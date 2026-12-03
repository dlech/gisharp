// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace GISharp.Analyzers
{
    /// <summary>
    /// Generates the members that every class defined in C# with
    /// <c>[GType]</c> (a subclass of GObject.Object) needs: the constructor
    /// for an object that GLib creates, the <c>ConstructProperties</c> of the
    /// class and the constructors that take it, and the code that GLib's
    /// <c>set_property</c> and <c>get_property</c> of the class call.
    /// </summary>
    /// <remarks>
    /// The class, and any class that it is nested in, must be
    /// <c>partial</c>. A member that the class already declares (e.g. its
    /// own constructor for a handle) is not generated.
    /// </remarks>
    [Generator(LanguageNames.CSharp)]
    public sealed class GTypeClassGenerator : IIncrementalGenerator
    {
        const string GTypeAttribute = "GISharp.Runtime.GTypeAttribute";
        const string GPropertyAttribute = "GISharp.Runtime.GPropertyAttribute";
        const string ObjectType = "GISharp.Lib.GObject.Object";
        const string ObsoleteAttribute = "System.ObsoleteAttribute";
        const string ExperimentalAttribute =
            "System.Diagnostics.CodeAnalysis.ExperimentalAttribute";
        const string Global = "global::";
        const string PropertyValues = "global::GISharp.Lib.GObject.Object.PropertyValues";
        const string Never =
            "[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]";

        internal static readonly DiagnosticDescriptor NotPartial = new(
            "GI1001",
            "A class defined in C# with [GType] must be partial",
            "The class '{0}' (and any class that it is nested in) must be partial, and not file-local, so that the source generator can generate its code for GLib",
            "Usage",
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor HandleConstructorBody = new(
            "GI1002",
            "The constructor for a handle should do nothing",
            "The constructor for a handle of '{0}' should do nothing: an object made by another constructor skips it, and an object that GLib creates skips the others; initialize members where they are declared",
            "Usage",
            DiagnosticSeverity.Warning,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor NoParentConstructor = new(
            "GI1003",
            "The parent of a class defined in C# with [GType] has no constructor for the generated ones",
            "Not all constructors of '{0}' are generated, as its parent '{1}' lacks {2}",
            "Usage",
            DiagnosticSeverity.Warning,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor PrimaryConstructor = new(
            "GI1004",
            "A class defined in C# with [GType] must not have a primary constructor",
            "The class '{0}' has a primary constructor, which every other constructor must call, so no constructors are generated for it: neither the one for an object that GLib creates (as GtkBuilder does), nor those that take its ConstructProperties",
            "Usage",
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor Generic = new(
            "GI1005",
            "A class defined in C# with [GType] should not be generic",
            "The class '{0}' is generic, or nested in a generic class: its members are not generated, and GLib can create an object of it only by a public constructor for a handle that it declares, and of a subclass only by one that the subclass can call",
            "Usage",
            DiagnosticSeverity.Warning,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor NotInitialized = new(
            "GI1006",
            "A member of a class defined in C# with [GType] that can't be null should be initialized where it is declared",
            "'{1}' of '{0}' is not initialized where it is declared: the generated constructors (as the one for an object that GLib creates) leave it null; initialize it there, or make it nullable",
            "Usage",
            DiagnosticSeverity.Warning,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor LanguageVersionTooLow = new(
            "GI1007",
            "A class defined in C# with [GType] needs C# 9 or later",
            "The members of '{0}' are not generated: they need C# 9 or later (init accessors)",
            "Usage",
            DiagnosticSeverity.Warning,
            isEnabledByDefault: true
        );

        static readonly SymbolDisplayFormat typeFormat =
            SymbolDisplayFormat.FullyQualifiedFormat.AddMiscellaneousOptions(
                SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier
            );

        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            var classes = context.SyntaxProvider.ForAttributeWithMetadataName(
                GTypeAttribute,
                static (node, _) => node is ClassDeclarationSyntax,
                static (ctx, _) => Generate((INamedTypeSymbol)ctx.TargetSymbol, null)
            );
            context.RegisterSourceOutput(classes, static (spc, result) =>
            {
                if (result?.Source is not null)
                {
                    spc.AddSource(result.HintName, result.Source);
                }
            });
        }

        // (equatable, with no symbols or syntax, so the pipeline caches it)
        sealed class Result : System.IEquatable<Result>
        {
            public string HintName = "";
            public string? Source;

            public bool Equals(Result? other) =>
                other is not null && HintName == other.HintName && Source == other.Source;

            public override bool Equals(object? obj) => Equals(obj as Result);

            public override int GetHashCode() =>
                HintName.GetHashCode() ^ (Source?.GetHashCode() ?? 0);
        }

        // the diagnostics of a class, for GTypeClassAnalyzer (of the
        // compilation with the generated code)
        internal static void Analyze(
            INamedTypeSymbol type,
            List<Diagnostic> diagnostics,
            GeneratedCode? code
        )
        {
            Generate(type, diagnostics);
            if (code is not null)
            {
                AddNotInitialized(type, diagnostics, code);
            }
        }

        // the generated code of a compilation without its suppression of
        // CS8618 and CS9264, in one copy of the compilation (made once, for
        // all of its classes: the compiler binds each part of it once)
        internal sealed class GeneratedCode
        {
            readonly System.Lazy<(Compilation, Dictionary<SyntaxTree, SyntaxTree>)> copy;

            public GeneratedCode(Compilation compilation)
            {
                copy = new(() =>
                {
                    var trees = new Dictionary<SyntaxTree, SyntaxTree>();
                    foreach (var tree in compilation.SyntaxTrees)
                    {
                        if (
                            tree.FilePath.EndsWith(".GType.g.cs", System.StringComparison.Ordinal)
                            && WithoutSuppression(tree) is { } changed
                        )
                        {
                            trees.Add(tree, changed);
                        }
                    }
                    var copy = compilation
                        .RemoveSyntaxTrees(trees.Keys)
                        .AddSyntaxTrees(trees.Values);
                    return (copy, trees);
                });
            }

            // the semantic model of the generated code without its
            // suppression, by its hint name
            public SemanticModel? GetSemanticModel(string hintName)
            {
                var (compilation, trees) = copy.Value;
                foreach (var pair in trees)
                {
                    var path = pair.Key.FilePath;
                    if (
                        path == hintName
                        || path.EndsWith("/" + hintName, System.StringComparison.Ordinal)
                        || path.EndsWith("\\" + hintName, System.StringComparison.Ordinal)
                    )
                    {
                        return compilation.GetSemanticModel(pair.Value);
                    }
                }
                return null;
            }

            static SyntaxTree? WithoutSuppression(SyntaxTree tree)
            {
                var text = tree.GetText();
                var pragma = text.Lines.FirstOrDefault(x =>
                    x.ToString()
                        .StartsWith("#pragma warning disable ", System.StringComparison.Ordinal)
                );
                if (pragma.Text is null)
                {
                    return null;
                }
                return tree.WithChangedText(
                    text.WithChanges(
                        new TextChange(
                            new TextSpan(pragma.EndIncludingLineBreak, 0),
                            "#pragma warning restore CS8618, CS9264\n"
                        )
                    )
                );
            }
        }

        // GI1006: the members that the generated constructors leave null,
        // as the compiler reports them (CS8618, CS9264, e.g. not of a
        // property whose getter handles a field that is null), in the
        // generated code without its suppression of them; not of the
        // private constructor with ConstructProperties of a class that
        // declares its own, which call it, and initialize them
        static void AddNotInitialized(
            INamedTypeSymbol type,
            List<Diagnostic> diagnostics,
            GeneratedCode code
        )
        {
            if (!IsDefinedInCSharp(type) || !IsObject(type))
            {
                return;
            }
            // (the members that it may be, not initialized where declared)
            var candidates = NotInitializedMembers(type, required: false).ToList();
            if (candidates.Count == 0)
            {
                return;
            }
            var model = code.GetSemanticModel(HintName(type));
            if (model is null)
            {
                return;
            }
            var root = model.SyntaxTree.GetRoot();
            var reported = new HashSet<string>();
            foreach (var diagnostic in model.GetDiagnostics())
            {
                if (diagnostic.Id is not ("CS8618" or "CS9264"))
                {
                    continue;
                }
                var constructor = root.FindToken(diagnostic.Location.SourceSpan.Start)
                    .Parent?.AncestorsAndSelf()
                    .OfType<ConstructorDeclarationSyntax>()
                    .FirstOrDefault();
                if (constructor?.Modifiers.Any(SyntaxKind.PrivateKeyword) == true)
                {
                    continue;
                }
                // (the member's name, the first that the message quotes)
                var message = diagnostic.GetMessage(CultureInfo.InvariantCulture);
                var start = message.IndexOf('\'');
                var end = start < 0 ? -1 : message.IndexOf('\'', start + 1);
                if (end < 0)
                {
                    continue;
                }
                var memberName = message.Substring(start + 1, end - start - 1);
                foreach (var (member, location) in candidates)
                {
                    if (member.Name == memberName && reported.Add(memberName))
                    {
                        diagnostics.Add(
                            Diagnostic.Create(NotInitialized, location, type.Name, member.Name)
                        );
                    }
                }
            }
        }

        // (hint names are compared ignoring case: by the hash of the name)
        static string HintName(INamedTypeSymbol type) =>
            type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)
                .Replace(Global, "")
                .Replace("@", "")
                .Replace('<', '_')
                .Replace('>', '_')
            + $".{Hash(type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)):x8}"
            + ".GType.g.cs";

        // a property of the class with [GProperty] (or implementing a
        // property of an interface that has it)
        sealed class GProperty
        {
            public IPropertySymbol Symbol = null!;
            public string Name = "";

            // (registered as a GObject property, see GetGProperties())
            public bool IsRegistered;
            public IMethodSymbol? SetMethod;
            public IMethodSymbol? GetMethod;

            // (an explicit implementation is accessed through its interface)
            public string Access = "";
        }

        // the generated code of the class, or (with diagnostics) its
        // diagnostics only
        static Result? Generate(INamedTypeSymbol type, List<Diagnostic>? diagnostics)
        {
            if (!IsDefinedInCSharp(type) || !IsObject(type))
            {
                return null;
            }
            var result = new Result { HintName = HintName(type) };

            if (
                type.DeclaringSyntaxReferences.FirstOrDefault()?.SyntaxTree.Options
                is CSharpParseOptions { LanguageVersion: < LanguageVersion.CSharp9 }
            )
            {
                diagnostics?.Add(
                    Diagnostic.Create(
                        LanguageVersionTooLow,
                        type.Locations.FirstOrDefault(),
                        type.Name
                    )
                );
                return null;
            }

            if (IsGeneric(type))
            {
                diagnostics?.Add(
                    Diagnostic.Create(Generic, type.Locations.FirstOrDefault(), type.Name)
                );
                return null;
            }

            // (declared in the source, not generated: the analyzer sees the
            // compilation with the generated ones)
            var constructors = type
                .InstanceConstructors.Where(x => !x.IsImplicitlyDeclared && !IsGeneratedHere(x))
                .ToList();
            var hasHandleConstructor = constructors.Any(IsHandleConstructor);
            foreach (var constructor in constructors.Where(IsHandleConstructor))
            {
                var syntax = (constructor.PartialImplementationPart ?? constructor)
                    .DeclaringSyntaxReferences.Select(x => x.GetSyntax())
                    .OfType<ConstructorDeclarationSyntax>()
                    .FirstOrDefault();
                if (
                    syntax
                    is { ExpressionBody: not null }
                        or { Body.Statements.Count: > 0 }
                        or { Initializer.ThisOrBaseKeyword.RawKind: (int)SyntaxKind.ThisKeyword }
                )
                {
                    diagnostics?.Add(
                        Diagnostic.Create(
                            HandleConstructorBody,
                            syntax.Identifier.GetLocation(),
                            type.Name
                        )
                    );
                }
            }
            // (every other constructor must call its primary constructor:
            // none is generated; also with GI1001, which partial doesn't fix)
            var primary = HasPrimaryConstructor(type);
            if (primary)
            {
                // (also for an abstract class: without its generated
                // constructors, a subclass has none to chain to)
                diagnostics?.Add(
                    Diagnostic.Create(
                        PrimaryConstructor,
                        type.Locations.FirstOrDefault(),
                        type.Name
                    )
                );
            }
            if (!IsPartial(type))
            {
                // (an error even with a constructor for a handle, with which
                // it works today: the runtime sets and gets its properties
                // by reflection, which is to go)
                diagnostics?.Add(
                    Diagnostic.Create(NotPartial, type.Locations.FirstOrDefault(), type.Name)
                );
                return null;
            }

            var hasValuesConstructor = constructors.Any(IsValuesConstructor);
            var hasParameterless = constructors.Any(x => x.Parameters.Length == 0);
            // (also the one for a handle, which a class declares to initialize
            // something, which a constructor without parameters would not)
            var declaresConstructors = constructors.Count > 0;
            // (a member of its own by the name, not the generated struct)
            var hasOwnStruct =
                type.GetMembers("ConstructProperties").Any(x => !IsGeneratedHere(x))
                || type.Name == "ConstructProperties";

            var hasStructConstructor = constructors.Any(x =>
                x.Parameters.Length == 1 && IsGeneratedStruct(x.Parameters[0], type)
            );
            var generateHandleConstructor = !primary && !hasHandleConstructor;
            var generateConstructors = !primary;
            var parent = type.BaseType!;
            var missing = new List<string>();
            if (generateHandleConstructor && !HasConstructor(parent, type, handle: true))
            {
                generateHandleConstructor = false;
                missing.Add(
                    "an accessible constructor for a handle, which the one for an object that GLib creates calls"
                );
            }
            if (
                generateConstructors
                && !hasValuesConstructor
                && !HasConstructor(parent, type, handle: false)
            )
            {
                generateConstructors = false;
                // (the ones that it would generate; one without parameters
                // exists anyway where the parent has one that base() can
                // call: the one that C# declares, or the generated one that
                // replaces it)
                var dropped = new List<string>();
                if (!type.IsSealed)
                {
                    dropped.Add("with PropertyValues");
                }
                if (!hasOwnStruct && !hasStructConstructor)
                {
                    dropped.Add("with ConstructProperties");
                }
                if (!declaresConstructors && !HasParameterless(parent, type, declared: false))
                {
                    dropped.Add("without parameters");
                }
                if (dropped.Count > 0)
                {
                    missing.Add(
                        (missing.Count == 0 ? "an accessible constructor" : "one")
                            + " for PropertyValues, which "
                            + (dropped.Count == 1 ? "the one " : "the ones ")
                            + string.Join(", ", dropped.Take(dropped.Count - 1))
                            + (dropped.Count > 1 ? " and " : "")
                            + dropped[dropped.Count - 1]
                            + (dropped.Count == 1 ? " calls" : " call")
                    );
                }
            }
            if (missing.Count > 0)
            {
                diagnostics?.Add(
                    Diagnostic.Create(
                        NoParentConstructor,
                        type.Locations.FirstOrDefault(),
                        type.Name,
                        parent.Name,
                        string.Join(", and ", missing)
                    )
                );
            }
            var declaresOthers = constructors.Any(x =>
                !IsHandleConstructor(x) && !IsValuesConstructor(x)
            );
            // (GI1006: by AddNotInitialized(), of the generated code; of a
            // required member, which the compiler doesn't report, here)
            if (generateHandleConstructor)
            {
                foreach (var (member, location) in NotInitializedMembers(type, required: true))
                {
                    diagnostics?.Add(
                        Diagnostic.Create(NotInitialized, location, type.Name, member.Name)
                    );
                }
            }
            if (diagnostics is not null)
            {
                return null;
            }

            var properties = GetGProperties(type);

            var name = Escape(type.Name);
            var sb = new StringBuilder();
            // (the diagnostic IDs of the obsolete and experimental members that
            // the generated code uses: not a use of them)
            var ids = new SortedSet<string>(System.StringComparer.Ordinal)
            {
                "CS0612",
                "CS0618",
                "CS8601",
                "CS8618",
                "CS9264",
            };
            for (var t = type.BaseType; t is not null; t = t.BaseType)
            {
                AddIds(t, ids);
            }
            foreach (
                var constructor in type.BaseType!.InstanceConstructors.Concat(
                    type.InstanceConstructors
                )
            )
            {
                foreach (var attribute in constructor.GetAttributes())
                {
                    AddId(attribute, ids);
                }
            }
            var ns = type.ContainingNamespace;
            if (ns is { IsGlobalNamespace: false })
            {
                sb.Append("namespace ")
                    .AppendLine(string.Join(".", Namespaces(ns).Select(x => Escape(x.Name))));
                sb.AppendLine("{");
            }
            var containing = new List<INamedTypeSymbol>();
            for (var t = type.ContainingType; t is not null; t = t.ContainingType)
            {
                containing.Insert(0, t);
            }
            foreach (var t in containing)
            {
                sb.Append("partial ").Append(Keyword(t)).Append(' ').AppendLine(Escape(t.Name));
                sb.AppendLine("{");
            }
            sb.Append("partial class ").AppendLine(name);
            sb.AppendLine("{");

            if (generateHandleConstructor)
            {
                sb.AppendLine(
                    $$"""
                    /// <summary>
                    /// For an object that GLib creates (e.g. GtkBuilder, or
                    /// g_object_new()): for internal runtime use only.
                    /// </summary>
                    {{Never}}
                    public {{name}}(global::System.IntPtr handle, global::GISharp.Runtime.Transfer ownership) : base(handle, ownership)
                    {
                    }

                    """
                );
            }

            if (!hasOwnStruct)
            {
                AppendConstructProperties(sb, type, properties, ids);
            }

            var valuesConstructor = hasValuesConstructor;
            if (generateConstructors && !type.IsSealed && !hasValuesConstructor)
            {
                sb.AppendLine(
                    $$"""
                    /// <summary>
                    /// Creates a new object of this class with properties.
                    /// </summary>
                    /// <param name="properties">
                    /// the values of the properties that were set
                    /// </param>
                    {{Never}}
                    protected {{name}}({{PropertyValues}} properties) : base(properties)
                    {
                    }

                    """
                );
                valuesConstructor = true;
            }
            var chain = valuesConstructor ? "this" : "base";
            // (its own constructors, but for a handle: the ones to make it
            // with, which may call this one)
            if (generateConstructors && !hasOwnStruct && !hasStructConstructor)
            {
                // (of an abstract class: for its own constructors, and for
                // those of its subclasses)
                var structAccess = declaresOthers
                    ? "private"
                    : (
                        HasOverloadResolutionPriority(type)
                            ? "[global::System.Runtime.CompilerServices.OverloadResolutionPriority(1)]\n"
                            : ""
                    ) + (type.IsAbstract ? "protected" : "public");
                sb.AppendLine(
                    $$"""
                    /// <summary>
                    /// Creates a new <see cref="{{name}}"/> with
                    /// <paramref name="properties"/> (g_object_new()).
                    /// </summary>
                    /// <param name="properties">
                    /// the properties, by the members that are set
                    /// </param>
                    {{structAccess}} {{name}}(ConstructProperties properties) : {{chain}}(properties.GetValues())
                    {
                    }

                    """
                );
            }
            if (
                !generateConstructors
                && generateHandleConstructor
                && !declaresConstructors
                && HasParameterless(parent, type, declared: false)
            )
            {
                // (the one that C# would declare, which the one for a handle
                // replaces)
                var access = type.IsAbstract ? "protected" : "public";
                sb.AppendLine(
                    $$"""
                    /// <summary>
                    /// Creates a new <see cref="{{name}}"/>.
                    /// </summary>
                    {{access}} {{name}}() : base()
                    {
                    }

                    """
                );
            }
            if (generateConstructors && !declaresConstructors && !hasParameterless)
            {
                // (as the one that C# declares for a class without any; by
                // the parent's own, which C# would call, of a class defined
                // in C#, not of a class from C, whose one makes an object of
                // its own type)
                var access = type.IsAbstract ? "protected" : "public";
                var initializer =
                    IsDefinedInCSharp(parent) && HasParameterless(parent, type, declared: true)
                        ? "base()"
                        : $"{chain}({PropertyValues}.Empty)";
                sb.AppendLine(
                    $$"""
                    /// <summary>
                    /// Creates a new <see cref="{{name}}"/> (g_object_new()).
                    /// </summary>
                    {{access}} {{name}}() : {{initializer}}
                    {
                    }

                    """
                );
            }

            AppendDispatch(sb, type, properties);

            sb.AppendLine("}");
            foreach (var _ in containing)
            {
                sb.AppendLine("}");
            }
            if (ns is { IsGlobalNamespace: false })
            {
                sb.AppendLine("}");
            }
            var header = new StringBuilder();
            header.AppendLine("// <auto-generated/> by GISharp.Analyzers.GTypeClassGenerator");
            header.AppendLine("#nullable enable");
            header.Append("#pragma warning disable ").AppendLine(string.Join(", ", ids));
            result.Source = header.Append(sb).ToString();
            return result;
        }

        static void AppendConstructProperties(
            StringBuilder sb,
            INamedTypeSymbol type,
            List<GProperty> properties,
            ISet<string> ids
        )
        {
            // its own properties, and of its parents defined in C# (whose
            // ConstructProperties is generated too, but not visible here),
            // up to the nearest parent with a ConstructProperties, whose
            // members it copies
            var members = new List<string>();
            // (by C# name, and by GObject name: not a member of a parent for a
            // property that the class has, even read-only)
            var names = new HashSet<string>();
            var gnames = new HashSet<string>();
            var hides = false;
            foreach (var p in properties.Where(x => x.IsRegistered))
            {
                AddOwn(p);
            }
            for (var parent = type.BaseType; parent is not null; parent = parent.BaseType)
            {
                var parentStruct = parent
                    .GetTypeMembers("ConstructProperties")
                    .FirstOrDefault(x => x.TypeKind == TypeKind.Struct && CanAccess(x, type));
                if (parent.GetMembers("ConstructProperties").Any(x => CanAccess(x, type)))
                {
                    hides = true;
                }
                // (one of its own, which is not as generated: by the
                // properties of the parent, as of a parent without one)
                if (
                    parentStruct is not null
                    && parentStruct
                        .GetMembers("GetValues")
                        .OfType<IMethodSymbol>()
                        .Any(x => x.Parameters.Length == 0 && !x.IsStatic)
                )
                {
                    AddIds(parentStruct, ids);
                    var structName = parentStruct.ToDisplayString(
                        SymbolDisplayFormat.FullyQualifiedFormat
                    );
                    foreach (
                        var member in parentStruct
                            .GetMembers()
                            .OfType<IPropertySymbol>()
                            .Where(x =>
                                x.DeclaredAccessibility == Accessibility.Public
                                && x.SetMethod is { IsInitOnly: true }
                            )
                    )
                    {
                        var memberGName = StructMemberGPropertyName(member)
                            ?? GPropertyName(parent, member.Name);
                        if (
                            !names.Add(member.Name)
                            || memberGName is not null && !gnames.Add(memberGName)
                            || IsStructMemberName(member.Name)
                        )
                        {
                            continue;
                        }
                        var access = MemberAccess(member.Type, type);
                        if (access is null)
                        {
                            continue;
                        }
                        var memberType = member.Type.ToDisplayString(typeFormat);
                        AddIds(member.Type, ids);
                        members.Add(
                            $$"""
                            /// <inheritdoc cref="{{Cref(member)}}"/>
                            {{GPropertyAttributeOf(memberGName)}}{{Attributes(
                                member,
                                ids
                            )}}{{access}} {{New(member.Name)}}{{memberType}} @{{member.Name}} { init => __values = {{PropertyValues}}.With(__values, new {{structName}} { @{{member.Name}} = value }.GetValues()); }

                            """
                        );
                    }
                    break;
                }
                if (
                    IsDefinedInCSharp(parent)
                    && IsPartial(parent)
                    && parent.GetMembers("ConstructProperties").Length == 0
                    && parent.Name != "ConstructProperties"
                    && !IsGeneric(parent)
                    && parentStruct is null
                )
                {
                    hides = true;
                }
                if (!IsDefinedInCSharp(parent))
                {
                    // (e.g. GObject.Object, which has none)
                    continue;
                }
                foreach (var p in GetGProperties(parent).Where(x => x.IsRegistered))
                {
                    AddOwn(p);
                }
            }

            void AddOwn(GProperty p)
            {
                // (an explicit implementation by the property of its
                // interface, which has the doc)
                var documented = p.Symbol.ExplicitInterfaceImplementations.FirstOrDefault()
                    ?? p.Symbol;
                var memberName = documented.Name;
                var isNew = names.Add(memberName);
                isNew &= gnames.Add(p.Name);
                if (!isNew || p.SetMethod is null || IsStructMemberName(memberName))
                {
                    return;
                }
                var access = MemberAccess(p.Symbol.Type, type);
                if (access is null)
                {
                    return;
                }
                var memberType = p.Symbol.Type.ToDisplayString(typeFormat);
                AddIds(p.Symbol.Type, ids);
                var gname = Literal(p.Name);
                members.Add(
                    $$"""
                    /// <inheritdoc cref="{{Cref(documented)}}"/>
                    {{GPropertyAttributeOf(p.Name)}}{{Attributes(
                        p.Symbol,
                        ids
                    )}}{{access}} {{New(memberName)}}{{memberType}} @{{memberName}} { init => __values = {{PropertyValues}}.With(__values, {{gname}}, value); }

                    """
                );
            }

            var modifiers = hides ? "public new" : "public";
            var of = type.IsAbstract
                ? $"a new object of a subclass of <see cref=\"{Escape(type.Name)}\"/>"
                : $"a new <see cref=\"{Escape(type.Name)}\"/>";
            sb.AppendLine(
                $$"""
                /// <summary>
                /// The properties of {{of}},
                /// which it is created with: construct-only properties, which can't
                /// be set later, and any other that can be set.
                /// </summary>
                {{modifiers}} struct ConstructProperties
                {
                """
            );
            if (members.Count > 0)
            {
                sb.AppendLine($"{PropertyValues}? __values;");
                sb.AppendLine();
            }
            foreach (var member in members)
            {
                sb.AppendLine(member);
            }
            var valuesExpression =
                members.Count > 0
                    ? $"__values ?? {PropertyValues}.Empty"
                    : $"{PropertyValues}.Empty";
            sb.AppendLine(
                $$"""
                /// <summary>
                /// Gets the values of the members that were set, for the
                /// constructors.
                /// </summary>
                {{Never}}
                public readonly {{PropertyValues}} GetValues() => {{valuesExpression}};
                }

                """
            );
        }

        static void AppendDispatch(
            StringBuilder sb,
            INamedTypeSymbol type,
            List<GProperty> properties
        )
        {
            // (unless the class has its own)
            var own = type.GetMembers()
                .OfType<IMethodSymbol>()
                .Where(x =>
                    x.Parameters.Length == 2
                    && x.Parameters[0].Type.SpecialType == SpecialType.System_String
                    && x.Parameters[1].RefKind == RefKind.Ref
                )
                .Select(x => x.Name)
                .ToImmutableHashSet();
            var value = "ref global::GISharp.Lib.GObject.Value value";
            // a case for every property that the class registers: one that
            // the code can't set or get (e.g. init-only, or obsolete as an
            // error) by reflection, not by a property of its parent that it
            // hides
            if (properties.Count > 0 && !own.Contains("TrySetGProperty"))
            {
                sb.AppendLine(
                    $$"""
                    /// <inheritdoc/>
                    {{Never}}
                    protected override bool TrySetGProperty(string name, {{value}})
                    {
                    switch (name)
                    {
                    """
                );
                foreach (var p in properties)
                {
                    if (
                        !p.IsRegistered
                        || p.SetMethod is not { IsInitOnly: false }
                        || !CanUse(p, p.SetMethod)
                    )
                    {
                        sb.AppendLine($"case {Literal(p.Name)}: return false;");
                        continue;
                    }
                    var propertyType = p.Symbol.Type.ToDisplayString(typeFormat);
                    sb.AppendLine(
                        $$"""
                        case {{Literal(p.Name)}}:
                        {{p.Access}} = value.Get<{{propertyType}}>();
                        return true;
                        """
                    );
                }
                sb.AppendLine(
                    """
                    }
                    return base.TrySetGProperty(name, ref value);
                    }

                    """
                );
            }
            if (properties.Count > 0 && !own.Contains("TryGetGProperty"))
            {
                sb.AppendLine(
                    $$"""
                    /// <inheritdoc/>
                    {{Never}}
                    protected override bool TryGetGProperty(string name, {{value}})
                    {
                    switch (name)
                    {
                    """
                );
                foreach (var p in properties)
                {
                    if (!p.IsRegistered || p.GetMethod is null || !CanUse(p, p.GetMethod))
                    {
                        sb.AppendLine($"case {Literal(p.Name)}: return false;");
                        continue;
                    }
                    sb.AppendLine(
                        $$"""
                        case {{Literal(p.Name)}}:
                        value.Set({{p.Access}});
                        return true;
                        """
                    );
                }
                sb.AppendLine(
                    """
                    }
                    return base.TryGetGProperty(name, ref value);
                    }
                    """
                );
            }
        }

        // the properties that GObject.ObjectClass registers for the class (see
        // InitManagedClass()): its public ones, and its explicit
        // implementations of properties of interfaces, with [GProperty] (or
        // implementing a property of an interface that has it), by the name
        // that it registers (see TryGetGPropertyName())
        static List<GProperty> GetGProperties(INamedTypeSymbol type)
        {
            var ret = new List<GProperty>();
            var names = new HashSet<string>();
            foreach (var property in type.GetMembers().OfType<IPropertySymbol>())
            {
                if (property.IsStatic || property.IsIndexer)
                {
                    continue;
                }
                var isExplicit = property.ExplicitInterfaceImplementations.Length > 0;
                // (one that is not registered, but that the runtime finds by
                // its name: by reflection)
                var isRegistered =
                    property.DeclaredAccessibility == Accessibility.Public || isExplicit;
                var ifaceProperty = GetInterfaceProperty(type, property);
                var attribute = GetGPropertyAttribute(property)
                    ?? (ifaceProperty is null ? null : GetGPropertyAttribute(ifaceProperty));
                if (attribute is null)
                {
                    continue;
                }
                // (canonical, as GLib has it, and the runtime registers it:
                // e.g. "my-prop" for "my_prop")
                var gname = (
                    attribute.ConstructorArguments.FirstOrDefault().Value as string
                    ?? ifaceProperty?.Name
                    ?? property.Name
                ).Replace('_', '-');
                if (!names.Add(gname))
                {
                    // (the runtime throws for a second one)
                    continue;
                }
                var access = isExplicit
                    ? $"(({property.ExplicitInterfaceImplementations[0].ContainingType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)})this).@{property.ExplicitInterfaceImplementations[0].Name}"
                    : $"this.@{property.Name}";
                ret.Add(
                    new GProperty
                    {
                        Symbol = property,
                        Name = gname,
                        Access = access,
                        // (an init accessor can't be called here: by reflection)
                        IsRegistered = isRegistered,
                        // (also of the property that it overrides, as C# has
                        // it; an init accessor can't be called here)
                        SetMethod = Accessor(property, set: true, type),
                        GetMethod = Accessor(property, set: false, type),
                    }
                );
            }
            // (the registered ones first, by the names)
            return ret.OrderBy(x => x.IsRegistered ? 0 : 1).ToList();
        }

        // (one that the class can access: e.g. not a private one of the
        // property that it overrides)
        static IMethodSymbol? Accessor(IPropertySymbol property, bool set, INamedTypeSymbol type)
        {
            for (var p = property; p is not null; p = p.OverriddenProperty)
            {
                var accessor = set ? p.SetMethod : p.GetMethod;
                if (accessor is not null)
                {
                    return CanAccess(accessor, type) ? accessor : null;
                }
            }
            return null;
        }

        static bool CanAccess(ISymbol member, INamedTypeSymbol type) =>
            SymbolEqualityComparer.Default.Equals(member.ContainingType, type)
            || member.DeclaredAccessibility switch
            {
                Accessibility.Private => false,
                Accessibility.Internal or Accessibility.ProtectedAndInternal =>
                    SymbolEqualityComparer.Default.Equals(
                        member.ContainingAssembly,
                        type.ContainingAssembly
                    ) || member.ContainingAssembly.GivesAccessTo(type.ContainingAssembly),
                _ => true,
            };

        // the accessibility of a member of ConstructProperties with the type
        // (public, as the struct, unless the type is less accessible), or
        // null (a type that it can't have)
        static string? MemberAccess(ITypeSymbol memberType, INamedTypeSymbol type)
        {
            static int Rank(ISymbol symbol)
            {
                var rank = 4;
                for (var s = symbol; s is not null; s = s.ContainingType)
                {
                    rank = System.Math.Min(
                        rank,
                        s.DeclaredAccessibility switch
                        {
                            Accessibility.Public or Accessibility.NotApplicable => 4,
                            Accessibility.ProtectedOrInternal => 3,
                            Accessibility.Internal => 2,
                            Accessibility.Protected or Accessibility.ProtectedAndInternal => 1,
                            _ => 0,
                        }
                    );
                }
                return rank;
            }
            if (
                UsedTypes(memberType)
                    .Where(x => x.TypeKind != TypeKind.TypeParameter && Rank(x) < 4)
                    .Any(x =>
                        !SymbolEqualityComparer.Default.Equals(
                            x.ContainingAssembly,
                            type.ContainingAssembly
                        ) && !x.ContainingAssembly.GivesAccessTo(type.ContainingAssembly)
                    )
            )
            {
                return null;
            }
            var used = UsedTypes(memberType)
                .Where(x => x.TypeKind != TypeKind.TypeParameter)
                .ToList();
            if (used.Any(x => Rank(x) < 2 && !IsAccessibleWherever(x, type)))
            {
                return null;
            }
            var typeRank = used.Select(Rank).Where(x => x >= 2).DefaultIfEmpty(4).Min();
            return typeRank == 4 ? "public" : "internal";
        }

        // a type that is private or protected (or nested in one) is
        // accessible wherever a member of the struct of the class is: the
        // class is nested privately in the class that the type is private
        // in (or, for a protected one, also protected in it)
        static bool IsAccessibleWherever(ITypeSymbol x, INamedTypeSymbol type)
        {
            for (ISymbol s = x; s.ContainingType is { } scope; s = s.ContainingType)
            {
                var access = s.DeclaredAccessibility;
                if (
                    access
                    is not (
                        Accessibility.Private
                        or Accessibility.Protected
                        or Accessibility.ProtectedAndInternal
                    )
                )
                {
                    continue;
                }
                var within = false;
                for (var t = type; t.ContainingType is not null; t = t.ContainingType)
                {
                    if (SymbolEqualityComparer.Default.Equals(t, scope))
                    {
                        break;
                    }
                    var restricted =
                        t.DeclaredAccessibility == Accessibility.Private
                        || access != Accessibility.Private
                            && t.DeclaredAccessibility
                                is Accessibility.Protected
                                    or Accessibility.ProtectedAndInternal
                            && SymbolEqualityComparer.Default.Equals(t.ContainingType, scope);
                    if (restricted && Contains(scope, t))
                    {
                        within = true;
                        break;
                    }
                }
                if (!within)
                {
                    return false;
                }
            }
            return true;

            static bool Contains(INamedTypeSymbol scope, INamedTypeSymbol t)
            {
                for (var u = t.ContainingType; u is not null; u = u.ContainingType)
                {
                    if (SymbolEqualityComparer.Default.Equals(u, scope))
                    {
                        return true;
                    }
                }
                return false;
            }
        }

        // (a member of ValueType or object, which a member of the struct by
        // the name hides)
        static string New(string name) =>
            name
                is "Equals"
                    or "GetHashCode"
                    or "ToString"
                    or "GetType"
                    or "MemberwiseClone"
                    or "ReferenceEquals"
                ? "new "
                : "";

        // the property of an interface that a property implements: the one
        // that it implements explicitly, or the first with [GProperty], by
        // the order of the interfaces, as ObjectClass finds it
        // (TryGetMatchingInterfacePropertyInfo(): by Type.GetInterfaceMap(),
        // which has a class's override of its parent's implementation, in
        // the order of Type.GetInterfaces())
        static IPropertySymbol? GetInterfaceProperty(
            INamedTypeSymbol type,
            IPropertySymbol property
        )
        {
            foreach (var explicitImplementation in property.ExplicitInterfaceImplementations)
            {
                return explicitImplementation;
            }
            foreach (var iface in type.AllInterfaces)
            {
                foreach (var member in iface.GetMembers().OfType<IPropertySymbol>())
                {
                    var implementation = type.FindImplementationForInterfaceMember(member);
                    if (GetGPropertyAttribute(member) is null || implementation is null)
                    {
                        continue;
                    }
                    for (var p = property; p is not null; p = p.OverriddenProperty)
                    {
                        if (SymbolEqualityComparer.Default.Equals(implementation, p))
                        {
                            return member;
                        }
                    }
                }
            }
            return null;
        }

        // (also of a property that it overrides, as the runtime gets it)
        static AttributeData? GetGPropertyAttribute(IPropertySymbol property)
        {
            for (var p = property; p is not null; p = p.OverriddenProperty)
            {
                var attribute = p.GetAttributes()
                    .FirstOrDefault(x => x.AttributeClass?.ToDisplayString() == GPropertyAttribute);
                if (attribute is not null)
                {
                    return attribute;
                }
            }
            return null;
        }

        static bool IsDefinedInCSharp(INamedTypeSymbol type)
        {
            var attribute = type.GetAttributes()
                .FirstOrDefault(x => x.AttributeClass?.ToDisplayString() == GTypeAttribute);
            if (attribute is null)
            {
                return false;
            }
            return !attribute.NamedArguments.Any(x =>
                x.Key == "IsProxyForUnmanagedType" && x.Value.Value is true
            );
        }

        static bool IsObject(INamedTypeSymbol type)
        {
            for (var t = type.BaseType; t is not null; t = t.BaseType)
            {
                if (t.ToDisplayString() == ObjectType)
                {
                    return true;
                }
            }
            return false;
        }

        // the [Obsolete] and [Experimental] of a property, for the member of
        // ConstructProperties that sets it (so its use is reported, as of the
        // property, and the member's code is not a use of them)
        static string Attributes(IPropertySymbol property, ISet<string> ids)
        {
            var sb = new StringBuilder();
            foreach (var attribute in property.GetAttributes())
            {
                var attributeClass = attribute.AttributeClass?.ToDisplayString();
                if (attributeClass is not (ObsoleteAttribute or ExperimentalAttribute))
                {
                    continue;
                }
                var arguments = attribute
                    .ConstructorArguments.Select(x => x.ToCSharpString())
                    .Concat(
                        attribute.NamedArguments.Select(x =>
                            $"{x.Key} = {x.Value.ToCSharpString()}"
                        )
                    );
                sb.Append($"[{Global}{attributeClass}({string.Join(", ", arguments)})] ");
                AddId(attribute, ids);
            }
            return sb.ToString();
        }

        // the diagnostic IDs of an obsolete or experimental type that the
        // generated code uses (and of the types that it is nested in)
        static void AddIds(ITypeSymbol type, ISet<string> ids)
        {
            foreach (var t in UsedTypes(type))
            {
                foreach (var attribute in AttributesOf(t))
                {
                    AddId(attribute, ids);
                }
            }
        }

        // the attributes of a symbol, and of its assembly and module (of a
        // type, not nested: of the types that it is nested in), which apply
        // to it, e.g. [assembly: Experimental]
        static IEnumerable<AttributeData> AttributesOf(ISymbol symbol)
        {
            var attributes = symbol.GetAttributes().AsEnumerable();
            if (symbol.ContainingType is null)
            {
                if (symbol.ContainingAssembly is { } assembly)
                {
                    attributes = attributes.Concat(assembly.GetAttributes());
                }
                if (symbol.ContainingModule is { } module)
                {
                    attributes = attributes.Concat(module.GetAttributes());
                }
            }
            return attributes;
        }

        // the type, the types that it is nested in, and its type arguments
        // and element types, which the code that uses it uses too
        static IEnumerable<ITypeSymbol> UsedTypes(ITypeSymbol type)
        {
            for (var t = type; t is not null; t = t.ContainingType)
            {
                yield return t;
                if (t is INamedTypeSymbol named)
                {
                    foreach (var x in named.TypeArguments.SelectMany(UsedTypes))
                    {
                        yield return x;
                    }
                }
            }
            var element = type switch
            {
                IArrayTypeSymbol array => array.ElementType,
                IPointerTypeSymbol pointer => pointer.PointedAtType,
                _ => null,
            };
            if (element is not null)
            {
                foreach (var x in UsedTypes(element))
                {
                    yield return x;
                }
            }
        }

        // the namespace and the ones that it is in, outermost first
        static IEnumerable<INamespaceSymbol> Namespaces(INamespaceSymbol ns)
        {
            var list = new List<INamespaceSymbol>();
            for (var n = ns; n is { IsGlobalNamespace: false }; n = n.ContainingNamespace)
            {
                list.Insert(0, n);
            }
            return list;
        }

        // (also a contextual keyword, e.g. extension, or record)
        static string Escape(string name) =>
            SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None
            || SyntaxFacts.GetContextualKeywordKind(name) != SyntaxKind.None
                ? "@" + name
                : name;

        internal static bool IsCallableWithoutArguments(IMethodSymbol method) =>
            method.Parameters.All(x => x.IsOptional || x.IsParams);

        // the GObject name of the property of the class (or of a parent) with
        // the name, as the member of its ConstructProperties sets it
        internal static string? GPropertyName(INamedTypeSymbol type, string name)
        {
            for (var t = type; t is not null; t = t.BaseType)
            {
                foreach (var property in t.GetMembers(name).OfType<IPropertySymbol>())
                {
                    if (GetGPropertyAttribute(property) is { } attribute)
                    {
                        return (
                            attribute.ConstructorArguments.FirstOrDefault().Value as string
                            ?? property.Name
                        ).Replace('_', '-');
                    }
                }
            }
            return null;
        }

        // the name of the property that a member of a ConstructProperties
        // sets, by its [GProperty], which CodeGen gives the members of a
        // binding's, and this generator those that it generates (as the
        // metadata has it only so: e.g. "xalign" of Alignment)
        internal static string? StructMemberGPropertyName(IPropertySymbol member) =>
            (
                GetGPropertyAttribute(member)?.ConstructorArguments.FirstOrDefault().Value as string
            )?.Replace('_', '-');

        // [GProperty] of a member of a ConstructProperties, with the name of
        // the property that it sets (if known)
        static string GPropertyAttributeOf(string? name) =>
            name is null ? "" : $"[{Global}GISharp.Runtime.GProperty({Literal(name)})] ";

        // (a name of the struct's own)
        static bool IsStructMemberName(string name) =>
            name is "GetValues" or "__values" or "ConstructProperties";

        // a constructor of the parent that base() calls: accessible, and not
        // ambiguous (one without parameters, or one with optional ones only)
        static bool HasParameterless(
            INamedTypeSymbol parent,
            INamedTypeSymbol type,
            bool declared,
            int depth = 0
        )
        {
            // (as the generated code leaves the parent: the generator sees it
            // without that code, with the one that C# declares, which the
            // generated one for a handle removes, and the analyzer with it;
            // of one that declares none, one is generated where it has one
            // with PropertyValues to call, or else as C# would declare it,
            // by base())
            if (
                !declared
                && depth < 32
                && IsGeneratedFor(parent)
                && !parent.InstanceConstructors.Any(x =>
                    !x.IsImplicitlyDeclared && !IsGeneratedHere(x)
                )
            )
            {
                return HasConstructor(parent.BaseType, parent, handle: false)
                    || parent.BaseType is INamedTypeSymbol grandparent
                        && HasParameterless(grandparent, parent, declared: false, depth + 1);
            }
            var candidates = parent
                .InstanceConstructors.Where(x =>
                    (!declared || !x.IsImplicitlyDeclared)
                    && !IsGeneratedHere(x)
                    && IsCallableWithoutArguments(x)
                    && IsAccessible(x, type)
                )
                .ToList();
            return candidates.Any(x => x.Parameters.Length == 0) || candidates.Count == 1;
        }

        // (a class that this generator generates constructors for)
        static bool IsGeneratedFor(INamedTypeSymbol type) =>
            IsDefinedInCSharp(type)
            && IsObject(type)
            && !IsGeneric(type)
            && IsPartial(type)
            && !HasPrimaryConstructor(type);

        // the members that a constructor may have to initialize (that can't
        // be null), and that are not initialized where they are declared
        static IEnumerable<(ISymbol Member, Location Location)> NotInitializedMembers(
            INamedTypeSymbol type,
            bool required
        )
        {
            foreach (var @event in type.GetMembers().OfType<IEventSymbol>().Where(_ => !required))
            {
                if (
                    @event.IsStatic
                    || !@event.Type.IsReferenceType
                    || @event.NullableAnnotation != NullableAnnotation.NotAnnotated
                )
                {
                    continue;
                }
                var syntax = @event
                    .DeclaringSyntaxReferences.Select(x => x.GetSyntax())
                    .OfType<VariableDeclaratorSyntax>()
                    .FirstOrDefault();
                if (
                    syntax
                        is {
                            Initializer: null,
                            Parent.Parent: EventFieldDeclarationSyntax declaration,
                        }
                    && !declaration.Modifiers.Any(SyntaxKind.PartialKeyword)
                )
                {
                    yield return (@event, syntax.Identifier.GetLocation());
                }
            }
            foreach (var field in type.GetMembers().OfType<IFieldSymbol>())
            {
                if (
                    field.IsStatic
                    || field.IsConst
                    || !field.Type.IsReferenceType
                    || field.NullableAnnotation != NullableAnnotation.NotAnnotated
                )
                {
                    continue;
                }
                if (field.AssociatedSymbol is IPropertySymbol property)
                {
                    // (an auto-property)
                    var syntax = property
                        .DeclaringSyntaxReferences.Select(x => x.GetSyntax())
                        .OfType<PropertyDeclarationSyntax>()
                        .FirstOrDefault();
                    if (property.IsRequired != required || syntax is not { Initializer: null })
                    {
                        continue;
                    }
                    yield return (property, syntax.Identifier.GetLocation());
                }
                else if (!field.IsImplicitlyDeclared && field.IsRequired == required)
                {
                    var syntax = field
                        .DeclaringSyntaxReferences.Select(x => x.GetSyntax())
                        .OfType<VariableDeclaratorSyntax>()
                        .FirstOrDefault();
                    if (syntax is not { Initializer: null })
                    {
                        continue;
                    }
                    yield return (field, syntax.Identifier.GetLocation());
                }
            }
        }

        // (FNV-1a: the same in every process)
        static uint Hash(string value)
        {
            var hash = 2166136261;
            foreach (var c in value)
            {
                hash = unchecked((hash ^ c) * 16777619u);
            }
            return hash;
        }

        // the parameter is of the generated ConstructProperties of the class
        // (not visible here: as the code names it, which binds to it, or to
        // the one of a parent)
        // (declared by this generator: the analyzer sees the compilation with
        // the generated code)
        static bool IsGeneratedHere(ISymbol symbol) =>
            symbol.DeclaringSyntaxReferences.Any(r =>
                r.SyntaxTree.FilePath.EndsWith(".GType.g.cs", System.StringComparison.Ordinal)
            );

        static bool IsGeneratedStruct(IParameterSymbol parameter, INamedTypeSymbol type)
        {
            if (parameter.Type.Name != "ConstructProperties")
            {
                return false;
            }
            if (
                parameter.Type.TypeKind == TypeKind.Error
                || SymbolEqualityComparer.Default.Equals(parameter.Type.ContainingType, type)
            )
            {
                return true;
            }
            var syntax = parameter
                .DeclaringSyntaxReferences.Select(x => x.GetSyntax())
                .OfType<ParameterSyntax>()
                .FirstOrDefault()
                ?.Type;
            return syntax switch
            {
                IdentifierNameSyntax => true,
                QualifiedNameSyntax { Left: var left } => left switch
                {
                    SimpleNameSyntax x => x.Identifier.ValueText == type.Name,
                    AliasQualifiedNameSyntax x => x.Name.Identifier.ValueText == type.Name,
                    QualifiedNameSyntax x => x.Right.Identifier.ValueText == type.Name,
                    _ => false,
                },
                _ => false,
            };
        }

        static void AddId(AttributeData attribute, ISet<string> ids)
        {
            var id = attribute.AttributeClass?.ToDisplayString() switch
            {
                ExperimentalAttribute => attribute.ConstructorArguments.FirstOrDefault().Value
                    as string,
                ObsoleteAttribute => attribute
                    .NamedArguments.FirstOrDefault(x => x.Key == "DiagnosticId")
                    .Value.Value as string,
                _ => null,
            };
            if (id is { Length: > 0 } && id.All(x => char.IsLetterOrDigit(x) || x == '_'))
            {
                ids.Add(id);
            }
        }

        // the code can use the property (and its accessor, and its type, and
        // the property of the interface that it implements explicitly): not
        // obsolete as an error, or with a diagnostic ID, or experimental
        static bool CanUse(GProperty p, IMethodSymbol? accessor)
        {
            var symbols = new List<ISymbol?> { accessor };
            symbols.AddRange(UsedTypes(p.Symbol.Type));
            for (var x = p.Symbol; x is not null; x = x.OverriddenProperty)
            {
                symbols.Add(x);
                symbols.Add(
                    accessor?.MethodKind == MethodKind.PropertySet ? x.SetMethod : x.GetMethod
                );
            }
            foreach (var x in p.Symbol.ExplicitInterfaceImplementations)
            {
                symbols.Add(x);
                symbols.Add(
                    accessor?.MethodKind == MethodKind.PropertySet ? x.SetMethod : x.GetMethod
                );
                symbols.Add(x.ContainingType);
            }
            foreach (var symbol in symbols)
            {
                for (var s = symbol; s is not null; s = s.ContainingType)
                {
                    foreach (var attribute in AttributesOf(s))
                    {
                        switch (attribute.AttributeClass?.ToDisplayString())
                        {
                            case ExperimentalAttribute:
                                return false;
                            case ObsoleteAttribute:
                                if (
                                    attribute.ConstructorArguments.Length > 1
                                        && attribute.ConstructorArguments[1].Value is true
                                    || attribute.NamedArguments.Any(x => x.Key == "DiagnosticId")
                                )
                                {
                                    return false;
                                }
                                break;
                        }
                    }
                }
            }
            return true;
        }

        // (C# 13, which the project may not have)
        static bool HasOverloadResolutionPriority(INamedTypeSymbol type) =>
            type.DeclaringSyntaxReferences.FirstOrDefault()?.SyntaxTree.Options
                is not CSharpParseOptions { LanguageVersion: < LanguageVersion.CSharp13 };

        static bool HasPrimaryConstructor(INamedTypeSymbol type) =>
            type
                .DeclaringSyntaxReferences.Select(x => x.GetSyntax())
                .OfType<TypeDeclarationSyntax>()
                .Any(x => x.ParameterList is not null);

        // the class has a constructor (for a handle, or with PropertyValues)
        // that a generated one of its subclass can call: its own, or one that
        // is generated for it
        static bool HasConstructor(INamedTypeSymbol? type, INamedTypeSymbol from, bool handle)
        {
            if (type is null)
            {
                return false;
            }
            // (one that it declares, accessible or not, is not generated)
            var declared = type
                .InstanceConstructors.Where(x =>
                    handle ? IsHandleConstructor(x) : IsValuesConstructor(x)
                )
                .ToList();
            if (declared.Count > 0)
            {
                return declared.Any(x => IsAccessible(x, from));
            }
            if (!IsGeneratedFor(type))
            {
                return false;
            }
            // (public for a handle, protected with PropertyValues)
            return handle
                ? HasConstructor(type.BaseType, type, handle: true)
                : !type.IsSealed && HasConstructor(type.BaseType, type, handle: false);
        }

        // (by a subclass, which calls it as base())
        static bool IsAccessible(IMethodSymbol constructor, INamedTypeSymbol from) =>
            !constructor
                .GetAttributes()
                .Any(x =>
                    x.AttributeClass?.ToDisplayString() == ObsoleteAttribute
                    && x.ConstructorArguments.Length > 1
                    && x.ConstructorArguments[1].Value is true
                )
            && constructor.DeclaredAccessibility switch
            {
                Accessibility.Public
                or Accessibility.Protected
                or Accessibility.ProtectedOrInternal => true,
                Accessibility.Internal or Accessibility.ProtectedAndInternal =>
                    SymbolEqualityComparer.Default.Equals(
                        constructor.ContainingAssembly,
                        from.ContainingAssembly
                    ) || constructor.ContainingAssembly.GivesAccessTo(from.ContainingAssembly),
                _ => false,
            };

        // (the class, or a class that it is nested in)
        internal static bool IsGeneric(INamedTypeSymbol type)
        {
            for (var t = type; t is not null; t = t.ContainingType)
            {
                if (t.IsGenericType)
                {
                    return true;
                }
            }
            return false;
        }

        // the class and every class that it is nested in (declared in source)
        static bool IsPartial(INamedTypeSymbol type)
        {
            for (var t = type; t is not null; t = t.ContainingType)
            {
                // (the generated code is in another file)
                if (t.DeclaringSyntaxReferences.Length == 0 || t.IsFileLocal)
                {
                    return false;
                }
                var partial = t
                    .DeclaringSyntaxReferences.Select(x => x.GetSyntax())
                    .OfType<TypeDeclarationSyntax>()
                    .Any(x => x.Modifiers.Any(SyntaxKind.PartialKeyword));
                if (!partial)
                {
                    return false;
                }
            }
            return true;
        }

        internal static bool IsHandleConstructor(IMethodSymbol constructor) =>
            constructor.Parameters.Length == 2
            && constructor.Parameters[0].Type.SpecialType == SpecialType.System_IntPtr
            && constructor.Parameters[1].Type.ToDisplayString() == "GISharp.Runtime.Transfer";

        internal static bool IsValuesConstructor(IMethodSymbol constructor) =>
            constructor.Parameters.Length == 1 && IsPropertyValues(constructor.Parameters[0].Type);

        static bool IsPropertyValues(ITypeSymbol type) =>
            type.ToDisplayString().TrimEnd('?') == "GISharp.Lib.GObject.Object.PropertyValues";

        static string Keyword(INamedTypeSymbol type) =>
            type switch
            {
                { IsRecord: true, TypeKind: TypeKind.Struct } => "record struct",
                { IsRecord: true } => "record",
                { TypeKind: TypeKind.Struct } => "struct",
                { TypeKind: TypeKind.Interface } => "interface",
                _ => "class",
            };

        static string Cref(ISymbol symbol) =>
            Global
            + symbol
                .OriginalDefinition.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat)
                .Replace('<', '{')
                .Replace('>', '}');

        static string Literal(string value) => SymbolDisplay.FormatLiteral(value, quote: true);
    }
}
