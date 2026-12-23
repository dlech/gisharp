// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace GISharp.Analyzers
{
    /// <summary>
    /// Reports uses of the low-level ways to make an object, which GISharp
    /// keeps public for the runtime and for generated code, where a program
    /// has a safe or typed one.
    /// </summary>
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class ObjectUsageAnalyzer : DiagnosticAnalyzer
    {
        const string Category = "Usage";

        internal static readonly DiagnosticDescriptor HandleConstructorCall = new(
            "GI1301",
            "Don't call the constructor for a handle",
            "'new {0}(handle, ownership)' makes another C# object for a GObject that may already have one, and the ownership must match the handle's; use {1}.GetInstance<{0}>(handle, ownership) for a handle from C{2}",
            Category,
            DiagnosticSeverity.Warning,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor UntypedPropertyName = new(
            "GI1302",
            "Set a property by its typed ConstructProperties member",
            "The property \"{0}\" of '{1}' has a typed member, {1}.ConstructProperties.{2}: create the object with {3} instead of by the name with CreateInstance",
            Category,
            DiagnosticSeverity.Warning,
            isEnabledByDefault: true
        );

        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        [HandleConstructorCall, UntypedPropertyName];

        public override void Initialize(AnalysisContext context)
        {
            // (not in generated code, which calls them on purpose)
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.EnableConcurrentExecution();
            context.RegisterCompilationStartAction(static start =>
            {
                var objectType = start.Compilation.GetTypeByMetadataName(
                    "GISharp.Lib.GObject.Object"
                );
                if (objectType is null)
                {
                    return;
                }
                start.RegisterOperationAction(
                    ctx => AnalyzeCreation(ctx, objectType),
                    OperationKind.ObjectCreation
                );
                start.RegisterOperationAction(
                    ctx => AnalyzeInvocation(ctx, objectType),
                    OperationKind.Invocation
                );
            });
        }

        static bool IsObject(ITypeSymbol? type, INamedTypeSymbol objectType)
        {
            for (var t = type; t is not null; t = t.BaseType)
            {
                if (SymbolEqualityComparer.Default.Equals(t, objectType))
                {
                    return true;
                }
            }
            return false;
        }

        // the body of a factory registered with the runtime (a lambda passed
        // as the factory of GTypeRegistry.Register() or TryRegister(), or of
        // Opaque.AddFactory()), which the runtime calls only to wrap a handle
        // that has no C# object yet, with its ownership
        static bool IsRegisteredFactory(IObjectCreationOperation creation)
        {
            // (what the lambda returns, also of a conditional, but not what
            // a lambda or local function in it returns, nor an object that
            // it doesn't return, which would be a second C# object of the
            // handle)
            IOperation child = creation;
            var operation = creation.Parent;
            while (
                operation is IConversionOperation or IParenthesizedOperation
                || operation is IConditionalOperation conditional && conditional.Condition != child
                || operation is ICoalesceOperation
            )
            {
                child = operation;
                operation = operation.Parent;
            }
            if (operation is not IReturnOperation)
            {
                return false;
            }
            while (
                operation is not (null or IAnonymousFunctionOperation or ILocalFunctionOperation)
            )
            {
                operation = operation.Parent;
            }
            if (operation is not IAnonymousFunctionOperation lambda)
            {
                return false;
            }
            operation = lambda.Parent;
            while (
                operation
                    is IConversionOperation
                        or IDelegateCreationOperation
                        or IConditionalOperation
                        or ICoalesceOperation
                        or IParenthesizedOperation
            )
            {
                operation = operation.Parent;
            }
            return operation
                    is IArgumentOperation
                    {
                        Parameter.Name: "factory",
                        Parent: IInvocationOperation { TargetMethod: var method },
                    }
                && method.Name is "Register" or "TryRegister" or "AddFactory"
                && method.ContainingType.ToDisplayString()
                    is "GISharp.Runtime.GTypeRegistry"
                        or "GISharp.Runtime.Opaque";
        }

        // GI1301: new X(handle, ownership) (not a constructor's chaining to
        // its parent's, which is no object creation)
        static void AnalyzeCreation(OperationAnalysisContext ctx, INamedTypeSymbol objectType)
        {
            var creation = (IObjectCreationOperation)ctx.Operation;
            if (
                creation.Constructor is IMethodSymbol constructor
                && GTypeClassGenerator.IsHandleConstructor(constructor)
                && IsObject(creation.Type, objectType)
                && creation.Type is INamedTypeSymbol type
                && !IsRegisteredFactory(creation)
            )
            {
                var model = creation.SemanticModel!;
                var position = creation.Syntax.SpanStart;
                var name = CallSiteName(type, model, position);
                // (the code that creates an object, of the forms that bind at
                // the call site to the constructor without parameters, or to
                // the one of ConstructProperties)
                var plain = BindsToConstructor(
                    model,
                    position,
                    type,
                    $"new {name}()",
                    properties: false
                )
                    is string required
                    ? $"new {name}(){required}"
                    : null;
                var typed = TypedCreation(model, position, type, name, "…", "…");
                var create = (plain, typed) switch
                {
                    (string p, string t) => $", or {p} or {t} to create an object",
                    (string p, null) => $", or {p} to create an object",
                    (null, string t) => $", or {t} to create an object",
                    _ => "",
                };
                var opaque = ctx.Compilation.GetTypeByMetadataName("GISharp.Runtime.Opaque");
                ctx.ReportDiagnostic(
                    Diagnostic.Create(
                        HandleConstructorCall,
                        creation.Syntax.GetLocation(),
                        name,
                        opaque is null ? "Opaque" : OpaqueName(opaque, model, position),
                        create
                    )
                );
            }
        }

        // new X(new() { … }), or of a call site where it is ambiguous (C# 12
        // or earlier, of another constructor of one argument), new X(new
        // X.ConstructProperties { … }), if either binds to the constructor
        // of ConstructProperties
        static string? TypedCreation(
            SemanticModel model,
            int position,
            INamedTypeSymbol type,
            string name,
            string members,
            string value
        )
        {
            if (
                BindsToConstructor(
                    model,
                    position,
                    type,
                    $"new {name}(new() {{ }})",
                    properties: true,
                    value
                )
                is string required
            )
            {
                return $"new {name}(new() {{ {members} }}){required}";
            }
            if (
                BindsToConstructor(
                    model,
                    position,
                    type,
                    $"new {name}(new {name}.ConstructProperties {{ }})",
                    properties: true,
                    value
                )
                is string explicitRequired
            )
            {
                return $"new {name}(new {name}.ConstructProperties {{ {members} }}){explicitRequired}";
            }
            return null;
        }

        // whether code, bound at the call site, calls one constructor of the
        // type, without parameters (or of optional ones, not params) or of
        // its ConstructProperties, that isn't [Obsolete] as an error
        // (CS0619): if so, the object initializer of the required members
        // that it leaves unset (CS9035), as " { Q = value }", or "" (null
        // if the call site can't set one)
        static string? BindsToConstructor(
            SemanticModel model,
            int position,
            INamedTypeSymbol type,
            string code,
            bool properties,
            string value = "…"
        )
        {
            if (
                model
                    .GetSpeculativeSymbolInfo(
                        position,
                        SyntaxFactory.ParseExpression(code),
                        SpeculativeBindingOption.BindAsExpression
                    )
                    .Symbol
                    is not IMethodSymbol { MethodKind: MethodKind.Constructor } constructor
                || !SymbolEqualityComparer.Default.Equals(constructor.ContainingType, type)
            )
            {
                return null;
            }
            var shape = properties
                ? constructor.Parameters.Length == 1
                    && constructor.Parameters[0].Type
                        is INamedTypeSymbol { Name: "ConstructProperties" } p
                    && SymbolEqualityComparer.Default.Equals(p.ContainingType, type)
                : constructor.Parameters.All(x => x.IsOptional && !x.IsParams);
            if (!shape || IsObsoleteError(constructor))
            {
                return null;
            }
            return Required(model, position, type, constructor, value);
        }

        // (whether a member, or a property's set accessor, is [Obsolete] as
        // an error, which code that uses it can't (CS0619))
        static bool IsObsoleteError(ISymbol member) =>
            (member is IPropertySymbol { SetMethod: { } set } ? new[] { member, set } : [member])
                .SelectMany(x => x.GetAttributes())
                .Any(x =>
                    x.AttributeClass?.ToDisplayString() == "System.ObsoleteAttribute"
                    && x.ConstructorArguments.Length == 2
                    && x.ConstructorArguments[1].Value is true
                );

        // (a name as code writes it: with @ of a keyword)
        static string Escaped(string name) =>
            SyntaxFacts.GetKeywordKind(name) == SyntaxKind.None ? name : "@" + name;

        // " { Q = value, … }" of the required members that the constructor
        // leaves unset, "" if none, null if the call site can't set one
        static string? Required(
            SemanticModel model,
            int position,
            INamedTypeSymbol type,
            IMethodSymbol constructor,
            string value
        )
        {
            if (
                constructor
                    .GetAttributes()
                    .Any(x =>
                        x.AttributeClass?.ToDisplayString()
                        == "System.Diagnostics.CodeAnalysis.SetsRequiredMembersAttribute"
                    )
            )
            {
                return "";
            }
            var names = new List<string>();
            var types = new List<INamedTypeSymbol>();
            for (INamedTypeSymbol? t = type; t is not null; t = t.BaseType)
            {
                types.Insert(0, t);
            }
            foreach (var t in types)
            {
                foreach (var member in t.GetMembers())
                {
                    if (
                        member
                            is not (
                                IPropertySymbol { IsRequired: true }
                                or IFieldSymbol { IsRequired: true }
                            )
                        || names.Contains(member.Name)
                    )
                    {
                        continue;
                    }
                    var setter = member is IPropertySymbol { SetMethod: { } set } ? set : member;
                    if (
                        !model.IsAccessible(position, member)
                        || !model.IsAccessible(position, setter)
                        || IsObsoleteError(member)
                    )
                    {
                        return null;
                    }
                    names.Add(member.Name);
                }
            }
            return names.Count == 0
                ? ""
                : " { " + string.Join(", ", names.Select(x => $"{Escaped(x)} = {value}")) + " }";
        }

        // the name of Opaque as an expression at a place can write it (a
        // member of the name hides the type there), else with global::
        static string OpaqueName(INamedTypeSymbol opaque, SemanticModel model, int position)
        {
            var name = CallSiteName(opaque, model, position);
            var bound = model
                .GetSpeculativeSymbolInfo(
                    position,
                    SyntaxFactory.ParseExpression(name),
                    SpeculativeBindingOption.BindAsExpression
                )
                .Symbol;
            return SymbolEqualityComparer.Default.Equals(bound, opaque)
                ? name
                : opaque.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        }

        // the name of a type as the code at a place can write it: the
        // shortest that binds to it there, else with global::; without the
        // ? of a nullable reference type (new T?() is no code)
        static string CallSiteName(ITypeSymbol type, SemanticModel model, int position)
        {
            type = type.WithNullableAnnotation(NullableAnnotation.NotAnnotated);
            var name = type.ToMinimalDisplayString(model, position);
            var bound = model
                .GetSpeculativeTypeInfo(
                    position,
                    SyntaxFactory.ParseTypeName(name),
                    SpeculativeBindingOption.BindAsTypeOrNamespace
                )
                .Type;
            return SymbolEqualityComparer.Default.Equals(
                bound?.WithNullableAnnotation(NullableAnnotation.NotAnnotated),
                type
            )
                ? name
                : type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        }

        // the names and values passed to CreateInstance(), expanded, as an
        // array, or as a collection expression
        static ImmutableArray<IOperation>? Names(IInvocationOperation invocation)
        {
            foreach (var argument in invocation.Arguments)
            {
                if (argument.Parameter?.IsParams != true)
                {
                    continue;
                }
                var value = argument.Value;
                while (value is IConversionOperation conversion)
                {
                    value = conversion.Operand;
                }
                return value switch
                {
                    IArrayCreationOperation { Initializer: { } initializer } =>
                        initializer.ElementValues,
                    // (up to a spread, after which the places of the
                    // names are not known)
                    ICollectionExpressionOperation collection => collection
                        .Elements.TakeWhile(x => x is not ISpreadOperation)
                        .ToImmutableArray(),
                    _ => null,
                };
            }
            return null;
        }

        // if the member of a ConstructProperties sets the GObject property
        // (canonical name)
        static bool Sets(IPropertySymbol member, string name)
        {
            for (var i = 0; i < 16; i++)
            {
                var owner = member.ContainingType.ContainingType;
                if (owner is null)
                {
                    return false;
                }
                // (by its [GProperty], of CodeGen or of the generator, which
                // names the property; else as below, of a member without it)
                if (GTypeClassGenerator.StructMemberGPropertyName(member) is string gproperty)
                {
                    return gproperty == name;
                }
                var syntax = member
                    .SetMethod?.DeclaringSyntaxReferences.Select(x => x.GetSyntax())
                    .FirstOrDefault();
                if (syntax is null)
                {
                    // (of a reference, as the generated bindings: by the
                    // class's property with [GProperty]; else by the name, as
                    // the generator names a member for a property without a
                    // C# property, with "_" when the class has a member of
                    // that name; a C# property without [GProperty] of the
                    // member's name (as an interface's) may set another
                    // property, which the metadata doesn't say)
                    if (GTypeClassGenerator.GPropertyName(owner, member.Name) is string gname)
                    {
                        return gname == name;
                    }
                    for (var t = owner; t is not null; t = t.BaseType)
                    {
                        if (t.GetMembers(member.Name).OfType<IPropertySymbol>().Any())
                        {
                            return false;
                        }
                    }
                    return member.Name == PascalCase(name) || member.Name == PascalCase(name) + "_";
                }
                // (generated in the compilation: its init accessor sets it by
                // the name, With(__values, "name", value), or as the member of
                // the parent's struct that it copies)
                var with = syntax
                    .DescendantNodesAndSelf()
                    .OfType<InvocationExpressionSyntax>()
                    .FirstOrDefault(x =>
                        x.Expression
                            is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "With" }
                    );
                if (with is null)
                {
                    return false;
                }
                if (
                    with.ArgumentList.Arguments.Count == 3
                    && with.ArgumentList.Arguments[1].Expression is LiteralExpressionSyntax literal
                    && literal.IsKind(SyntaxKind.StringLiteralExpression)
                )
                {
                    return literal.Token.ValueText == name;
                }
                // (the nearest parent's)
                IPropertySymbol? copied = null;
                for (var t = owner.BaseType; t is not null && copied is null; t = t.BaseType)
                {
                    if (
                        t.GetTypeMembers("ConstructProperties")
                            .FirstOrDefault(x => x.TypeKind == TypeKind.Struct)
                        is INamedTypeSymbol parentStruct
                    )
                    {
                        copied = parentStruct
                            .GetMembers(member.Name)
                            .OfType<IPropertySymbol>()
                            .FirstOrDefault();
                        if (copied is null)
                        {
                            return false;
                        }
                    }
                }
                if (copied is null)
                {
                    return false;
                }
                member = copied;
            }
            return false;
        }

        // ("use-default-fallbacks" as UseDefaultFallbacks)
        static string PascalCase(string name) =>
            string.Concat(
                name.Split('-')
                    .Where(x => x.Length > 0)
                    .Select(x => char.ToUpperInvariant(x[0]) + x.Substring(1))
            );

        // GI1302: Object.CreateInstance<T>("name", value, ...) with a name of
        // a property that T's ConstructProperties has a member for
        static void AnalyzeInvocation(OperationAnalysisContext ctx, INamedTypeSymbol objectType)
        {
            var invocation = (IInvocationOperation)ctx.Operation;
            var method = invocation.TargetMethod;
            if (
                method.Name != "CreateInstance"
                || !SymbolEqualityComparer.Default.Equals(method.ContainingType, objectType)
                || method.TypeArguments.Length != 1
                || method.TypeArguments[0] is not INamedTypeSymbol type
                || type.GetTypeMembers("ConstructProperties")
                    .FirstOrDefault(x => x.TypeKind == TypeKind.Struct)
                    is not INamedTypeSymbol properties
                || Names(invocation) is not ImmutableArray<IOperation> elements
                // (the typed way: new T(ConstructProperties), where it can
                // be called: not of an abstract class, and a protected one
                // only from T, as through T)
                || type.IsAbstract
                || !type.InstanceConstructors.Any(x =>
                    x.Parameters.Length == 1
                    && SymbolEqualityComparer.Default.Equals(x.Parameters[0].Type, properties)
                    && ctx.Compilation.IsSymbolAccessibleWithin(
                        x,
                        ctx.ContainingSymbol.ContainingType ?? (ISymbol)ctx.Compilation.Assembly,
                        throughType: type
                    )
                )
            )
            {
                return;
            }
            // (the names are at the even places, the values at the odd ones)
            for (var i = 0; i < elements.Length; i += 2)
            {
                var element = elements[i];
                while (element is IConversionOperation conversion)
                {
                    element = conversion.Operand;
                }
                if (element.ConstantValue is not { HasValue: true, Value: string name })
                {
                    continue;
                }
                var canonical = name.Replace('_', '-');
                foreach (var member in properties.GetMembers().OfType<IPropertySymbol>())
                {
                    if (
                        member.DeclaredAccessibility == Accessibility.Public
                        && member.SetMethod is not null
                        && Sets(member, canonical)
                    )
                    {
                        // (not of a member that code can't set, CS0619)
                        if (IsObsoleteError(member))
                        {
                            break;
                        }
                        // (as the code at the call site names it and can
                        // create it)
                        var model = element.SemanticModel!;
                        var position = element.Syntax.SpanStart;
                        var typeName = CallSiteName(type, model, position);
                        if (
                            TypedCreation(
                                model,
                                position,
                                type,
                                typeName,
                                $"{Escaped(member.Name)} = value",
                                "value"
                            )
                            is string typed
                        )
                        {
                            ctx.ReportDiagnostic(
                                Diagnostic.Create(
                                    UntypedPropertyName,
                                    element.Syntax.GetLocation(),
                                    name,
                                    typeName,
                                    Escaped(member.Name),
                                    typed
                                )
                            );
                        }
                        break;
                    }
                }
            }
        }
    }
}
