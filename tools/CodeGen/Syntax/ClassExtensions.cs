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
        // lists GdkPaintable, like GdkTexture), whose signals and properties the
        // parent has
        internal static bool IsImplementedByParent(this Class @class, Implements implements)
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
                .AddRange(@class.GetPropertiesMembers())
                .AddRange(@class.Constructors.GetMemberDeclarations())
                .AddRange(@class.Signals.GetMemberDeclarations())
                .AddRange(
                    @class
                        .Implements.Where(x => !@class.IsImplementedByParent(x))
                        .GetSignalMemberDeclarations()
                )
                .AddRange(@class.GetInterfacePropertyDeclarations())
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

        // derives from GObject.Object (not the one of the runtime itself, and
        // not a fundamental type such as GParamSpec)
        static bool IsObjectSubclass(this Class @class)
        {
            for (var parent = @class.ParentType; parent is not null; parent = parent.ParentType)
            {
                if (parent.Namespace.Name == "GObject" && parent.GirName == "Object")
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Gets the <c>ConstructProperties</c> of a class, a struct with a member for
        /// each property that can be set (its own, its ancestors' and its
        /// interfaces'), and the constructors that take them (see
        /// Object(PropertyValues)): <c>new SimpleAction(new() { Name = "open" })</c>
        /// </summary>
        /// <remarks>
        /// A struct, with priority over another constructor of one argument
        /// (e.g. <c>Label(string? str)</c>), so <c>new Label(null)</c> is still
        /// that one and <c>new Label(new() { … })</c> is this one; a struct
        /// can't inherit, so it has the properties of the ancestors too.
        /// </remarks>
        static IEnumerable<MemberDeclarationSyntax> GetPropertiesMembers(this Class @class)
        {
            var members = @class.GetPropertiesMembersCore().Select(WithLeadingNewLine).ToList();
            if (members.Count > 0)
            {
                // (the doc comment of the member after them starts on its own line)
                members[^1] = members[^1]
                    .WithTrailingTrivia(
                        members[^1].GetTrailingTrivia().Add(EndOfLine("\n")).Add(EndOfLine("\n"))
                    );
            }
            return members;
        }

        // (a doc comment of a member starts on its own line)
        static T WithLeadingNewLine<T>(T node)
            where T : SyntaxNode =>
            node.WithLeadingTrivia(node.GetLeadingTrivia().Insert(0, EndOfLine("\n")));

        // a class with a ConstructProperties (an abstract one too, for the
        // ConstructProperties of its subclasses that are defined in C#, which
        // GISharp's source generator makes from it)
        static bool HasConstructProperties(this Class @class) => @class.IsObjectSubclass();

        static IEnumerable<MemberDeclarationSyntax> GetPropertiesMembersCore(this Class @class)
        {
            if (!@class.IsObjectSubclass())
            {
                yield break;
            }
            foreach (var member in @class.GetConstructPropertiesMembers())
            {
                yield return member;
            }

            // (for the public one and those of subclasses; below any other
            // constructor, so base(null) of a subclass is still e.g.
            // TextBuffer(TextTagTable? table))
            var access = @class.IsSealed() ? "private" : "protected";
            yield return ParseMemberDeclaration(
                $$"""
                /// <summary>
                /// Creates a new object of this class with properties.
                /// </summary>
                /// <param name="properties">
                /// the values of the properties that were set
                /// </param>
                [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
                [System.Runtime.CompilerServices.OverloadResolutionPriority(-1)]
                {{access}} {{@class.ManagedName}}(GISharp.Lib.GObject.Object.PropertyValues properties) : base(properties)
                {
                }
                """
            )!;
        }

        // the ConstructProperties struct of a class, and the constructor that
        // takes it
        static IEnumerable<MemberDeclarationSyntax> GetConstructPropertiesMembers(this Class @class)
        {
            var members = List<MemberDeclarationSyntax>()
                .Add(
                    ParseMemberDeclaration("GISharp.Lib.GObject.Object.PropertyValues? values;\n")!
                );
            // the nearest one of each name (e.g. one that a class overrides)
            var names = new HashSet<string>();
            foreach (var (owner, property) in @class.GetSettableProperties())
            {
                if (!names.Add(property.GirName))
                {
                    continue;
                }
                try
                {
                    // (one that is part of the managed property of its getter
                    // has the name of that one)
                    var managedName = property.IsMerged
                        ? owner
                            .ManagedProperties.First(x => x.GObjectProperty == property)
                            .ManagedName
                        : property.ManagedName;
                    members = members.Add(
                        property.GetPropertiesMemberDeclaration(managedName, @class.Namespace)
                    );
                }
                catch (System.Exception)
                {
                    // (none for a property of a type that is not generated,
                    // e.g. a Pango one: its managed property is not generated
                    // either, which is logged there; logging it here would mark
                    // the GObject property as failed in gir.xml)
                }
            }
            // (no field for none, e.g. of GInitiallyUnowned)
            var hasMembers = members.Count > 1;
            if (!hasMembers)
            {
                members = members.RemoveAt(0);
            }
            var valuesExpression = hasMembers
                ? "values ?? GISharp.Lib.GObject.Object.PropertyValues.Empty"
                : "GISharp.Lib.GObject.Object.PropertyValues.Empty";
            members = members.Add(
                ParseMemberDeclaration(
                    $$"""
                    /// <summary>
                    /// Gets the values of the members that were set, for the
                    /// constructors.
                    /// </summary>
                    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
                    public readonly GISharp.Lib.GObject.Object.PropertyValues GetValues() =>
                        {{valuesExpression}};
                    """
                )!
            );

            var structModifiers = TokenList(Token(PublicKeyword));
            for (var parent = @class.ParentType; parent is not null; parent = parent.ParentType)
            {
                if (parent.HasConstructProperties())
                {
                    // (hides the one of an ancestor)
                    structModifiers = structModifiers.Add(Token(NewKeyword));
                    break;
                }
            }
            var of = @class.IsAbstract
                ? $@"a new object of a subclass of <see cref=""{@class.ManagedName}""/>"
                : $@"a new <see cref=""{@class.ManagedName}""/>";
            yield return StructDeclaration("ConstructProperties")
                .WithModifiers(structModifiers)
                .WithMembers(List(members.Select(WithLeadingNewLine)))
                .WithLeadingTrivia(
                    ParseLeadingTrivia(
                        $@"/// <summary>
                        /// The properties of {of},
                        /// which it is created with: construct-only properties, which can't
                        /// be set later, and any other that can be set.
                        /// </summary>
                        "
                    )
                );

            if (@class.IsAbstract)
            {
                // (a subclass defined in C# has its own, with these members)
                yield break;
            }
            if (!hasMembers && @class.NeedsCallback())
            {
                // (an object without its callback, which can't be set later:
                // GtkCallbackAction calls NULL when it is activated)
                yield break;
            }
            yield return ParseMemberDeclaration(
                $$"""
                /// <summary>
                /// Creates a new <see cref="{{@class.ManagedName}}"/> with
                /// <paramref name="properties"/> (g_object_new()).
                /// </summary>
                /// <param name="properties">
                /// the properties, by the members that are set
                /// </param>
                [System.Runtime.CompilerServices.OverloadResolutionPriority(1)]
                public {{@class.ManagedName}}(ConstructProperties properties) : this(properties.GetValues())
                {
                }

                """
            )!;
        }

        // whether each constructor function needs a callback (other than the
        // GDestroyNotify of another parameter, which the bindings supply)
        static bool NeedsCallback(this Class @class) =>
            @class.Constructors.Any()
            && @class.Constructors.All(x =>
            {
                var parameters = x.Parameters.RegularParameters.ToArray();
                return parameters
                    .Where((_, i) => !parameters.Any(y => y.DestroyIndex == i))
                    .Any(y => y.Type.Interface is Callback && !y.IsNullable);
            });

        // the properties that can be set at construction, with the type that
        // declares each: the class's own, then of its interfaces, then the
        // same for each ancestor below GObject.Object
        static IEnumerable<(GIRegisteredType Owner, Property Property)> GetSettableProperties(
            this Class @class
        )
        {
            for (var c = @class; c is not null && c.IsObjectSubclass(); c = c.ParentType)
            {
                foreach (var property in c.Properties.Where(x => x.IsWriteable))
                {
                    yield return (c, property);
                }
                foreach (var implements in c.Implements)
                {
                    var iface = implements.Interface;
                    foreach (var property in iface.Properties.Where(x => x.IsWriteable))
                    {
                        yield return (iface, property);
                    }
                }
            }
        }

        // as GetModifiers() makes it sealed
        static bool IsSealed(this Class @class) => @class.GTypeStruct is null && !@class.IsAbstract;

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
