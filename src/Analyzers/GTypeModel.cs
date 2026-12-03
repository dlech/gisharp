// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Microsoft.CodeAnalysis;

namespace GISharp.Analyzers
{
    /// <summary>
    /// A class registered in C# (with <c>[GType]</c>, or a subclass of
    /// Object that the runtime registers by a parent's that it inherits), as
    /// the runtime registers it with GLib: what
    /// <see cref="GTypeClassGenerator"/> generates its code by, and
    /// <see cref="GTypeRulesAnalyzer"/> checks.
    /// </summary>
    sealed class GTypeModel
    {
        internal const string GTypeAttribute = "GISharp.Runtime.GTypeAttribute";
        internal const string GPropertyAttribute = "GISharp.Runtime.GPropertyAttribute";
        internal const string GSignalAttribute = "GISharp.Runtime.GSignalAttribute";
        internal const string ObjectType = "GISharp.Lib.GObject.Object";
        internal const string BoxedType = "GISharp.Runtime.Boxed";

        GTypeModel(
            INamedTypeSymbol type,
            AttributeData gtype,
            bool isInherited,
            bool gtypeInterfaceFirst
        )
        {
            Type = type;
            GType = gtype;
            IsInherited = isInherited;
            this.gtypeInterfaceFirst = gtypeInterfaceFirst;
            Name = GTypeName(type, gtype);
        }

        // (the members below are computed when first read)
        readonly bool gtypeInterfaceFirst;
        ImmutableArray<INamedTypeSymbol> interfaces;
        ImmutableArray<IMethodSymbol> constructors;
        ImmutableArray<GPropertyModel> properties;
        ImmutableArray<GSignalModel> signals;

        /// <summary>The class.</summary>
        public INamedTypeSymbol Type { get; }

        /// <summary>
        /// Its <c>[GType]</c>, or the parent's that it is registered by.
        /// </summary>
        public AttributeData GType { get; }

        /// <summary>
        /// Registered by the <c>[GType]</c> of a parent: without its own.
        /// </summary>
        public bool IsInherited { get; }

        /// <summary>
        /// The name that the runtime registers it by, or <c>null</c> (of a
        /// generic class, by its type arguments).
        /// </summary>
        public string? Name { get; }

        /// <summary>Its parent, which it is registered as a subclass of.</summary>
        public INamedTypeSymbol? Parent => Type.BaseType;

        /// <summary>
        /// The GType interfaces (with <c>[GType]</c>) that it implements,
        /// itself or by its parents.
        /// </summary>
        public ImmutableArray<INamedTypeSymbol> Interfaces =>
            interfaces.IsDefault
                ? interfaces = [
                    .. Type.AllInterfaces.Where(x =>
                        AttributeOf(x.OriginalDefinition, GTypeAttribute) is not null
                    ),
                ]
                : interfaces;

        /// <summary>
        /// The constructors that it declares (not those that the compiler
        /// declares, nor those that <see cref="GTypeClassGenerator"/>
        /// generates).
        /// </summary>
        public ImmutableArray<IMethodSymbol> Constructors =>
            constructors.IsDefault
                ? constructors = [
                    .. Type.InstanceConstructors.Where(x =>
                        !x.IsImplicitlyDeclared && !GTypeClassGenerator.IsGeneratedHere(x)
                    ),
                ]
                : constructors;

        /// <summary>
        /// Its properties with <c>[GProperty]</c> (its own, of a property
        /// that they override, or of the interface's property that they
        /// implement), in the order of its members: also those that the
        /// runtime doesn't register.
        /// </summary>
        public ImmutableArray<GPropertyModel> Properties =>
            properties.IsDefault
                ? properties = GPropertyModel.AllOf(Type, gtypeInterfaceFirst)
                : properties;

        /// <summary>
        /// Its events with <c>[GSignal]</c> (their own, or of an event that
        /// they override), in the order of its members: also those that the
        /// runtime doesn't register.
        /// </summary>
        public ImmutableArray<GSignalModel> Signals =>
            signals.IsDefault ? signals = GSignalModel.AllOf(Type) : signals;

        /// <summary>
        /// The model of a class that the runtime registers as one defined in
        /// C#, or <c>null</c> (see <see cref="GPropertyModel.InterfacePropertyOf"/>
        /// for <paramref name="gtypeInterfaceFirst"/>).
        /// </summary>
        public static GTypeModel? Of(INamedTypeSymbol type, bool gtypeInterfaceFirst)
        {
            if (type.TypeKind != TypeKind.Class || !IsObject(type))
            {
                return null;
            }
            if (AttributeOf(type, GTypeAttribute) is AttributeData own)
            {
                return IsProxy(own)
                    ? null
                    : new(type, own, isInherited: false, gtypeInterfaceFirst);
            }
            return InheritedGType(type) is AttributeData inherited
                ? new(type, inherited, isInherited: true, gtypeInterfaceFirst)
                : null;
        }

        internal static AttributeData? AttributeOf(ISymbol symbol, string attributeClass) =>
            symbol
                .GetAttributes()
                .FirstOrDefault(x => x.AttributeClass?.ToDisplayString() == attributeClass);

        // (of an unmanaged type, which the runtime doesn't register)
        internal static bool IsProxy(AttributeData attribute) =>
            attribute.NamedArguments.Any(x =>
                x.Key == "IsProxyForUnmanagedType" && x.Value.Value is true
            );

        // the name that the runtime registers the type by (an enum of int or
        // uint with [GType], not of a proxy, or a class of a model), or
        // null: not of a proxy, whose type a library of GLib registers
        internal static string? RegisteredName(INamedTypeSymbol type)
        {
            if (type.TypeKind == TypeKind.Enum)
            {
                return
                    AttributeOf(type, GTypeAttribute) is AttributeData attribute
                    && !IsProxy(attribute)
                    && type.EnumUnderlyingType?.SpecialType
                        is SpecialType.System_Int32
                            or SpecialType.System_UInt32
                    ? GTypeName(type, attribute)
                    : null;
            }
            return Of(type, gtypeInterfaceFirst: true)?.Name;
        }

        // (GISharp.Lib.GObject.Object itself, by its name)
        internal static bool IsObjectType(ITypeSymbol? type) =>
            type?.ToDisplayString() == ObjectType;

        // (a subclass of Object)
        internal static bool IsObject(ITypeSymbol type)
        {
            for (var t = type.BaseType; t is not null; t = t.BaseType)
            {
                if (t.ToDisplayString() == ObjectType)
                {
                    return true;
                }
            }
            return false;
        }

        // (with [GType], not a proxy for an unmanaged type)
        internal static bool IsDefinedInCSharp(ITypeSymbol type) =>
            AttributeOf(type, GTypeAttribute) is AttributeData attribute && !IsProxy(attribute);

        // the [GType] of its nearest parent that has one, if the runtime
        // registers a subclass of Object without [GType] of its own by it
        // (the attribute is inherited): one defined in C# without a name
        // (by a proxy's, it finds no GType of its own; by a name, it
        // registers the name again)
        internal static AttributeData? InheritedGType(ITypeSymbol type)
        {
            if (AttributeOf(type, GTypeAttribute) is not null || !IsObject(type))
            {
                return null;
            }
            for (var t = type.BaseType; t is not null; t = t.BaseType)
            {
                if (AttributeOf(t, GTypeAttribute) is AttributeData attribute)
                {
                    return
                        !IsProxy(attribute)
                        && attribute.ConstructorArguments.FirstOrDefault().Value is null
                        ? attribute
                        : null;
                }
            }
            return null;
        }

        // (that the runtime registers as a class defined in C#)
        internal static bool IsRegisteredInCSharp(ITypeSymbol type) =>
            IsDefinedInCSharp(type) || InheritedGType(type) is not null;

        /// <summary>
        /// The ParamSpec that the runtime makes for a property of the type
        /// (ObjectClass.InitManagedClass(), by the type's GType), or
        /// <c>null</c> for a type that a property can't have: the one list of
        /// the types of properties.
        /// </summary>
        internal static ParamKind? ParamKindOf(ITypeSymbol type)
        {
            switch (type.SpecialType)
            {
                case SpecialType.System_Boolean:
                    return ParamKind.Boolean;
                case SpecialType.System_SByte:
                    return ParamKind.Char;
                case SpecialType.System_Byte:
                    return ParamKind.UChar;
                case SpecialType.System_Int32:
                    return ParamKind.Int;
                case SpecialType.System_UInt32:
                    return ParamKind.UInt;
                case SpecialType.System_Int64:
                    return ParamKind.Int64;
                case SpecialType.System_UInt64:
                    return ParamKind.UInt64;
                case SpecialType.System_Single:
                    return ParamKind.Float;
                case SpecialType.System_Double:
                    return ParamKind.Double;
                case SpecialType.System_String:
                    return ParamKind.String;
                case SpecialType.System_IntPtr:
                    return ParamKind.Pointer;
            }
            if (type is not INamedTypeSymbol named)
            {
                // (arrays, pointers, type parameters)
                return null;
            }
            var definition = named.OriginalDefinition;
            switch (definition.ToDisplayString())
            {
                case "System.Runtime.InteropServices.CLong":
                    return ParamKind.Long;
                case "System.Runtime.InteropServices.CULong":
                    return ParamKind.ULong;
                case "GISharp.Runtime.Utf8":
                case "GISharp.Runtime.Filename":
                case "GISharp.Runtime.ByteString":
                    return ParamKind.String;
                case "GISharp.Runtime.GType":
                    return ParamKind.GType;
                case "GISharp.Lib.GLib.Variant":
                    return ParamKind.Variant;
                case ObjectType:
                    return ParamKind.Object;
            }
            var attribute = AttributeOf(definition, GTypeAttribute);
            if (attribute is null)
            {
                // (a subclass of Object registered by a parent's [GType]; or
                // a generic type of a proxy, e.g. Strv<T>, of its parent's)
                if (InheritedGType(definition) is not null)
                {
                    return ParamKind.Object;
                }
                return GenericProxyBase(definition) is INamedTypeSymbol parent
                    ? ParamKindOf(parent)
                    : null;
            }
            var proxy = IsProxy(attribute);
            switch (definition.TypeKind)
            {
                // (of int or uint, which the runtime registers, or a proxy)
                case TypeKind.Enum
                    when proxy
                        || definition.EnumUnderlyingType?.SpecialType
                            is SpecialType.System_Int32
                                or SpecialType.System_UInt32:
                    return definition
                        .GetAttributes()
                        .Any(x => x.AttributeClass?.ToDisplayString() == "System.FlagsAttribute")
                        ? ParamKind.Flags
                        : ParamKind.Enum;
                case TypeKind.Class when IsObject(definition):
                    return ParamKind.Object;
                // (a proxy of a boxed type: the runtime registers no other,
                // GI1108)
                case TypeKind.Class when proxy && IsBoxed(definition):
                case TypeKind.Struct when proxy:
                    return ParamKind.Boxed;
                default:
                    return null;
            }
        }

        // the parent of a generic type without [GType] of its own (e.g.
        // Strv<T>, of Strv), whose GType TypeExtensions.Register() gives it:
        // of a proxy's [GType], inherited, not Boxed's
        internal static INamedTypeSymbol? GenericProxyBase(INamedTypeSymbol definition) =>
            definition.IsGenericType
            && AttributeOf(definition, GTypeAttribute) is null
            && definition.BaseType?.OriginalDefinition is INamedTypeSymbol parent
            && parent.ToDisplayString() != BoxedType
            && AttributeOf(parent, GTypeAttribute) is AttributeData attribute
            && IsProxy(attribute)
                ? parent
                : null;

        // (a subclass of Boxed)
        static bool IsBoxed(INamedTypeSymbol type)
        {
            for (var t = type.BaseType; t is not null; t = t.BaseType)
            {
                if (t.ToDisplayString() == BoxedType)
                {
                    return true;
                }
            }
            return false;
        }

        // its own, or of a property that it overrides (as the runtime gets
        // it: the attribute is inherited)
        internal static AttributeData? GPropertyOf(IPropertySymbol property)
        {
            for (var p = property; p is not null; p = p.OverriddenProperty)
            {
                if (AttributeOf(p, GPropertyAttribute) is AttributeData attribute)
                {
                    return attribute;
                }
            }
            return null;
        }

        internal static AttributeData? GSignalOf(IEventSymbol @event)
        {
            for (var e = @event; e is not null; e = e.OverriddenEvent)
            {
                if (AttributeOf(e, GSignalAttribute) is AttributeData attribute)
                {
                    return attribute;
                }
            }
            return null;
        }

        // the name that GTypeExtensions.GetGTypeName() gives it: of
        // [GType], or of Type.ToString() (e.g. "Ns-Outer+Inner"), or null
        // for a generic type (GI1005)
        internal static string? GTypeName(INamedTypeSymbol type, AttributeData attribute) =>
            attribute.ConstructorArguments.FirstOrDefault().Value as string
            ?? (GTypeClassGenerator.IsGeneric(type) ? null : RuntimeGTypeName(type));

        // the name that GTypeExtensions.GetGTypeName() gives a class without
        // a name in [GType] (its own, or one that it inherits): of its
        // Type.ToString() (e.g. "Ns.Outer`1+Inner[System.Int32]" as
        // "Ns-Outer--of--1+InnerSystem-Int32"), with System.Int32 for a type
        // parameter (as of some type argument of a valid name)
        internal static string RuntimeGTypeName(INamedTypeSymbol type) =>
            RuntimeTypeName(type)
                .Replace('.', '-')
                .Replace("[]", "--Array--")
                .Replace("`", "--of--")
                .Replace("[", "")
                .Replace("]", "");

        // as Type.ToString() (by the names without '@'), with System.Int32
        // for a type parameter
        static string RuntimeTypeName(ITypeSymbol type)
        {
            switch (type)
            {
                case ITypeParameterSymbol:
                    return "System.Int32";
                case IDynamicTypeSymbol:
                    return "System.Object";
                case IPointerTypeSymbol pointer:
                    return RuntimeTypeName(pointer.PointedAtType) + "*";
                case IArrayTypeSymbol array:
                    return RuntimeTypeName(array.ElementType)
                        + "["
                        + new string(',', array.Rank - 1)
                        + "]";
                case INamedTypeSymbol named:
                    var names = new List<string>();
                    var arguments = new List<ITypeSymbol>();
                    for (var t = named; t is not null; t = t.ContainingType)
                    {
                        names.Insert(0, t.MetadataName);
                        arguments.InsertRange(0, t.TypeArguments);
                    }
                    var full = string.Join("+", names);
                    for (
                        var ns = named.ContainingNamespace;
                        ns is not null && !ns.IsGlobalNamespace;
                        ns = ns.ContainingNamespace
                    )
                    {
                        full = ns.MetadataName + "." + full;
                    }
                    if (arguments.Count > 0)
                    {
                        full += "[" + string.Join(",", arguments.Select(RuntimeTypeName)) + "]";
                    }
                    return full;
                default:
                    // (e.g. a function pointer, as "System.Void()": not of a
                    // valid name)
                    return "()";
            }
        }
    }

    /// <summary>
    /// The ParamSpec that the runtime makes for a property, by the
    /// fundamental GType of its type (of GType itself, a GParamSpecGType).
    /// </summary>
    enum ParamKind
    {
        Boolean,
        Char,
        UChar,
        Int,
        UInt,
        Long,
        ULong,
        Int64,
        UInt64,
        Float,
        Double,
        Enum,
        Flags,
        String,
        Pointer,
        GType,
        Boxed,
        Object,
        Variant,
    }

    /// <summary>
    /// A property with <c>[GProperty]</c> (its own, of a property that it
    /// overrides, or of the interface's property that it implements), as
    /// the runtime registers it (see ObjectClass.InitManagedClass()).
    /// </summary>
    sealed class GPropertyModel
    {
        GPropertyModel(
            IPropertySymbol symbol,
            AttributeData attribute,
            IPropertySymbol? interfaceProperty,
            bool gtypeInterfaceFirst
        )
        {
            this.gtypeInterfaceFirst = gtypeInterfaceFirst;
            Symbol = symbol;
            Attribute = attribute;
            InterfaceProperty = interfaceProperty;
            // (canonical, as GLib has it, and the runtime registers it: e.g.
            // "my-prop" for "my_prop"; as TryGetGPropertyName())
            Name = (
                attribute.ConstructorArguments.FirstOrDefault().Value as string
                ?? interfaceProperty?.Name
                ?? symbol.Name
            ).Replace('_', '-');
            SetMethod = Accessor(symbol, set: true);
            GetMethod = Accessor(symbol, set: false);
        }

        readonly bool gtypeInterfaceFirst;

        /// <summary>The property.</summary>
        public IPropertySymbol Symbol { get; }

        /// <summary>
        /// Its <c>[GProperty]</c>: its own, or of the property that it
        /// overrides, or of the interface's property that it implements.
        /// </summary>
        public AttributeData Attribute { get; }

        /// <summary>
        /// The property of an interface that it implements (see
        /// <see cref="InterfacePropertyOf"/>).
        /// </summary>
        public IPropertySymbol? InterfaceProperty { get; }

        /// <summary>The property that it overrides.</summary>
        public IPropertySymbol? Overridden => Symbol.OverriddenProperty;

        /// <summary>
        /// Its canonical GObject name (e.g. "my-prop" for "my_prop").
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// An instance property, not an indexer: the runtime registers no
        /// other.
        /// </summary>
        public bool IsInstance => !Symbol.IsStatic && !Symbol.IsIndexer;

        /// <summary>
        /// The runtime registers it (as ObjectClass): public, or non-public
        /// with a matching property of an interface (an explicit
        /// implementation).
        /// </summary>
        public bool IsRegistered =>
            Symbol.DeclaredAccessibility == Accessibility.Public || InterfaceProperty is not null;

        /// <summary>
        /// The ParamSpec that the runtime makes for it, or <c>null</c> of a
        /// type that a property can't have.
        /// </summary>
        public ParamKind? Kind => GTypeModel.ParamKindOf(Symbol.Type);

        /// <summary>
        /// A construct (or construct-only) property, by its
        /// <c>[GProperty]</c>.
        /// </summary>
        public bool IsConstruct => IsConstructAttribute(Attribute);

        /// <summary>
        /// It implements an interface's GObject property (not a plain
        /// interface's if it overrides the parent's GObject property, which
        /// GLib overrides by its name).
        /// </summary>
        public bool ImplementsInterfaceGProperty =>
            InterfaceProperty is not null
            && GTypeModel.GPropertyOf(InterfaceProperty) is not null
            && !(
                GTypeModel.AttributeOf(InterfaceProperty.ContainingType, GTypeModel.GTypeAttribute)
                    is null
                && Symbol.OverriddenProperty is IPropertySymbol parentGProperty
                && GObjectName(parentGProperty, gtypeInterfaceFirst) is not null
            );

        /// <summary>
        /// Its setter that its class can call (also of the property that it
        /// overrides, as C# has it; not a private one of that).
        /// </summary>
        public IMethodSymbol? SetMethod { get; }

        /// <summary>Its getter that its class can call (as the setter).</summary>
        public IMethodSymbol? GetMethod { get; }

        /// <summary>
        /// The model of a property with <c>[GProperty]</c>, or <c>null</c>
        /// (see <see cref="InterfacePropertyOf"/> for
        /// <paramref name="gtypeInterfaceFirst"/>).
        /// </summary>
        public static GPropertyModel? Of(IPropertySymbol property, bool gtypeInterfaceFirst)
        {
            var interfaceProperty = InterfacePropertyOf(property, gtypeInterfaceFirst);
            var attribute = GTypeModel.GPropertyOf(property)
                ?? (interfaceProperty is null ? null : GTypeModel.GPropertyOf(interfaceProperty));
            return attribute is null
                ? null
                : new(property, attribute, interfaceProperty, gtypeInterfaceFirst);
        }

        /// <summary>
        /// The models of the properties of a type with <c>[GProperty]</c>,
        /// in the order of its members.
        /// </summary>
        public static ImmutableArray<GPropertyModel> AllOf(
            INamedTypeSymbol type,
            bool gtypeInterfaceFirst
        ) =>
            [
                .. type.GetMembers()
                    .OfType<IPropertySymbol>()
                    .Select(x => Of(x, gtypeInterfaceFirst))
                    .Where(x => x is not null)
                    .Select(x => x!),
            ];

        /// <summary>
        /// The canonical GObject name of a property with <c>[GProperty]</c>
        /// (of its own, of a property that it overrides, or of an
        /// interface's that it implements), as
        /// ReflectionExtensions.TryGetGPropertyName(), or <c>null</c>.
        /// </summary>
        public static string? GObjectName(IPropertySymbol property, bool gtypeInterfaceFirst) =>
            Of(property, gtypeInterfaceFirst)?.Name;

        /// <summary>
        /// The property of an interface that a property implements: the one
        /// that it implements explicitly, or the first with
        /// <c>[GProperty]</c> by the order of the interfaces, as ObjectClass
        /// finds it (TryGetMatchingInterfacePropertyInfo(): by
        /// Type.GetInterfaceMap(), which has a class's override of its
        /// parent's implementation, in the order of Type.GetInterfaces()).
        /// </summary>
        /// <param name="property">the property</param>
        /// <param name="gtypeInterfaceFirst">
        /// of a GType interface first, as GTypeRulesAnalyzer has it (GLib
        /// overrides a GType interface's property by its name), not as the
        /// runtime does: they differ for a property that implements
        /// properties with <c>[GProperty]</c> of a plain interface and of a
        /// GType interface (which registers where their names are the
        /// same), until the analyzer reports one of a plain interface's
        /// </param>
        public static IPropertySymbol? InterfacePropertyOf(
            IPropertySymbol property,
            bool gtypeInterfaceFirst
        )
        {
            foreach (var explicitImplementation in property.ExplicitInterfaceImplementations)
            {
                return explicitImplementation;
            }
            var ifaces = gtypeInterfaceFirst
                ? property.ContainingType.AllInterfaces.OrderBy(x =>
                    GTypeModel.AttributeOf(x.OriginalDefinition, GTypeModel.GTypeAttribute) is null
                )
                : property.ContainingType.AllInterfaces.AsEnumerable();
            foreach (var iface in ifaces)
            {
                foreach (var member in iface.GetMembers().OfType<IPropertySymbol>())
                {
                    // (or a property that overrides it: GetInterfaceMap()
                    // has the override)
                    var implementation =
                        property.ContainingType.FindImplementationForInterfaceMember(member);
                    if (
                        GTypeModel.AttributeOf(member, GTypeModel.GPropertyAttribute) is null
                        || implementation is null
                    )
                    {
                        continue;
                    }
                    for (var p = property; p is not null; p = p.OverriddenProperty)
                    {
                        if (SymbolEqualityComparer.Default.Equals(implementation, p))
                        {
                            return member;
                        }
                    }
                }
            }
            return null;
        }

        // (Construct or ConstructOnly: GPropertyConstruct.Yes or Only, as
        // ObjectClass compares it; no other value makes a construct property)
        internal static bool IsConstructAttribute(AttributeData attribute) =>
            attribute.NamedArguments.FirstOrDefault(x => x.Key == "Construct").Value.Value
                is 1
                    or 2;

        // (one that the class can access: e.g. not a private one of the
        // property that it overrides)
        static IMethodSymbol? Accessor(IPropertySymbol property, bool set)
        {
            for (var p = property; p is not null; p = p.OverriddenProperty)
            {
                var accessor = set ? p.SetMethod : p.GetMethod;
                if (accessor is not null)
                {
                    return GTypeClassGenerator.CanAccess(accessor, property.ContainingType)
                        ? accessor
                        : null;
                }
            }
            return null;
        }
    }

    /// <summary>
    /// An event with <c>[GSignal]</c> (its own, or of an event that it
    /// overrides), as the runtime registers it.
    /// </summary>
    sealed class GSignalModel
    {
        GSignalModel(IEventSymbol symbol, AttributeData attribute)
        {
            Symbol = symbol;
            Attribute = attribute;
            RawName =
                attribute.ConstructorArguments.FirstOrDefault().Value as string ?? symbol.Name;
            Name = RawName.Replace('_', '-');
        }

        /// <summary>The event.</summary>
        public IEventSymbol Symbol { get; }

        /// <summary>
        /// Its <c>[GSignal]</c>: its own, or of the event that it overrides.
        /// </summary>
        public AttributeData Attribute { get; }

        /// <summary>
        /// Its name as <c>[GSignal]</c> has it (or the event's), which
        /// Signal.ValidateName() validates.
        /// </summary>
        public string RawName { get; }

        /// <summary>
        /// Its canonical name, as GLib has it: GLib looks a signal up by it.
        /// </summary>
        public string Name { get; }

        /// <summary>The runtime registers it: public (as GetEvents()).</summary>
        public bool IsRegistered => Symbol.DeclaredAccessibility == Accessibility.Public;

        /// <summary>
        /// The model of an event with <c>[GSignal]</c>, or <c>null</c>.
        /// </summary>
        public static GSignalModel? Of(IEventSymbol @event) =>
            GTypeModel.GSignalOf(@event) is AttributeData attribute ? new(@event, attribute) : null;

        /// <summary>
        /// The models of the events of a type with <c>[GSignal]</c>, in the
        /// order of its members.
        /// </summary>
        public static ImmutableArray<GSignalModel> AllOf(INamedTypeSymbol type) =>
            [
                .. type.GetMembers()
                    .OfType<IEventSymbol>()
                    .Select(Of)
                    .Where(x => x is not null)
                    .Select(x => x!),
            ];
    }
}
