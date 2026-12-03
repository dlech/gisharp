// SPDX-License-Identifier: MIT

using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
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
            "The property \"{0}\" of '{1}' has a typed member, {1}.ConstructProperties.{2}: set it there, and create the object with new, instead of by its name with CreateInstance",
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
                        creation.Type!.Name
                    )
                );
            }
        }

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
                || invocation
                    .Arguments.FirstOrDefault(x => x.ArgumentKind == ArgumentKind.ParamArray)
                    ?.Value
                    is not IArrayCreationOperation { Initializer: { } initializer }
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
                        && GTypeClassGenerator.GPropertyName(type, member.Name) == canonical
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
