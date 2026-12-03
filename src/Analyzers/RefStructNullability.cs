using System.Collections.Immutable;
using System.Linq;
using System.Threading;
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
            // (each argument of a call: of a method (and the receiver of an
            // extension method, not of an extension block's member, which
            // isn't an argument), a delegate, a local function, a
            // constructor, this() or base(), an indexer, and Add() of a
            // collection initializer)
            context.RegisterOperationAction(AnalyzeArgument, OperationKind.Argument);
        }

        static void AnalyzeArgument(OperationAnalysisContext context)
        {
            var arg = (IArgumentOperation)context.Operation;

            // (by its parameter, which positions don't give for a params
            // array or the receiver of an extension method; not of an
            // omitted optional parameter, whose default its declaration
            // gives)
            if (arg.ArgumentKind != ArgumentKind.Explicit || arg.Parameter is not { } param)
            {
                return;
            }

            if (!param.Type.IsRefLikeType)
            {
                return;
            }

            if (!param.GetAttributes().Any(x => x.AttributeClass?.Name == "DisallowNullAttribute"))
            {
                return;
            }

            if (MayBeNull(arg.Value, context.CancellationToken))
            {
                // (at the argument, or at the expression where there is no
                // argument syntax: of a receiver, or an element of a
                // collection initializer)
                var syntax = (SyntaxNode?)ArgumentSyntaxOf(arg.Syntax) ?? arg.Syntax;
                context.ReportDiagnostic(
                    Diagnostic.Create(descriptor, syntax.GetLocation(), param.Name)
                );
            }
        }

        // (the syntax of an argument in parentheses or ! is the expression
        // in them)
        static ArgumentSyntax? ArgumentSyntaxOf(SyntaxNode syntax)
        {
            var s = syntax;
            while (
                s.Parent is ParenthesizedExpressionSyntax
                || s.Parent.IsKind(SyntaxKind.SuppressNullableWarningExpression)
            )
            {
                s = s.Parent;
            }

            return s as ArgumentSyntax ?? s.Parent as ArgumentSyntax;
        }

        // whether a value of a ref struct may hold no reference: default;
        // the null literal, or a reference (or a type parameter's value,
        // or a Nullable<T>) that may be null, converted to the ref struct (by any conversion:
        // as Span's of an array and UnownedUtf8's of Utf8, assumed to give
        // one without a reference); a value of Span or ReadOnlySpan without
        // a reference, converted by their operators (which keep it); an
        // empty collection expression of a type without a builder (Span
        // and ReadOnlySpan); new() of a struct without arguments that has
        // no constructor without parameters of its own; stackalloc of a
        // constant length 0 or without elements; or a branch of a
        // conditional (the one a constant condition takes) or an arm of a
        // switch, of a ref struct, or the right of ??. Not a value that a
        // conversion other than an operator gives of a value that isn't
        // null (as int to int? or to object), nor the receiver of ?.
        // (which it calls of one that isn't null). Not one that !
        // suppresses, nor a ref struct's variable (nullable analysis
        // follows references only), nor the result of a method, a property
        // or an assignment (as AsSpan() of null, or Span<T>.Empty).
        static bool MayBeNull(IOperation value, CancellationToken cancellationToken)
        {
            if (Suppressed(value.Syntax))
            {
                return false;
            }

            switch (value)
            {
                case IDefaultValueOperation:
                case ILiteralOperation { ConstantValue: { HasValue: true, Value: null } }:
                case ICollectionExpressionOperation { Elements.Length: 0, ConstructMethod: null }:
                case IObjectCreationOperation
                {
                    Arguments.Length: 0,
                    Type.IsValueType: true,
                    Constructor: null or { IsImplicitlyDeclared: true },
                } creation when creation.Initializer is null or { Initializers.Length: 0 }:
                    return true;
                case IConversionOperation
                {
                    Conversion.IsUserDefined: false,
                    Operand.Type: { IsValueType: true, IsRefLikeType: false } type,
                } when !MayBeNullable(type):
                case IConditionalAccessInstanceOperation:
                    return false;
                case IConversionOperation conversion:
                    return (
                            !conversion.Conversion.IsUserDefined
                            || MayBeNullable(conversion.Operand.Type)
                            || IsSpan(conversion.Conversion.MethodSymbol?.ContainingType)
                        ) && MayBeNull(conversion.Operand, cancellationToken);
                // (of a reference, nullable analysis knows which branch a
                // constant condition takes, below)
                case IConditionalOperation
                {
                    Type.IsValueType: true,
                    Condition.ConstantValue: { HasValue: true, Value: bool constant },
                } conditional:
                    return (constant ? conditional.WhenTrue : conditional.WhenFalse) is { } branch
                        && MayBeNull(branch, cancellationToken);
                case IConditionalOperation { Type.IsValueType: true } conditional:
                    return MayBeNull(conditional.WhenTrue, cancellationToken)
                        || conditional.WhenFalse is { } whenFalse
                            && MayBeNull(whenFalse, cancellationToken);
                case ISwitchExpressionOperation { Type.IsValueType: true } switchExpression:
                    return switchExpression.Arms.Any(x => MayBeNull(x.Value, cancellationToken));
                case ICoalesceOperation coalesce:
                    return MayBeNull(coalesce.WhenNull, cancellationToken);
            }

            // (of stackalloc, an operation without a kind of its own)
            if (value.Syntax is StackAllocArrayCreationExpressionSyntax stackAlloc)
            {
                return IsEmpty(stackAlloc, value.SemanticModel, cancellationToken);
            }

            return MayBeNullable(value.Type)
                && value.SemanticModel is { } model
                && model.GetTypeInfo(value.Syntax, cancellationToken).Nullability.FlowState
                    == NullableFlowState.MaybeNull;
        }

        // (of a type whose values nullable analysis follows: a reference,
        // a type parameter that isn't a value type, or a Nullable<T>)
        static bool MayBeNullable(ITypeSymbol? type) =>
            type is { IsValueType: false }
            || type?.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T;

        static bool IsSpan(INamedTypeSymbol? type) =>
            type
                is {
                    Name: "Span" or "ReadOnlySpan",
                    Arity: 1,
                    ContainingNamespace:
                    { Name: "System", ContainingNamespace.IsGlobalNamespace: true },
                };

        // (of a constant length 0, or no elements)
        static bool IsEmpty(
            StackAllocArrayCreationExpressionSyntax stackAlloc,
            SemanticModel? model,
            CancellationToken cancellationToken
        )
        {
            if (stackAlloc.Initializer is { } initializer)
            {
                return initializer.Expressions.Count == 0;
            }

            return stackAlloc.Type is ArrayTypeSyntax { RankSpecifiers.Count: 1 } arrayType
                && arrayType.RankSpecifiers[0].Sizes.Count == 1
                && model?.GetConstantValue(arrayType.RankSpecifiers[0].Sizes[0], cancellationToken)
                    is {
                        HasValue: true,
                        Value: 0
                            or 0u
                            or 0L
                            or 0UL
                            or (short)0
                            or (ushort)0
                            or (byte)0
                            or (sbyte)0
                            or '\0',
                    };
        }

        // (of an expression in ! (in parentheses or not), which has no
        // operation of its own)
        static bool Suppressed(SyntaxNode syntax)
        {
            for (SyntaxNode? s = syntax; s is ExpressionSyntax; s = s.Parent)
            {
                if (s.IsKind(SyntaxKind.SuppressNullableWarningExpression))
                {
                    return true;
                }

                if (
                    s.Parent is not ParenthesizedExpressionSyntax
                    && s.Parent?.IsKind(SyntaxKind.SuppressNullableWarningExpression) != true
                )
                {
                    return false;
                }
            }

            return false;
        }
    }
}
