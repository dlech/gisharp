// SPDX-License-Identifier: MIT
// Copyright (c) 2018-2020 David Lechner <david@lechnology.com>

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using GISharp.CodeGen.Gir;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;
using static Microsoft.CodeAnalysis.CSharp.SyntaxKind;

namespace GISharp.CodeGen.Syntax
{
    public static class ManagedExtensions
    {
        /// <summary>
        /// Gets the C# property declaration for a GIR managed (not GObject) property
        /// </summary>
        public static PropertyDeclarationSyntax GetDeclaration(this ManagedProperty property)
        {
            var type = property.Getter.ReturnValue.GetManagedTypeName();
            // (a string[] for an array of strings that can be set, as in
            // ConstructProperties, so that a collection expression can be
            // assigned)
            var arrayType = type.ToString().TrimEnd('?');
            var isStringArray =
                property.Setter is not null
                && arrayType
                    is "GISharp.Runtime.UnownedZeroTerminatedCPtrArray<GISharp.Runtime.Utf8>"
                        or "GISharp.Lib.GLib.Strv<GISharp.Runtime.Utf8>";
            if (isStringArray)
            {
                type = ParseTypeName(
                    property.Getter.ReturnValue.IsNullable ? "string[]?" : "string[]"
                );
            }

            var syntax = PropertyDeclaration(type, property.ManagedName)
                .WithModifiers(property.GetCommonAccessModifiers())
                .WithAttributeLists(property.GetCommonAttributeLists());

            // also the GObject property (so it is found by its name, e.g. for
            // PropertyChanged)
            var gobjectProperty = property.GObjectProperty;
            if (gobjectProperty is not null)
            {
                syntax = syntax.AddAttributeLists(gobjectProperty.GetGPropertyAttributeList());
            }

            var getter = property.Getter;
            if (getter is Function)
            {
                syntax = syntax.AddModifiers(Token(StaticKeyword));
            }

            // the getter and setter of an extension property are (private)
            // extension methods, called with the receiver of the extension
            var receiver = property.GetExtensionReceiver()?.ManagedName;
            var receiverArg = receiver is null ? "" : receiver;
            var receiverPrefix = receiver is null ? "" : $"{receiver}, ";

            var @ref = getter.ReturnValue.IsRefReturn() ? "ref " : "";
            var getterCall = $"{getter.ManagedName}({receiverArg})";
            var getterExpression = ParseExpression(
                !isStringArray ? $"{@ref}{getterCall}"
                : getter.ReturnValue.IsNullable
                    ? $"{getterCall} is {{ UnsafeHandle: not 0 }} array ? GISharp.Runtime.CPtrArrayExtensions.ToStringArray(array) : null"
                : arrayType.StartsWith("GISharp.Lib.GLib.Strv<", StringComparison.Ordinal)
                    ? $"{getterCall}.ToStringArray()"
                // (an extension method, whose namespace isn't imported)
                : $"GISharp.Runtime.CPtrArrayExtensions.ToStringArray({getterCall})"
            );
            var getAccessor = AccessorDeclaration(GetAccessorDeclaration);
            getAccessor =
                // (an array that belongs to the object, which must not be
                // finalized before the strings are copied)
                isStringArray
                && getter is not Function
                && !arrayType.StartsWith("GISharp.Lib.GLib.Strv<", StringComparison.Ordinal)
                    ? getAccessor.WithBody(
                        Block(
                            ParseStatement($"var ret = {getterExpression};\n"),
                            ParseStatement($"System.GC.KeepAlive({receiver ?? "this"});\n"),
                            ParseStatement("return ret;\n")
                        )
                    )
                    : getAccessor
                        .WithExpressionBody(ArrowExpressionClause(getterExpression))
                        .WithSemicolonToken(Token(SemicolonToken));
            // (readonly, if its getter is, see IsReadOnlyStructMember())
            if (getter is Method getterMethod && getterMethod.IsReadOnlyStructMember())
            {
                getAccessor = getAccessor.AddModifiers(Token(ReadOnlyKeyword));
            }
            syntax = syntax.AddAccessorListAccessors(getAccessor);

            var setter = property.Setter;
            if (setter is not null)
            {
                var nullForgiving = "";
                if (!setter.Parameters.Last().IsNullable && getter.ReturnValue.IsNullable)
                {
                    if (getter.ReturnValue.IsUnownedUtf8())
                    {
                        nullForgiving = ".Value";
                    }
                    else
                    {
                        syntax = syntax.AddAttributeLists(
                            AttributeList()
                                .AddAttributes(
                                    Attribute(ParseName($"{typeof(DisallowNullAttribute)}"))
                                )
                        );
                        nullForgiving = "!"; // work around https://github.com/dotnet/roslyn/issues/38943
                    }
                }

                if (setter.Parameters.Last().IsNullable && !getter.ReturnValue.IsNullable)
                {
                    syntax = syntax.AddAttributeLists(
                        AttributeList()
                            .AddAttributes(Attribute(ParseName($"{typeof(AllowNullAttribute)}")))
                    );
                }

                var valueExpression = $"value{nullForgiving}";
                if (isStringArray)
                {
                    const string Strv = "new GISharp.Lib.GLib.Strv<GISharp.Runtime.Utf8>";
                    valueExpression = setter.Parameters.Last().IsNullable
                        ? $"value is null ? default : (GISharp.Runtime.UnownedZeroTerminatedCPtrArray<GISharp.Runtime.Utf8>){Strv}(value)"
                        : $"{Strv}(value ?? throw new System.ArgumentNullException(nameof(value)))";
                }
                var setterExpression = ParseExpression(
                    $"{setter.ManagedName}({receiverPrefix}{valueExpression})"
                );
                var setAccessor = AccessorDeclaration(SetAccessorDeclaration)
                    .WithExpressionBody(ArrowExpressionClause(setterExpression))
                    .WithSemicolonToken(Token(SemicolonToken));
                // TODO: it is possible that setter might have different access modifier
                syntax = syntax.AddAccessorListAccessors(setAccessor);
            }
            else if (
                gobjectProperty is { IsWriteable: true, IsConstructOnly: false }
                && property.Getter is not Function
                && receiver is null
            )
            {
                // no C setter, but the GObject property can be set
                var setAccessor = AccessorDeclaration(SetAccessorDeclaration)
                    .WithExpressionBody(ArrowExpressionClause(gobjectProperty.GetSetExpression()))
                    .WithSemicolonToken(Token(SemicolonToken));
                syntax = syntax.AddAccessorListAccessors(setAccessor);
            }

            // (a property without a setter is readonly itself, not its getter)
            if (
                syntax.AccessorList.Accessors.Count == 1
                && syntax.AccessorList.Accessors[0].Modifiers.Any(ReadOnlyKeyword)
            )
            {
                syntax = syntax
                    .WithAccessorList(
                        syntax.AccessorList.WithAccessors(
                            SingletonList(
                                syntax.AccessorList.Accessors[0].WithModifiers(TokenList())
                            )
                        )
                    )
                    .AddModifiers(Token(ReadOnlyKeyword));
            }

            var trivia = property.Doc.GetDocCommentTrivia();
            if (isStringArray)
            {
                trivia = trivia.AddRange(
                    ParseLeadingTrivia(
                        "/// <value>\n"
                            + "/// a copy of the strings: changing an element of the array has no\n"
                            + "/// effect until the array is assigned to the property\n"
                            + "/// </value>\n"
                    )
                );
            }
            syntax = syntax
                .WithLeadingTrivia(trivia)
                .WithAdditionalAnnotations(new SyntaxAnnotation("extern doc"));

            return syntax;
        }

        /// <summary>
        /// Gets the member declarations for the properties, logging a warning
        /// for any exceptions that are thrown.
        /// </summary>
        internal static SyntaxList<MemberDeclarationSyntax> GetMemberDeclarations(
            this IEnumerable<ManagedProperty> properties
        )
        {
            var list = List<MemberDeclarationSyntax>();
            // extension properties, in one extension block per receiver
            var extensionBlocks = new Dictionary<string, List<MemberDeclarationSyntax>>();

            foreach (var property in properties)
            {
                try
                {
                    var declaration = property.GetDeclaration();
                    if (property.GetExtensionReceiver() is GIArg receiver)
                    {
                        var key = $"{receiver.GetSpecializedManagedType()} {receiver.ManagedName}";
                        if (!extensionBlocks.TryGetValue(key, out var members))
                        {
                            extensionBlocks[key] = members = new();
                        }
                        members.Add(declaration);
                    }
                    else
                    {
                        list = list.Add(declaration);
                    }
                }
                catch (Exception ex)
                {
                    property.LogException(ex);
                }
            }

            foreach (var (receiver, members) in extensionBlocks)
            {
                var block = (TypeDeclarationSyntax)
                    ParseMemberDeclaration($"extension({receiver})\n{{\n}}\n")!;
                list = list.Add(block.AddMembers(members.ToArray()));
            }

            return list;
        }

        /// <summary>
        /// Gets the instance parameter of the getter if the property is an
        /// extension property.
        /// </summary>
        static GIArg GetExtensionReceiver(this ManagedProperty property) =>
            property.Getter is Method { IsExtensionMethod: true } method
                ? method.Parameters.InstanceParameter
                : null;
    }
}
