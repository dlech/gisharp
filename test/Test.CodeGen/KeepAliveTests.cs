// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using NUnit.Framework;

namespace GISharp.Test.CodeGen
{
    /// <summary>
    /// Finds a forgotten <c>GC.KeepAlive()</c> in the source of the libraries
    /// (hand-written and generated).
    /// </summary>
    /// <remarks>
    /// Without it, the garbage collector can finalize an object, and free its
    /// unmanaged memory, while a call still uses the pointer read from it (in
    /// an optimized build only, so other tests don't notice).
    ///
    /// The rule: in a member that reads the pointer of an object (an
    /// <c>Opaque</c>), something keeps the object alive after each use of the
    /// pointer, also of one stored in a local variable.
    ///
    /// (An object is still alive at a use if any code that can run after it
    /// uses the object, so a <c>GC.KeepAlive()</c> in a branch is enough.)
    ///
    /// What the rule doesn't see:
    /// <list type="bullet">
    /// <item>a pointer stored in a field, a tuple or a <c>Span</c>, got from a
    /// call or a <c>fixed</c> array, or returned to the caller</item>
    /// <item><c>this</c> in a member that returns a pointer or a ref struct:
    /// taken to be of its object, so its callers in the source are checked
    /// instead</item>
    /// <item>objects of other types, e.g. <c>OwnedValue</c>, a delegate passed
    /// as a function pointer, or the <c>Owner</c> of an unowned array</item>
    /// <item>a <c>GC.KeepAlive()</c> outside of the lambda that uses the
    /// pointer, which may run later</item>
    /// </list>
    /// </remarks>
    public class KeepAliveTests
    {
        // Members that don't need it, with the reason.
        static readonly Dictionary<string, string> exceptions = new()
        {
            ["OpaqueInt.Value: this"] = "the pointer is the value",
            ["Object.CreateView: this"] = "it has a reference of its own",
            ["CPtrArrayExtensions.ToWeakCPtrArray: x"] = "its callers are checked",
        };

        const string opaque = """
            using System;
            namespace GISharp.Runtime
            {
                public interface IOpaque { IntPtr UnsafeHandle { get; } }
                public abstract class Opaque : IOpaque, IDisposable
                {
                    protected IntPtr handle;
                    public virtual IntPtr UnsafeHandle => handle;
                    public void Dispose() { }
                }
                public class Weak : Opaque { }
                public static class Extensions
                {
                    public static extern Weak ToWeakCPtrArray(this Opaque[] x);
                }
            }
            """;

        static readonly SymbolDisplayFormat nameFormat = new(
            typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypes,
            memberOptions: SymbolDisplayMemberOptions.IncludeContainingType
        );

        static readonly MetadataReference[] references = (
            (string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!
        )
            .Split(Path.PathSeparator)
            .Where(x => !Path.GetFileName(x).StartsWith("GISharp", StringComparison.Ordinal))
            .Select(x => (MetadataReference)MetadataReference.CreateFromFile(x))
            .ToArray();

        static CSharpCompilation Compile(IEnumerable<SyntaxTree> trees) =>
            CSharpCompilation.Create(
                "Test",
                trees,
                references,
                new(OutputKind.DynamicallyLinkedLibrary, allowUnsafe: true)
            );

        // whether the value points into the object (the caller must keep the
        // object alive then)
        static bool IsPointer(ITypeSymbol type) =>
            type.TypeKind is TypeKind.Pointer or TypeKind.FunctionPointer
            || type.SpecialType is SpecialType.System_IntPtr or SpecialType.System_UIntPtr
            || type.IsRefLikeType;

        static ITypeSymbol? GetReturnType(ISymbol member, out bool isRef)
        {
            isRef =
                member
                    is IMethodSymbol { RefKind: not RefKind.None }
                        or IPropertySymbol { RefKind: not RefKind.None };
            return member switch
            {
                IMethodSymbol x => x.ReturnType,
                IPropertySymbol x => x.Type,
                _ => null,
            };
        }

        static bool IsOpaque(ITypeSymbol? type)
        {
            if (type is ITypeParameterSymbol parameter)
            {
                return parameter.ConstraintTypes.Any(IsOpaque);
            }
            for (; type is not null; type = type.BaseType)
            {
                if (type.Name is "Opaque" or "IOpaque")
                {
                    return true;
                }
            }
            return false;
        }

        // Gets where the value of a read is used: the read itself, or the uses
        // of the local variables that it is stored in.
        static IEnumerable<SyntaxNode> GetUses(
            SyntaxNode member,
            SyntaxNode read,
            SemanticModel model,
            HashSet<ISymbol> locals
        )
        {
            // (casts, dereferences etc. of it)
            var value = read;
            while (
                value.Parent
                    is CastExpressionSyntax
                        or ParenthesizedExpressionSyntax
                        or PostfixUnaryExpressionSyntax
                        or PrefixUnaryExpressionSyntax
                        or ConditionalExpressionSyntax
                        or MemberAccessExpressionSyntax
                        or BinaryExpressionSyntax
                        {
                            RawKind: (int)SyntaxKind.CoalesceExpression
                                or (int)SyntaxKind.AddExpression
                        }
            )
            {
                value = value.Parent;
            }
            var local = value.Parent switch
            {
                EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax x } =>
                    model.GetDeclaredSymbol(x),
                AssignmentExpressionSyntax x when x.Right == value => model
                    .GetSymbolInfo(x.Left)
                    .Symbol,
                _ => null,
            };
            if (local is not ILocalSymbol { Type: var type } || !IsPointer(type))
            {
                yield return read;
                yield break;
            }
            if (!locals.Add(local))
            {
                yield break;
            }
            foreach (var name in member.DescendantNodes().OfType<IdentifierNameSyntax>())
            {
                if (
                    name.Identifier.ValueText != local.Name
                    || !SymbolEqualityComparer.Default.Equals(
                        model.GetSymbolInfo(name).Symbol,
                        local
                    )
                    // (a write, or only the value)
                    || name.Parent is AssignmentExpressionSyntax assignment
                        && assignment.Left == name
                    || IsCompared(name)
                    || IsReturned(name)
                )
                {
                    continue;
                }
                foreach (var use in GetUses(member, name, model, locals))
                {
                    yield return use;
                }
            }
        }

        static bool IsCompared(SyntaxNode expression) =>
            expression.Parent
                is IsPatternExpressionSyntax
                    or BinaryExpressionSyntax
                    {
                        RawKind: (int)SyntaxKind.EqualsExpression
                            or (int)SyntaxKind.NotEqualsExpression
                    };

        // (the pointer itself, with casts)
        static bool IsReturned(SyntaxNode expression) =>
            expression
                .Ancestors()
                .SkipWhile(x => x is CastExpressionSyntax or ParenthesizedExpressionSyntax)
                .First() is ReturnStatementSyntax;

        // whether what keeps the object alive can't run after the use
        static bool IsSkipped(SyntaxNode member, SyntaxNode use, SyntaxNode keepAlive) =>
            // it is in another function, or in a branch that excludes the use
            keepAlive
                .Ancestors()
                .TakeWhile(x => x != member)
                .Any(x =>
                    !x.Contains(use)
                    && (
                        x
                            is CatchClauseSyntax
                                or AnonymousFunctionExpressionSyntax
                                or LocalFunctionStatementSyntax
                        || x is ElseClauseSyntax { Parent: IfStatementSyntax parent }
                            && parent.Statement.Contains(use)
                        || x is SwitchSectionSyntax { Parent: { } sections }
                            && sections
                                .ChildNodes()
                                .OfType<SwitchSectionSyntax>()
                                .Any(y => y.Contains(use))
                    )
                )
            // or the member is always left first
            || member
                .DescendantNodes(x =>
                    x is not (LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax)
                )
                .Where(x => x is ReturnStatementSyntax or ThrowStatementSyntax)
                .Any(x =>
                    x.Span.End > use.SpanStart
                    && x.SpanStart < keepAlive.SpanStart
                    && (
                        x.Contains(use)
                        || x.Parent is BlockSyntax or SwitchSectionSyntax && x.Parent.Contains(use)
                    )
                    && !keepAlive
                        .Ancestors()
                        .OfType<FinallyClauseSyntax>()
                        .Any(y => y.Parent!.Contains(x))
                );

        /// <summary>
        /// Gets the members of the trees that read a pointer and don't keep
        /// its object alive.
        /// </summary>
        static List<(string Name, SyntaxNode Read)> Check(
            CSharpCompilation compilation,
            IEnumerable<SyntaxTree> trees
        )
        {
            // the methods, accessors etc., with their method or property
            var members = new List<(ISymbol Symbol, SyntaxNode Syntax, SemanticModel Model)>();
            foreach (var tree in trees)
            {
                var model = compilation.GetSemanticModel(tree);
                foreach (var node in tree.GetRoot().DescendantNodes())
                {
                    if (
                        node
                        is BaseMethodDeclarationSyntax
                            or PropertyDeclarationSyntax { ExpressionBody: not null }
                            or IndexerDeclarationSyntax { ExpressionBody: not null }
                    )
                    {
                        members.Add((model.GetDeclaredSymbol(node)!, node, model));
                    }
                    else if (node is AccessorDeclarationSyntax)
                    {
                        var accessor = (IMethodSymbol)model.GetDeclaredSymbol(node)!;
                        members.Add(
                            (
                                accessor.MethodKind == MethodKind.PropertyGet
                                    ? accessor.AssociatedSymbol!
                                    : accessor,
                                node,
                                model
                            )
                        );
                    }
                }
            }

            // what gives the pointer of an object: UnsafeHandle and handle, and
            // members that return a pointer that they got from these
            var sources = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
            bool IsSource(ISymbol? symbol) =>
                symbol is IFieldSymbol { Name: "handle", ContainingType.Name: "Opaque" }
                || symbol is IPropertySymbol { Name: "UnsafeHandle" } property
                    && IsOpaque(property.ContainingType)
                // (an array of the pointers, which doesn't keep the objects)
                || symbol is IMethodSymbol { Name: "ToWeakCPtrArray" }
                || symbol is not null && sources.Contains(symbol.OriginalDefinition);

            IEnumerable<(SyntaxNode Node, ExpressionSyntax? Receiver)> GetReads(
                SyntaxNode member,
                SemanticModel model
            )
            {
                foreach (var name in member.DescendantNodes().OfType<SimpleNameSyntax>())
                {
                    if (
                        name.Identifier.ValueText
                            is not ("handle" or "UnsafeHandle" or "ToWeakCPtrArray")
                            && !sources.Any(x => x.Name == name.Identifier.ValueText)
                        || !IsSource(model.GetSymbolInfo(name).Symbol)
                        // (not nameof(), or a write)
                        || name.Ancestors()
                            .OfType<InvocationExpressionSyntax>()
                            .Any(x =>
                                x.Expression is IdentifierNameSyntax { Identifier.Text: "nameof" }
                            )
                    )
                    {
                        continue;
                    }
                    ExpressionSyntax expression = name;
                    ExpressionSyntax? receiver = null;
                    if (name.Parent is MemberAccessExpressionSyntax access && access.Name == name)
                    {
                        expression = access;
                        receiver = access.Expression;
                    }
                    else if (name.Parent is MemberBindingExpressionSyntax binding)
                    {
                        var conditional = binding
                            .Ancestors()
                            .OfType<ConditionalAccessExpressionSyntax>()
                            .First();
                        expression = conditional;
                        receiver = conditional.Expression;
                    }
                    if (
                        expression.Parent is AssignmentExpressionSyntax assignment
                            && (
                                assignment.Left == expression
                                || assignment.Left is IdentifierNameSyntax { Identifier.Text: "_" }
                            )
                        // (only the value of the pointer is used)
                        || IsCompared(expression)
                        || expression.Parent
                            is MemberAccessExpressionSyntax { Name.Identifier.Text: "GetHashCode" }
                    )
                    {
                        continue;
                    }
                    yield return (
                        expression,
                        receiver is null or ThisExpressionSyntax or BaseExpressionSyntax
                            ? null
                            : receiver
                    );
                }
            }

            for (var isNew = true; isNew; )
            {
                isNew = false;
                foreach (var (symbol, syntax, model) in members)
                {
                    if (
                        GetReturnType(symbol, out var isRef) is { } type
                        && (IsPointer(type) || isRef)
                        && !symbol.IsStatic
                        // (the caller owns what these return)
                        && !symbol.Name.StartsWith("Take", StringComparison.Ordinal)
                        && IsOpaque(symbol.ContainingType)
                        && !sources.Contains(symbol)
                        && GetReads(syntax, model).Any(x => x.Receiver is null)
                    )
                    {
                        isNew = sources.Add(symbol);
                    }
                }
            }

            // the members that keep their object alive, so calling one after
            // the last read is enough
            var keepers = members
                .Where(x =>
                    !x.Symbol.IsStatic
                    && x.Syntax.DescendantNodes()
                        .OfType<InvocationExpressionSyntax>()
                        .Any(x =>
                            x.ToString() is "GC.KeepAlive(this)" or "System.GC.KeepAlive(this)"
                        )
                )
                .Select(x => x.Symbol)
                .ToHashSet(SymbolEqualityComparer.Default);

            var violations = new List<(string, SyntaxNode)>();
            foreach (var (symbol, syntax, model) in members)
            {
                var reads = GetReads(syntax, model)
                    // (the caller of these keeps it alive: of Dispose(bool), it
                    // is Dispose() or the finalizer)
                    .Where(x =>
                        x.Receiver is not null
                        || !IsSource(symbol)
                            && symbol is not IMethodSymbol { Name: "Dispose", Parameters.Length: 1 }
                    )
                    .GroupBy(x => x.Receiver?.ToString() ?? "this");
                foreach (var read in reads)
                {
                    var (last, receiver) = read.Last();
                    var receiverSymbol = receiver is null
                        ? null
                        : model.GetSymbolInfo(receiver).Symbol;
                    // (an element is kept by its array)
                    var names = new HashSet<string> { read.Key };
                    if (receiver is ElementAccessExpressionSyntax element)
                    {
                        names.Add(element.Expression.ToString());
                    }
                    if (
                        receiverSymbol?.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax()
                        is VariableDeclaratorSyntax { Initializer.Value: var initializer }
                    )
                    {
                        names.UnionWith(
                            initializer
                                .DescendantNodesAndSelf()
                                .OfType<ElementAccessExpressionSyntax>()
                                .Select(x => x.Expression.ToString())
                        );
                    }
                    if (
                        receiverSymbol?.DeclaringSyntaxReferences.FirstOrDefault()?.GetSyntax()
                        is ForEachStatementSyntax loop
                    )
                    {
                        names.Add(loop.Expression.ToString());
                    }
                    // (or the elements that a lambda gets)
                    if (
                        receiverSymbol is IParameterSymbol
                        && receiver!
                            .Ancestors()
                            .OfType<AnonymousFunctionExpressionSyntax>()
                            .FirstOrDefault()
                            ?.Parent?.Parent?.Parent
                            is InvocationExpressionSyntax
                            {
                                Expression: MemberAccessExpressionSyntax { Expression: var source }
                            }
                    )
                    {
                        names.Add(source.ToString());
                    }
                    bool IsKept(SyntaxNode use) =>
                        syntax
                            .DescendantNodes()
                            .OfType<InvocationExpressionSyntax>()
                            .Any(x =>
                                (
                                    x.Expression.ToString()
                                        is "GC.KeepAlive"
                                            or "System.GC.KeepAlive"
                                        && x.SpanStart > use.SpanStart
                                        && !IsSkipped(syntax, use, x)
                                    // (nothing frees it after that)
                                    || x.Expression.ToString() == "GC.SuppressFinalize"
                                        && x.SpanStart > last.SpanStart
                                        && !IsSkipped(syntax, last, x)
                                )
                                && names.Contains(x.ArgumentList.Arguments[0].Expression.ToString())
                            )
                        || syntax
                            .DescendantNodes()
                            .OfType<InvocationExpressionSyntax>()
                            .Any(x =>
                                x.SpanStart > use.Span.End
                                && !IsSkipped(syntax, use, x)
                                && x.Expression.ToString() == $"{read.Key}.Dispose"
                            )
                        || receiver is null
                            && syntax
                                .DescendantNodes()
                                .OfType<IdentifierNameSyntax>()
                                .Any(x =>
                                    x.SpanStart
                                        > use.FirstAncestorOrSelf<StatementSyntax>()?.Span.End
                                    && x.Parent is not MemberAccessExpressionSyntax
                                    && !IsSkipped(syntax, use, x)
                                    && model.GetSymbolInfo(x).Symbol is { } symbol
                                    && (
                                        keepers.Contains(symbol.OriginalDefinition)
                                        || symbol.Name == "Dispose"
                                    )
                                )
                        // written to after it (e.g. with the result of the call)
                        || syntax
                            .DescendantNodes()
                            .OfType<AssignmentExpressionSyntax>()
                            .Any(x =>
                                !IsSkipped(syntax, use, x)
                                && x.Span.End > use.Span.End
                                && x.Left.ToString().Replace("this.", "")
                                    == (receiver is null ? "handle" : $"{read.Key}.handle")
                            )
                        // a conversion to a ref struct, which the caller gets
                        || symbol
                            is IMethodSymbol
                            {
                                MethodKind: MethodKind.Conversion,
                                ReturnType.IsRefLikeType: true
                            }
                        // disposed at the end of the member
                        || receiverSymbol is ILocalSymbol local
                            && local.DeclaringSyntaxReferences[0].GetSyntax().Parent?.Parent
                                is LocalDeclarationStatementSyntax { UsingKeyword.RawKind: not 0 }
                                    or UsingStatementSyntax
                        // returned to unmanaged code, which doesn't own it:
                        // nothing here can keep it
                        || receiverSymbol?.Name == "ret"
                            && symbol
                                .GetAttributes()
                                .Any(x => x.AttributeClass?.Name == "UnmanagedCallersOnlyAttribute")
                        // never collected
                        || receiverSymbol is IFieldSymbol { IsStatic: true, IsReadOnly: true };
                    var locals = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
                    if (
                        read.SelectMany(x => GetUses(syntax, x.Node, model, locals))
                            .FirstOrDefault(x => !IsKept(x)) is
                        { } use
                    )
                    {
                        violations.Add(($"{symbol.ToDisplayString(nameFormat)}: {read.Key}", use));
                    }
                }
            }
            return violations;
        }

        static string GetSourceDirectory([CallerFilePath] string path = "") =>
            Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, "..", "..", "src"));

        [Test]
        public void TestLibraries()
        {
            var src = GetSourceDirectory();
            var separator = Path.DirectorySeparatorChar;
            var trees = new[] { "Runtime", "Lib" }
                .SelectMany(x =>
                    Directory.EnumerateFiles(
                        Path.Combine(src, x),
                        "*.cs",
                        SearchOption.AllDirectories
                    )
                )
                .Where(x =>
                    !x.Contains($"{separator}obj{separator}")
                    && !x.Contains($"{separator}bin{separator}")
                )
                .AsParallel()
                .Select(x => CSharpSyntaxTree.ParseText(File.ReadAllText(x), path: x))
                .ToArray();
            var violations = Check(Compile(trees), trees).Select(x => x.Name).ToHashSet();
            Assert.That(
                violations.Where(x => !exceptions.ContainsKey(x)).Order(),
                Is.Empty,
                "these need a GC.KeepAlive() after the last use of the pointer"
            );
            Assert.That(exceptions.Keys.Except(violations), Is.Empty, "no longer needed");
        }

        static string[] CheckMembers(string members)
        {
            var tree = CSharpSyntaxTree.ParseText(
                $$"""
                using System;
                using GISharp.Runtime;
                unsafe class Thing : Opaque
                {
                    static extern int f(IntPtr x);
                    static extern int f(IntPtr x, int y);
                    static extern IntPtr g(IntPtr x);
                    int Size { get { var ret = f(UnsafeHandle); GC.KeepAlive(this); return ret; } }
                    {{members}}
                }
                """
            );
            var compilation = Compile([CSharpSyntaxTree.ParseText(opaque), tree]);
            Assert.That(
                compilation
                    .GetDiagnostics()
                    .Where(x => x.Severity == DiagnosticSeverity.Error && x.Id != "CS0501"),
                Is.Empty
            );
            return Check(compilation, [tree]).Select(x => x.Name).ToArray();
        }

        [TestCase("int A => f(UnsafeHandle);", "this")]
        [TestCase("int A() { var x = handle; return f(x); }", "this")]
        [TestCase("static int A(Thing t) => f(t.UnsafeHandle);", "t")]
        [TestCase("static int A(Thing? t) => f(t?.UnsafeHandle ?? default);", "t")]
        // (of a type parameter)
        [TestCase("static int A<T>(T t) where T : Opaque => f(t.UnsafeHandle);", "t")]
        // (kept before the read only)
        [TestCase("int A() { GC.KeepAlive(this); return f(UnsafeHandle); }", "this")]
        // (skipped by a return)
        [TestCase(
            "int A(bool b) { var x = f(UnsafeHandle); if (b) { return f(handle); } GC.KeepAlive(this); return x; }",
            "this"
        )]
        // (each accessor is checked)
        [TestCase(
            "int A { get { var x = f(handle); GC.KeepAlive(this); return x; } set { f(handle, value); } }",
            "this"
        )]
        // (through a member that returns the pointer)
        [TestCase("IntPtr P => handle; int A => f(P);", "this")]
        [TestCase("ReadOnlySpan<int> P => new((void*)handle, 1); int A => P[0];", "this")]
        // (Size keeps it alive only until it is called)
        [TestCase("int A => f(handle, Size);", "this")]
        [TestCase("int A() { var x = handle; var n = Size; return f(x, n); }", "this")]
        // (kept before the last use only)
        [TestCase("int A() { var x = handle; GC.KeepAlive(this); return f(x); }", "this")]
        [TestCase(
            "int A() { var x = handle; var y = (int*)x; GC.KeepAlive(this); return *y; }",
            "this"
        )]
        [TestCase("static void A(Thing @in) { var @x = @in.handle; f(@x); }", "@in")]
        // (left before it)
        [TestCase(
            "void A(bool b) { if (b) { f(handle); throw new Exception(); } GC.KeepAlive(this); }",
            "this"
        )]
        [TestCase(
            "int A(int i) { switch (i) { case 1: return f(handle); } GC.KeepAlive(this); return 0; }",
            "this"
        )]
        [TestCase("void A(bool b) { if (b) { f(handle); return; } handle = default; }", "this")]
        // (an array of pointers)
        [TestCase("static int A(Thing[] t) => f(t.ToWeakCPtrArray().UnsafeHandle);", "t")]
        // (kept in the other branch, or in a lambda, only)
        [TestCase(
            "void A(bool b) { if (b) { f(handle); } else { f(handle, 1); GC.KeepAlive(this); } }",
            "this"
        )]
        [TestCase("void A() { f(handle); Action a = () => GC.KeepAlive(this); }", "this")]
        // (called for what it does)
        [TestCase("IntPtr P(int x) { f(handle, x); return handle; } void A() { P(1); }", "this")]
        // (of an interface)
        [TestCase("static int A<T>(T t) where T : IOpaque => f(t.UnsafeHandle);", "t")]
        // (the other object isn't kept)
        [TestCase("int A(Thing t) { var x = f(t.handle); GC.KeepAlive(this); return x; }", "t")]
        [TestCase("static Thing N => new(); int A() => f(N.UnsafeHandle);", "N")]
        public void TestForgotten(string members, string name)
        {
            Assert.That(
                CheckMembers(members),
                Has.One.EndsWith($".A: {name}").Or.One.Contains($".A.set: {name}")
            );
        }

        [TestCase("int A { get { var x = f(handle); GC.KeepAlive(this); return x; } }")]
        [TestCase("static void A(Thing t) { f(t.UnsafeHandle); GC.KeepAlive(t); }")]
        [TestCase("static void A() { using var t = new Thing(); f(t.UnsafeHandle); }")]
        [TestCase("static void A() { using (var t = new Thing()) { f(t.UnsafeHandle); } }")]
        [TestCase("static readonly Thing t = new(); static int A() => f(t.UnsafeHandle);")]
        // (also after a return without a read)
        [TestCase(
            "void A() { var x = handle; if (x == default) { return; } f(x); GC.KeepAlive(this); }"
        )]
        [TestCase(
            "int A() { var x = handle; if (x == default) { return 0; } f(x); GC.KeepAlive(this); return 1; }"
        )]
        [TestCase(
            "int A(bool b) { if (b) { f(handle); GC.KeepAlive(this); return 0; } return 1; }"
        )]
        [TestCase("void A(bool b) { f(handle); if (b) { GC.KeepAlive(this); } }")]
        [TestCase(
            "void A() { if (f(UnsafeHandle) == 0) { return; } f(handle); GC.KeepAlive(this); }"
        )]
        [TestCase("static void A(Thing t) { f(t.handle); t.Dispose(); }")]
        [TestCase("static void A(Thing t) { try { f(t.handle); } finally { t.Dispose(); } }")]
        [TestCase("int A() { try { return f(handle); } finally { GC.KeepAlive(this); } }")]
        // (the caller keeps it alive)
        [TestCase("IntPtr A => handle;")]
        // (its result is stored in the object)
        [TestCase("void A() { handle = g(handle); }")]
        [TestCase("void A() { f(handle); Dispose(); }")]
        [TestCase("void A() { f(handle); _ = Size; }")]
        [TestCase(
            "static void A(Thing[] t) { using var x = t.ToWeakCPtrArray(); f(x.UnsafeHandle); GC.KeepAlive(t); }"
        )]
        // (only the value)
        [TestCase("bool A(Thing t) => handle == t.handle;")]
        [TestCase("string A => nameof(handle);")]
        [TestCase(
            "static void A(Thing[] ts) { foreach (var t in ts) { f(t.handle); } GC.KeepAlive(ts); }"
        )]
        [TestCase("static void A(Thing[] ts) { f(ts[0].handle); GC.KeepAlive(ts); }")]
        [TestCase("static void A(Thing[] ts) { var t = ts[0]; f(t.handle); GC.KeepAlive(ts); }")]
        public void TestKept(string members)
        {
            Assert.That(CheckMembers(members), Is.Empty);
        }
    }
}
