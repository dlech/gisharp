// SPDX-License-Identifier: MIT
// Copyright (c) 2018-2021 David Lechner <david@lechnology.com>

using System;
using System.Collections.Generic;
using System.Linq;
using GISharp.CodeGen.Gir;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;
using static Microsoft.CodeAnalysis.CSharp.SyntaxKind;

namespace GISharp.CodeGen.Syntax
{
    public static class FunctionExtensions
    {
        /// <summary>
        /// Gets the C# class member declarations for a GIR method
        /// </summary>
        public static SyntaxList<MemberDeclarationSyntax> GetClassMembers(this Function function)
        {
            IEnumerable<MemberDeclarationSyntax> getMembers()
            {
                yield return function.GetExternMethodDeclaration();

                if (!function.IsPInvokeOnly)
                {
                    yield return function.GetCheckArgsMethodDeclaration();

                    if (function.IsCheckReturn)
                    {
                        yield return function.GetCheckReturnMethodDeclaration();
                    }

                    var declaration = function
                        .GetStaticMethodDeclaration()
                        .WithBody(function.GetInvokeBlock(function.CIdentifier));
                    if (function.HidesInherited() && !declaration.Modifiers.Any(NewKeyword))
                    {
                        declaration = declaration.AddModifiers(Token(NewKeyword));
                    }
                    foreach (var d in function.WithTryMethod(declaration))
                    {
                        foreach (
                            var o in function
                                .WithUtf8StringOverload(d)
                                .SelectMany(function.WithStringArrayOverload)
                        )
                        {
                            yield return o;
                        }
                    }
                }

                if (function.IsComparable())
                {
                    yield return function.GetIComparableInterfaceMethodDeclaration();
                    foreach (var op in function.GetComparisonOperatorDeclarations())
                    {
                        yield return op;
                    }
                }

                if (function.IsFinish)
                {
                    yield return function
                        .GetFinishMethodDeclaration()
                        .WithBody(Block(function.GetFinishMethodStatements()));
                }
            }

            return List(getMembers());
        }

        /// <summary>
        /// Tests if the static method of a function of a class hides one of
        /// an ancestor class (e.g. ToggleButton.NewWithMnemonic() and
        /// Button.NewWithMnemonic()).
        /// </summary>
        static bool HidesInherited(this Function function)
        {
            if (function.ParentNode is not Class @class)
            {
                return false;
            }
            // (or the overload with strings of one, see WithUtf8StringOverload())
            if (function.HidesInheritedUtf8StringOverload())
            {
                return true;
            }
            var signature = function.GetManagedSignature();
            for (var parent = @class.ParentType; parent is not null; parent = parent.ParentType)
            {
                if (
                    parent.Functions.Any(x =>
                        x.ManagedName == function.ManagedName
                        && !x.IsPInvokeOnly
                        && !x.IsNotGenerated()
                        && x.TryGetManagedSignature() is { } s
                        && s.SequenceEqual(signature)
                    )
                )
                {
                    return true;
                }
            }
            return false;
        }

        // the parameter types and whether they are passed by reference
        // (nullable annotations are not part of the signature, and nor is
        // ref or out)
        static List<string> GetManagedSignature(this Function function) =>
            function
                .ManagedParameters.RegularParameters.Select(x =>
                    $"{(x.Direction == "in" ? "" : "ref ")}{x.Type.GetManagedType().TrimEnd('?')}"
                )
                .ToList();

        // or null if a type can't be resolved (the parent function is not
        // generated, but it may not be marked yet: a class may come before its
        // parent)
        static List<string> TryGetManagedSignature(this Function function)
        {
            try
            {
                return function.GetManagedSignature();
            }
#pragma warning disable CA1031 // Do not catch general exception types
            catch (Exception)
#pragma warning restore CA1031
            {
                return null;
            }
        }

        /// <summary>
        /// Tests if a compare function is for IComparable&lt;T&gt; (its
        /// CompareTo(T other) and comparison operators): not one of a struct
        /// that takes it by ref (not const), which they can't pass.
        /// </summary>
        internal static bool IsComparable(this Function function) =>
            function.IsCompare
            && !function.ManagedParameters.Any(x => x.IsByRefValueType() && !x.IsConstPointer());

        /// <summary>
        /// Appends base types for interfaces implemented by functions to a class
        /// declaration, if any.
        /// </summary>
        public static SeparatedSyntaxList<BaseTypeSyntax> GetBaseListTypes(
            this IEnumerable<Function> functions
        )
        {
            var list = SeparatedList<BaseTypeSyntax>();
            foreach (var function in functions)
            {
                var type = (GIRegisteredType)function.ParentNode;
                if (function.IsComparable())
                {
                    // if we have an Compare method, then we implement the IComparable<T> interface
                    var typeName = string.Concat(
                        typeof(IComparable<>).FullName.TakeWhile(x => x != '`')
                    );
                    typeName = string.Format("{0}<{1}>", typeName, type.ManagedName);
                    list = list.Add(SimpleBaseType(ParseTypeName(typeName)));
                }
            }
            return list;
        }

        /// <summary>
        /// Gets a CompareTo() method implementation for <see cref="IComparable{T}"/>.
        /// </summary>
        static MethodDeclarationSyntax GetIComparableInterfaceMethodDeclaration(
            this Function function
        )
        {
            if (!function.IsCompare)
            {
                throw new ArgumentException(
                    "function must be flagged as gs:special-func=compare",
                    nameof(function)
                );
            }
            var argType = function.ManagedParameters.Last().Type;
            var otherParamType = ParseTypeName(argType.GetManagedType());
            var nullCheck = "";

            if (!argType.IsValueType())
            {
                otherParamType = NullableType(otherParamType);
                nullCheck = $"?? throw new System.ArgumentNullException(nameof(other))";
            }

            var declaringType = (GIRegisteredType)function.ParentNode;
            var declaration = MethodDeclaration(ParseName("System.Int32"), "CompareTo")
                .AddModifiers(Token(PublicKeyword))
                // (readonly, of a struct, see MethodExtensions.IsReadOnlyStructMember())
                .AddModifiers(
                    declaringType is Record { IsDisguised: false, IsGTypeStructFor: null }
                        ? [Token(ReadOnlyKeyword)]
                        : []
                )
                .AddParameterListParameters(Parameter(Identifier("other")).WithType(otherParamType))
                .AddBodyStatements(
                    ReturnStatement(
                        ParseExpression($"{function.ManagedName}(this, other{nullCheck})")
                    )
                )
                .WithLeadingTrivia(
                    ParseLeadingTrivia(
                        $@"/// <inheritdoc/>
                /// <seealso cref=""{function.Namespace.ManagedNamespace}.{declaringType.ManagedName}.{function.ManagedName}""/>
                "
                    )
                );

            return declaration;
        }

        /// <summary>
        /// Gets comparison operator declarations for all 4 comparison types.
        /// </summary>
        /// <remarks>
        /// Implementation is like this:
        /// <code>
        /// public static bool operator >(T a, T b)
        /// {
        ///      return Compare(a, b) > 0;
        /// }
        /// </code>
        /// </remarks>
        static IEnumerable<OperatorDeclarationSyntax> GetComparisonOperatorDeclarations(
            this Function function
        )
        {
            if (!function.IsCompare)
            {
                throw new ArgumentException(
                    "function must be flagged as gs:special-func=compare",
                    nameof(function)
                );
            }

            var returnType = ParseName("System.Boolean");
            var operators = new[]
            {
                Token(LessThanToken),
                Token(GreaterThanToken),
                Token(LessThanEqualsToken),
                Token(GreaterThanEqualsToken),
            };

            var parameterList = function.ManagedParameters.GetParameterList();

            foreach (var op in operators)
            {
                var declaration = OperatorDeclaration(returnType, op)
                    .AddModifiers(Token(PublicKeyword), Token(StaticKeyword))
                    .WithParameterList(parameterList)
                    .AddBodyStatements(
                        ReturnStatement(
                            ParseExpression(
                                $@"{function.ManagedName}({string.Join(
                                ", ", parameterList.Parameters.Select(x => x.Identifier.ToFullString())
                            )}) {op.ToFullString()} 0"
                            )
                        )
                    )
                    .WithLeadingTrivia(ParseLeadingTrivia("/// <inheritdoc/>\n"));
                yield return declaration;
            }
        }

        static SyntaxList<StatementSyntax> GetFinishMethodStatements(this Function function)
        {
            return List(function.GetFinishMethodStatements(function.CIdentifier));
        }

        /// <summary>
        /// Gets the member declarations for the functions, logging a warning
        /// for any exceptions that are thrown.
        /// </summary>
        internal static SyntaxList<MemberDeclarationSyntax> GetMemberDeclarations(
            this IEnumerable<Function> functions
        )
        {
            var list = List<MemberDeclarationSyntax>();

            foreach (var function in functions)
            {
                try
                {
                    list = list.AddRange(function.GetClassMembers());
                }
                catch (Exception ex)
                {
                    function.LogException(ex);
                }
            }

            return list;
        }
    }
}
