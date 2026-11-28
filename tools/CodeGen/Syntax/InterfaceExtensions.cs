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
    public static class InterfaceExtensions
    {
        /// <summary>
        /// Gets the C# interface declaration for a GIR interface
        /// </summary>
        public static InterfaceDeclarationSyntax GetInterfaceDeclaration(this Interface @interface)
        {
            var baseTypes = SeparatedList(@interface.Prerequisites.Select(x => x.GetBaseType()));

            if (!baseTypes.Any(x => x.ToString().Contains("GInterface")))
            {
                // if there was not an instantiatable prerequisite, use GObject
                var type = $"GISharp.Lib.GObject.GInterface<GISharp.Lib.GObject.Object>";
                baseTypes = baseTypes.Add(SimpleBaseType(ParseTypeName(type)));
            }

            var syntax = InterfaceDeclaration(@interface.ManagedName)
                .AddModifiers(Token(PublicKeyword), Token(UnsafeKeyword), Token(PartialKeyword))
                .WithBaseList(BaseList(baseTypes))
                .WithAttributeLists(@interface.GetGTypeAttributeLists())
                .AddAttributeLists(
                    AttributeList()
                        .AddAttributes(
                            Attribute(
                                    ParseName("GISharp.Runtime.GInterfaceImplementationAttribute")
                                )
                                .AddArgumentListArguments(
                                    AttributeArgument(
                                        ParseExpression(
                                            $"typeof({@interface.GetManagedType()}Implementation)"
                                        )
                                    )
                                )
                        )
                )
                .WithLeadingTrivia(@interface.Doc.GetDocCommentTrivia())
                .WithAdditionalAnnotations(new SyntaxAnnotation("extern doc"));

            return syntax;
        }

        /// <summary>
        /// Gets the declaration of the interface that classes implementing the
        /// GIR interface in managed code implement (e.g. IFileImplementation
        /// for IFile)
        /// </summary>
        public static InterfaceDeclarationSyntax GetImplementationInterfaceDeclaration(
            this Interface @interface
        )
        {
            var doc = ParseLeadingTrivia(
                $"""
                /// <summary>
                /// Implemented by classes that implement <see cref="{@interface.ManagedName}"/>
                /// in managed code: its virtual methods and properties.
                /// </summary>

                """
            );
            // Not the implementation interfaces of the prerequisites: a
            // subclass may get those from its parent class (e.g. GIcon from
            // GThemedIcon for ILoadableIcon). Registration checks that each
            // GType interface that isn't inherited is implemented.
            return InterfaceDeclaration(@interface.ManagedName + "Implementation")
                .AddModifiers(Token(PublicKeyword), Token(UnsafeKeyword), Token(PartialKeyword))
                .WithBaseList(
                    BaseList(
                        SingletonSeparatedList<BaseTypeSyntax>(
                            SimpleBaseType(ParseTypeName(@interface.GetManagedType()))
                        )
                    )
                )
                .WithLeadingTrivia(doc);
        }

        /// <summary>
        /// Gets the member declarations of the implementation interface
        /// </summary>
        public static SyntaxList<MemberDeclarationSyntax> GetImplementationInterfaceMembers(
            this Interface @interface
        )
        {
            var interfaceType = @interface.GetManagedType();
            var members = List<MemberDeclarationSyntax>();
            foreach (var property in @interface.Properties.Where(x => !x.IsMerged))
            {
                try
                {
                    // only if I<Name> declares it (that can fail too)
                    property.GetInterfaceDeclaration();
                    members = members.Add(property.GetImplementationDeclaration(interfaceType));
                }
                catch (System.Exception ex)
                {
                    property.LogException(ex);
                }
            }
            return members.AddRange(@interface.VirtualMethods.GetMemberDeclarations(true));
        }

        /// <summary>
        /// Gets the C# interface member declarations for a GIR interface
        /// </summary>
        public static SyntaxList<MemberDeclarationSyntax> GetInterfaceMembers(
            this Interface @interface
        )
        {
            var members = List<MemberDeclarationSyntax>()
                .AddRange(@interface.Constants.GetMemberDeclarations())
                .AddRange(@interface.Properties.GetMemberDeclarations(true))
                .AddRange(@interface.Signals.GetMemberDeclarations(true))
                .AddRange(@interface.Functions.GetMemberDeclarations());

            if (@interface.GTypeName is not null)
            {
                // _GType is internal, so it hides the one of a prerequisite
                // interface in the same assembly
                var hidesInherited = @interface.Prerequisites.Any(x =>
                    x.Type is Interface prerequisite
                    && prerequisite.Namespace.Name == @interface.Namespace.Name
                    && prerequisite.GTypeName is not null
                );
                members = members.Insert(0, @interface.GetGTypeFieldDeclaration(hidesInherited));
                // (not if the prerequisite class is sealed, i.e. has no class
                // struct)
                if (@interface.HasProxy())
                {
                    var proxyHidesInherited = @interface.Prerequisites.Any(x =>
                        x.Type is Interface prerequisite
                        && prerequisite.Namespace.Name == @interface.Namespace.Name
                        && prerequisite.GTypeName is not null
                        && prerequisite.HasProxy()
                    );
                    members = members.Add(@interface.GetProxyClassDeclaration(proxyHidesInherited));
                }
            }

            return members;
        }

        // a nested Proxy class, unless the class it would derive from is
        // sealed (i.e. has no class struct)
        static bool HasProxy(this Interface @interface) =>
            @interface.GetPrerequisiteClass() is not { GTypeStruct: null };

        // the class that implementations must derive from, also when it is
        // required through a prerequisite interface
        static Class GetPrerequisiteClass(this Interface @interface) =>
            @interface.Prerequisites.Select(x => x.Type).OfType<Class>().FirstOrDefault()
            ?? @interface
                .Prerequisites.Select(x => x.Type)
                .OfType<Interface>()
                .Select(x => x.GetPrerequisiteClass())
                .FirstOrDefault(x => x is not null);

        /// <summary>
        /// Gets a class that wraps an object whose class has no managed type
        /// (e.g. a class that is private to its library, like GLocalFile for
        /// IFile). The interface has default implementations for everything,
        /// so the class has no members of its own.
        /// </summary>
        static ClassDeclarationSyntax GetProxyClassDeclaration(
            this Interface @interface,
            bool hidesInherited
        )
        {
            var baseClass = @interface.GetPrerequisiteClass()?.GetManagedType()
                ?? "GISharp.Lib.GObject.Object";
            return (ClassDeclarationSyntax)
                ParseMemberDeclaration(
                    $$"""
                    /// <summary>
                    /// Wraps objects that implement <see cref="{{@interface.ManagedName}}"/>
                    /// but whose class has no managed type.
                    /// </summary>
                    internal {{(
                        hidesInherited ? "new " : ""
                    )}}sealed class Proxy : {{baseClass}}, {{@interface.GetManagedType()}}
                    {
                        public Proxy(System.IntPtr handle, GISharp.Runtime.Transfer ownership) : base(handle, ownership)
                        {
                        }
                    }
                    """
                )!;
        }

        /// <summary>
        /// Gets the C# extension class declaration for a GIR interface
        /// </summary>
        public static ClassDeclarationSyntax GetExtClassDeclaration(this Interface @interface)
        {
            // trim "I" prefix
            var identifier = @interface.ManagedName[1..];
            return ClassDeclaration(identifier)
                .AddModifiers(
                    Token(PublicKeyword),
                    Token(StaticKeyword),
                    Token(UnsafeKeyword),
                    Token(PartialKeyword)
                )
                .WithLeadingTrivia(
                    ParseLeadingTrivia(
                        string.Format(
                            @"/// <summary>
                /// Extension methods for <see cref=""{0}""/>
                /// </summary>
                ",
                            @interface.ManagedName
                        )
                    )
                );
        }

        /// <summary>
        /// Gets the C# extension class member declarations for a GIR interface
        /// </summary>
        public static SyntaxList<MemberDeclarationSyntax> GetExtClassMembers(
            this Interface @interface
        )
        {
            var members = List<MemberDeclarationSyntax>()
                .Add(@interface.Fields.GetStructDeclaration())
                .AddRange(@interface.ManagedProperties.GetMemberDeclarations())
                .AddRange(@interface.Methods.GetMemberDeclarations());

            return List(members);
        }
    }
}
