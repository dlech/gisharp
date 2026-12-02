using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;
using static Microsoft.CodeAnalysis.LanguageNames;

namespace GISharp.Analyzers
{
    [DiagnosticAnalyzer(CSharp)]
    public sealed class RefStructNullability : DiagnosticAnalyzer
    {
        static readonly DiagnosticDescriptor descriptor = new(
            "GI0001",
            "ref struct nullability",
            "The argument of '{0}', a ref struct that disallows null, may be null",
            "Nullability",
            DiagnosticSeverity.Warning,
            isEnabledByDefault: true
        );

        static readonly ImmutableArray<DiagnosticDescriptor> supported = ImmutableArray.Create(
            descriptor
        );

        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => supported;

        public override void Initialize(AnalysisContext context)
        {
            context.EnableConcurrentExecution();
            context.ConfigureGeneratedCodeAnalysis(
                GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics
            );
            context.RegisterOperationAction(AnalyzeInvocation, OperationKind.Invocation);
        }

        static void AnalyzeInvocation(OperationAnalysisContext context)
        {
            var invocation = (IInvocationOperation)context.Operation;
            var semanticModel = invocation.SemanticModel;
            if (semanticModel is null)
            {
                return;
            }

            // (by the parameter of each, which positions don't give for a
            // params array or the receiver of an extension method)
            foreach (var arg in invocation.Arguments)
            {
                if (
                    arg.ArgumentKind != ArgumentKind.Explicit
                    || arg.Parameter is not { } param
                    || arg.Syntax is not ArgumentSyntax syntax
                )
                {
                    continue;
                }

                if (!param.Type.IsRefLikeType)
                {
                    continue;
                }

                if (
                    !param
                        .GetAttributes()
                        .Any(x => x.AttributeClass?.Name == "DisallowNullAttribute")
                )
                {
                    continue;
                }

                var typeInfo = semanticModel.GetTypeInfo(
                    syntax.Expression,
                    context.CancellationToken
                );
                if (typeInfo.Type is null)
                {
                    continue;
                }

                if (
                    typeInfo.Nullability.FlowState == NullableFlowState.MaybeNull
                    || syntax.Expression is LiteralExpressionSyntax literal
                        && literal.IsKind(SyntaxKind.DefaultLiteralExpression)
                    || syntax.Expression is DefaultExpressionSyntax
                )
                {
                    context.ReportDiagnostic(
                        Diagnostic.Create(descriptor, syntax.GetLocation(), param.Name)
                    );
                }
            }
        }
    }
}
