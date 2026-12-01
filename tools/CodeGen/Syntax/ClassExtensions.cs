// SPDX-License-Identifier: MIT
// Copyright (c) 2018-2021 David Lechner <david@lechnology.com>

using System.Linq;
using GISharp.CodeGen.Gir;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;
using static Microsoft.CodeAnalysis.CSharp.SyntaxKind;

namespace GISharp.CodeGen.Syntax
{
    public static class ClassExtensions
    {
        /// <summary>
        /// Gets the C# class declaration for a GIR class
        /// </summary>
        public static ClassDeclarationSyntax GetClassDeclaration(this Class @class)
        {
            var identifier = @class.ManagedName;
            return ClassDeclaration(identifier)
                .WithAttributeLists(@class.GetGTypeAttributeLists())
                .WithModifiers(@class.GetModifiers())
                .WithBaseList(@class.GetBaseList())
                .WithLeadingTrivia(@class.Doc.GetDocCommentTrivia())
                .WithAdditionalAnnotations(new SyntaxAnnotation("extern doc"));
        }

        static SyntaxTokenList GetModifiers(this Class @class)
        {
            var list = TokenList(Token(PublicKeyword));

            if (@class.IsAbstract)
            {
                list = list.Add(Token(AbstractKeyword));
            }

            if (@class.GTypeStruct is null && !@class.IsAbstract)
            {
                // if there is no GType Struct, then we know this class cannot
                // be inherited, so call it sealed (but not an abstract one,
                // e.g. GdkDrag, whose subclasses are private to its library,
                // and which C# can't seal, and whose proxy derives from it)
                list = list.Add(Token(SealedKeyword));
            }

            list = list.Add(Token(UnsafeKeyword));

            // partial *must* be last
            list = list.Add(Token(PartialKeyword));

            return list;
        }

        static BaseListSyntax GetBaseList(this Class @class)
        {
            var parentType = @class.ParentType?.GetManagedType()
                ?? "GISharp.Lib.GObject.TypeInstance";
            var list = SeparatedList<BaseTypeSyntax>()
                .Add(SimpleBaseType(ParseTypeName(parentType)))
                .AddRange(
                    @class.Implements.Select(x =>
                        SimpleBaseType(ParseTypeName(x.Interface.GetManagedType()))
                    )
                )
                .AddRange(@class.Functions.GetBaseListTypes())
                .AddRange(@class.Methods.GetBaseListTypes());
            return BaseList(list);
        }

        // an interface that a parent class implements too (e.g. GdkMemoryTexture
        // lists GdkPaintable, like GdkTexture), whose signals the parent has
        static bool IsImplementedByParent(this Class @class, Implements implements)
        {
            var name = implements.Interface.GetManagedType();
            for (var parent = @class.ParentType; parent is not null; parent = parent.ParentType)
            {
                if (parent.Implements.Any(x => x.Interface.GetManagedType() == name))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Gets the C# class member declarations for a GIR class
        /// </summary>
        public static SyntaxList<MemberDeclarationSyntax> GetClassMembers(this Class @class)
        {
            var members = List<MemberDeclarationSyntax>()
                .Add(@class.Fields.GetStructDeclaration().AddModifiers(Token(NewKeyword)))
                .AddRange(@class.Constants.GetMemberDeclarations())
                .AddRange(@class.Properties.GetMemberDeclarations())
                .AddRange(@class.ManagedProperties.GetMemberDeclarations())
                .AddIf(!@class.IsCustomDefaultConstructor, () => @class.GetDefaultConstructor())
                .AddRange(@class.Constructors.GetMemberDeclarations())
                .AddRange(@class.Signals.GetMemberDeclarations())
                .AddRange(
                    @class
                        .Implements.Where(x => !@class.IsImplementedByParent(x))
                        .GetSignalMemberDeclarations()
                )
                .AddRange(@class.Functions.GetMemberDeclarations())
                .AddRange(@class.Methods.GetMemberDeclarations())
                .AddRange(@class.VirtualMethods.GetMemberDeclarations());

            if (@class.GTypeName is not null && @class.GTypeGetter != "intern")
            {
                // _GType is internal, so it hides the parent's if the parent
                // is in the same assembly
                var parent = @class.ParentType;
                var hidesInherited =
                    parent is not null
                    && parent.Namespace.Name == @class.Namespace.Name
                    && parent.GTypeName is not null
                    && parent.GTypeGetter != "intern";
                members = members.Insert(0, @class.GetGTypeFieldDeclaration(hidesInherited));
            }

            if (@class.IsAbstract && @class.GTypeName is not null)
            {
                members = members.Add(@class.GetProxyClassDeclaration());
            }

            return members;
        }

        /// <summary>
        /// Gets a class that wraps an object of an abstract class whose own
        /// class has no managed type (e.g. a GMemoryInputStream, whose class is
        /// private to GIO, for InputStream).
        /// </summary>
        static ClassDeclarationSyntax GetProxyClassDeclaration(this Class @class)
        {
            // Proxy is internal, so it hides the one of an abstract ancestor in
            // the same assembly
            var hidesInherited = false;
            for (var parent = @class.ParentType; parent is not null; parent = parent.ParentType)
            {
                if (parent.Namespace.Name != @class.Namespace.Name)
                {
                    break;
                }
                if (parent.IsAbstract && parent.GTypeName is not null)
                {
                    hidesInherited = true;
                    break;
                }
            }
            return (ClassDeclarationSyntax)
                ParseMemberDeclaration(
                    $$"""
                    /// <summary>
                    /// Wraps objects of a subclass of <see cref="{{@class.ManagedName}}"/>
                    /// that has no managed type.
                    /// </summary>
                    internal {{(
                        hidesInherited ? "new " : ""
                    )}}sealed class Proxy : {{@class.GetManagedType()}}
                    {
                        public Proxy(System.IntPtr handle, GISharp.Runtime.Transfer ownership) : base(handle, ownership)
                        {
                        }
                    }
                    """
                )!;
        }
    }
}
