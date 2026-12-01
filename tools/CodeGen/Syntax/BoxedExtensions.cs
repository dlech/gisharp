// SPDX-License-Identifier: MIT
// Copyright (c) 2018-2021 David Lechner <david@lechnology.com>

using System.Collections.Generic;
using System.Linq;
using GISharp.CodeGen.Gir;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;
using static Microsoft.CodeAnalysis.CSharp.SyntaxKind;

namespace GISharp.CodeGen.Syntax
{
    public static class BoxedExtensions
    {
        /// <summary>
        /// Gets the C# class declaration for a GIR boxed
        /// </summary>
        public static ClassDeclarationSyntax GetClassDeclaration(this Boxed boxed)
        {
            var identifier = boxed.ManagedName;

            var syntax = ClassDeclaration(identifier)
                .WithModifiers(
                    TokenList(
                        boxed
                            .GetInheritanceModifiers(Token(SealedKeyword))
                            .Prepend(Token(PublicKeyword))
                            .Append(Token(UnsafeKeyword))
                            .Append(Token(PartialKeyword))
                    )
                )
                .WithBaseList(boxed.GetBaseList())
                .WithAttributeLists(boxed.GetGTypeAttributeLists())
                .WithLeadingTrivia(boxed.Doc.GetDocCommentTrivia())
                .WithAdditionalAnnotations(new SyntaxAnnotation("extern doc"));

            return syntax;
        }

        static BaseListSyntax GetBaseList(this Boxed boxed)
        {
            var list = SeparatedList<BaseTypeSyntax>()
                .Add(SimpleBaseType(ParseTypeName("GISharp.Runtime.Boxed")))
                .AddRange(boxed.Functions.GetBaseListTypes())
                .AddRange(boxed.Methods.GetBaseListTypes());
            return BaseList(list);
        }

        /// <summary>
        /// Gets the C# class member declarations for a GIR record
        /// </summary>
        public static SyntaxList<MemberDeclarationSyntax> GetClassMembers(this Boxed boxed)
        {
            var fieldStructModifiers = new List<SyntaxToken>();

            var members = List<MemberDeclarationSyntax>()
                .AddIf(boxed.GTypeGetter != "intern", () => boxed.GetGTypeFieldDeclaration())
                .Add(
                    boxed.Fields.GetStructDeclaration().AddModifiers(fieldStructModifiers.ToArray())
                )
                .AddRange(boxed.Constants.GetMemberDeclarations())
                .AddRange(boxed.ManagedProperties.GetMemberDeclarations())
                .AddIf(!boxed.IsCustomDefaultConstructor, () => boxed.GetDefaultConstructor())
                .AddRange(boxed.Constructors.GetMemberDeclarations())
                .AddRange(boxed.Functions.GetMemberDeclarations())
                .AddRange(boxed.Methods.GetMemberDeclarations())
                .AddIf(boxed.IsCopiedByGType() && !boxed.IsCustomDispose, () =>
                    boxed.GetDisposeByGTypeDeclaration()
                );

            return members;
        }

        /// <summary>
        /// Tests if a boxed type has no copy, ref, free or unref function of
        /// its own in its GIR (e.g. GdkEventSequence), so that it is copied
        /// and freed by its GType (g_boxed_copy() and g_boxed_free()).
        /// </summary>
        internal static bool IsCopiedByGType(this Boxed boxed) =>
            boxed.GTypeGetter != "intern"
            && !boxed.Methods.Any(x => x.IsRef || x.IsCopy || x.IsFree || x.IsUnref);

        static MemberDeclarationSyntax GetDisposeByGTypeDeclaration(this Boxed boxed) =>
            ParseMemberDeclaration(
                """
                /// <inheritdoc/>
                protected override void Dispose(bool disposing)
                {
                    if (handle != System.IntPtr.Zero)
                    {
                        BoxedFree(_GType, handle);
                    }
                    base.Dispose(disposing);
                    GISharp.Runtime.GMarshal.PopUnhandledException(disposing);
                }
                """
            )!;
    }
}
