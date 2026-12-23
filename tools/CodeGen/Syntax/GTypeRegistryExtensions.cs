// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace GISharp.CodeGen.Syntax
{
    static class GTypeRegistryExtensions
    {
        const string GTypeAttribute = "GISharp.Runtime.GTypeAttribute";
        const string GPropertyAttribute = "GISharp.Runtime.GPropertyAttribute";
        const string GPropertyAttributeShort = "GISharp.Runtime.GProperty";

        /// <summary>
        /// Gets a GTypeRegistry.Register() statement for each type in the
        /// compilation unit that has a GTypeAttribute.
        /// </summary>
        public static IEnumerable<string> GetGTypeRegistrations(this CompilationUnitSyntax unit)
        {
            foreach (var ns in unit.Members.OfType<BaseNamespaceDeclarationSyntax>())
            {
                var types = ns.Members.OfType<BaseTypeDeclarationSyntax>().ToList();
                foreach (var type in types)
                {
                    var attribute = type
                        .AttributeLists.SelectMany(x => x.Attributes)
                        .FirstOrDefault(x => x.Name.ToString() == GTypeAttribute);
                    if (
                        attribute?.ArgumentList?.Arguments.FirstOrDefault()?.Expression
                        is not LiteralExpressionSyntax nameLiteral
                    )
                    {
                        // (of a type without a GType, e.g. GModule, which the
                        // runtime wraps by it, not by reflection, which
                        // NativeAOT can break: its factory)
                        if (
                            attribute is null
                            && type is TypeDeclarationSyntax { TypeParameterList: null }
                            && HasProxyConstructor(type)
                        )
                        {
                            var plainName = $"{ns.Name}.{type.Identifier.ValueText}";
                            yield return $"GISharp.Runtime.Opaque.AddFactory(typeof({plainName}), static (handle, ownership) => new {plainName}(handle, ownership));";
                        }
                        continue;
                    }
                    if (type is TypeDeclarationSyntax { TypeParameterList: not null })
                    {
                        continue;
                    }

                    var name = nameLiteral.Token.ValueText;
                    var typeName = $"{ns.Name}.{type.Identifier.ValueText}";

                    // the _GType field is in the type, or for enums, in the
                    // Extensions (or for error domains, Domain) class next to it
                    var holderNames =
                        type is EnumDeclarationSyntax
                            ? new[]
                            {
                                $"{type.Identifier.ValueText}Extensions",
                                $"{type.Identifier.ValueText}Domain",
                            }
                            : new[] { type.Identifier.ValueText };
                    var holder = types
                        .OfType<TypeDeclarationSyntax>()
                        .Where(t => holderNames.Contains(t.Identifier.ValueText))
                        .FirstOrDefault(DeclaresGType);
                    var getGType = holder is null
                        ? "null"
                        : $"static () => {ns.Name}.{holder.Identifier.ValueText}._GType";

                    var factory =
                        HasProxyConstructor(type)
                            ? $"static (handle, ownership) => new {typeName}(handle, ownership)"
                        : HasNestedProxy(type)
                            ? $"static (handle, ownership) => new {typeName}.Proxy(handle, ownership)"
                        : "null";

                    // (of an interface or abstract class, the class that
                    // its proxy derives from: not by reflection, which
                    // NativeAOT can break)
                    var proxyBase = GetNestedProxyBase(type);
                    yield return proxyBase is null
                        ? $"GISharp.Runtime.GTypeRegistry.Register(\"{name}\", typeof({typeName}), {getGType}, {factory});"
                        : $"GISharp.Runtime.GTypeRegistry.Register(\"{name}\", typeof({typeName}), {getGType}, {factory}, typeof({proxyBase}));";

                    // (of a struct, a boxed default value of it, which a
                    // copy of a boxed value is read into: not made by
                    // reflection, which NativeAOT can break)
                    if (type is StructDeclarationSyntax)
                    {
                        yield return $"GISharp.Runtime.GTypeRegistry.AddStructFactory(typeof({typeName}), static () => default({typeName}));";
                    }

                    // (the names of the managed properties of its GObject
                    // properties, for PropertyChanged: not by reflection,
                    // which NativeAOT can break)
                    var properties = GetGProperties(type).ToList();
                    if (properties.Count > 0)
                    {
                        var names = string.Join(", ", properties.Select(x => x.Name));
                        var managedNames = string.Join(
                            ", ",
                            properties.Select(x => $"\"{x.ManagedName}\"")
                        );
                        yield return $"GISharp.Lib.GObject.ObjectClass.AddPropertyNames(typeof({typeName}), new string[] {{ {names} }}, new string[] {{ {managedNames} }});";
                    }

                    if (
                        type is TypeDeclarationSyntax declaration
                        && declaration
                            .Members.OfType<MethodDeclarationSyntax>()
                            .Any(m =>
                                m.Identifier.ValueText
                                == SignalExtensions.RegisterSignalCallbacks(
                                    type.Identifier.ValueText
                                )
                            )
                    )
                    {
                        yield return $"{typeName}.{SignalExtensions.RegisterSignalCallbacks(type.Identifier.ValueText)}();";
                    }
                }
            }
        }

        // the generic containers of GLib, whose closed types (e.g.
        // WeakList<Widget>) the generated code can't register by their GType
        // (theirs is the container's, e.g. GList)
        static readonly HashSet<string> genericContainers =
        [
            "GISharp.Lib.GLib.Array",
            "GISharp.Lib.GLib.HashTable",
            "GISharp.Lib.GLib.List",
            "GISharp.Lib.GLib.PtrArray",
            "GISharp.Lib.GLib.SList",
            "GISharp.Lib.GLib.Strv",
            "GISharp.Lib.GLib.WeakHashTable",
            "GISharp.Lib.GLib.WeakList",
            "GISharp.Lib.GLib.WeakSList",
        ];

        /// <summary>
        /// Gets an Opaque.AddFactory() statement for each closed type of a
        /// generic container of GLib that the compilation unit names (fully
        /// qualified, as the generated code does), e.g. of
        /// <c>WeakList&lt;Widget&gt;</c>: the runtime wraps a handle in one by
        /// it, not by reflection, which NativeAOT can break.
        /// </summary>
        public static IEnumerable<string> GetGenericFactoryRegistrations(
            this CompilationUnitSyntax unit
        )
        {
            foreach (var node in unit.DescendantNodes())
            {
                var (left, generic) = node switch
                {
                    QualifiedNameSyntax { Right: GenericNameSyntax g } q => (q.Left.ToString(), g),
                    MemberAccessExpressionSyntax { Name: GenericNameSyntax g } m => (
                        m.Expression.ToString(),
                        g
                    ),
                    _ => (null, null),
                };
                // (not of an open type, e.g. PtrArray<T> or PtrArray<>,
                // which has no factory)
                if (
                    generic is null
                    || !genericContainers.Contains(
                        $"{left!.Replace("global::", "")}.{generic.Identifier.ValueText}"
                    )
                    || generic.TypeArgumentList.Arguments.Any(IsOpen)
                )
                {
                    continue;
                }
                // (without the annotations of nullable reference types,
                // which typeof() can't have: the elements of all but a GArray
                // are references, and those of a GArray unmanaged structs)
                var type = $"{left}.{generic.NormalizeWhitespace()}";
                if (generic.Identifier.ValueText != "Array")
                {
                    type = type.Replace("?", "");
                }
                yield return $"GISharp.Runtime.Opaque.AddFactory(typeof({type}), static (handle, ownership) => new {type}(handle, ownership));";
            }
        }

        // a type argument that is a type parameter (unqualified: the
        // generated code qualifies its types) or omitted, or has one
        static bool IsOpen(TypeSyntax type) =>
            type switch
            {
                OmittedTypeArgumentSyntax or IdentifierNameSyntax => true,
                NullableTypeSyntax nullable => IsOpen(nullable.ElementType),
                GenericNameSyntax generic => generic.TypeArgumentList.Arguments.Any(IsOpen),
                QualifiedNameSyntax qualified => qualified.Right is GenericNameSyntax g
                    && IsOpen(g),
                AliasQualifiedNameSyntax alias => alias.Name is GenericNameSyntax a && IsOpen(a),
                ArrayTypeSyntax array => IsOpen(array.ElementType),
                _ => false,
            };

        // the GObject properties that a type declares (not its nested
        // types, e.g. ConstructProperties): their name (a literal) and the
        // name of their managed property
        static IEnumerable<(string Name, string ManagedName)> GetGProperties(
            BaseTypeDeclarationSyntax type
        )
        {
            if (type is not TypeDeclarationSyntax declaration)
            {
                yield break;
            }
            foreach (var property in declaration.Members.OfType<PropertyDeclarationSyntax>())
            {
                var attribute = property
                    .AttributeLists.SelectMany(x => x.Attributes)
                    .FirstOrDefault(x =>
                        x.Name.ToString() is GPropertyAttribute or GPropertyAttributeShort
                    );
                if (
                    attribute?.ArgumentList?.Arguments.FirstOrDefault()?.Expression
                    is LiteralExpressionSyntax literal
                )
                {
                    yield return (literal.ToString(), property.Identifier.ValueText);
                }
            }
        }

        // the class of an interface or an abstract class for objects whose
        // class has no managed type
        static bool HasNestedProxy(BaseTypeDeclarationSyntax type) =>
            type is TypeDeclarationSyntax declaration
            && (
                declaration is InterfaceDeclarationSyntax
                || declaration.Modifiers.Any(SyntaxKind.AbstractKeyword)
            )
            && declaration
                .Members.OfType<ClassDeclarationSyntax>()
                .Any(c => c.Identifier.ValueText == "Proxy");

        // the class that the nested Proxy class (see HasNestedProxy())
        // derives from: the first of its base list, which the generated code
        // writes fully qualified
        static string? GetNestedProxyBase(BaseTypeDeclarationSyntax type) =>
            HasNestedProxy(type)
                ? ((TypeDeclarationSyntax)type)
                    .Members.OfType<ClassDeclarationSyntax>()
                    .First(c => c.Identifier.ValueText == "Proxy")
                    .BaseList?.Types.FirstOrDefault()
                    ?.Type.ToString()
                : null;

        static bool DeclaresGType(TypeDeclarationSyntax type) =>
            type
                .Members.OfType<FieldDeclarationSyntax>()
                .Any(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_GType"));

        // a public (IntPtr handle, Transfer ownership) constructor of a
        // non-abstract class
        static bool HasProxyConstructor(BaseTypeDeclarationSyntax type) =>
            type is ClassDeclarationSyntax @class
            && !@class.Modifiers.Any(SyntaxKind.AbstractKeyword)
            && !@class.Modifiers.Any(SyntaxKind.StaticKeyword)
            && @class
                .Members.OfType<ConstructorDeclarationSyntax>()
                .Any(c =>
                    c.Modifiers.Any(SyntaxKind.PublicKeyword)
                    && c.ParameterList.Parameters.Count == 2
                    && c.ParameterList.Parameters[0].Type?.ToString() == "System.IntPtr"
                    && c.ParameterList.Parameters[1].Type?.ToString() == "GISharp.Runtime.Transfer"
                );
    }
}
