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

        GTypeModel(INamedTypeSymbol type, AttributeData gtype, bool isInherited)
        {
            Type = type;
            GType = gtype;
            IsInherited = isInherited;
            Name = GTypeName(type, gtype);
        }

        // (the members below are computed when first read)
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
            properties.IsDefault ? properties = GPropertyModel.AllOf(Type) : properties;

        /// <summary>
        /// Its events with <c>[GSignal]</c> (their own, or of an event that
        /// they override), in the order of its members: also those that the
        /// runtime doesn't register.
        /// </summary>
        public ImmutableArray<GSignalModel> Signals =>
            signals.IsDefault ? signals = GSignalModel.AllOf(Type) : signals;

        /// <summary>
        /// The model of a class that the runtime registers as one defined in
        /// C#, or <c>null</c>.
        /// </summary>
        public static GTypeModel? Of(INamedTypeSymbol type)
        {
            if (type.TypeKind != TypeKind.Class || !IsObject(type))
            {
                return null;
            }
            if (AttributeOf(type, GTypeAttribute) is AttributeData own)
            {
                return IsProxy(own) ? null : new(type, own, isInherited: false);
            }
            return InheritedGType(type) is AttributeData inherited
                ? new(type, inherited, isInherited: true)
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
            return Of(type)?.Name;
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

        // the nearest parent with [GType], of a subclass of Object without
        // [GType] of its own, if its [GType] is one defined in C# (named or
        // not): the runtime registers such a subclass only by its own
        // [GType] (GI1101)
        internal static INamedTypeSymbol? CSharpGTypeParent(ITypeSymbol type)
        {
            if (AttributeOf(type, GTypeAttribute) is not null || !IsObject(type))
            {
                return null;
            }
            for (var t = type.BaseType; t is not null; t = t.BaseType)
            {
                if (AttributeOf(t, GTypeAttribute) is AttributeData attribute)
                {
                    return IsProxy(attribute) ? null : t;
                }
            }
            return null;
        }

        // (that the runtime registers as a class defined in C#)
        internal static bool IsRegisteredInCSharp(ITypeSymbol type) =>
            IsDefinedInCSharp(type) || InheritedGType(type) is not null;

        // the types other than GISharp's own and enums that the runtime maps
        // to a GType, by their names
        static readonly ImmutableHashSet<string> signalTypes = ImmutableHashSet.Create(
            "System.Runtime.InteropServices.CLong",
            "System.Runtime.InteropServices.CULong",
            "GISharp.Runtime.Utf8",
            "GISharp.Runtime.Filename",
            "GISharp.Runtime.GType",
            "GISharp.Lib.GObject.ParamSpec",
            "GISharp.Lib.GObject.Object",
            "GISharp.Lib.GLib.Variant"
        );

        /// <summary>
        /// The runtime maps the type of a signal's parameter or return value
        /// (by value) to a GType.
        /// </summary>
        internal static bool IsSignalType(ITypeSymbol type)
        {
            switch (type.SpecialType)
            {
                case SpecialType.System_Void:
                case SpecialType.System_Boolean:
                case SpecialType.System_SByte:
                case SpecialType.System_Byte:
                case SpecialType.System_Int32:
                case SpecialType.System_UInt32:
                case SpecialType.System_Int64:
                case SpecialType.System_UInt64:
                case SpecialType.System_Single:
                case SpecialType.System_Double:
                case SpecialType.System_String:
                case SpecialType.System_IntPtr:
                    return true;
            }
            if (type is not INamedTypeSymbol named)
            {
                // (arrays, pointers, type parameters)
                return false;
            }
            if (
                named.OriginalDefinition.SpecialType
                    is SpecialType.System_Nullable_T
                        or SpecialType.System_Enum
                || named.OriginalDefinition.ToDisplayString()
                    is BoxedType
                        or "GISharp.Runtime.ByteString"
            )
            {
                // (Boxed has [GType] of the abstract GBoxed; ByteString, of
                // gchararray, but the runtime converts no gchararray to it)
                return false;
            }
            // (a subclass of Object without [GType] of its own has its
            // parent's, which is inherited)
            return signalTypes.Contains(named.OriginalDefinition.ToDisplayString())
                || AttributeOf(named.OriginalDefinition, GTypeAttribute) is AttributeData own
                    && (!IsProxy(own) || HasProxyGType(named.OriginalDefinition))
                || InheritedGType(named.OriginalDefinition) is not null
                || GenericProxyBase(named.OriginalDefinition) is not null;
        }

        // (of a proxy type, whose GType the runtime finds by its static
        // _GType field that isn't public, as a binding's generated code has
        // it, as TypeExtensions.GetGType(): the type's own, an enum's in its
        // Extensions or Domain class, a generic type's in its parent; one of
        // a referenced assembly has it, as its internal members aren't seen)
        static bool HasProxyGType(INamedTypeSymbol definition)
        {
            if (!definition.Locations.Any(x => x.IsInSource))
            {
                return true;
            }
            var implementation = definition;
            if (definition.TypeKind == TypeKind.Enum)
            {
                var name =
                    definition.Name
                    + (
                        AttributeOf(definition, "GISharp.Runtime.GErrorDomainAttribute") is null
                            ? "Extensions"
                            : "Domain"
                    );
                implementation = (
                    definition.ContainingType?.GetTypeMembers(name)
                    ?? definition.ContainingNamespace.GetTypeMembers(name)
                ).FirstOrDefault(x => x.Arity == 0);
                if (implementation is null)
                {
                    return false;
                }
            }
            else if (
                definition.IsGenericType
                && definition.BaseType?.OriginalDefinition.ToDisplayString() != BoxedType
            )
            {
                if (definition.BaseType is not { } parent)
                {
                    return false;
                }
                // (a referenced assembly's proxy; not System.ValueType or
                // System.Object, of a generic type of no parent with one)
                if (!parent.OriginalDefinition.Locations.Any(x => x.IsInSource))
                {
                    return AttributeOf(parent.OriginalDefinition, GTypeAttribute)
                            is AttributeData attribute
                        && IsProxy(attribute);
                }
                implementation = parent.OriginalDefinition;
            }
            return implementation
                .GetMembers("_GType")
                .OfType<IFieldSymbol>()
                .Any(x =>
                    x.IsStatic
                    && x.DeclaredAccessibility != Accessibility.Public
                    && x.Type.ToDisplayString() == "GISharp.Runtime.GType"
                );
        }

        /// <summary>
        /// The ParamSpec that the generated class init makes for a property
        /// of the type (by the type's GType), or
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
                    return ParamKind.String;
                // (not yet: the runtime converts no gchararray to a
                // ByteString; a Value can't be NULL, which a boxed GValue
                // property can be, e.g. by g_object_set())
                case "GISharp.Runtime.ByteString":
                case "GISharp.Lib.GObject.Value":
                    return null;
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
            // (whose GType the runtime can't find, and throws at class init)
            if (proxy && !HasProxyGType(definition))
            {
                return null;
            }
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

        // (of an override of an event with [GSignal], whose signal a parent
        // registers: GLib can't register it again; not of one with a
        // [GSignal] of its own of another name than each event that it
        // overrides, which registers that signal)
        internal static bool IsSignalOfParent(IEventSymbol @event)
        {
            if (GSignalModel.Of(@event)?.Name is not string name)
            {
                return false;
            }
            for (var e = @event.OverriddenEvent; e is not null; e = e.OverriddenEvent)
            {
                if (GSignalModel.Of(e)?.Name == name)
                {
                    return true;
                }
            }
            return false;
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
    /// the generated class init installs it.
    /// </summary>
    sealed class GPropertyModel
    {
        GPropertyModel(
            IPropertySymbol symbol,
            AttributeData attribute,
            IPropertySymbol? interfaceProperty
        )
        {
            Symbol = symbol;
            Attribute = attribute;
            InterfaceProperty = interfaceProperty;
            Original =
                ImplementsInterfaceGProperty ? interfaceProperty
                : symbol.OverriddenProperty is IPropertySymbol overridden
                && Of(overridden) is not null
                    ? overridden
                : null;
            // (canonical, as GLib has it, and the runtime registers it: e.g.
            // "my-prop" for "my_prop"; as TryGetGPropertyName(): of the
            // property that GLib overrides by it, if any)
            Name =
                Original is null
                    ? (NameOf(attribute) ?? interfaceProperty?.Name ?? symbol.Name).Replace(
                        '_',
                        '-'
                    )
                : ImplementsInterfaceGProperty
                    ? (NameOf(GTypeModel.GPropertyOf(Original)!) ?? Original.Name).Replace('_', '-')
                : Of(Original)!.Name;
            SetMethod = Accessor(symbol, set: true);
            GetMethod = Accessor(symbol, set: false);
        }

        ImmutableArray<IPropertySymbol> implemented;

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
        /// The GObject property that GLib overrides by it, by its name, with
        /// its ParamSpec (of its name, flags and default value): the GType
        /// interface's that it implements, or else the parent's that it
        /// overrides; <c>null</c> of one that registers its own.
        /// </summary>
        public IPropertySymbol? Original { get; }

        /// <summary>
        /// The name that a <c>[GProperty]</c> gives (its first argument), or
        /// <c>null</c>.
        /// </summary>
        internal static string? NameOf(AttributeData attribute) =>
            attribute.ConstructorArguments.FirstOrDefault().Value as string;

        /// <summary>
        /// The value of Construct that a <c>[GProperty]</c> gives (0, No, of
        /// none).
        /// </summary>
        internal static int ConstructOf(AttributeData attribute) =>
            attribute.NamedArguments.FirstOrDefault(x => x.Key == "Construct").Value.Value
                is int value
                ? value
                : 0;

        /// <summary>
        /// Its canonical GObject name (e.g. "my-prop" for "my_prop").
        /// </summary>
        public string Name { get; }

        /// <summary>
        /// An instance property, not an indexer: the runtime can get and
        /// set no other (it registers a public static property or indexer,
        /// whose value it then can't get or set).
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
        /// Its <c>[Range]</c> (of DataAnnotations), as its ParamSpec's
        /// minimum and maximum, or why GLib doesn't take it; <c>null</c> of
        /// none.
        /// </summary>
        public PropertyRange? Range => PropertyRange.Of(this);

        /// <summary>
        /// A construct (or construct-only) property, by its
        /// <c>[GProperty]</c>.
        /// </summary>
        public bool IsConstruct => IsConstructAttribute(Attribute);

        /// <summary>
        /// It implements a GType interface's GObject property (with
        /// <c>[GProperty]</c>), which GLib overrides by its name.
        /// </summary>
        public bool ImplementsInterfaceGProperty =>
            InterfaceProperty is not null
            && GTypeModel.GPropertyOf(InterfaceProperty) is not null
            && IsGTypeInterface(InterfaceProperty.ContainingType);

        /// <summary>
        /// The properties of interfaces that it implements, of interfaces
        /// with <c>[GType]</c> and without: by its own accessors, or by
        /// those of a parent's implementation that it overrides (as
        /// Type.GetInterfaceMap() has them).
        /// </summary>
        public ImmutableArray<IPropertySymbol> ImplementedProperties =>
            implemented.IsDefault
                ? implemented = [.. ImplementedPropertiesOf(Symbol)]
                : implemented;

        /// <summary>
        /// Its setter that its class can call (also of the property that it
        /// overrides, as C# has it; not a private one of that).
        /// </summary>
        public IMethodSymbol? SetMethod { get; }

        /// <summary>Its getter that its class can call (as the setter).</summary>
        public IMethodSymbol? GetMethod { get; }

        /// <summary>
        /// The model of a property with <c>[GProperty]</c>, or <c>null</c>.
        /// </summary>
        public static GPropertyModel? Of(IPropertySymbol property)
        {
            var interfaceProperty = InterfacePropertyOf(property);
            var attribute = GTypeModel.GPropertyOf(property)
                ?? (interfaceProperty is null ? null : GTypeModel.GPropertyOf(interfaceProperty));
            return attribute is null ? null : new(property, attribute, interfaceProperty);
        }

        /// <summary>
        /// The models of the properties of a type with <c>[GProperty]</c>,
        /// in the order of its members.
        /// </summary>
        public static ImmutableArray<GPropertyModel> AllOf(INamedTypeSymbol type) =>
            [
                .. type.GetMembers()
                    .OfType<IPropertySymbol>()
                    .Select(Of)
                    .Where(x => x is not null)
                    .Select(x => x!),
            ];

        /// <summary>
        /// The canonical GObject name of a property with <c>[GProperty]</c>
        /// (of its own, of a property that it overrides, or of an
        /// interface's that it implements), as
        /// ReflectionExtensions.TryGetGPropertyName(), or <c>null</c>.
        /// </summary>
        public static string? GObjectName(IPropertySymbol property) => Of(property)?.Name;

        /// <summary>
        /// The property of an interface that a property implements: the one
        /// that it implements explicitly, or else the first with
        /// <c>[GProperty]</c>, of a GType interface's first (GLib overrides
        /// a GType interface's property by its name). A property that
        /// implements one of an interface without <c>[GType]</c> is GI1212,
        /// so the order matters for no other: the runtime takes the first
        /// with <c>[GProperty]</c> in the order of Type.GetInterfaces()
        /// (TryGetMatchingInterfacePropertyInfo()).
        /// </summary>
        public static IPropertySymbol? InterfacePropertyOf(IPropertySymbol property)
        {
            foreach (var explicitImplementation in property.ExplicitInterfaceImplementations)
            {
                return explicitImplementation;
            }
            return ImplementedPropertiesOf(property)
                .Where(x => GTypeModel.AttributeOf(x, GTypeModel.GPropertyAttribute) is not null)
                .OrderBy(x => IsGTypeInterface(x.ContainingType) ? 0 : 1)
                .FirstOrDefault();
        }

        // the properties of interfaces that a property implements (or a
        // property that it overrides, whose implementation it is now, as
        // GetInterfaceMap() has it), in the order of the interfaces; not
        // an interface's implementation of another's (e.g. of
        // IActionImplementation, of IAction's), which is no member to
        // implement
        static IEnumerable<IPropertySymbol> ImplementedPropertiesOf(IPropertySymbol property)
        {
            var type = property.ContainingType;
            foreach (var iface in type.AllInterfaces)
            {
                foreach (var member in iface.GetMembers().OfType<IPropertySymbol>())
                {
                    if (member.IsStatic || member.ExplicitInterfaceImplementations.Length > 0)
                    {
                        continue;
                    }
                    var implementation = type.FindImplementationForInterfaceMember(member);
                    if (implementation is null)
                    {
                        continue;
                    }
                    for (var p = property; p is not null; p = p.OverriddenProperty)
                    {
                        if (SymbolEqualityComparer.Default.Equals(implementation, p))
                        {
                            yield return member;
                            break;
                        }
                    }
                }
            }
        }

        // (with [GType]: of a GInterface)
        internal static bool IsGTypeInterface(INamedTypeSymbol iface) =>
            GTypeModel.AttributeOf(iface.OriginalDefinition, GTypeModel.GTypeAttribute) is not null;

        // (Construct or ConstructOnly: GPropertyConstruct.Yes or Only, as
        // ObjectClass compares it; no other value makes a construct property)
        internal static bool IsConstructAttribute(AttributeData attribute) =>
            ConstructOf(attribute) is 1 or 2;

        /// <summary>
        /// The ParamSpec that GLib takes of the GObject property name for
        /// a subclass of <paramref name="from"/> (from it up, bound classes
        /// too), as g_object_class_override_property() looks it up, the
        /// parents' before the interfaces': of the nearest class that
        /// installs it, or implements it by a GType interface's (that
        /// one's); past an override of a parent's. Else <c>null</c>.
        /// </summary>
        internal static ParamSpecFlags? ParamSpecOfParents(INamedTypeSymbol? from, string name)
        {
            for (var t = from; t is not null; t = t.BaseType)
            {
                foreach (var property in t.GetMembers().OfType<IPropertySymbol>())
                {
                    if (property.IsStatic || Of(property) is not { } p || p.Name != name)
                    {
                        continue;
                    }
                    // (of a class defined in C#, one that the runtime
                    // installs, GI1201 and GI1202 else)
                    if (
                        GTypeModel.IsDefinedInCSharp(t)
                        && !(p.IsRegistered && p.IsInstance && p.Kind is not null)
                    )
                    {
                        continue;
                    }
                    // (one that implements a GType interface's: its
                    // override redirects to a parent's of the name, if any,
                    // else to the interface's)
                    if (p.ImplementsInterfaceGProperty)
                    {
                        return ParamSpecOfParents(t.BaseType, name)
                            ?? FlagsOf(p.InterfaceProperty!, property);
                    }
                    if (p.Original is not null)
                    {
                        continue;
                    }
                    return FlagsOf(property);
                }
            }
            return null;
        }

        /// <summary>
        /// The flags of the ParamSpec of a property with [GProperty] (of a
        /// class or a GType interface) by its accessors and Construct; of a
        /// binding, a construct-only property has no setter, but is
        /// writable; of a class of a referenced assembly, whose non-public
        /// accessors aren't seen, writable by its ConstructProperties
        /// member too. Named by <paramref name="by"/>, the property of a
        /// class that implements an interface's.
        /// </summary>
        internal static ParamSpecFlags FlagsOf(IPropertySymbol property, IPropertySymbol? by = null)
        {
            var attribute = GTypeModel.GPropertyOf(property);
            var constructOnly = attribute is not null && ConstructOf(attribute) == 2;
            var type = property.ContainingType;
            var writable =
                property.SetMethod is not null
                || constructOnly && !GTypeModel.IsDefinedInCSharp(type)
                || property.DeclaringSyntaxReferences.IsEmpty
                    && GTypeModel.IsDefinedInCSharp(type)
                    && type.GetTypeMembers("ConstructProperties")
                        .Any(x => !x.GetMembers(property.Name).IsEmpty);
            return new ParamSpecFlags(
                by ?? property,
                property.Type,
                property.GetMethod is not null,
                writable,
                constructOnly
            );
        }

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

        /// <summary>
        /// The types of its delegate's return value and parameters that the
        /// runtime maps to no GType, or that are by reference (GI1208): the
        /// runtime registers no signal of them, and its generated class init
        /// installs none.
        /// </summary>
        public ImmutableArray<ITypeSymbol> InvalidTypes =>
            invalidTypes.IsDefault
                ? invalidTypes = [
                    .. Symbol.Type is INamedTypeSymbol { DelegateInvokeMethod: { } invoke }
                        ? new[] { (invoke.RefKind, invoke.ReturnType) }
                            .Concat(invoke.Parameters.Select(x => (x.RefKind, x.Type)))
                            .Where(x =>
                                x.Item1 != RefKind.None || !GTypeModel.IsSignalType(x.Item2)
                            )
                            .Select(x => x.Item2)
                        : [],
                ]
                : invalidTypes;

        ImmutableArray<ITypeSymbol> invalidTypes;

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
        // (not of an override of an event whose signal the parent registers)
        public static ImmutableArray<GSignalModel> AllOf(INamedTypeSymbol type) =>
            [
                .. type.GetMembers()
                    .OfType<IEventSymbol>()
                    .Where(x => !GTypeModel.IsSignalOfParent(x))
                    .Select(Of)
                    .Where(x => x is not null)
                    .Select(x => x!),
            ];
    }
}

namespace GISharp.Analyzers
{
    /// <summary>The flags of the ParamSpec of a property.</summary>
    sealed class ParamSpecFlags
    {
        public ParamSpecFlags(
            IPropertySymbol property,
            ITypeSymbol valueType,
            bool readable,
            bool writable,
            bool constructOnly
        )
        {
            Property = property;
            ValueType = valueType;
            Readable = readable;
            Writable = writable;
            ConstructOnly = constructOnly;
        }

        /// <summary>
        /// The property (with [GProperty]) of the class that makes it (of
        /// one that implements an interface's, that one).
        /// </summary>
        public IPropertySymbol Property { get; }

        /// <summary>The type of its value (of an interface's, that one's).</summary>
        public ITypeSymbol ValueType { get; }

        public bool Readable { get; }

        public bool Writable { get; }

        public bool ConstructOnly { get; }

        /// <summary>Of a binding (not defined in C#).</summary>
        public bool IsBound => !GTypeModel.IsDefinedInCSharp(Property.ContainingType);
    }

    /// <summary>
    /// The <c>[Range]</c> of a property with <c>[GProperty]</c>, which the
    /// generator makes its ParamSpec's minimum and maximum (with
    /// LaxValidation, so GLib clamps a value outside them), and a generated
    /// partial property's set accessor clamps to.
    /// </summary>
    sealed class PropertyRange
    {
        public const string AttributeName = "System.ComponentModel.DataAnnotations.RangeAttribute";

        PropertyRange(AttributeData attribute, double minimum, double maximum, string? problem)
        {
            Attribute = attribute;
            Minimum = minimum;
            Maximum = maximum;
            Problem = problem;
        }

        public AttributeData Attribute { get; }

        public double Minimum { get; }

        public double Maximum { get; }

        /// <summary>
        /// Why GLib doesn't take it, and what to write; <c>null</c> of one
        /// that it takes (of a minimum not greater than its maximum).
        /// </summary>
        public string? Problem { get; }

        /// <summary>Of the ParamSpec: no problem, and in order.</summary>
        public bool IsValid => Problem is null && Minimum <= Maximum;

        /// <summary>
        /// Whether a default value (<c>null</c>, the type's) of a property of
        /// the kind is in the range, as GLib compares it: in the property's
        /// type, with the bounds as the generated code has them.
        /// </summary>
        public bool Contains(object? value, ParamKind kind)
        {
            var number = value ?? 0;
            try
            {
                switch (kind)
                {
                    case ParamKind.Float:
                        var f = (float)System.Convert.ToDouble(number, invariant);
                        return f >= (float)Minimum && f <= (float)Maximum;
                    case ParamKind.Double:
                        var d = System.Convert.ToDouble(number, invariant);
                        return d >= Minimum && d <= Maximum;
                    case ParamKind.UInt64:
                        var u = System.Convert.ToUInt64(number, invariant);
                        return u >= (ulong)Minimum && u <= (ulong)Maximum;
                    default:
                        var l = System.Convert.ToInt64(number, invariant);
                        return l >= (long)Minimum && l <= (long)Maximum;
                }
            }
            catch (System.OverflowException)
            {
                return false;
            }
        }

        static readonly System.Globalization.CultureInfo invariant = System
            .Globalization
            .CultureInfo
            .InvariantCulture;

        public static PropertyRange? Of(GPropertyModel p)
        {
            if (GTypeModel.AttributeOf(p.Symbol, AttributeName) is not AttributeData attribute)
            {
                return null;
            }
            if (p.Original is IPropertySymbol original)
            {
                return new(
                    attribute,
                    0,
                    0,
                    $"GLib overrides the property with the ParamSpec of '{original.ContainingType.Name}.{original.Name}', of its range: remove it"
                );
            }
            var kind = p.Kind;
            if (Bounds(kind) is not (double low, double high))
            {
                return new(
                    attribute,
                    0,
                    0,
                    $"GLib has no range of a property of '{p.Symbol.Type.ToDisplayString()}', only of sbyte, byte, int, uint, long, ulong, float and double: remove it"
                );
            }
            var arguments = attribute.ConstructorArguments;
            double min,
                max;
            if (arguments.Length == 2 && arguments[0].Value is int a && arguments[1].Value is int b)
            {
                min = a;
                max = b;
            }
            else if (
                arguments.Length == 2
                && arguments[0].Value is double c
                && arguments[1].Value is double d
            )
            {
                min = c;
                max = d;
            }
            else
            {
                // (Range(Type, string, string), whose strings it converts
                // when it validates)
                const System.Globalization.NumberStyles style = System
                    .Globalization
                    .NumberStyles
                    .Float;
                var numbers =
                    arguments.Length == 3
                    && arguments[1].Value is string s1
                    && arguments[2].Value is string s2
                    && double.TryParse(s1, style, invariant, out var x)
                    && double.TryParse(s2, style, invariant, out var y)
                        ? $"[Range({Number(x)}, {Number(y)})]"
                        : "[Range(minimum, maximum)]";
                return new(
                    attribute,
                    0,
                    0,
                    $"Range(Type, string, string) converts its bounds when it validates, and the generator doesn't: give them as numbers, {numbers}"
                );
            }
            if (double.IsNaN(min) || double.IsNaN(max))
            {
                return new(
                    attribute,
                    0,
                    0,
                    "NaN is in no range: give it numbers, [Range(minimum, maximum)]"
                );
            }
            var minimumExclusive = attribute.NamedArguments.Any(x =>
                x.Key == "MinimumIsExclusive" && x.Value.Value is true
            );
            var maximumExclusive = attribute.NamedArguments.Any(x =>
                x.Key == "MaximumIsExclusive" && x.Value.Value is true
            );
            var integer = kind is not (ParamKind.Float or ParamKind.Double);
            var reasons = new List<string>();
            if (minimumExclusive || maximumExclusive)
            {
                reasons.Add(
                    "GLib's range includes its bounds, which MinimumIsExclusive or MaximumIsExclusive exclude"
                );
            }
            if (integer && (System.Math.Floor(min) != min || System.Math.Floor(max) != max))
            {
                reasons.Add("the range of an integer property has whole numbers");
            }
            if (min < low || max > high)
            {
                reasons.Add(
                    $"its bounds are outside the values of '{p.Symbol.Type.ToDisplayString()}'"
                );
            }
            if (reasons.Count == 0)
            {
                return new(attribute, min, max, null);
            }
            string fix;
            if (integer)
            {
                // (the whole numbers that it includes, of the type)
                var lo = System.Math.Max(
                    minimumExclusive ? System.Math.Floor(min) + 1 : System.Math.Ceiling(min),
                    low
                );
                var hi = System.Math.Min(
                    maximumExclusive ? System.Math.Ceiling(max) - 1 : System.Math.Floor(max),
                    high
                );
                fix =
                    lo <= hi
                        ? $"give it [Range({Number(lo)}, {Number(hi)})]"
                        : $"it includes no value of '{p.Symbol.Type.ToDisplayString()}': remove it, or give it bounds that include some";
            }
            else if (minimumExclusive || maximumExclusive)
            {
                fix =
                    "give it the bounds that it includes, without MinimumIsExclusive and MaximumIsExclusive";
            }
            else
            {
                fix =
                    $"give it [Range({Number(System.Math.Max(min, low))}, {Number(System.Math.Min(max, high))})]";
            }
            return new(attribute, min, max, string.Join("; ", reasons) + ": " + fix);
        }

        // (the values of a type that has a range; not CLong or CULong, whose
        // size depends on the platform)
        static (double, double)? Bounds(ParamKind? kind) =>
            kind switch
            {
                ParamKind.Char => (sbyte.MinValue, sbyte.MaxValue),
                ParamKind.UChar => (byte.MinValue, byte.MaxValue),
                ParamKind.Int => (int.MinValue, int.MaxValue),
                ParamKind.UInt => (uint.MinValue, uint.MaxValue),
                // (of doubles that convert: not 2^63 or 2^64, which
                // (double)long.MaxValue and (double)ulong.MaxValue are)
                ParamKind.Int64 => (long.MinValue, 9223372036854774784d),
                ParamKind.UInt64 => (0d, 18446744073709549568d),
                ParamKind.Float => (double.NegativeInfinity, double.PositiveInfinity),
                ParamKind.Double => (double.NegativeInfinity, double.PositiveInfinity),
                _ => null,
            };

        /// <summary>An argument of [Range]: an int, or a double.</summary>
        public static string Number(double value) =>
            double.IsPositiveInfinity(value) ? "double.PositiveInfinity"
            : double.IsNegativeInfinity(value) ? "double.NegativeInfinity"
            : System.Math.Floor(value) == value && value >= int.MinValue && value <= int.MaxValue
                ? ((int)value).ToString(invariant)
            : Double(value);

        static string Double(double value)
        {
            var text = value.ToString("R", invariant);
            return text.IndexOfAny(['.', 'E']) < 0 ? text + ".0" : text;
        }

        /// <summary>
        /// A value of the range as a constant of the property's type (as
        /// [DefaultValue] takes it, and the generated code).
        /// </summary>
        public static string Literal(double value, ParamKind kind) =>
            kind switch
            {
                ParamKind.Double => double.IsPositiveInfinity(value) ? "double.PositiveInfinity"
                : double.IsNegativeInfinity(value) ? "double.NegativeInfinity"
                : Double(value),
                ParamKind.Float => double.IsPositiveInfinity(value) ? "float.PositiveInfinity"
                : double.IsNegativeInfinity(value) ? "float.NegativeInfinity"
                : $"(float){Double(value)}",
                ParamKind.Int => ((long)value).ToString(invariant),
                ParamKind.UInt64 => $"(ulong){((ulong)value).ToString(invariant)}",
                ParamKind.Char => $"(sbyte)({((long)value).ToString(invariant)})",
                _ => $"({Keyword(kind)}){((long)value).ToString(invariant)}",
            };

        static string Keyword(ParamKind kind) =>
            kind switch
            {
                ParamKind.UChar => "byte",
                ParamKind.UInt => "uint",
                _ => "long",
            };
    }
}
