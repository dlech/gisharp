// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.Linq;
using GISharp.CodeGen.Gir;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace GISharp.CodeGen.Syntax
{
    /// <summary>
    /// The GObject properties of the interfaces of a class, as public
    /// properties of the class: <c>box.Orientation</c>.
    /// </summary>
    /// <remarks>
    /// One whose name clashes with another member is left out, as C# code would
    /// have an explicit interface implementation then: the interface has a
    /// default implementation, so <c>((IOrientable)box).Orientation</c>
    /// works. CodeGen logs that as an error (which doesn't stop it), because
    /// a clash that comes with a new version of a library takes a public
    /// property away; but not a clash with the name of the class itself
    /// (<c>Gtk.Text</c>), which no version of the class can have as a property.
    /// (CodeGen doesn't see hand-written members, or subclasses
    /// in other projects: the compiler reports those, by CS0102 and CS0108.)
    /// </remarks>
    public static class InterfacePropertyExtensions
    {
        internal static SyntaxList<MemberDeclarationSyntax> GetInterfacePropertyDeclarations(
            this Class @class
        ) =>
            List<MemberDeclarationSyntax>(
                @class
                    .GetPublicInterfaceProperties()
                    .Select(x =>
                        x.GetDeclaration()
                            .WithoutAnnotations("extern doc")
                            .WithLeadingTrivia(ParseLeadingTrivia("/// <inheritdoc />\n"))
                    )
            );

        /// <summary>
        /// Gets a message for each property of an interface that is left out
        /// for a clash. (Only after generating the code, which finds the
        /// members that can't be generated, and clash with nothing.)
        /// </summary>
        internal static IEnumerable<string> GetInterfacePropertyClashes(
            this Repository repository
        ) =>
            from @class in repository.Namespace.Classes
            where !@class.IsNotGenerated()
            from x in @class.GetInterfaceProperties()
            where x.Clash is not null && x.Property.ManagedName != @class.ManagedName
            select $"{x.Property.GetFullName()} is not a public property of {@class.GetManagedType()}: it clashes with {x.Clash}";

        static IEnumerable<Property> GetPublicInterfaceProperties(this Class @class) =>
            @class.GetInterfaceProperties().Where(x => x.Clash is null).Select(x => x.Property);

        // the properties of the interfaces that a class is the first to
        // implement, each with what it clashes with, if anything; without
        // those that a public property of the class or a parent is already
        static IEnumerable<(Property Property, string Clash)> GetInterfaceProperties(
            this Class @class
        )
        {
            // (the same GObject property of two interfaces is one property:
            // the one with the accessors of both, if any)
            var properties = new List<Property>();
            foreach (
                var property in @class
                    .Implements.Where(x => !@class.IsImplementedByParent(x))
                    .SelectMany(x => x.Interface.Properties)
                    .Where(x => !x.IsMerged && !x.IsNotGenerated() && x.HasMember())
                    .Where(x => x.HasGeneratedType())
            )
            {
                if (properties.Any(x => x.IsSameAs(property) && x.HasAccessorsOf(property)))
                {
                    continue;
                }
                // (in the place of the first that it stands for)
                var index = properties.FindIndex(isCovered);
                properties.RemoveAll(isCovered);
                properties.Insert(index < 0 ? properties.Count : index, property);
                bool isCovered(Property x) => x.IsSameAs(property) && property.HasAccessorsOf(x);
            }
            // (those that clash with none of the class's members)
            var candidates = new List<Property>();
            foreach (var property in properties)
            {
                var declared = @class
                    .SelfAndParents()
                    .SelectMany(x =>
                        x.GetGObjectProperties(x != @class)
                            .Select(p => (p.Property, p.Member, Class: x))
                    )
                    .FirstOrDefault(x => x.Property.GirName == property.GirName);
                if (
                    declared.Member is { } member
                    && (member.AccessModifiers ?? "public").Split(' ').Contains("public")
                    && member.ManagedName == property.ManagedName
                    && declared.Property.HasAccessorsOf(property)
                )
                {
                    continue;
                }
                // (e.g. IsSize of a property "size", which the class would have
                // twice)
                var clash = declared.Member is null
                    ? @class.GetMemberOfName(property.ManagedName)
                    : $"{declared.Class.GetManagedType()}.{declared.Member.ManagedName}";
                if (clash is null)
                {
                    candidates.Add(property);
                }
                else
                {
                    yield return (property, clash);
                }
            }
            foreach (var property in candidates)
            {
                yield return (
                    property,
                    candidates
                        .FirstOrDefault(x =>
                            x != property
                            && (
                                x.ManagedName == property.ManagedName
                                || x.GirName == property.GirName
                            )
                        )
                        ?.GetFullName()
                );
            }
        }

        // the GObject properties that a class declares, each with its C#
        // property, and (inherited) those of its interfaces
        static IEnumerable<(Property Property, GIBase Member)> GetGObjectProperties(
            this Class @class,
            bool withInterfaces
        ) =>
            @class
                .Properties.Where(x => !x.IsMerged && !x.IsNotGenerated() && x.HasMember())
                .Select(x => (x, (GIBase)x))
                .Concat(
                    @class
                        .ManagedProperties.Where(x =>
                            !x.IsNotGenerated() && x.GObjectProperty is not null
                        )
                        .Select(x => (x.GObjectProperty, (GIBase)x))
                )
                .Concat(
                    withInterfaces
                        ? @class.GetPublicInterfaceProperties().Select(x => (x, (GIBase)x))
                        : []
                );

        // the member that has a name in a class: its own (or the class
        // itself), a parent's, also of a parent's interface, or one that a
        // subclass (of the same project) declares
        static string GetMemberOfName(this Class @class, string name)
        {
            if (@class.ManagedName == name)
            {
                return @class.GetManagedType();
            }
            foreach (var x in @class.SelfAndParents())
            {
                if (
                    x.DeclaresMember(name, x == @class)
                    || x != @class
                        && x.GetPublicInterfaceProperties().Any(p => p.ManagedName == name)
                )
                {
                    return $"{x.GetManagedType()}.{name}";
                }
            }
            var subclass = @class.Namespace.Classes.FirstOrDefault(x =>
                x != @class
                && !x.IsNotGenerated()
                && x.IsSubclassOf(@class)
                && x.DeclaresMember(name, false)
            );
            return subclass is null ? null : $"{subclass.GetManagedType()}.{name}";
        }

        static bool DeclaresMember(this Class @class, string name, bool withPrivate) =>
            Enumerable
                .Empty<GIBase>()
                .Concat(@class.Constants)
                .Concat(@class.Properties.Where(x => !x.IsMerged && x.HasMember()))
                .Concat(@class.ManagedProperties)
                .Concat(@class.Signals)
                .Concat(@class.Functions.Where(x => !x.IsPInvokeOnly))
                .Concat(@class.Methods.Where(x => !x.IsPInvokeOnly))
                .Concat(@class.VirtualMethods)
                .Any(x =>
                    x.ManagedName == name
                    && !x.IsNotGenerated()
                    && (withPrivate || x.AccessModifiers != "private")
                );

        static bool IsSameAs(this Property property, Property other) =>
            property.GirName == other.GirName
            && property.ManagedName == other.ManagedName
            && property.Type.GetManagedType() == other.Type.GetManagedType();

        // (of the class's property: a construct-only one has no setter)
        static bool HasAccessorsOf(this Property property, Property other) =>
            (property.IsReadable || !other.IsReadable)
            && (
                property.IsWriteable && !property.IsConstructOnly
                || !other.IsWriteable
                || other.IsConstructOnly
            );

        // (see GetMemberDeclarations() of properties)
        static bool HasMember(this Property property) =>
            property.IsReadable || !property.IsConstructOnly;

        // (not e.g. a Pango one: the interface doesn't have the property then
        // either, which is logged there)
        static bool HasGeneratedType(this Property property)
        {
            try
            {
                property.Type.GetManagedType();
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        static string GetFullName(this Property property) =>
            $"{((GIRegisteredType)property.ParentNode).GetManagedType()}.{property.ManagedName}";

        static bool IsSubclassOf(this Class @class, Class parent)
        {
            try
            {
                return @class.SelfAndParents().Contains(parent);
            }
            catch (Exception)
            {
                // (a parent that can't be resolved: the class fails to
                // generate, not this one)
                return false;
            }
        }

        static IEnumerable<Class> SelfAndParents(this Class @class)
        {
            for (var c = @class; c is not null; c = c.ParentType)
            {
                yield return c;
            }
        }
    }
}
