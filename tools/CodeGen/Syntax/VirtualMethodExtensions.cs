// SPDX-License-Identifier: MIT
// Copyright (c) 2018-2021 David Lechner <david@lechnology.com>

using System;
using System.Collections.Generic;
using System.Linq;
using GISharp.CodeGen.Gir;
using GISharp.Runtime;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;
using static Microsoft.CodeAnalysis.CSharp.SyntaxKind;

namespace GISharp.CodeGen.Syntax
{
    public static class VirtualMethodExtensions
    {
        public static IEnumerable<MethodDeclarationSyntax> GetClassMembers(
            this VirtualMethod method
        )
        {
            var delcaringType = (GIRegisteredType)method.ParentNode;
            var gtypeStruct = delcaringType.GTypeStructNode;
            var field = gtypeStruct.Fields.Single(x => x.GirName == method.GirName);
            var type = ParseTypeName(
                $"{gtypeStruct.ManagedName}.Unmanaged{field.Callback.ManagedName}"
            );
            // (of the instance's class, or of its nearest parent not defined
            // in C#: an override's call of the base method calls the parent
            // class's implementation, as C does, not the declaring class's)
            var invoker =
                $"GISharp.Lib.GObject.TypeClass.GetInheritedVirtualMethod<{type}>(UnsafeHandle)";

            var returnType = method.ReturnValue.GetManagedTypeName();
            var parameterList = method.ManagedParameters.GetParameterList();
            // (of a method without results, no return value, error,
            // by-reference parameter or async callback (which a caller would
            // wait for), nothing if the class has none, as C
            // checks the parent class's pointer, e.g. GObject's notify; of
            // another, C's result varies, e.g. G_IO_ERROR_NOT_SUPPORTED of
            // GFileInputStream's seek, so it throws NotSupportedException)
            var noResults =
                returnType.ToString() == "void"
                && !method.ThrowsGErrorException
                && parameterList.Parameters.All(x => x.Modifiers.Count == 0)
                && !method.ManagedParameters.Any(x => x.Scope == "async");
            if (noResults)
            {
                invoker = "__inherited";
            }
            var body = method.GetInvokeBlock(invoker, checkArgs: false);
            if (noResults)
            {
                body = body.WithStatements(
                    body.Statements.Insert(
                        0,
                        ParseStatement(
                            $"if (!GISharp.Lib.GObject.TypeClass.TryGetInheritedVirtualMethod<{type}>(UnsafeHandle, out var __inherited))\n{{\nreturn;\n}}\n"
                        )
                    )
                );
            }

            var syntax = MethodDeclaration(returnType, method.ManagedName)
                .WithAttributeLists(method.GetAttributeLists())
                .AddModifiers(
                    Token(ProtectedKeyword),
                    Token(InternalKeyword),
                    Token(VirtualKeyword)
                )
                .WithParameterList(parameterList)
                .WithBody(body)
                .WithLeadingTrivia(
                    TriviaList()
                        .AddRange(method.Doc.GetDocCommentTrivia())
                        .AddRange(
                            method.ManagedParameters.RegularParameters.SelectMany(x =>
                                x.Doc.GetDocCommentTrivia()
                            )
                        )
                        .AddRange(method.ReturnValue.Doc.GetDocCommentTrivia())
                        .AddRange(method.GetGErrorExceptionDocCommentTrivia())
                )
                .WithAdditionalAnnotations(new SyntaxAnnotation("extern doc"));

            yield return syntax;
        }

        /// <summary>
        /// Gets the C# interface method declaration for a GIR virtual method
        /// </summary>
        public static MethodDeclarationSyntax GetInterfaceDeclaration(this VirtualMethod method)
        {
            var returnType = method.ReturnValue.GetManagedTypeName();
            return MethodDeclaration(returnType, method.ManagedName)
                .WithAttributeLists(method.GetAttributeLists())
                .WithParameterList(method.ManagedParameters.GetParameterList())
                .WithSemicolonToken(Token(SemicolonToken))
                .WithLeadingTrivia(
                    TriviaList()
                        .AddRange(method.Doc.GetDocCommentTrivia())
                        .AddRange(
                            method.ManagedParameters.RegularParameters.SelectMany(x =>
                                x.Doc.GetDocCommentTrivia()
                            )
                        )
                        .AddRange(method.ReturnValue.Doc.GetDocCommentTrivia())
                        .AddRange(method.GetGErrorExceptionDocCommentTrivia())
                )
                .WithAdditionalAnnotations(new SyntaxAnnotation("extern doc"));
        }

        static SyntaxList<AttributeListSyntax> GetAttributeLists(this VirtualMethod method)
        {
            var attrName = typeof(GVirtualMethodAttribute).FullName;

            var delcaringType = (GIRegisteredType)method.ParentNode;
            var gtypeStruct = delcaringType.GTypeStructNode;
            var field = gtypeStruct.Fields.Single(x => x.GirName == method.GirName);
            if (field.IsNotGenerated())
            {
                // (e.g. a parameter of the callback is not supported)
                throw new NotSupportedException(
                    $"the {gtypeStruct.GirName}.{field.GirName} virtual method is not generated"
                );
            }
            var type = ParseTypeName(
                $"{gtypeStruct.ManagedName}.Unmanaged{field.Callback.ManagedName}"
            );
            var typeArg = AttributeArgument(TypeOfExpression(type));
            var marshalArg = AttributeArgument(
                    TypeOfExpression(
                        ParseTypeName(
                            $"{gtypeStruct.ManagedName}.{field.Callback.ManagedName}Marshal"
                        )
                    )
                )
                .WithNameEquals(NameEquals("Marshal"));

            // TODO: there is an unused GIR attribute must-chain-up="1" that
            // could be turned into a parameter to GVirtualMethodAttribute

            var attr = Attribute(ParseName(attrName)).AddArgumentListArguments(typeArg, marshalArg);
            var list = method.GetCommonAttributeLists().Add(AttributeList().AddAttributes(attr));

            return list;
        }

        /// <summary>
        /// Gets the member declarations for the virtual methods, logging a warning
        /// for any exceptions that are thrown.
        /// </summary>
        internal static SyntaxList<MemberDeclarationSyntax> GetMemberDeclarations(
            this IEnumerable<VirtualMethod> methods,
            bool forInterface = false
        )
        {
            var list = List<MemberDeclarationSyntax>();

            foreach (var method in methods)
            {
                try
                {
                    if (forInterface)
                    {
                        list = list.Add(method.GetInterfaceDeclaration());
                    }
                    else
                    {
                        list = list.AddRange(method.GetClassMembers());
                    }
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
