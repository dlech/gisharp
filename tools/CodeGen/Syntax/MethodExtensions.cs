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
    public static class MethodExtensions
    {
        /// <summary>
        /// Gets the C# class member declarations for a GIR method
        /// </summary>
        public static SyntaxList<MemberDeclarationSyntax> GetClassMembers(this Method method)
        {
            IEnumerable<MemberDeclarationSyntax> getMembers()
            {
                yield return method.GetExternMethodDeclaration();
                if (!method.IsPInvokeOnly)
                {
                    yield return method.GetCheckArgsMethodDeclaration();

                    if (method.IsCheckReturn)
                    {
                        yield return method.GetCheckReturnMethodDeclaration();
                    }

                    var declaration = method
                        .GetInstanceMethodDeclaration()
                        .WithBody(method.GetInvokeBlock(method.CIdentifier));

                    if (method.IsEqual && !method.IsExtensionMethod)
                    {
                        // IEquatable parameter is always nullable so we need
                        // to correct the type and add a null check
                        var otherParam = method.ManagedParameters.RegularParameters.Single();
                        if (!otherParam.IsNullable && !otherParam.Type.IsValueType())
                        {
                            var oldParam = declaration.ParameterList.Parameters.Single();
                            var newParam = oldParam.WithType(NullableType(oldParam.Type));
                            declaration = declaration.ReplaceNode(oldParam, newParam);
                        }
                        if (!otherParam.Type.IsValueType())
                        {
                            declaration = declaration.WithBody(
                                Block(
                                    declaration.Body.Statements.Prepend(
                                        IfStatement(
                                            ParseExpression($"{otherParam.ManagedName} is null"),
                                            Block(
                                                ReturnStatement(
                                                    LiteralExpression(FalseLiteralExpression)
                                                )
                                            )
                                        )
                                    )
                                )
                            );
                        }
                    }

                    // (new for one that hides the overload with strings of a
                    // method of a parent, see WithUtf8StringOverload(), or a
                    // member of a parent with its signature)
                    if (
                        (method.HidesInheritedUtf8StringOverload() || method.HidesInheritedMember())
                        && !declaration.Modifiers.Any(NewKeyword)
                    )
                    {
                        declaration = declaration.AddModifiers(Token(NewKeyword));
                    }

                    foreach (var d in method.WithTryMethod(declaration))
                    {
                        foreach (
                            var o in method
                                .WithUtf8StringOverload(d)
                                .SelectMany(method.WithStringArrayOverload)
                        )
                        {
                            yield return o;
                        }
                    }
                }

                if (method.IsFinish)
                {
                    yield return method
                        .GetFinishMethodDeclaration()
                        .WithBody(Block(method.GetFinishMethodStatements()));
                }

                if (
                    method.IsRef
                    && !method.Ancestors.OfType<GIRegisteredType>().Single().IsCustomTake
                )
                {
                    // if there is an unmanaged ref method, use it to override the
                    // managed Take() method
                    var takeReturnType = ParseTypeName("System.IntPtr");
                    var paramType = method.Parameters.InstanceParameter.Type.GetUnmanagedType();
                    // (the finalizer could release the last reference before
                    // the call takes one)
                    var takeBody = Block(
                        ParseStatement(
                            $"var ret = ({takeReturnType}){method.CIdentifier}(({paramType})UnsafeHandle);\n"
                        ),
                        ParseStatement("System.GC.KeepAlive(this);\n"),
                        ParseStatement("return ret;\n")
                    );
                    var takeOverride = MethodDeclaration(takeReturnType, "Take")
                        .AddModifiers(Token(PublicKeyword), Token(OverrideKeyword))
                        .WithBody(takeBody)
                        .WithLeadingTrivia(
                            ParseLeadingTrivia(
                                @"/// <summary>
                        /// Takes ownership of the unmanaged pointer without freeing it.
                        /// The managed object can no longer be used (will throw disposed exception).
                        /// </summary>
                        "
                            )
                        );
                    yield return takeOverride;
                }

                if (
                    (method.IsUnref || method.IsFree)
                    && !method.Ancestors.OfType<GIRegisteredType>().Single().IsCustomDispose
                )
                {
                    var disposeMethod = MethodDeclaration(
                            PredefinedType(Token(VoidKeyword)),
                            "Dispose"
                        )
                        .AddParameterListParameters(
                            Parameter(Identifier("disposing"))
                                .WithType(PredefinedType(Token(BoolKeyword)))
                        )
                        .AddModifiers(Token(ProtectedKeyword), Token(OverrideKeyword))
                        .WithBody(
                            Block(
                                IfStatement(
                                    ParseExpression("handle != System.IntPtr.Zero"),
                                    Block(
                                        ExpressionStatement(
                                            ParseExpression(
                                                $"{method.CIdentifier}((UnmanagedStruct*)handle)"
                                            )
                                        )
                                    )
                                ),
                                // zero the handle before raising exceptions so
                                // that it is not freed again by the finalizer
                                ExpressionStatement(ParseExpression("base.Dispose(disposing)")),
                                ExpressionStatement(
                                    ParseExpression(
                                        "GISharp.Runtime.GMarshal.PopUnhandledException(disposing)"
                                    )
                                )
                            )
                        )
                        .WithLeadingTrivia(
                            ParseLeadingTrivia(
                                @"/// <inheritdoc/>
                        "
                            )
                        );
                    yield return disposeMethod;
                }

                if (method.IsEqual && !method.IsExtensionMethod)
                {
                    yield return method.GetOverrideEqualsMethodDeclaration();
                    yield return method.GetEqualityOperatorDeclaration();
                    yield return method.GetInequalityOperatorDeclaration();
                }
            }

            return List(getMembers());
        }

        /// <summary>
        /// Tests if a method is a readonly member of a struct: its instance
        /// parameter is const (e.g. gtk_text_iter_get_offset()), so that it
        /// can be called on an in parameter or a readonly field without a
        /// (defensive) copy.
        /// </summary>
        internal static bool IsReadOnlyStructMember(this Method method) =>
            !method.IsExtensionMethod
            && method.ParentNode is Record { IsDisguised: false, IsGTypeStructFor: null }
            && method.Parameters.InstanceParameter is { } instance
            && instance.IsConstPointer();

        /// <summary>
        /// Gets the C# instance method declaration for a GIR method
        /// </summary>
        public static MethodDeclarationSyntax GetInstanceMethodDeclaration(this Method method)
        {
            var returnType = method.ReturnValue.GetManagedTypeName();

            var attributeLists = method.GetCommonAttributeLists();
            if ((method.IsHash || method.IsToString) && !method.IsExtensionMethod)
            {
                // an override of a member that is not obsolete can't be
                // obsolete (CS0809), e.g. gtk_tree_path_to_string()
                var obsolete = typeof(ObsoleteAttribute).FullName;
                attributeLists = List(
                    attributeLists.Where(x => x.Attributes.All(a => a.Name.ToString() != obsolete))
                );
            }

            var syntax = MethodDeclaration(returnType, method.ManagedName)
                .WithModifiers(method.GetAccessModifiers())
                .WithAttributeLists(attributeLists)
                .WithParameterList(method.ManagedParameters.GetParameterList())
                .WithBody(Block());

            if (method.IsExtensionMethod)
            {
                syntax = syntax.AddModifiers(Token(StaticKeyword));
            }
            else if (method.IsReadOnlyStructMember())
            {
                syntax = syntax.AddModifiers(Token(ReadOnlyKeyword));
            }

            if (method.IsToString && !method.IsExtensionMethod)
            {
                var stringType = ParseTypeName("string");
                if (method.ReturnValue.IsNullable)
                {
                    stringType = NullableType(stringType);
                }
                syntax = syntax.WithReturnType(stringType);
            }

            var triviaParameters = method.ManagedParameters.RegularParameters.Cast<GIArg>();
            if (method.IsExtensionMethod)
            {
                triviaParameters = triviaParameters.Prepend(method.ManagedParameters.ThisParameter);
            }
            if (!method.ReturnValue.IsSkip)
            {
                triviaParameters = triviaParameters.Append(method.ReturnValue);
            }

            var trivia = TriviaList()
                .AddRange(method.Doc.GetDocCommentTrivia())
                .AddRange(triviaParameters.SelectMany(x => x.Doc.GetDocCommentTrivia()))
                .AddRange(method.GetGErrorExceptionDocCommentTrivia());

            // only set "extern doc" if method is public (or protected); by
            // kind, since a modifier of gs:access-modifiers is parsed, with
            // trivia, so not equivalent to Token()
            if (syntax.Modifiers.Any(x => x.IsKind(PublicKeyword) || x.IsKind(ProtectedKeyword)))
            {
                syntax = syntax
                    .WithLeadingTrivia(trivia)
                    .WithAdditionalAnnotations(new SyntaxAnnotation("extern doc"));
            }

            return syntax;
        }

        /// <summary>
        /// Gets a method declaration that overrides object.Equals.
        /// </summary>
        static MethodDeclarationSyntax GetOverrideEqualsMethodDeclaration(this Method method)
        {
            var type = method.Parameters.InstanceParameter.Type.GetManagedType();
            var identifier = method
                .Parameters.InstanceParameter.Type.GetManagedType()
                .Split('.')
                .Last()
                .ToCamelCase();
            var syntax = MethodDeclaration(ParseTypeName("bool"), "Equals")
                .AddModifiers(Token(PublicKeyword), Token(OverrideKeyword))
                .AddParameterListParameters(
                    Parameter(Identifier("other")).WithType(ParseTypeName("object?"))
                )
                .AddBodyStatements(
                    IfStatement(
                        ParseExpression($"other is {type} {identifier}"),
                        Block(ReturnStatement(ParseExpression($"Equals({identifier})")))
                    ),
                    ReturnStatement(ParseExpression($"base.Equals(other)"))
                )
                .WithLeadingTrivia(ParseLeadingTrivia("/// <inheritdoc/>\n"));

            return syntax;
        }

        private static OperatorDeclarationSyntax GetEqualityOperatorDeclaration(this Method method)
        {
            var type = method.ManagedParameters.RegularParameters.Single().Type;
            var parameterType = ParseTypeName(type.GetManagedType());

            if (!type.IsValueType())
            {
                parameterType = NullableType(parameterType);
            }

            return OperatorDeclaration(ParseTypeName("bool"), Token(EqualsEqualsToken))
                .AddModifiers(Token(PublicKeyword), Token(StaticKeyword))
                .AddParameterListParameters(
                    Parameter(Identifier("a")).WithType(parameterType),
                    Parameter(Identifier("b")).WithType(parameterType)
                )
                .AddBodyStatements(
                    ReturnStatement(
                        ParseExpression(
                            type.IsValueType() ? "a.Equals(b)" : "a?.Equals(b) ?? b is null"
                        )
                    )
                )
                .WithLeadingTrivia(
                    ParseLeadingTrivia(
                        @"/// <inheritdoc/>
                "
                    )
                );
        }

        private static OperatorDeclarationSyntax GetInequalityOperatorDeclaration(
            this Method method
        )
        {
            var type = method.ManagedParameters.RegularParameters.Single().Type;
            var parameterType = ParseTypeName(type.GetManagedType());

            if (!type.IsValueType())
            {
                parameterType = NullableType(parameterType);
            }

            return OperatorDeclaration(
                    ParseTypeName("System.Boolean"),
                    Token(ExclamationEqualsToken)
                )
                .AddModifiers(Token(PublicKeyword), Token(StaticKeyword))
                .AddParameterListParameters(
                    Parameter(Identifier("a")).WithType(parameterType),
                    Parameter(Identifier("b")).WithType(parameterType)
                )
                .AddBodyStatements(
                    ReturnStatement(
                        ParseExpression(
                            type.IsValueType() ? "!a.Equals(b)" : "!(a?.Equals(b) ?? b is null)"
                        )
                    )
                )
                .WithLeadingTrivia(
                    ParseLeadingTrivia(
                        @"/// <inheritdoc/>
                "
                    )
                );
        }

        static SyntaxTokenList GetAccessModifiers(this Method method)
        {
            if ((method.IsHash || method.IsToString) && !method.IsExtensionMethod)
            {
                return TokenList(Token(PublicKeyword), Token(OverrideKeyword));
            }

            return method.GetCommonAccessModifiers();
        }

        /// <summary>
        /// Appends base types for interfaces implemented by methods to a class
        /// declaration, if any.
        /// </summary>
        public static SeparatedSyntaxList<BaseTypeSyntax> GetBaseListTypes(
            this IEnumerable<Method> methods
        )
        {
            var list = SeparatedList<BaseTypeSyntax>();
            foreach (var method in methods)
            {
                var type = (GIRegisteredType)method.ParentNode;
                if (method.IsEqual)
                {
                    // if we have an Equals method, then we implement the IEquatable<T> interface
                    var typeName = string.Concat(
                        typeof(IEquatable<>).FullName.TakeWhile(x => x != '`')
                    );
                    typeName = string.Format("{0}<{1}>", typeName, type.ManagedName);
                    list = list.Add(SimpleBaseType(ParseTypeName(typeName)));
                }
            }
            return list;
        }

        static SyntaxList<StatementSyntax> GetFinishMethodStatements(this Method method)
        {
            return List(method.GetFinishMethodStatements(method.CIdentifier));
        }

        /// <summary>
        /// Gets the member declarations for the methods, logging a warning
        /// for any exceptions that are thrown.
        /// </summary>
        internal static SyntaxList<MemberDeclarationSyntax> GetMemberDeclarations(
            this IEnumerable<Method> methods
        )
        {
            var list = List<MemberDeclarationSyntax>();

            foreach (var method in methods)
            {
                try
                {
                    list = list.AddRange(method.GetClassMembers());
                }
                catch (Exception ex)
                {
                    method.LogException(ex);
                }
            }

            return list;
        }
    }
}
