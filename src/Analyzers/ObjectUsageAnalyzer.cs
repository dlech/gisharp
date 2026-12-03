// SPDX-License-Identifier: MIT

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
            "'new {0}(handle, ownership)' makes another C# object for a GObject that may already have one, and the ownership must match the handle's; use Opaque.GetInstance<{0}>() for a handle from C",
            Category,
            DiagnosticSeverity.Warning,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor UntypedPropertyName = new(
            "GI1302",
            "Set a property by its typed ConstructProperties member",
            "The property \"{0}\" of '{1}' has a typed member, {1}.ConstructProperties.{2}: create the object with new {1}(new() {{ {2} = value }}) instead of by the name with CreateInstance",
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

        // GI1301: new X(handle, ownership) (not a constructor's chaining to
        // its parent's, which is no object creation)
        static void AnalyzeCreation(OperationAnalysisContext ctx, INamedTypeSymbol objectType)
        {
            var creation = (IObjectCreationOperation)ctx.Operation;
            if (
                creation.Constructor is IMethodSymbol constructor
                && GTypeClassGenerator.IsHandleConstructor(constructor)
                && IsObject(creation.Type, objectType)
            )
            {
                ctx.ReportDiagnostic(
                    Diagnostic.Create(
                        HandleConstructorCall,
                        creation.Syntax.GetLocation(),
                        creation.Type!.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)
                    )
                );
            }
        }

        // the names and values passed to CreateInstance(), expanded or as an
        // array
        static IArrayInitializerOperation? Names(IInvocationOperation invocation)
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
                return (value as IArrayCreationOperation)?.Initializer;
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
                var syntax = member
                    .SetMethod?.DeclaringSyntaxReferences.Select(x => x.GetSyntax())
                    .FirstOrDefault();
                if (syntax is null)
                {
                    // (of a reference, as the generated bindings: by the
                    // class's property, or by the name, as the generator
                    // names a member for a property without one)
                    return GTypeClassGenerator.GPropertyName(owner, member.Name) is string gname
                        ? gname == name
                        : member.Name == PascalCase(name);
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
                || Names(invocation) is not IArrayInitializerOperation initializer
                // (the typed way: new T(ConstructProperties), where it can
                // be called)
                || !type.InstanceConstructors.Any(x =>
                    x.Parameters.Length == 1
                    && SymbolEqualityComparer.Default.Equals(x.Parameters[0].Type, properties)
                    && ctx.Compilation.IsSymbolAccessibleWithin(
                        x,
                        ctx.ContainingSymbol.ContainingType ?? (ISymbol)ctx.Compilation.Assembly
                    )
                )
            )
            {
                return;
            }
            // (the names are at the even places, the values at the odd ones)
            var elements = initializer.ElementValues;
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
                        ctx.ReportDiagnostic(
                            Diagnostic.Create(
                                UntypedPropertyName,
                                element.Syntax.GetLocation(),
                                name,
                                type.Name,
                                member.Name
                            )
                        );
                        break;
                    }
                }
            }
        }
    }
}
