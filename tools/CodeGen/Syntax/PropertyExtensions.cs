// SPDX-License-Identifier: MIT
// Copyright (c) 2018-2020 David Lechner <david@lechnology.com>

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using GISharp.CodeGen.Gir;
using GISharp.Runtime;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;
using static Microsoft.CodeAnalysis.CSharp.SyntaxKind;

namespace GISharp.CodeGen.Syntax
{
    public static class PropertyExtensions
    {
        /// <summary>
        /// Gets the C# property declaration for a GIR property
        /// </summary>
        public static PropertyDeclarationSyntax GetDeclaration(this Property property)
        {
            var type = ParseTypeName(property.GetManagedType());

            if (property.IsNullable())
            {
                type = NullableType(type);
            }

            var modifiers = property.GetCommonAccessModifiers();
            if (property.UnusableMessage is not null)
            {
                // (it hides the one of an ancestor)
                modifiers = modifiers.Add(Token(NewKeyword));
            }

            var syntax = PropertyDeclaration(type, property.ManagedName)
                .WithModifiers(modifiers)
                .WithAttributeLists(property.GetAttributeLists())
                .AddAttributeLists(property.GetGPropertyAttributeList())
                .WithLeadingTrivia(property.Doc.GetDocCommentTrivia())
                .WithAdditionalAnnotations(new SyntaxAnnotation("extern doc"));

            if (property.IsReadable)
            {
                var getAccessor = AccessorDeclaration(GetAccessorDeclaration)
                    .WithExpressionBody(ArrowExpressionClause(property.GetGetExpression(type)))
                    .WithSemicolonToken(Token(SemicolonToken));
                syntax = syntax.AddAccessorListAccessors(getAccessor);
            }

            // (not a construct-only one, which can only be set when the object
            // is created: GLib refuses it after that, with a critical)
            if (property.IsWriteable && !property.IsConstructOnly)
            {
                var setAccessor = AccessorDeclaration(SetAccessorDeclaration)
                    .WithExpressionBody(ArrowExpressionClause(property.GetSetExpression()))
                    .WithSemicolonToken(Token(SemicolonToken));
                syntax = syntax.AddAccessorListAccessors(setAccessor);
            }

            return syntax;
        }

        static SyntaxList<AttributeListSyntax> GetAttributeLists(this Property property)
        {
            return property.GetCommonAttributeLists();
        }

        static ExpressionSyntax GetGetExpression(this Property property, TypeSyntax type)
        {
            var getter = $"({type})GetProperty";
            var expression = $"{getter}(\"{property.GirName}\")!";
            return ParseExpression(expression);
        }

        /// <summary>
        /// Gets the expression for setting the GObject property to <c>value</c>
        /// </summary>
        internal static ExpressionSyntax GetSetExpression(this Property property)
        {
            var expression = $"SetProperty(\"{property.GirName}\", value)";
            return ParseExpression(expression);
        }

        /// <summary>
        /// Gets the C# interface property declaration for a GIR property
        /// </summary>
        public static PropertyDeclarationSyntax GetInterfaceDeclaration(this Property property)
        {
            var type = ParseTypeName(property.GetManagedType());

            if (property.IsNullable())
            {
                type = NullableType(type);
            }

            var syntax = PropertyDeclaration(type, property.ManagedName)
                .WithAttributeLists(property.GetCommonAttributeLists())
                .AddAttributeLists(property.GetGPropertyAttributeList())
                .WithLeadingTrivia(property.Doc.GetDocCommentTrivia())
                .WithAdditionalAnnotations(new SyntaxAnnotation("extern doc"));

            // default implementation, so that any GObject can implement the
            // interface without code of its own
            if (property.IsReadable)
            {
                var getAccessor = AccessorDeclaration(GetAccessorDeclaration)
                    .WithExpressionBody(
                        ArrowExpressionClause(
                            ParseExpression(
                                $"({type})((GISharp.Lib.GObject.Object)this).GetProperty(\"{property.GirName}\"){(property.IsNullable() ? "" : "!")}"
                            )
                        )
                    )
                    .WithSemicolonToken(Token(SemicolonToken));
                syntax = syntax.AddAccessorListAccessors(getAccessor);
            }

            if (property.IsWriteable)
            {
                var setAccessor = AccessorDeclaration(SetAccessorDeclaration)
                    .WithExpressionBody(
                        ArrowExpressionClause(
                            ParseExpression(
                                $"((GISharp.Lib.GObject.Object)this).SetProperty(\"{property.GirName}\", value)"
                            )
                        )
                    )
                    .WithSemicolonToken(Token(SemicolonToken));
                syntax = syntax.AddAccessorListAccessors(setAccessor);
            }

            return syntax;
        }

        /// <summary>
        /// Gets the property declaration for an interface's implementation
        /// interface: classes that implement the interface in managed code
        /// must implement its properties (GLib requires it)
        /// </summary>
        public static PropertyDeclarationSyntax GetImplementationDeclaration(
            this Property property,
            string interfaceType
        )
        {
            var type = ParseTypeName(property.GetManagedType());

            if (property.IsNullable())
            {
                type = NullableType(type);
            }

            // re-abstracts the default implementation of the interface
            var syntax = PropertyDeclaration(type, property.ManagedName)
                .AddModifiers(Token(AbstractKeyword))
                .WithExplicitInterfaceSpecifier(
                    ExplicitInterfaceSpecifier(ParseName(interfaceType))
                );

            if (property.IsReadable)
            {
                var getAccessor = AccessorDeclaration(GetAccessorDeclaration)
                    .WithSemicolonToken(Token(SemicolonToken));
                syntax = syntax.AddAccessorListAccessors(getAccessor);
            }

            if (property.IsWriteable)
            {
                var setAccessor = AccessorDeclaration(SetAccessorDeclaration)
                    .WithSemicolonToken(Token(SemicolonToken));
                syntax = syntax.AddAccessorListAccessors(setAccessor);
            }

            return syntax;
        }

        /// <summary>
        /// Gets the member of the <c>ConstructProperties</c> of a class for a property
        /// that can be set (see <see cref="ClassExtensions"/>), which sets it
        /// when the object is created: <c>{ init => values = PropertyValues.With(values, "name", value); }</c>
        /// </summary>
        public static PropertyDeclarationSyntax GetPropertiesMemberDeclaration(
            this Property property,
            string managedName,
            Namespace codeNamespace
        )
        {
            // (an array of strings is a string[], which Value.Set() takes for
            // a GStrv, so collection expressions work)
            var typeName = property.IsStrv() ? "string[]" : property.GetManagedType();
            TypeSyntax type = ParseTypeName(typeName);
            if (property.IsNullable())
            {
                type = NullableType(type);
            }

            // (docs of another namespace, for an inherited property of one)
            var trivia = property.Doc.GetDocCommentTrivia(codeNamespace: codeNamespace);
            if (!trivia.Any(x => x.IsKind(SingleLineDocumentationCommentTrivia)))
            {
                trivia = ParseLeadingTrivia(
                    $@"/// <summary>
                    /// The <c>{property.GirName}</c> property.
                    /// </summary>
                    "
                );
            }

            var initAccessor = AccessorDeclaration(InitAccessorDeclaration)
                .WithExpressionBody(
                    ArrowExpressionClause(
                        ParseExpression(
                            $"values = GISharp.Lib.GObject.Object.PropertyValues.With(values, \"{property.GirName}\", value)"
                        )
                    )
                )
                .WithSemicolonToken(Token(SemicolonToken));

            // (with the name of the property that it sets, which the
            // metadata has only so: e.g. "xalign" of Alignment)
            var gproperty = Attribute(ParseName("GISharp.Runtime.GProperty"))
                .AddArgumentListArguments(
                    AttributeArgument(
                        LiteralExpression(StringLiteralExpression, Literal(property.GirName))
                    )
                );
            return PropertyDeclaration(type, managedName)
                .AddModifiers(Token(PublicKeyword))
                .WithAttributeLists(property.GetCommonAttributeLists())
                .AddAttributeLists(AttributeList().AddAttributes(gproperty))
                .AddAccessorListAccessors(initAccessor)
                .WithLeadingTrivia(trivia);
        }

        // (that of any reference type, unless a fixup says that it never is)
        static bool IsNullable(this Property property) =>
            (property.IsStrv() || !property.Type.IsValueType()) && !property.IsNeverNull;

        // a zero-terminated array of strings (a GStrv)
        static bool IsStrv(this Property property) =>
            property.Type is Gir.Array { IsZeroTerminated: true } array
            && array.TypeParameters.Single().GirName is "utf8" or "filename";

        /// <summary>
        /// Gets the managed type of the property (without nullability)
        /// </summary>
        static string GetManagedType(this Property property) =>
            // strings are System.String, like in methods (Value.Get()
            // returns them as such)
            property.Type.GirName == "utf8"
            && property.Type is not Gir.Array
                ? "string"
                : property.Type.GetManagedType();

        internal static AttributeListSyntax GetGPropertyAttributeList(this Property property)
        {
            // create the attribute
            var attrName = ParseName(typeof(GPropertyAttribute).FullName);
            var nameArg = ParseExpression($"\"{property.GirName}\"");
            var attr = Attribute(attrName).AddArgumentListArguments(AttributeArgument(nameArg));

            // add optional Construct = GPropertyConstruct.X argument
            var construct = GPropertyConstruct.No;
            if (property.IsConstruct)
            {
                construct = GPropertyConstruct.Yes;
            }
            if (property.IsConstructOnly)
            {
                construct = GPropertyConstruct.Only;
            }
            if (construct != GPropertyConstruct.No)
            {
                var constructType = $"{typeof(GPropertyConstruct)}.{construct}";
                var constructArg = AttributeArgument(
                    ParseExpression(nameof(GPropertyAttribute.Construct))
                );
                constructArg = constructArg.WithExpression(
                    AssignmentExpression(
                        SimpleAssignmentExpression,
                        constructArg.Expression,
                        ParseExpression(constructType)
                    )
                );
                attr = attr.AddArgumentListArguments(constructArg);
            }

            return AttributeList().AddAttributes(attr);
        }

        /// <summary>
        /// Gets the member declarations for the properties, logging a warning
        /// for any exceptions that are thrown.
        /// </summary>
        internal static SyntaxList<MemberDeclarationSyntax> GetMemberDeclarations(
            this IEnumerable<Property> properties,
            bool forInterface = false
        )
        {
            var list = List<MemberDeclarationSyntax>();

            foreach (var property in properties)
            {
                if (property.IsMerged)
                {
                    // declared as the managed property of its getter
                    continue;
                }
                if (!forInterface && property.IsConstructOnly && !property.IsReadable)
                {
                    // nothing it could do after the object is created
                    continue;
                }
                try
                {
                    if (forInterface)
                    {
                        list = list.Add(property.GetInterfaceDeclaration());
                    }
                    else
                    {
                        list = list.Add(property.GetDeclaration());
                    }
                }
                catch (Exception ex)
                {
                    property.LogException(ex);
                }
            }

            return list;
        }
    }
}
