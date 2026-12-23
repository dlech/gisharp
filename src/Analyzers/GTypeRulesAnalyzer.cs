// SPDX-License-Identifier: MIT

using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.RegularExpressions;
using GISharp.Runtime;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace GISharp.Analyzers
{
    /// <summary>
    /// Reports what GISharp would refuse at run time, when it registers a
    /// type defined in C# with the GObject type system (often far from the
    /// cause), or what it would silently ignore: the rules of
    /// <c>[GType]</c>, <c>[GProperty]</c> and <c>[GSignal]</c>.
    /// </summary>
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class GTypeRulesAnalyzer : DiagnosticAnalyzer
    {
        const string Category = "Usage";

        internal static readonly DiagnosticDescriptor NoGType = new(
            "GI1101",
            "A subclass of Object with constructors, properties or signals needs [GType]",
            "'{0}' is a subclass of Object without [GType] of its own, which a class defined in C# needs, for its constructors and its [GProperty] and [GSignal] members; add [GType]",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        // (GI1101 of a subclass of a class defined in C#, which inherits its
        // [GType])
        internal static readonly DiagnosticDescriptor NoGTypeInherited = new(
            "GI1101",
            "A subclass of Object with constructors, properties or signals needs [GType]",
            "'{0}' has [GType] only by inheriting that of '{1}': the runtime registers a class defined in C# only by its own [GType], with the code generated for it; add [GType] (and make it, and any class that it is nested in, partial)",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        // (GI1101 of such a class that is generic, which can't have [GType],
        // GI1005)
        internal static readonly DiagnosticDescriptor NoGTypeInheritedGeneric = new(
            "GI1101",
            "A subclass of Object with constructors, properties or signals needs [GType]",
            "'{0}' is a subclass of '{1}', which is defined in C#, but is generic, or nested in a generic class: the runtime registers a class defined in C# only by its own [GType], with the code generated for it, which a generic class can't have",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor WrongBaseConstructor = new(
            "GI1102",
            "A constructor of a class defined in C# must chain to base(PropertyValues)",
            "This constructor of '{0}' chains to '{1}', which creates an object of the parent's GType (or none); chain to base(PropertyValues), as base(PropertyValues.Empty), or to another constructor of '{0}'",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        // (GI1102 of a constructor of a class whose constructors are
        // generated, which doesn't chain to one of them)
        internal static readonly DiagnosticDescriptor NotChainedToGenerated = new(
            "GI1102",
            "A constructor of a class defined in C# must chain with this(…) to a generated one",
            "This constructor of '{0}' chains to '{1}', not with this(…) to a constructor of '{0}' that the generator writes, which creates the object: chain to this(), this(new ConstructProperties {{ … }}) or another constructor of '{0}' that does",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        // (GI1102 of a constructor of such a class that chains to its
        // generated one for a handle)
        internal static readonly DiagnosticDescriptor ChainedToHandleConstructor = new(
            "GI1102",
            "A constructor of a class defined in C# must chain with this(…) to a generated one",
            "This constructor of '{0}' chains to '{1}', which wraps the handle of an object that exists (GLib makes the proxies of objects of '{0}' by it), and creates none: chain to this(), this(new ConstructProperties {{ … }}) or another constructor of '{0}' that does",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        // (GI1102 of a constructor that chains to one for a handle)
        internal static readonly DiagnosticDescriptor WrappingConstructor = new(
            "GI1102",
            "A constructor of a class registered in C# other than the one for a handle must not wrap a handle",
            "This constructor of '{0}' chains to '{1}', which wraps a handle: only the constructor of '{0}' for a handle, (IntPtr, Transfer), may (declare it, if '{0}' has none), by which alone GLib makes the proxies of objects of '{0}' and of its subclasses (another wraps the handle of an object that exists, or none); do its work in DoConstructed() or in member initializers, get the proxy of a handle by Object.GetInstance<T>(handle, ownership), or {2} to create an object",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        // (GI1102 of the constructor for a handle)
        internal static readonly DiagnosticDescriptor HandleConstructorNotWrapping = new(
            "GI1102",
            "The constructor for a handle of a class registered in C# must chain to the parent's constructor for a handle",
            "This constructor of '{0}' for a handle chains to '{1}', not to the parent's constructor for a handle with its handle: it is to wrap the handle of an object that exists (GLib makes the proxy of an object of '{0}' by a public one, or of a subclass by the subclass's, which chains to it), and another constructor creates another object, or wraps none; {2}",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        // (GI1102 of a constructor of the parameters of one that the
        // generator writes, which it then doesn't)
        internal static readonly DiagnosticDescriptor CopyOfGeneratedConstructor = new(
            "GI1102",
            "A class whose constructors are generated must not declare one of theirs",
            "The generator already writes '{0}', {1}: remove this constructor and {2}",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor EnumInGeneric = new(
            "GI1113",
            "An enum with [GType] must not be in a generic type",
            "The enum '{0}' has [GType], but it is in the generic type '{1}', of which each constructed type (as of int, of string) has another enum: of a name in [GType], each registers it again, which GLib refuses; of none, each its own name, which isn't valid of some type arguments (as of ','): move '{0}' out of '{1}'",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor InvalidGTypeNameFileLocal = new(
            "GI1103",
            "A GType name must be valid",
            "The GType name of '{1}' is the name that C# gives a file-local type (or one in it), '{0}', which is not valid: {2}",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor InvalidGTypeName = new(
            "GI1103",
            "A GType name must be valid",
            "The GType name '{0}' of '{1}' is not valid: it needs at least 3 characters, of A-Z, a-z, 0-9, '_', '-' and '+', starting with a letter or '_'",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor DuplicateGTypeName = new(
            "GI1104",
            "A GType name must be unique",
            "The GType name '{0}' of '{1}' is also the name of '{2}': GLib registers a name only once",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true,
            customTags: WellKnownDiagnosticTags.CompilationEnd
        );

        // (of a name of a type of GLib's, which it registers when it loads
        // or when first used)
        internal static readonly DiagnosticDescriptor DuplicateGLibName = new(
            "GI1104",
            "A GType name must be unique",
            "The GType name '{0}' of '{1}' is the name of a type of GLib, which registers a name only once: give '{1}' another name, such as [GType(\"My{0}\")]",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true,
            customTags: WellKnownDiagnosticTags.CompilationEnd
        );

        // the names of the types that GLib registers when libgobject loads:
        // its 21 fundamental types (G_TYPE_NONE, "void", to G_TYPE_VARIANT)
        // and their subtypes then (of GLib 2.88, by g_type_children())
        static readonly HashSet<string> glibNames = new(System.StringComparer.Ordinal)
        {
            "void",
            "GInterface",
            "GTypePlugin",
            "gchar",
            "guchar",
            "gboolean",
            "gint",
            "guint",
            "glong",
            "gulong",
            "gint64",
            "guint64",
            "GEnum",
            "GFlags",
            "gfloat",
            "gdouble",
            "gchararray",
            "gpointer",
            "GType",
            "GBoxed",
            "GValueArray",
            // (of GObject, registered when first used, by
            // g_type_module_get_type(), e.g. when GIO loads its modules; it
            // has no proxy)
            "GTypeModule",
            // (boxed types of GLib that libgobject registers when first
            // used, by their g_*_get_type(), which have no proxy)
            "GBookmarkFile",
            "GChecksum",
            "GDate",
            "GDir",
            "GHmac",
            "GIOChannel",
            "GMappedFile",
            "GMarkupParseContext",
            "GMatchInfo",
            "GPatternSpec",
            "GRand",
            "GRegex",
            "GString",
            "GStrvBuilder",
            "GThread",
            "GTree",
            "GUri",
            "GParam",
            "GParamChar",
            "GParamUChar",
            "GParamBoolean",
            "GParamInt",
            "GParamUInt",
            "GParamLong",
            "GParamULong",
            "GParamInt64",
            "GParamUInt64",
            "GParamUnichar",
            "GParamEnum",
            "GParamFlags",
            "GParamFloat",
            "GParamDouble",
            "GParamString",
            "GParamParam",
            "GParamBoxed",
            "GParamPointer",
            "GParamValueArray",
            "GParamObject",
            "GParamOverride",
            "GParamGType",
            "GParamVariant",
            "GObject",
            "GVariant",
        };

        internal static readonly DiagnosticDescriptor EnumType = new(
            "GI1105",
            "An enum with [GType] must be int or uint",
            "The enum '{0}' has [GType], but its underlying type is '{1}': GLib's enums and flags are int or uint",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor NoImplementationInterface = new(
            "GI1106",
            "A class that implements a GType interface must implement its implementation interface",
            "'{0}' implements '{1}' but not '{2}', which has the properties and virtual methods that GLib needs",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor AutoSetter = new(
            "GI1220",
            "A property with [GProperty] should emit notify when its value changes",
            "'{0}' has an auto set accessor, which doesn't emit notify when the value changes (in C#, or by GLib): {1}",
            Category,
            DiagnosticSeverity.Warning,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor RangeIgnored = new(
            "GI1223",
            "The [Range] of a property with [GProperty] must be one that GLib takes",
            "The [Range] of '{0}' has no effect: {1}",
            Category,
            DiagnosticSeverity.Warning,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor RangeOrder = new(
            "GI1224",
            "The range of a property with [GProperty] must have its default value",
            "The [Range] of '{0}' has a minimum, {1}, greater than its maximum, {2}, which GLib rejects (the generator gives the property no range): give it [Range({2}, {1})]",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor RangeDefault = new(
            "GI1224",
            "The range of a property with [GProperty] must have its default value",
            "The default value of '{0}', {1}, is outside its [Range], {2} to {3}, so GLib makes no property of it: {4}",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor StartValue = new(
            "GI1222",
            "A property with [GProperty] should start as its default value",
            "'{0}' starts as {1}, not its default value, {2}, which GLib takes for a new object's (as g_object_new() of no value, a reset and introspection do), but sets of a construct property only: {3}",
            Category,
            DiagnosticSeverity.Warning,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor PartialInitializer = new(
            "GI1221",
            "A partial property with [GProperty] can't have an initializer",
            "'{0}' is partial, which the generator implements, and can't have an initializer (CS8050): {1}",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor NoChainUp = new(
            "GI1107",
            "An override of a virtual method documented to chain up must chain up",
            "'{0}' must call base.{1}(): {2} needs the parent's implementation",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        // (of an override of a method that a parent re-abstracts, which no
        // override can call)
        internal static readonly DiagnosticDescriptor NoChainUpAbstract = new(
            "GI1107",
            "An override of a virtual method documented to chain up must chain up",
            "'{0}' cannot call base.{1}(), which '{2}' makes abstract: {3} needs the implementation of {1}() that '{2}' overrides; override {1}() in '{2}', not abstract, calling base.{1}()",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor PropertyDispatchOverride = new(
            "GI1111",
            "A class registered in C# must not override DoSetProperty or DoGetProperty",
            "'{0}' overrides {1}(), which replaces the runtime's {2} of the class, which GLib calls only for the [GProperty] properties that '{3}' installs or overrides, and which calls their {4}: remove the override, and put any code of it that they need in their {4}",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor NoPrerequisite = new(
            "GI1112",
            "A class must be a subclass of the prerequisite of the GType interfaces that it implements",
            "'{0}' implements {1}, whose GType interfaces GLib adds only to a subclass of '{2}' (their prerequisite): make '{0}' a subclass of '{2}', or {3}",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor OverrideOfSignal = new(
            "GI1216",
            "A field-like or abstract event must not override an event whose signal a parent installs",
            ReplacedSignalMessage,
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        // (GI1216 and GI1218: one fix, which builds however the class uses
        // the event; {3} is the replaced event's name)
        const string ReplacedSignalMessage =
            "'{0}' replaces '{1}', whose signal '{2}' GLib emits by raising '{1}', so the handlers added to '{0}' don't run when GLib emits '{2}': rename '{0}' as an event of its own, without override, sealed or new (virtual, if events override it and it isn't abstract), and not with [GSignal(\"{2}\")], rename the events that override or hide it to match (keeping their override or new), and add the handlers that are to run when GLib emits '{2}' to the inherited '{3}' ({3} += …)";

        internal static readonly DiagnosticDescriptor HidesSignal = new(
            "GI1218",
            "A field-like or abstract event should not hide an event of a signal",
            ReplacedSignalMessage,
            Category,
            DiagnosticSeverity.Warning,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor NotObject = new(
            "GI1108",
            "A type with [GType] must be a subclass of Object or an enum",
            "'{0}' has [GType], but it is neither a subclass of Object nor an enum, so GLib can't register it",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor ParentNoGType = new(
            "GI1109",
            "The parent of a class defined in C# must have [GType]",
            "'{0}' has the parent '{1}', a subclass of Object without [GType] of its own, so GLib can't register it",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor NoMarshal = new(
            "GI1110",
            "A virtual method of a binding that a class defined in C# overrides or implements must have a marshal class",
            "'{0}' {3} '{1}', whose [GVirtualMethod] has no Marshal, so the class init doesn't install it and GLib never calls it: the binding of '{2}' needs to be generated again",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor PropertyShape = new(
            "GI1201",
            "A property with [GProperty] must be a public instance property that is not an indexer, or else an explicit implementation of an interface's property",
            "'{0}' has [GProperty], but it is {1}: a GObject property is a public instance property, not an indexer, or an explicit implementation of an interface's property (the runtime doesn't register a property that is not public, and can't get or set a static one or an indexer)",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor PropertyType = new(
            "GI1202",
            "The type of a property with [GProperty] must be one that the runtime makes a GObject property of",
            "The type '{1}' of the property '{0}' is not one that the runtime makes a GObject property of: a subclass of Object with a GType, a proxy of a boxed type or an enum with [GType] of int or uint (of a proxy, one with IsProxyForUnmanagedType = true needs a static _GType field of its GType that isn't public, as a binding's: in the type, of an enum in the static class <enum>Extensions (<enum>Domain, of an error domain), of a generic class in its parent, a proxy with [GType] (a generic struct or interface can't be one)), or one of bool, sbyte, byte, int, uint, long, ulong, float, double, CLong, CULong, string, Utf8, Filename, IntPtr, GType and Variant (not ByteString, which the runtime converts to no gchararray: use Utf8 or Filename; not Value, which can't be the NULL that a GValue property can be: use Variant, or the type of its values)",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor ConstructNoSetter = new(
            "GI1203",
            "A construct property must have a setter",
            "The property '{0}' is a construct property, but it has no set or init accessor, so GLib can't set it",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor ConstructInitializer = new(
            "GI1204",
            "A construct property should not have an initializer",
            "The initializer of the construct property '{0}' has no effect: GLib sets the property while it creates the object, to its default value if none is given; set the default value with [DefaultValue] (and an initializer of the same value, if the property needs one to be non-nullable), or make the property nullable",
            Category,
            DiagnosticSeverity.Warning,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor DuplicatePropertyName = new(
            "GI1205",
            "The GObject names of the properties of a class must be unique",
            "The property '{0}' has the GObject name '{1}'{3}, as '{2}' has",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        // (GI1205 of a name derived from the C# name)
        internal static readonly DiagnosticDescriptor DerivedNameOfParentsProperty = new(
            "GI1205",
            "The GObject names of the properties of a class must be unique",
            "The property '{0}' has the GObject name '{1}', derived from its C# name, as '{2}' of its parent has, so GLib and GtkBuilder take '{0}' for it in a '{3}': give it a name of its own, as [GProperty(\"other-name\")], or [GProperty(\"{1}\")] to replace the parent's",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        // (GI1205 of a name given, that a parent's property of another C# name
        // has derived)
        internal static readonly DiagnosticDescriptor NameOfParentsDerivedProperty = new(
            "GI1205",
            "The GObject names of the properties of a class must be unique",
            "The property '{0}' has the GObject name '{1}', as '{2}' of its parent has, derived from its C# name, so GLib and GtkBuilder take '{0}' for it in a '{3}': give it another name, or, to replace the parent's, its C# name too",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor SignalEvent = new(
            "GI1206",
            "An event with [GSignal] must be a public field-like instance event",
            "The event '{0}' has [GSignal], but it is not a public field-like instance event, which GLib's signal calls: declare it 'public event' with no add and remove accessors, and not static, abstract, extern or partial",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor SignalName = new(
            "GI1207",
            "A signal name must be valid",
            "The signal name '{0}' of '{1}' is not valid: it must start with a letter, followed by letters, digits and either '-' or '_'",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor SignalType = new(
            "GI1208",
            "The parameter and return types of a signal must be ones that the runtime passes to GLib",
            "The type '{1}' of the signal '{0}' is not one that the runtime passes to GLib (or is by reference): it must be by value, and a type with [GType] (an enum of int or uint; one with IsProxyForUnmanagedType = true needs a static _GType field of its GType that isn't public, as a binding's: in the type, of an enum in the static class <enum>Extensions (<enum>Domain, of an error domain), of a generic class in its parent, a proxy with [GType] (a generic struct or interface can't be one)) or one of void, bool, sbyte, byte, int, uint, long, ulong, float, double, CLong, CULong, string, Utf8, Filename, IntPtr, GType, Object, ParamSpec and Variant (not ByteString, which the runtime converts to no gchararray: use Utf8 or Filename)",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor CleanupReturn = new(
            "GI1217",
            "A signal that returns a value must not run its class closure in the cleanup stage",
            "'{0}' returns '{1}', but its [GSignal] has When = EmissionStage.Cleanup, a stage in which GLib discards the value that the event's handlers return: remove When = EmissionStage.Cleanup, or make the event's delegate return void",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor PropertyName = new(
            "GI1209",
            "A GObject property name must be valid",
            "The GObject name '{0}' of the property '{1}' is not valid: it must start with a letter, followed by letters, digits, '-' and '_'{2}",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor DuplicateSignalName = new(
            "GI1210",
            "A signal name must be unique in the class and its parents",
            "The event '{0}' has the signal name '{1}', as '{2}' has, which GLib registers once in a class and its parents: {3}",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        // (GI1212 of the implementation of an interface's property)
        internal static readonly DiagnosticDescriptor ImplementsPlainInterface = new(
            "GI1212",
            "A property with [GProperty] can only override a GObject property",
            "'{0}' is a GObject property, and it implements '{1}', of an interface without [GType], which has no GObject property for GLib to override; implement '{1}' explicitly, by a property without [GProperty] that gets or sets '{0}'",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        // (GI1212 of an explicit implementation with its own [GProperty])
        internal static readonly DiagnosticDescriptor ExplicitlyImplementsPlainInterface = new(
            "GI1212",
            "A property with [GProperty] can only override a GObject property",
            "'{0}' is a GObject property by its [GProperty], and it implements '{1}', of an interface without [GType], which has no GObject property for GLib to override; remove its [GProperty]",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        // (GI1212 of an implementation of two GType interfaces' properties)
        internal static readonly DiagnosticDescriptor ImplementsTwoGTypeInterfaces = new(
            "GI1212",
            "A property with [GProperty] can only override a GObject property",
            "'{0}' implements '{1}' and '{2}', the GObject properties of two interfaces, of which the runtime overrides one only; implement each of them explicitly",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        // (GI1212 of the [GProperty] of an interface without [GType])
        internal static readonly DiagnosticDescriptor GPropertyOfPlainInterface = new(
            "GI1212",
            "A property with [GProperty] can only override a GObject property",
            "'{0}' is a GObject property by the [GProperty] of '{1}', of an interface without [GType], which has no GObject property for GLib to override; remove [GProperty] from '{1}'",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor OverrideNotGProperty = new(
            "GI1212",
            "A property with [GProperty] can only override a GObject property",
            "'{0}' overrides or implements '{1}', which is not a GObject property (with [GProperty], of a parent or of an interface with [GType]): GLib overrides it by its name, and finds none: {2}",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor InterfaceOfBoundParent = new(
            "GI1219",
            "A class must not implement a GType interface with GObject properties again that a bound parent implements",
            "'{0}' implements '{1}' again, which its bound parent '{2}' implements, with the GObject properties {3}: C# then takes a property of '{5}' for the interface's, which '{2}' doesn't see the value of: don't implement '{4}' in '{0}'{6}",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor InterfacePropertyOfImplementingParent = new(
            "GI1219",
            "A class must override the property by which a parent implements a GType interface's property again",
            "'{0}' implements '{1}', the GObject property '{2}' of a GType interface, which its parent implements by '{3}', but doesn't override '{3}', so '{3}' doesn't see what GLib and '{0}' set: {4}",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor InterfacePropertyOfParent = new(
            "GI1219",
            "A class must not implement an interface's GObject property whose name a parent's property has",
            "'{0}' implements '{1}', the GObject property '{2}' of a GType interface, but the parent's property '{3}' has that GObject name, and GLib takes it for '{1}' (C# and GLib then read and write different properties): {4}",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor InterfacePropertyOverridesOther = new(
            "GI1219",
            "A property that implements an interface's GObject property must not override a parent's GObject property of another name",
            "'{0}' implements '{1}', the GObject property '{2}' of a GType interface, and overrides '{3}', the GObject property '{4}', so that one C# property stands for both, and the generator notifies only '{2}' when it changes: declare it with new, not override",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor InterfacePropertyNotFound = new(
            "GI1219",
            "A class must declare the property that implements an interface's GObject property",
            "'{0}' implements '{1}', the GObject property '{2}' of a GType interface, by the inherited '{3}', which the generator doesn't implement it by (only by a property that '{0}' declares), so GLib finds no property '{2}' for '{0}' and refuses it: {4}",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor OverrideName = new(
            "GI1213",
            "An override of a GObject property has its name, flags and default value",
            "The name '{1}' that the [GProperty] of '{0}' gives has no effect: '{0}' overrides or implements '{2}', which GLib overrides by its name, '{3}'",
            Category,
            DiagnosticSeverity.Warning,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor OverrideConstruct = new(
            "GI1213",
            "An override of a GObject property has its name, flags and default value",
            "The Construct ({1}) that the [GProperty] of '{0}' gives has no effect: '{0}' overrides or implements '{2}', which GLib overrides with its flags (Construct {3})",
            Category,
            DiagnosticSeverity.Warning,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor OverrideDefaultValue = new(
            "GI1213",
            "An override of a GObject property has its name, flags and default value",
            "The [DefaultValue] of '{0}' has no effect: '{0}' overrides or implements '{1}', which GLib overrides with its ParamSpec, of its default value",
            Category,
            DiagnosticSeverity.Warning,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor DefaultValueNoEffect = new(
            "GI1215",
            "A [DefaultValue] or Construct that the runtime doesn't take has no effect",
            "The [DefaultValue] of '{0}' has no effect: the ParamSpec of {1}, which the runtime makes for it, has no default value: remove it",
            Category,
            DiagnosticSeverity.Warning,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor ConstructNoEffect = new(
            "GI1215",
            "A [DefaultValue] or Construct that the runtime doesn't take has no effect",
            "The Construct ({1}) that the [GProperty] of '{0}' gives has no effect: the runtime makes a construct property of GPropertyConstruct.Yes or Only only",
            Category,
            DiagnosticSeverity.Warning,
            isEnabledByDefault: true
        );

        // (GI1215 of a ParamSpec whose default value the runtime gives
        // always)
        internal static readonly DiagnosticDescriptor DefaultValueFixed = new(
            "GI1215",
            "A [DefaultValue] or Construct that the runtime doesn't take has no effect",
            "The [DefaultValue] of '{0}' has no effect: the runtime makes the ParamSpec of {1} for it with the default value {2}, always: remove it",
            Category,
            DiagnosticSeverity.Warning,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor DefaultValueType = new(
            "GI1214",
            "The default value of a property with [GProperty] must be one that GLib takes",
            "The [DefaultValue] of the property '{0}' is a '{1}', not a '{2}': the runtime takes a default value of the property's type only",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        // (GI1214 of [DefaultValue(Type, string)])
        internal static readonly DiagnosticDescriptor DefaultValueConverted = new(
            "GI1214",
            "The default value of a property with [GProperty] must be one that GLib takes",
            "The [DefaultValue] of the property '{0}' is a string to convert, not a constant of its type '{1}': the runtime takes what the string converts to, or nothing (the type's default) if it doesn't convert; give a constant, as [DefaultValue(value)]",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        // (GI1214 of an enum)
        internal static readonly DiagnosticDescriptor DefaultValueEnum = new(
            "GI1214",
            "The default value of a property with [GProperty] must be one that GLib takes",
            "The default value of the property '{0}', {1}, is not a value of the enum '{2}': GLib makes no property of it; give the property [DefaultValue] of a value of '{2}', and initialize it to the same value, which GLib takes for a new object's (of a partial one, which the generator implements, [DefaultValue] alone, which the generator initializes it to)",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        // (GI1214 of flags)
        internal static readonly DiagnosticDescriptor DefaultValueFlags = new(
            "GI1214",
            "The default value of a property with [GProperty] must be one that GLib takes",
            "The default value of the property '{0}', {1}, has bits that no value of the flags '{2}' has: GLib makes no property of it",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor DefaultValueNaN = new(
            "GI1214",
            "The default value of a property with [GProperty] must be one that GLib takes",
            "The [DefaultValue] of the property '{0}' is NaN, which is in no range, so GLib makes no property of it: give a number, or remove [DefaultValue] (the default is 0)",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        [
            NoGType,
            NoGTypeInherited,
            NoGTypeInheritedGeneric,
            WrongBaseConstructor,
            NotChainedToGenerated,
            ChainedToHandleConstructor,
            CopyOfGeneratedConstructor,
            WrappingConstructor,
            HandleConstructorNotWrapping,
            InvalidGTypeName,
            InvalidGTypeNameFileLocal,
            EnumInGeneric,
            DuplicateGTypeName,
            DuplicateGLibName,
            EnumType,
            NoImplementationInterface,
            NoChainUp,
            NoChainUpAbstract,
            AutoSetter,
            PartialInitializer,
            RangeIgnored,
            RangeOrder,
            RangeDefault,
            StartValue,
            PropertyDispatchOverride,
            NoPrerequisite,
            OverrideOfSignal,
            HidesSignal,
            NotObject,
            ParentNoGType,
            NoMarshal,
            PropertyShape,
            PropertyType,
            ConstructNoSetter,
            ConstructInitializer,
            DuplicatePropertyName,
            DerivedNameOfParentsProperty,
            NameOfParentsDerivedProperty,
            InterfaceOfBoundParent,
            InterfacePropertyOfImplementingParent,
            InterfacePropertyOfParent,
            InterfacePropertyOverridesOther,
            InterfacePropertyNotFound,
            SignalEvent,
            SignalName,
            SignalType,
            CleanupReturn,
            PropertyName,
            DuplicateSignalName,
            OverrideNotGProperty,
            OverrideName,
            OverrideConstruct,
            OverrideDefaultValue,
            DefaultValueNoEffect,
            DefaultValueFixed,
            ConstructNoEffect,
            ImplementsPlainInterface,
            ExplicitlyImplementsPlainInterface,
            GPropertyOfPlainInterface,
            ImplementsTwoGTypeInterfaces,
            DefaultValueType,
            DefaultValueConverted,
            DefaultValueEnum,
            DefaultValueFlags,
            DefaultValueNaN,
        ];

        // the virtual methods whose overrides must chain up, by the class
        // that declares them: GObject's constructed, dispose and finalize
        // ("should chain up"); GApplication's startup and shutdown, which
        // GLib checks, with a critical, and its add_platform_data,
        // before_emit and after_emit ("Must chain up", which GtkApplication's
        // startup notification and session restore need); GtkWidget's "Must
        // chain up" ones that GISharp binds, so not css_changed; and the
        // library that needs the parent's implementation
        static readonly ImmutableDictionary<
            string,
            (string Library, ImmutableHashSet<string> Methods)
        > chainUp = new Dictionary<string, (string, ImmutableHashSet<string>)>
        {
            [GTypeModel.ObjectType] = (
                "GLib",
                ImmutableHashSet.Create("DoConstructed", "DoDispose", "DoFinalize")
            ),
            ["GISharp.Lib.Gio.Application"] = (
                "GLib",
                ImmutableHashSet.Create(
                    "DoStartup",
                    "DoShutdown",
                    "DoAddPlatformData",
                    "DoBeforeEmit",
                    "DoAfterEmit"
                )
            ),
            ["GISharp.Lib.Gtk.Widget"] = (
                "GTK",
                ImmutableHashSet.Create(
                    "DoRoot",
                    "DoUnroot",
                    "DoSetFocusChild",
                    "DoSystemSettingChanged"
                )
            ),
        }.ToImmutableDictionary();

        static readonly ImmutableHashSet<string> chainUpNames = chainUp
            .Values.SelectMany(x => x.Methods)
            .ToImmutableHashSet();

        // as GType.AssertGTypeName() (\z: $ matches before a final newline)
        static readonly Regex gtypeName = new("^[A-Za-z_][0-9A-Za-z_\\-\\+]{2,}\\z");

        // (as GLib checks a GType name)
        internal static bool IsValidGTypeName(string name) => gtypeName.IsMatch(name);

        // as Signal.ValidateName(), and GLib's g_signal_is_valid_name()
        static readonly Regex signalName = new("^[a-zA-Z](?:[a-zA-Z0-9_]*|[a-zA-Z0-9-]*)\\z");

        // as GLib's g_param_spec_is_valid_name()
        static readonly Regex propertyName = new("^[A-Za-z][A-Za-z0-9_-]*\\z");

        // (GISharp's [GType], [GProperty], [GSignal] and Object are found by
        // their names, as GTypeModel finds them for GTypeClassGenerator too;
        // the other types here by their symbols, and the symbols of GType
        // and Object only tell whether the compilation references GISharp,
        // and GType's the assembly of GISharp.Runtime, as
        // GetTypeByMetadataName() finds them: of the compilation itself if
        // it has a class of the same name)
        sealed class Context(Compilation compilation)
        {
            public readonly INamedTypeSymbol? DefaultValue = compilation.GetTypeByMetadataName(
                "System.ComponentModel.DefaultValueAttribute"
            );

            // (from a subclass)
            public bool IsAccessible(ISymbol symbol, INamedTypeSymbol within) =>
                compilation.IsSymbolAccessibleWithin(symbol, within);

            // (of a tree of the compilation, to follow a constructor's
            // initializer in any; none of one in another assembly)
            public SemanticModel? ModelOf(SyntaxTree tree) =>
                compilation.ContainsSyntaxTree(tree)
                    ? models.GetOrAdd(tree, x => compilation.GetSemanticModel(x))
                    : null;

            readonly ConcurrentDictionary<SyntaxTree, SemanticModel> models = new();

            public readonly INamedTypeSymbol? Object = compilation.GetTypeByMetadataName(
                "GISharp.Lib.GObject.Object"
            );
            public readonly INamedTypeSymbol? GType = compilation.GetTypeByMetadataName(
                "GISharp.Runtime.GTypeAttribute"
            );
            public readonly INamedTypeSymbol? GInterfaceImplementation =
                compilation.GetTypeByMetadataName(
                    "GISharp.Runtime.GInterfaceImplementationAttribute"
                );

            // the types with [GType] defined in C#, by their GType name
            public readonly ConcurrentDictionary<
                string,
                ConcurrentBag<(INamedTypeSymbol Type, Location Location)>
            > Names = new();

            public static AttributeData? Attribute(
                ISymbol symbol,
                INamedTypeSymbol? attributeClass
            ) =>
                attributeClass is null
                    ? null
                    : symbol
                        .GetAttributes()
                        .FirstOrDefault(x =>
                            SymbolEqualityComparer.Default.Equals(x.AttributeClass, attributeClass)
                        );

            public static bool IsObjectConstructor(IMethodSymbol constructor) =>
                constructor.Parameters.Length == 0
                && GTypeModel.IsObjectType(constructor.ContainingType);
        }

        public override void Initialize(AnalysisContext context)
        {
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.EnableConcurrentExecution();
            context.RegisterCompilationStartAction(static start =>
            {
                var c = new Context(start.Compilation);
                if (c.Object is null || c.GType is null)
                {
                    // (GISharp is not referenced)
                    return;
                }
                start.RegisterSymbolAction(ctx => AnalyzeType(ctx, c), SymbolKind.NamedType);
                start.RegisterOperationAction(
                    ctx => AnalyzeConstructor(ctx, c),
                    OperationKind.ConstructorBody
                );
                start.RegisterOperationAction(
                    ctx => AnalyzeInitializer(ctx, c),
                    OperationKind.PropertyInitializer
                );
                start.RegisterOperationBlockAction(ctx => AnalyzeChainUp(ctx, c));
                start.RegisterSymbolAction(AnalyzePropertyDispatch, SymbolKind.Method);
                start.RegisterSymbolAction(AnalyzeReplacedSignal, SymbolKind.Event);
                start.RegisterCompilationEndAction(ctx => ReportDuplicateNames(ctx, c));
            });
        }

        static void AnalyzeType(SymbolAnalysisContext ctx, Context c)
        {
            var type = (INamedTypeSymbol)ctx.Symbol;
            var attribute = GTypeModel.AttributeOf(type, GTypeModel.GTypeAttribute);
            if (attribute is null)
            {
                if (type.TypeKind != TypeKind.Class || !GTypeModel.IsObject(type))
                {
                    return;
                }
                // (a subclass of a class defined in C#, which the runtime
                // registers by its own [GType] only: the rest is moot)
                if (GTypeModel.CSharpGTypeParent(type) is INamedTypeSymbol parent)
                {
                    ctx.ReportDiagnostic(
                        Diagnostic.Create(
                            GTypeClassGenerator.IsGeneric(type)
                                ? NoGTypeInheritedGeneric
                                : NoGTypeInherited,
                            type.Locations[0],
                            type.Name,
                            parent.Name
                        )
                    );
                    return;
                }
                // (members to register, or the constructor that the compiler
                // declares, or a primary constructor, by an implicit base() to
                // Object(), which refuses a subclass, or to one that creates
                // an object, which Object(PropertyValues) refuses)
                if (
                    NeedsGType(type, c, ctx.CancellationToken)
                    || ImplicitBaseConstructor(type, c) is IMethodSymbol target
                        && (CreatesObject(target, c) || Context.IsObjectConstructor(target))
                )
                {
                    ctx.ReportDiagnostic(Diagnostic.Create(NoGType, type.Locations[0], type.Name));
                }
                // (of no model: its members of another shape, or that
                // implement interfaces' properties that GI1212 rejects,
                // which NeedsGType() doesn't count, get their own error,
                // as of a class with [GType])
                foreach (var member in type.GetMembers())
                {
                    if (
                        member is IPropertySymbol { IsOverride: false } property
                        && GTypeModel.GPropertyOf(property) is not null
                        && GPropertyModel.Of(property) is GPropertyModel p
                    )
                    {
                        if (
                            !ReportPropertyShape(ctx, p)
                            && InterfacesDiagnostic(p) is Diagnostic interfaces
                        )
                        {
                            ctx.ReportDiagnostic(interfaces);
                        }
                    }
                    else if (
                        member is IEventSymbol @event
                        && !GTypeModel.IsSignalOfParent(@event)
                        && GSignalModel.Of(@event) is GSignalModel signal
                        && !IsSignalShape(signal, ctx.CancellationToken)
                    )
                    {
                        ctx.ReportDiagnostic(
                            Diagnostic.Create(SignalEvent, @event.Locations[0], @event.Name)
                        );
                    }
                }
                return;
            }
            if (GTypeModel.IsProxy(attribute))
            {
                return;
            }

            var location = attribute
                .ApplicationSyntaxReference?.GetSyntax(ctx.CancellationToken)
                .GetLocation()
                ?? type.Locations[0];
            // (GI1104 checks the name of a type that the runtime registers,
            // below: an enum of int or uint, or a class of a model, by the
            // model's)
            var validName = false;
            // (an enum in a generic type, GI1113; of its name in [GType]
            // checked too (GI1103, GI1104), which moving it out doesn't fix)
            var generic = type.TypeKind == TypeKind.Enum ? GenericContainerOf(type) : null;
            if (generic is not null)
            {
                ctx.ReportDiagnostic(
                    Diagnostic.Create(
                        EnumInGeneric,
                        type.Locations[0],
                        type.Name,
                        generic.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)
                    )
                );
            }
            // (without a name in [GType], of a file-local type or one in a
            // file-local type,
            // by the name that C# gives it: of a class, GI1001's, which says
            // to remove 'file'; of a type that isn't an enum, GI1108's; of an
            // enum, a name of its own, which works where removing 'file' may
            // not, of a name of another type, or not valid)
            // (not of one in a generic type, whose GI1113 says to move it
            // out, of which C# gives it another name; nor its GTypeName,
            // null of no name in [GType])
            if (
                generic is null
                && attribute.ConstructorArguments.FirstOrDefault().Value is not string
                && FileLocalOf(type) is not null
            )
            {
                if (type.TypeKind == TypeKind.Enum)
                {
                    ctx.ReportDiagnostic(
                        Diagnostic.Create(
                            InvalidGTypeNameFileLocal,
                            location,
                            GTypeModel.RuntimeGTypeName(type),
                            type.Name,
                            "give [GType] a name of its own, unique in the program (of at least 3 characters, of A-Z, a-z, 0-9, '_', '-' and '+', starting with a letter or '_')"
                        )
                    );
                }
            }
            else if (GTypeModel.GTypeName(type, attribute) is string name)
            {
                if (!gtypeName.IsMatch(name))
                {
                    ctx.ReportDiagnostic(
                        Diagnostic.Create(InvalidGTypeName, location, name, type.Name)
                    );
                }
                else
                {
                    validName = true;
                }
            }

            if (type.TypeKind == TypeKind.Enum)
            {
                var underlying = type.EnumUnderlyingType;
                if (
                    underlying?.SpecialType
                    is not (SpecialType.System_Int32 or SpecialType.System_UInt32)
                )
                {
                    ctx.ReportDiagnostic(
                        Diagnostic.Create(
                            EnumType,
                            type.Locations[0],
                            type.Name,
                            underlying?.ToDisplayString()
                        )
                    );
                }
                else if (validName)
                {
                    c.Names.GetOrAdd(GTypeModel.GTypeName(type, attribute)!, _ => new())
                        .Add((type, location));
                }
                return;
            }

            if (type.TypeKind != TypeKind.Class || !GTypeModel.IsObject(type))
            {
                ctx.ReportDiagnostic(Diagnostic.Create(NotObject, type.Locations[0], type.Name));
                return;
            }

            AnalyzeVirtualMethods(ctx, type);

            // (registering the class registers its parent, by its own
            // [GType], or a parent's that it inherits, or, of a generic class
            // without [GType] of a proxy, by the proxy's GType)
            for (
                var t = type.BaseType;
                t is not null && !GTypeModel.IsObjectType(t);
                t = t.BaseType
            )
            {
                if (
                    GTypeModel.AttributeOf(t, GTypeModel.GTypeAttribute) is null
                    && GTypeModel.InheritedGType(t) is null
                    && !IsGenericOfProxy(t, c)
                )
                {
                    ctx.ReportDiagnostic(
                        Diagnostic.Create(ParentNoGType, type.Locations[0], type.Name, t.Name)
                    );
                    break;
                }
            }

            AnalyzeInterfaces(ctx, c, type);
            AnalyzePrerequisites(ctx, type);
            AnalyzeImplicitConstructor(ctx, c, type);
            // (of a class registered in C#, a subclass of Object)
            var model = GTypeModel.Of(type)!;
            // (also of a class that the runtime doesn't register for an
            // error above, e.g. GI1106 or GI1109, which fixing it registers)
            if (validName)
            {
                c.Names.GetOrAdd(model.Name!, _ => new()).Add((type, location));
            }
            AnalyzeProperties(ctx, c, model);
            AnalyzeEvents(ctx, c, model);
        }

        // (a subclass of Object without [GType] with members to register,
        // not overrides, which are used by the object's type, nor members of
        // another shape, which get their own error (GI1201, GI1206), nor
        // implementations of interfaces' properties that GI1212 rejects;
        // AnalyzeConstructor() reports one whose constructor creates an
        // object of its GType)
        static bool NeedsGType(
            INamedTypeSymbol type,
            Context c,
            System.Threading.CancellationToken cancellationToken
        ) =>
            type.GetMembers()
                .Any(x =>
                    x switch
                    {
                        IPropertySymbol p => !p.IsOverride
                            && GTypeModel.GPropertyOf(p) is not null
                            && GPropertyModel.Of(p)
                                is { IsInstance: true, IsRegistered: true } model
                            && InterfacesDiagnostic(model) is null,
                        IEventSymbol e => !GTypeModel.IsSignalOfParent(e)
                            && GSignalModel.Of(e) is GSignalModel signal
                            && IsSignalShape(signal, cancellationToken),
                        _ => false,
                    }
                );

        // (the outermost generic type that a type is in, out of which it
        // is in none)
        static INamedTypeSymbol? GenericContainerOf(INamedTypeSymbol type)
        {
            INamedTypeSymbol? generic = null;
            for (var t = type.ContainingType; t is not null; t = t.ContainingType)
            {
                if (t.TypeParameters.Length > 0)
                {
                    generic = t.OriginalDefinition;
                }
            }
            return generic;
        }

        // (the type, or one that it is in, that is file-local)
        static INamedTypeSymbol? FileLocalOf(INamedTypeSymbol type)
        {
            for (INamedTypeSymbol? t = type; t is not null; t = t.ContainingType)
            {
                if (t.IsFileLocal)
                {
                    return t;
                }
            }
            return null;
        }

        // GI1201 of a [GProperty] of another shape than a public instance
        // property that is not an indexer, or an explicit implementation of
        // an interface's property (one diagnostic, of the first of static,
        // an indexer, not public); whether it reported one
        static bool ReportPropertyShape(SymbolAnalysisContext ctx, GPropertyModel p)
        {
            var property = p.Symbol;
            var what =
                !p.IsInstance ? (property.IsStatic ? "static" : "an indexer")
                : !p.IsRegistered ? "not public"
                : null;
            if (what is null)
            {
                return false;
            }
            ctx.ReportDiagnostic(
                Diagnostic.Create(PropertyShape, property.Locations[0], property.Name, what)
            );
            return true;
        }

        // (GI1206: a public field-like instance event, with a field of its
        // name, which the signal's closure gets: not partial, whose
        // implementation has accessors)
        internal static bool IsSignalShape(
            GSignalModel signal,
            System.Threading.CancellationToken cancellationToken
        )
        {
            var @event = signal.Symbol;
            return signal.IsRegistered
                && !@event.IsStatic
                && !@event.IsAbstract
                // (C# reads an extern event only by += and -=: it has no field)
                && !@event.IsExtern
                && @event.DeclaringSyntaxReferences.Any(x =>
                    x.GetSyntax(cancellationToken)
                        is VariableDeclaratorSyntax
                        {
                            Parent.Parent: EventFieldDeclarationSyntax declaration,
                        }
                    && !declaration.Modifiers.Any(m => m.ValueText == "partial")
                );
        }

        // (a generic class without [GType] of a proxy, or one nested in a
        // generic class, a generic type to the runtime, which takes the
        // GType of its parent's _GType, as TypeExtensions.Register(); not of
        // a parent without [GType], which has no _GType of its own)
        static bool IsGenericOfProxy(INamedTypeSymbol type, Context c) =>
            GTypeModel.AttributeOf(type, GTypeModel.GTypeAttribute) is null
            && GTypeClassGenerator.IsGeneric(type)
            && type.BaseType is INamedTypeSymbol parent
            && IsProxyClass(parent, c);

        // (with [GType] of its own, for an unmanaged type)
        static bool IsProxyClass(INamedTypeSymbol type, Context c) =>
            GTypeModel.AttributeOf(type, GTypeModel.GTypeAttribute) is AttributeData attribute
            && GTypeModel.IsProxy(attribute);

        // whether the runtime can register the GType of a class registered in
        // C# (of some type arguments, of a generic one), and so of its
        // parents, which TypeExtensions.Register() registers first: by the
        // name that GetGTypeName() gives it, which GType.AssertGTypeName()
        // checks (e.g. a comma, as of two type arguments or more, is
        // rejected), up to a proxy or Object, or a generic class without
        // [GType] of a proxy, which the runtime maps to the proxy's GType
        // (not another parent without [GType] that is not registered by one
        // that it inherits: GI1109); not by the other reasons that it
        // can't, which other rules report (e.g. a name of GLib's, GI1104);
        // byTypeArguments: only by what its type arguments put in a name not
        // given by [GType], a ',', '*' or '(' (as of two type arguments or
        // more), which no name of a class has (not by a parent that isn't
        // registered, GI1109, nor by another name that isn't valid, as of a
        // class, renamed to fix it)
        static bool CanRegister(INamedTypeSymbol type, Context c, bool byTypeArguments = false)
        {
            for (INamedTypeSymbol? t = type; t is not null; t = t.BaseType)
            {
                if (!GTypeModel.IsRegisteredInCSharp(t))
                {
                    if (GTypeModel.IsObjectType(t) || IsProxyClass(t, c) || IsGenericOfProxy(t, c))
                    {
                        return true;
                    }
                    if (byTypeArguments)
                    {
                        // (past it, GI1109: adding [GType] to it doesn't
                        // register a parent of it)
                        continue;
                    }
                    return false;
                }
                var explicitName =
                    GTypeModel
                        .AttributeOf(t, GTypeModel.GTypeAttribute)
                        ?.ConstructorArguments.FirstOrDefault()
                        .Value as string;
                var name = explicitName ?? GTypeModel.RuntimeGTypeName(t);
                if (
                    byTypeArguments
                        ? explicitName is null && name.IndexOfAny([',', '*', '(']) >= 0
                        : !gtypeName.IsMatch(name)
                )
                {
                    return false;
                }
            }
            return true;
        }

        // the overrides of virtual methods of bindings, and the
        // implementations of those of GType interfaces, that the generated
        // class init installs by the marshal class of the [GVirtualMethod]
        // (GTypeClassGenerator.AppendClassInit()): of none, GLib never calls
        // them
        static void AnalyzeVirtualMethods(SymbolAnalysisContext ctx, INamedTypeSymbol type)
        {
            // (once per method: one can override a virtual method and
            // implement an interface's, or implement several interfaces')
            var reported = new HashSet<IMethodSymbol>(SymbolEqualityComparer.Default);
            foreach (var method in type.GetMembers().OfType<IMethodSymbol>())
            {
                if (!method.IsOverride || method.IsStatic)
                {
                    continue;
                }
                var root = method;
                while (root.OverriddenMethod is IMethodSymbol overridden)
                {
                    root = overridden;
                }
                Report(method, root, "overrides");
            }
            foreach (var iface in type.AllInterfaces)
            {
                foreach (var member in iface.GetMembers().OfType<IMethodSymbol>())
                {
                    if (
                        type.FindImplementationForInterfaceMember(member) is IMethodSymbol method
                        && SymbolEqualityComparer.Default.Equals(method.ContainingType, type)
                    )
                    {
                        Report(method, member, "implements");
                    }
                }
            }

            void Report(IMethodSymbol method, IMethodSymbol virtualMethod, string how)
            {
                if (
                    GTypeModel.AttributeOf(virtualMethod, "GISharp.Runtime.GVirtualMethodAttribute")
                        is AttributeData attribute
                    && !attribute.NamedArguments.Any(x =>
                        x.Key == "Marshal" && x.Value.Value is not null
                    )
                    && reported.Add(method)
                )
                {
                    ctx.ReportDiagnostic(
                        Diagnostic.Create(
                            NoMarshal,
                            method.Locations[0],
                            type.Name,
                            $"{virtualMethod.ContainingType.Name}.{virtualMethod.Name}",
                            virtualMethod.ContainingType.ToDisplayString(),
                            how
                        )
                    );
                }
            }
        }

        // (GI1106: the generated registration throws, see
        // GTypeClassGenerator.InterfacesToAdd())
        static void AnalyzeInterfaces(SymbolAnalysisContext ctx, Context c, INamedTypeSymbol type)
        {
            foreach (var iface in type.AllInterfaces)
            {
                if (
                    Context
                        .Attribute(iface.OriginalDefinition, c.GInterfaceImplementation)
                        ?.ConstructorArguments.FirstOrDefault()
                        .Value
                    is not INamedTypeSymbol implementation
                )
                {
                    continue;
                }
                if (Implements(type, implementation) || IsInherited(type, iface, implementation))
                {
                    continue;
                }
                ctx.ReportDiagnostic(
                    Diagnostic.Create(
                        NoImplementationInterface,
                        type.Locations[0],
                        type.Name,
                        iface.ToDisplayString(),
                        implementation.ToDisplayString()
                    )
                );
            }
        }

        // (GI1112: the generated registration of an interface of which the
        // class isn't a subclass of the prerequisite, the T of its
        // GInterface<T>, throws, ObjectClass.AddManagedInterface()'s, as
        // g_type_add_interface_static() would refuse it; the
        // interface prerequisites are its C# base interfaces, which the
        // compiler checks)
        static void AnalyzePrerequisites(SymbolAnalysisContext ctx, INamedTypeSymbol type)
        {
            if (GTypeClassGenerator.IsGeneric(type))
            {
                // (GI1005: never registered)
                return;
            }
            // (one of each prerequisite, naming each interface that the
            // class declares that needs it, as it names it, e.g. its
            // implementation interface, also one that another one implements
            // too: the runtime adds the GType interface once, so dropping
            // only one may leave it, or GI1106)
            var byPrerequisite = new Dictionary<INamedTypeSymbol, List<INamedTypeSymbol>>(
                SymbolEqualityComparer.Default
            );
            foreach (var declared in type.Interfaces)
            {
                var prerequisites = declared
                    .AllInterfaces.Prepend(declared)
                    .Where(iface =>
                        // (the runtime adds only an interface with [GType],
                        // as GTypeClassGenerator.InterfacesToAdd(), of a
                        // binding: one of C# is GI1108's)
                        GTypeModel.AttributeOf(iface.OriginalDefinition, GTypeModel.GTypeAttribute)
                            is AttributeData attribute
                        && GTypeModel.IsProxy(attribute)
                        // (the parent's rule)
                        && !(type.BaseType is not null && Implements(type.BaseType, iface))
                    )
                    .SelectMany(iface => iface.Interfaces)
                    .Where(x =>
                        x.OriginalDefinition.ToDisplayString()
                        == "GISharp.Lib.GObject.GInterface<T>"
                    )
                    .Select(x => x.TypeArguments[0])
                    .OfType<INamedTypeSymbol>()
                    .Where(x => !IsSubclass(type, x))
                    .Distinct<INamedTypeSymbol>(SymbolEqualityComparer.Default);
                foreach (var prerequisite in prerequisites)
                {
                    if (!byPrerequisite.TryGetValue(prerequisite, out var interfaces))
                    {
                        byPrerequisite.Add(prerequisite, interfaces = []);
                    }
                    interfaces.Add(declared);
                }
            }
            foreach (var entry in byPrerequisite)
            {
                var names = ListOf(entry.Value.Select(x => $"'{x.ToDisplayString()}'").ToList());
                ctx.ReportDiagnostic(
                    Diagnostic.Create(
                        NoPrerequisite,
                        type.Locations[0],
                        type.Name,
                        names,
                        entry.Key.ToDisplayString(),
                        entry.Value.Count == 1
                            ? $"don't implement {names}"
                            : $"implement none of {names}"
                    )
                );
            }
        }

        // ('a', 'a and b', 'a, b and c')
        static string ListOf(List<string> items) =>
            items.Count < 2
                ? string.Join("", items)
                : string.Join(", ", items.Take(items.Count - 1)) + " and " + items[items.Count - 1];

        static bool IsSubclass(INamedTypeSymbol type, INamedTypeSymbol parent)
        {
            for (ITypeSymbol? t = type; t is not null; t = t.BaseType)
            {
                if (
                    SymbolEqualityComparer.Default.Equals(
                        t.OriginalDefinition,
                        parent.OriginalDefinition
                    )
                )
                {
                    return true;
                }
            }
            return false;
        }

        static bool Implements(INamedTypeSymbol type, INamedTypeSymbol iface) =>
            type.AllInterfaces.Any(x =>
                SymbolEqualityComparer.Default.Equals(
                    x.OriginalDefinition,
                    iface.OriginalDefinition
                )
            );

        // (as GTypeClassGenerator.IsInherited(): implemented by the parent class,
        // and not again by the class itself)
        static bool IsInherited(
            INamedTypeSymbol type,
            INamedTypeSymbol iface,
            INamedTypeSymbol implementation
        ) =>
            type.BaseType is INamedTypeSymbol baseType
            && Implements(baseType, iface)
            && !ImplementsItself(type, iface)
            && !(Implements(type, implementation) && ImplementsItself(type, implementation));

        static bool ImplementsItself(INamedTypeSymbol type, INamedTypeSymbol iface)
        {
            var actual = type.AllInterfaces.FirstOrDefault(x =>
                SymbolEqualityComparer.Default.Equals(
                    x.OriginalDefinition,
                    iface.OriginalDefinition
                )
            );
            // (as Type.GetInterfaceMap(), whose target of a member is the
            // class's own override of a parent's implementation)
            return actual is not null
                && actual
                    .GetMembers()
                    .OfType<IMethodSymbol>()
                    .Any(m =>
                        type.FindImplementationForInterfaceMember(m) is IMethodSymbol implementation
                        && (
                            SymbolEqualityComparer.Default.Equals(
                                implementation.ContainingType,
                                type
                            ) || IsOverriddenIn(type, implementation)
                        )
                    );
        }

        // (by a method, or an accessor, of the class itself)
        static bool IsOverriddenIn(INamedTypeSymbol type, IMethodSymbol method) =>
            type.GetMembers(method.Name)
                .OfType<IMethodSymbol>()
                .Any(m =>
                {
                    for (var o = m.OverriddenMethod; o is not null; o = o.OverriddenMethod)
                    {
                        if (
                            SymbolEqualityComparer.Default.Equals(
                                o.OriginalDefinition,
                                method.OriginalDefinition
                            )
                        )
                        {
                            return true;
                        }
                    }
                    return false;
                });

        // the constructor of the parent that the class's constructor chains
        // to by an implicit base(): the one that the compiler declares for a
        // class that declares none (not partial: GI1001), or the generator in
        // its place (GI1003), or a primary constructor with no arguments for
        // the parent (GI1004)
        static IMethodSymbol? ImplicitBaseConstructor(INamedTypeSymbol type, Context c)
        {
            var implicitBase = type.InstanceConstructors.Any(x =>
                x.IsImplicitlyDeclared
                || x.Parameters.Length == 0
                    && x.DeclaringSyntaxReferences.Length > 0
                    && x.DeclaringSyntaxReferences.All(r =>
                        r.SyntaxTree.FilePath.EndsWith(
                            ".GType.g.cs",
                            System.StringComparison.Ordinal
                        )
                        && r.GetSyntax()
                            is ConstructorDeclarationSyntax
                            {
                                Initializer:
                                {
                                    ThisOrBaseKeyword.ValueText: "base",
                                    ArgumentList.Arguments.Count: 0,
                                },
                            }
                    )
                || x.DeclaringSyntaxReferences.Any(r =>
                    r.GetSyntax() is TypeDeclarationSyntax { BaseList: var baseList }
                    && baseList?.Types.FirstOrDefault() is not PrimaryConstructorBaseTypeSyntax
                )
            );
            return implicitBase ? ParameterlessConstructor(type, c) : null;
        }

        // (whether a parent's constructor wraps the handle that it is passed:
        // the one for a handle, or one that takes a handle and more,
        // (IntPtr, Transfer, ...), that chains to one that does with a
        // handle, followed in the compilation, else taken to;
        // it gets GI1102 of its own, of a class registered in C#)
        static bool WrapsHandle(
            IMethodSymbol constructor,
            Context c,
            System.Threading.CancellationToken cancellationToken,
            int depth = 0
        ) =>
            GTypeClassGenerator.IsHandleConstructor(constructor)
            || TakesHandleAndMore(constructor)
                && (
                    depth > 16
                    // (a chain that passes no handle wraps none, to its own
                    // constructor for a handle too)
                    || ChainedParentConstructor(constructor, c, cancellationToken, out var noHandle)
                        is var next
                        && !noHandle
                        && (next is null || WrapsHandle(next, c, cancellationToken, depth + 1))
                );

        // (whether the parent has a constructor that wraps a handle that
        // the class can chain to)
        static bool HasParentHandleConstructor(
            INamedTypeSymbol type,
            Context c,
            System.Threading.CancellationToken cancellationToken
        ) => ParentWrappingConstructor(type, c, cancellationToken) is not null;

        // (the parent's constructor that wraps a handle that the class can
        // chain to: the one for a handle, or else one that takes a handle and
        // more that wraps it, of default values first)
        static IMethodSymbol? ParentWrappingConstructor(
            INamedTypeSymbol type,
            Context c,
            System.Threading.CancellationToken cancellationToken
        ) =>
            type
                .BaseType?.InstanceConstructors.Where(x =>
                    c.IsAccessible(x, type)
                    && (
                        GTypeClassGenerator.IsHandleConstructor(x)
                        || TakesHandleAndMore(x) && WrapsHandle(x, c, cancellationToken)
                    )
                )
                .OrderBy(x =>
                    GTypeClassGenerator.IsHandleConstructor(x) ? 0
                    : OfDefaultValues(x) ? 1
                    : 2
                )
                .FirstOrDefault();

        // (whether base(handle, ownership) can call it: its parameters after
        // the handle and ownership have default values)
        static bool OfDefaultValues(IMethodSymbol constructor) =>
            constructor.Parameters.Skip(2).All(p => p.IsOptional || p.IsParams);

        static bool TakesHandleAndMore(IMethodSymbol constructor) =>
            constructor.Parameters.Length > 2
            && constructor.Parameters[0].Type.SpecialType == SpecialType.System_IntPtr
            && constructor.Parameters[1].Type.ToDisplayString() == "GISharp.Runtime.Transfer";

        // (whether its primary constructor is the one for a handle)
        static bool IsPrimaryHandleConstructor(INamedTypeSymbol type) =>
            type.InstanceConstructors.FirstOrDefault(x =>
                x.DeclaringSyntaxReferences.Any(r => r.GetSyntax() is TypeDeclarationSyntax)
            )
                is IMethodSymbol primary
            && GTypeClassGenerator.IsHandleConstructor(primary);

        // (of its parent, that base() calls)
        static IMethodSymbol? ParameterlessConstructor(INamedTypeSymbol type, Context c) =>
            CallableWithoutArguments(
                type.BaseType?.InstanceConstructors.Where(x => c.IsAccessible(x, type))
            );

        // (of constructors, the one that C# calls without arguments: of
        // those of the highest [OverloadResolutionPriority], one without
        // parameters, or else one whose parameters all have default values,
        // or else one with a params array, in its expanded form, of no
        // default values first)
        static IMethodSymbol? CallableWithoutArguments(IEnumerable<IMethodSymbol>? constructors)
        {
            var callable = constructors
                ?.Where(x => x.Parameters.All(p => p.IsOptional || p.IsParams))
                .ToList();
            if (callable is null || callable.Count == 0)
            {
                return null;
            }
            var priority = callable.Max(Priority);
            return callable
                .Where(x => Priority(x) == priority)
                .OrderBy(x =>
                    x.Parameters.Length == 0 ? 0
                    : x.Parameters.All(p => p.IsOptional) ? 1
                    : x.Parameters.All(p => p.IsParams) ? 2
                    : 3
                )
                .FirstOrDefault();

            static int Priority(IMethodSymbol constructor) =>
                constructor
                    .GetAttributes()
                    .FirstOrDefault(x =>
                        x.AttributeClass?.ToDisplayString()
                        == "System.Runtime.CompilerServices.OverloadResolutionPriorityAttribute"
                    )
                    ?.ConstructorArguments.FirstOrDefault()
                    .Value
                    is int x
                    ? x
                    : 0;
        }

        static void AnalyzeImplicitConstructor(
            SymbolAnalysisContext ctx,
            Context c,
            INamedTypeSymbol type
        )
        {
            // (also of a class that isn't partial, with GI1001: making it
            // partial doesn't fix it if no constructors are generated for it,
            // e.g. for a primary constructor, or for a generic class)
            if (
                GTypeClassGenerator.GeneratesConstructors(type)
                || GTypeClassGenerator.ReportsLanguageVersion(type)
            )
            {
                return;
            }
            var target = ImplicitBaseConstructor(type, c);
            if (target is null)
            {
                return;
            }
            // (a primary constructor for a handle, whose base() passes no
            // handle: the other constructors chain to it)
            if (
                IsPrimaryHandleConstructor(type)
                && HasParentHandleConstructor(type, c, ctx.CancellationToken)
            )
            {
                ReportNotWrapping(
                    ctx.ReportDiagnostic,
                    c,
                    type.Locations[0],
                    type,
                    target,
                    ctx.CancellationToken
                );
                return;
            }
            if (GTypeClassGenerator.IsHandleConstructor(target))
            {
                // (only a subclass calls the implicit or primary constructor of an
                // abstract class)
                ReportWrapping(
                    ctx.ReportDiagnostic,
                    c,
                    type.Locations[0],
                    type,
                    target,
                    needsGType: false
                );
            }
            else if (!CreatesObject(target, c))
            {
                ctx.ReportDiagnostic(
                    Diagnostic.Create(
                        WrongBaseConstructor,
                        type.Locations[0],
                        type.Name,
                        target.ToDisplayString()
                    )
                );
            }
        }

        // GI1102 of a constructor for a handle that doesn't chain to the
        // parent's, with its handle (whatever its access: one that GLib
        // doesn't call, by C#, wraps no handle either); none of a class
        // whose GType can't be registered by its type arguments, of which
        // GLib makes no proxies
        static void ReportNotWrapping(
            System.Action<Diagnostic> report,
            Context c,
            Location location,
            INamedTypeSymbol type,
            IMethodSymbol target,
            System.Threading.CancellationToken cancellationToken
        )
        {
            if (!CanRegister(type, c, byTypeArguments: true))
            {
                return;
            }
            // (to the parent's that wraps a handle: by base(handle,
            // ownership), or by its name, of more parameters without default
            // values)
            var wrapping = ParentWrappingConstructor(type, c, cancellationToken);
            var chain =
                wrapping is null
                || GTypeClassGenerator.IsHandleConstructor(wrapping)
                || OfDefaultValues(wrapping)
                    ? "chain to base(handle, ownership)"
                    : $"chain to '{wrapping.ToDisplayString()}' with its handle, as base(handle, ownership, ...)";
            // (of a class with a primary constructor, which every other
            // constructor must call, by this(), not base(): to it, if it
            // wraps a handle, else none)
            var primary = type.InstanceConstructors.FirstOrDefault(x =>
                !GTypeClassGenerator.IsHandleConstructor(x)
                && x.DeclaringSyntaxReferences.Any(r => r.GetSyntax() is TypeDeclarationSyntax)
            );
            report(
                Diagnostic.Create(
                    HandleConstructorNotWrapping,
                    location,
                    type.Name,
                    target.ToDisplayString(),
                    primary is null ? chain
                        : TakesHandleAndMore(primary) && WrapsHandle(primary, c, cancellationToken)
                            ? "chain to the primary constructor with its handle, as this(handle, ownership, ...)"
                        : $"declare no primary constructor, which every other constructor must call, and {chain}"
                )
            );
        }

        // GI1102 of a constructor that chains to one for a handle, with the
        // advice to create an object: by base(PropertyValues), which refuses
        // a class without [GType] of its own unless only a subclass calls the
        // constructor; none of a class whose GType can't be registered by
        // its type arguments, of which GLib makes no proxies
        static void ReportWrapping(
            System.Action<Diagnostic> report,
            Context c,
            Location location,
            INamedTypeSymbol type,
            IMethodSymbol target,
            bool needsGType
        )
        {
            if (!CanRegister(type, c, byTypeArguments: true))
            {
                return;
            }
            report(
                Diagnostic.Create(
                    WrappingConstructor,
                    location,
                    type.Name,
                    target.ToDisplayString(),
                    needsGType
                        ? "add [GType] and chain to base(PropertyValues), as base(PropertyValues.Empty),"
                        : "chain to base(PropertyValues), as base(PropertyValues.Empty),"
                )
            );
        }

        static void AnalyzeConstructor(OperationAnalysisContext ctx, Context c)
        {
            if (
                ctx.ContainingSymbol
                    is not IMethodSymbol
                    {
                        MethodKind: MethodKind.Constructor,
                        ContainingType: INamedTypeSymbol type,
                    } constructor
                || type.TypeKind != TypeKind.Class
                || !GTypeModel.IsObject(type)
            )
            {
                return;
            }
            var attribute = GTypeModel.AttributeOf(type, GTypeModel.GTypeAttribute);
            if (
                attribute is not null && GTypeModel.IsProxy(attribute)
                // (GI1101 of the class)
                || GTypeModel.CSharpGTypeParent(type) is not null
            )
            {
                return;
            }
            // (GI1007 first: its fix decides the constructors)
            if (GTypeClassGenerator.ReportsLanguageVersion(type))
            {
                return;
            }
            var body = (IConstructorBodyOperation)ctx.Operation;
            if (attribute is not null && GTypeClassGenerator.GeneratesConstructors(type))
            {
                AnalyzeOwnConstructor(ctx, c, type, constructor, body);
                return;
            }
            IMethodSymbol? target;
            Location location;
            // (of a base() that passes no handle: to a parent's constructor
            // for a handle with a default value of it, implicitly or not)
            bool defaultArguments;
            // (of a this() that passes no handle to one that takes one)
            var defaultHandle = false;
            if (
                body.Initializer is IExpressionStatementOperation
                {
                    Operation: IInvocationOperation invocation
                }
            )
            {
                target = invocation.TargetMethod;
                defaultArguments = invocation.Arguments.Any(x =>
                    x.ArgumentKind == ArgumentKind.DefaultValue && x.Parameter?.Ordinal == 0
                );
                defaultHandle = invocation.Arguments.Any(x =>
                    x.ArgumentKind == ArgumentKind.DefaultValue
                    && x.Parameter is { Ordinal: 0, Type.SpecialType: SpecialType.System_IntPtr }
                );
                location = invocation.IsImplicit
                    ? constructor.Locations[0]
                    : invocation.Syntax.GetLocation();
            }
            else if (
                body.Syntax is ConstructorDeclarationSyntax { Initializer: null }
                && type.BaseType is INamedTypeSymbol baseType
            )
            {
                // (an implicit base())
                target = ParameterlessConstructor(type, c);
                defaultArguments = true;
                location = constructor.Locations[0];
            }
            else
            {
                return;
            }
            if (target is null)
            {
                return;
            }
            var isHandleConstructor = GTypeClassGenerator.IsHandleConstructor(constructor);
            // (to the parent's constructor for a handle, with a handle, or
            // to one that takes a handle and more)
            var wraps = !defaultArguments && WrapsHandle(target, c, ctx.CancellationToken);
            // (none, of a class whose parent has no constructor for a handle
            // that it can chain to, which none can wrap: as before)
            var canWrap =
                isHandleConstructor && HasParentHandleConstructor(type, c, ctx.CancellationToken);
            if (SymbolEqualityComparer.Default.Equals(target.ContainingType, type))
            {
                // (this(): to its own constructor for a handle, from another
                // one, as to the parent's: it wraps a handle of an object of
                // the parent's GType, or none; also of a class registered by
                // a parent's [GType], whose proxies GLib makes by its own)
                if (
                    GTypeClassGenerator.IsHandleConstructor(target)
                    && !GTypeClassGenerator.IsHandleConstructor(constructor)
                    && (attribute is not null || GTypeModel.InheritedGType(type) is not null)
                )
                {
                    ReportWrapping(
                        ctx.ReportDiagnostic,
                        c,
                        location,
                        type,
                        target,
                        needsGType: attribute is null && NeedsOwnGType(type, constructor)
                    );
                }
                // (from its own for a handle, to another one that doesn't
                // chain to the parent's for a handle with a handle: it
                // creates an object, or none; followed in any tree of the
                // compilation, the generator's too; one that chains to the
                // parent's for a handle gets GI1102 of its own, the values of
                // its arguments not followed)
                else if (
                    isHandleConstructor
                    && !GTypeClassGenerator.IsHandleConstructor(target)
                    && (attribute is not null || GTypeModel.InheritedGType(type) is not null)
                    && canWrap
                    && ChainedParentConstructor(target, c, ctx.CancellationToken, out var noHandle)
                        is IMethodSymbol chained
                    // (or that passes it no handle, as base() to one for a
                    // handle with a default value of it, or this() to one of
                    // its own that takes a handle)
                    && (
                        defaultHandle || noHandle || !WrapsHandle(chained, c, ctx.CancellationToken)
                    )
                )
                {
                    ReportNotWrapping(
                        ctx.ReportDiagnostic,
                        c,
                        location,
                        type,
                        target,
                        ctx.CancellationToken
                    );
                }
                // (to a protected one, which creates an object of the class:
                // Object(PropertyValues) refuses a class without [GType] of
                // its own, AnalyzeConstructor() of the protected one doesn't)
                else if (
                    attribute is null
                    && !type.IsAbstract
                    && !IsSubclassOnly(constructor)
                    && IsSubclassOnly(target)
                    && !GTypeClassGenerator.IsHandleConstructor(target)
                    && GTypeModel.InheritedGType(type) is not null
                    && ChainedParentConstructor(target, c, ctx.CancellationToken, out _)
                        is IMethodSymbol next
                    && (CreatesObject(next, c) || Context.IsObjectConstructor(next))
                )
                {
                    ctx.ReportDiagnostic(Diagnostic.Create(NoGType, location, type.Name));
                }
                return;
            }
            if (
                attribute is null
                && GTypeModel.InheritedGType(type) is not null
                && isHandleConstructor
                && canWrap
            )
            {
                // (the one for a handle, of a class registered by a parent's
                // [GType], whose proxies GLib makes by it)
                if (!wraps)
                {
                    ReportNotWrapping(
                        ctx.ReportDiagnostic,
                        c,
                        location,
                        type,
                        target,
                        ctx.CancellationToken
                    );
                }
                return;
            }
            if (
                attribute is null
                && GTypeModel.InheritedGType(type) is not null
                && !isHandleConstructor
                && GTypeClassGenerator.IsHandleConstructor(target)
            )
            {
                // (to the parent's for a handle, of a class registered by a
                // parent's [GType], whose proxies GLib makes by its own)
                ReportWrapping(
                    ctx.ReportDiagnostic,
                    c,
                    location,
                    type,
                    target,
                    needsGType: NeedsOwnGType(type, constructor)
                );
                return;
            }
            if (attribute is null)
            {
                // (Object(PropertyValues) refuses a class without [GType] of
                // its own, unless it is registered by a parent's and only a
                // subclass calls the constructor (of an abstract class, or
                // protected), and Object() any subclass; one that only wraps a
                // handle is a proxy; AnalyzeType() reports one with members to
                // register)
                var inherited = GTypeModel.InheritedGType(type) is not null;
                var subclassOnly = type.IsAbstract || IsSubclassOnly(constructor);
                if (
                    (CreatesObject(target, c) || Context.IsObjectConstructor(target))
                    && !(inherited && subclassOnly && !Context.IsObjectConstructor(target))
                    && !(!inherited && NeedsGType(type, c, ctx.CancellationToken))
                )
                {
                    ctx.ReportDiagnostic(Diagnostic.Create(NoGType, location, type.Name));
                }
                return;
            }
            if (isHandleConstructor && canWrap)
            {
                if (!wraps)
                {
                    ReportNotWrapping(
                        ctx.ReportDiagnostic,
                        c,
                        location,
                        type,
                        target,
                        ctx.CancellationToken
                    );
                }
                return;
            }
            if (CreatesObject(target, c))
            {
                return;
            }
            // (to the parent's constructor for a handle from another one, as
            // one that takes a handle and more: it can't create an object,
            // and wraps a handle that it may not)
            if (GTypeClassGenerator.IsHandleConstructor(target))
            {
                ReportWrapping(ctx.ReportDiagnostic, c, location, type, target, needsGType: false);
            }
            else
            {
                ctx.ReportDiagnostic(
                    Diagnostic.Create(
                        WrongBaseConstructor,
                        location,
                        type.Name,
                        target.ToDisplayString()
                    )
                );
            }
        }

        // GI1102 of a constructor of a class whose constructors are
        // generated, that doesn't chain with this() to one of them (or to
        // another of its own, which gets GI1102 of its own), or chains to
        // the one for a handle (in the order of the decision table of
        // TestOwnConstructor)
        static void AnalyzeOwnConstructor(
            OperationAnalysisContext ctx,
            Context c,
            INamedTypeSymbol type,
            IMethodSymbol constructor,
            IConstructorBodyOperation body
        )
        {
            // (a generated one)
            if (constructor.DeclaringSyntaxReferences.All(x => GTypeClassGenerator.IsGenerated(x)))
            {
                return;
            }
            // (one of the parameters of one that the generator writes, which
            // it then doesn't: its signature as the generator writes it, and
            // what it is)
            var copy =
                !GTypeClassGenerator.IsByValue(constructor) ? default
                : constructor.Parameters.Length == 0
                    ? (
                        $"{type.Name}()",
                        "the constructor without parameters, which creates the object"
                    )
                : GTypeClassGenerator.IsHandleConstructor(constructor)
                    ? (
                        $"{type.Name}(IntPtr handle, Transfer ownership)",
                        $"the constructor for a handle, by which GLib makes the proxies of objects of '{type.Name}'"
                    )
                : GTypeClassGenerator.IsValuesConstructor(constructor) && !type.IsSealed
                    ? (
                        $"{type.Name}(PropertyValues properties)",
                        "the constructor with PropertyValues, by which subclasses create objects"
                    )
                : GTypeClassGenerator.IsStructConstructor(constructor)
                && !GTypeClassGenerator.HasOwnStruct(type)
                    ? (
                        $"{type.Name}(ConstructProperties properties)",
                        "the constructor with ConstructProperties, which creates the object"
                    )
                : default((string Signature, string What)?);
            if (copy is ({ } signature, { } what))
            {
                ctx.ReportDiagnostic(
                    Diagnostic.Create(
                        CopyOfGeneratedConstructor,
                        constructor.Locations[0],
                        signature,
                        what,
                        GTypeClassGenerator.IsHandleConstructor(constructor)
                            ? "put any code of it in member initializers, which run in it"
                            : $"put its code in an override of DoConstructed() that calls base.DoConstructed() first, which runs for each object of '{type.Name}' (also one that GLib creates), or in member initializers"
                    )
                );
                return;
            }
            IMethodSymbol? target = null;
            var location = constructor.Locations[0];
            if (
                body.Initializer is IExpressionStatementOperation
                {
                    Operation: IInvocationOperation invocation
                }
            )
            {
                target = invocation.TargetMethod;
                if (!invocation.IsImplicit)
                {
                    location = invocation.Syntax.GetLocation();
                }
            }
            else if (body.Syntax is not ConstructorDeclarationSyntax { Initializer: null })
            {
                return;
            }
            if (
                target is not null
                && SymbolEqualityComparer.Default.Equals(target.ContainingType, type)
            )
            {
                if (GTypeClassGenerator.IsHandleConstructor(target))
                {
                    ctx.ReportDiagnostic(
                        Diagnostic.Create(
                            ChainedToHandleConstructor,
                            location,
                            type.Name,
                            target.ToDisplayString()
                        )
                    );
                }
                return;
            }
            ctx.ReportDiagnostic(
                Diagnostic.Create(
                    NotChainedToGenerated,
                    location,
                    type.Name,
                    target?.ToDisplayString()
                        ?? ParameterlessConstructor(type, c)?.ToDisplayString()
                        ?? "base()"
                )
            );
        }

        // the constructor that a constructor's initializer chains to (of
        // the compilation's trees only), and whether it passes it no
        // handle: the default value of one, (IntPtr = 0, ...)
        static IMethodSymbol? ChainedConstructor(
            IMethodSymbol constructor,
            Context c,
            System.Threading.CancellationToken cancellationToken,
            out bool noHandle
        )
        {
            noHandle = false;
            // (of a partial constructor, the implementation has the initializer)
            var implementation = constructor.PartialImplementationPart ?? constructor;
            foreach (var reference in implementation.DeclaringSyntaxReferences)
            {
                var model = c.ModelOf(reference.SyntaxTree);
                if (
                    model is not null
                    // (or a primary constructor, of its type's declaration)
                    && reference.GetSyntax(cancellationToken)
                        is (
                                ConstructorDeclarationSyntax
                                or TypeDeclarationSyntax { ParameterList: not null }
                            )
                            and var syntax
                    && model.GetOperation(syntax, cancellationToken)
                        is IConstructorBodyOperation
                        {
                            Initializer: IExpressionStatementOperation
                            {
                                Operation: IInvocationOperation invocation
                            },
                        }
                )
                {
                    noHandle = invocation.Arguments.Any(x =>
                        x.ArgumentKind == ArgumentKind.DefaultValue
                        && x.Parameter
                            is { Ordinal: 0, Type.SpecialType: SpecialType.System_IntPtr }
                    );
                    return invocation.TargetMethod;
                }
                // (a primary constructor with an implicit base(): the
                // parent's that it can call without arguments)
                if (
                    model is not null
                    && reference.GetSyntax(cancellationToken)
                        is TypeDeclarationSyntax { ParameterList: not null, BaseList: var baseList }
                    && baseList?.Types.FirstOrDefault() is not PrimaryConstructorBaseTypeSyntax
                )
                {
                    var target = CallableWithoutArguments(
                        implementation.ContainingType.BaseType?.InstanceConstructors.Where(x =>
                            c.IsAccessible(x, implementation.ContainingType)
                        )
                    );
                    noHandle =
                        target?.Parameters.FirstOrDefault()?.Type.SpecialType
                        == SpecialType.System_IntPtr;
                    return target;
                }
            }
            return null;
        }

        // the parent's constructor that a constructor chains to, through
        // this() to others of the class, not to the one for a handle, and
        // whether a step passes no handle
        static IMethodSymbol? ChainedParentConstructor(
            IMethodSymbol constructor,
            Context c,
            System.Threading.CancellationToken cancellationToken,
            out bool noHandle
        )
        {
            noHandle = false;
            var next = constructor;
            for (var i = 0; i < 16; i++)
            {
                next = ChainedConstructor(next, c, cancellationToken, out var none);
                noHandle |= none;
                if (
                    next is null
                    || GTypeClassGenerator.IsHandleConstructor(next)
                        && SymbolEqualityComparer.Default.Equals(
                            next.ContainingType,
                            constructor.ContainingType
                        )
                )
                {
                    return null;
                }
                if (
                    !SymbolEqualityComparer.Default.Equals(
                        next.ContainingType,
                        constructor.ContainingType
                    )
                )
                {
                    return next;
                }
            }
            return null;
        }

        // (of a class without [GType] of its own: whether Object(PropertyValues)
        // would refuse it, by a constructor that not only a subclass calls,
        // as of a class that isn't abstract, by one that isn't protected, or
        // of a sealed one, which has no subclasses)
        static bool NeedsOwnGType(INamedTypeSymbol type, IMethodSymbol constructor) =>
            !type.IsAbstract && (type.IsSealed || !IsSubclassOnly(constructor));

        // (that only a subclass calls)
        static bool IsSubclassOnly(IMethodSymbol constructor) =>
            constructor.DeclaredAccessibility
                is Accessibility.Protected
                    or Accessibility.ProtectedAndInternal;

        // a parent's constructor that creates an object of the GType of the
        // C# object: the one for PropertyValues, one for ConstructProperties
        // (which chains to it), or one of a class defined in C# (whose
        // constructors chain correctly) other than the one for a handle
        static bool CreatesObject(IMethodSymbol constructor, Context c) =>
            GTypeClassGenerator.IsValuesConstructor(constructor)
            || constructor.Parameters.Length == 1
                && constructor.Parameters[0].Type
                    is INamedTypeSymbol { Name: "ConstructProperties", ContainingType: { } t }
                && (GTypeModel.IsObjectType(t) || GTypeModel.IsObject(t))
            || (
                GTypeModel.IsRegisteredInCSharp(constructor.ContainingType)
                && !GTypeClassGenerator.IsHandleConstructor(constructor)
            );

        // An override of Object's DoSetProperty() or DoGetProperty() in a
        // class that the generated class init registers replaces the
        // set_property or get_property of its class (the class init
        // installs it), by which GLib sets and gets the properties that the
        // class installs or overrides (of which the class is the owner):
        // the runtime's, which call the properties' accessors: of any
        // class, whatever its properties (an override is useful only for
        // them; of none, GLib never calls it), so no other diagnostic's fix
        // changes this one.
        static void AnalyzePropertyDispatch(SymbolAnalysisContext ctx)
        {
            if (
                ctx.Symbol is not IMethodSymbol { IsOverride: true } method
                || method.Name is not ("DoSetProperty" or "DoGetProperty")
                // (registered by its generated class init: not of GI1101,
                // GI1001, GI1005 or GI1007, which has none)
                || GTypeModel.Of(method.ContainingType) is not { IsInherited: false }
                || !GTypeClassGenerator.IsPartial(method.ContainingType)
                || GTypeClassGenerator.IsGeneric(method.ContainingType)
                || GTypeClassGenerator.ReportsLanguageVersion(method.ContainingType)
            )
            {
                return;
            }
            var root = method.OverriddenMethod;
            while (root?.OverriddenMethod is not null)
            {
                root = root.OverriddenMethod;
            }
            var set = method.Name == "DoSetProperty";
            if (!GTypeModel.IsObjectType(root?.ContainingType))
            {
                return;
            }
            ctx.ReportDiagnostic(
                Diagnostic.Create(
                    PropertyDispatchOverride,
                    method.Locations[0],
                    $"{method.ContainingType.Name}.{method.Name}",
                    $"Object.{method.Name}",
                    set ? "set_property" : "get_property",
                    method.ContainingType.Name,
                    set ? "setters" : "getters"
                )
            );
        }

        // GI1216 (an override, an error) and GI1218 (new, a warning): the
        // class closure of a signal raises the event with [GSignal] that
        // installs it, of its field (or a binding's), so a field-like event
        // that overrides or hides it has a field of its own, whose handlers
        // don't run, and an abstract one has none.
        static void AnalyzeReplacedSignal(SymbolAnalysisContext ctx)
        {
            if (
                ctx.Symbol is not IEventSymbol @event
                || ReplacedSignalOf(@event, ctx.CancellationToken)
                    is not
                    (IEventSymbol replaced, string name)
            )
            {
                return;
            }
            ctx.ReportDiagnostic(
                Diagnostic.Create(
                    @event.IsOverride ? OverrideOfSignal : HidesSignal,
                    @event.Locations[0],
                    $"{@event.ContainingType.Name}.{@event.Name}",
                    $"{replaced.ContainingType.Name}.{replaced.Name}",
                    name,
                    replaced.Name
                )
            );
        }

        /// <summary>
        /// Of a field-like or abstract instance event that overrides or
        /// hides (through overrides and hidden events, past inaccessible
        /// members) an event with [GSignal] that installs a signal (of a
        /// binding, or of a class defined in C#, also of a referenced
        /// assembly; not GI1206 nor GI1208, nor one of a parent's signal's
        /// name), that event and its signal's name, else <c>null</c>
        /// (GI1216, GI1218). Not of an event with [GSignal] of its own that
        /// is abstract (GI1206) or new (a signal of its own).
        /// </summary>
        internal static (IEventSymbol, string)? ReplacedSignalOf(
            IEventSymbol @event,
            System.Threading.CancellationToken cancellationToken
        )
        {
            if (
                @event.IsStatic
                || @event.DeclaringSyntaxReferences.IsEmpty
                || !(@event.IsAbstract || IsFieldLike(@event, cancellationToken))
                || (
                    GTypeModel.AttributeOf(@event, GTypeModel.GSignalAttribute) is not null
                    && (@event.IsAbstract || !@event.IsOverride)
                )
            )
            {
                return null;
            }
            var e = @event;
            while (true)
            {
                for (var o = e.OverriddenEvent; o is not null; o = o.OverriddenEvent)
                {
                    if (InstalledSignalOf(o, cancellationToken) is string name)
                    {
                        return (o, name);
                    }
                    // (none past an abstract or field-like event, which has
                    // no base to call or one of its own, and which is
                    // reported itself)
                    if (o.IsAbstract || IsFieldLikeOrCompiled(o, cancellationToken))
                    {
                        return null;
                    }
                    e = o;
                }
                // (the root of the overrides: the nearest accessible member
                // of the name that it hides)
                var hidden = HiddenMemberOf(e);
                if (hidden is not IEventSymbol { IsStatic: false } h)
                {
                    return null;
                }
                if (InstalledSignalOf(h, cancellationToken) is string hiddenName)
                {
                    return (h, hiddenName);
                }
                if (h.IsAbstract || IsFieldLikeOrCompiled(h, cancellationToken))
                {
                    return null;
                }
                e = h;
            }
        }

        // (as C# finds it of the event's declaration, of its assembly)
        static ISymbol? HiddenMemberOf(IEventSymbol @event)
        {
            var assembly = @event.ContainingAssembly;
            for (var t = @event.ContainingType.BaseType; t is not null; t = t.BaseType)
            {
                foreach (var member in t.GetMembers(@event.Name))
                {
                    var accessible = member.DeclaredAccessibility switch
                    {
                        Accessibility.Private => false,
                        Accessibility.Internal or Accessibility.ProtectedAndInternal =>
                            SymbolEqualityComparer.Default.Equals(
                                member.ContainingAssembly,
                                assembly
                            ),
                        _ => true,
                    };
                    if (accessible)
                    {
                        return member;
                    }
                }
            }
            return null;
        }

        static string? InstalledSignalOf(
            IEventSymbol @event,
            System.Threading.CancellationToken cancellationToken
        ) =>
            GTypeModel.AttributeOf(@event, GTypeModel.GSignalAttribute) is not null
            && !GTypeModel.IsSignalOfParent(@event)
            && GSignalModel.Of(@event) is GSignalModel signal
            && (
                GTypeModel.IsDefinedInCSharp(@event.ContainingType)
                    ? IsInstalled(signal, cancellationToken)
                    // (of a binding, of metadata: not a proxy class in
                    // source, whose signal nothing installs; nor an event
                    // that can't be used, [Obsolete(..., true)], of a signal
                    // that GISharp doesn't bind, which nothing raises)
                    : @event.DeclaringSyntaxReferences.IsEmpty && !IsObsoleteError(@event)
            )
                ? signal.Name
                : null;

        // GI1220 of a [GProperty] property with an auto set accessor, which
        // never emits notify (not of init, nor of a construct-only one, which
        // doesn't change after construction, nor of an abstract one); GI1221
        // of an initializer of a partial one (CS8050); with the code to write,
        // which starts as its default value (GI1222); whether it's partial or
        // reported, so GI1222 isn't
        static bool AnalyzeNotify(
            SymbolAnalysisContext ctx,
            Context c,
            GPropertyModel p,
            out bool partialFix
        )
        {
            // (whether it is, or its fix makes it, a partial property)
            partialFix = false;
            var property = p.Symbol;
            // (of a property that goes into the model, of a class with its own
            // [GType] of C# 9 or later, whose code is generated: not one that
            // another rule rejects)
            if (
                p.Kind is null
                || !p.IsRegistered
                || GTypeModel.AttributeOf(property.ContainingType, GTypeModel.GTypeAttribute)
                    is null
                || IsInGeneric(property.ContainingType)
                || property.IsAbstract
                || !property.ExplicitInterfaceImplementations.IsEmpty
                // (of an override of a property that isn't a GObject
                // property, GI1212, whose fix decides whether it is one)
                || !p.ImplementsInterfaceGProperty
                    && property.OverriddenProperty is IPropertySymbol overridden
                    && GPropertyModel.GObjectName(overridden) is null
                || property
                    .DeclaringSyntaxReferences.Select(x => x.GetSyntax(ctx.CancellationToken))
                    .OfType<PropertyDeclarationSyntax>()
                    .FirstOrDefault()
                    is not { AccessorList: { } accessors } declaration
                || declaration.SyntaxTree.Options
                    is CSharpParseOptions { LanguageVersion: < LanguageVersion.CSharp9 }
            )
            {
                return false;
            }
            var model = c.ModelOf(declaration.SyntaxTree);
            var initializer = declaration.Initializer?.Value;
            // ([DefaultValue] of the initializer's value, of one that has one)
            var argument = initializer is null
                ? null
                : DefaultValueArgument(model, initializer, property.Type, ctx.CancellationToken, p);
            // (of a value outside its [Range]: not one to start as, GI1224)
            var outsideRange =
                argument is null
                && initializer is not null
                && DefaultValueArgument(model, initializer, property.Type, ctx.CancellationToken)
                    is not null;
            var outside =
                $"remove '= {initializer}', which is outside its [Range] (it starts as its default value, which the generator initializes it to)";
            // (not of a [DefaultValue] that GI1214 rejects: its fix first)
            if (
                !TryDefaultValue(
                    c,
                    property,
                    out var hasDefault,
                    out var defaultValue,
                    out var defaultText
                )
            )
            {
                return true;
            }
            // (starting as its [DefaultValue]: not as null, of a reference
            // that isn't nullable)
            var startsAsDefault =
                hasDefault
                && (
                    defaultValue is not null
                    || !property.Type.IsReferenceType
                    || property.Type.NullableAnnotation != NullableAnnotation.NotAnnotated
                );
            var changeDefault = $"change its [DefaultValue] to [DefaultValue({argument})]";
            var type = declaration.Type.ToString();
            var field = "_" + char.ToLowerInvariant(property.Name[0]) + property.Name.Substring(1);
            // (starting as its default value: of [DefaultValue], or of the
            // initializer, with [DefaultValue] of it)
            // (of a default value outside its [Range], GI1224's, which gives
            // the value: not it, nor an initializer whose value isn't known
            // to be in it)
            var defaultOutside =
                p is { Range.IsValid: true, Kind: ParamKind rangeKind }
                && !p.Range.Contains(defaultValue, rangeKind);
            var start =
                startsAsDefault && !defaultOutside ? defaultText
                : outsideRange || defaultOutside && argument is null ? null
                : initializer?.ToString();
            var addDefault =
                !startsAsDefault && argument is not null
                    ? hasDefault
                        ? $", and {changeDefault}"
                        : $", and [DefaultValue({argument})]"
                    : "";
            var handWrittenAccessors = string.Join(
                " and ",
                accessors.Accessors.Select(x =>
                {
                    var modifiers = x.Modifiers.Count == 0 ? "" : x.Modifiers + " ";
                    return x.Kind() switch
                    {
                        SyntaxKind.GetAccessorDeclaration => $"'{modifiers}get => {field};'",
                        SyntaxKind.InitAccessorDeclaration =>
                            $"'{modifiers}init => {field} = value;'",
                        _ =>
                            $"'{modifiers}set {{ if (!System.Collections.Generic.EqualityComparer<{type}>.Default.Equals({field}, value)) {{ {field} = value; Notify(\"{p.Name}\"); }} }}'",
                    };
                })
            );
            var handWritten =
                $"give it a backing field {field}{(start is null ? "" : $" = {start}")}, {handWrittenAccessors}{addDefault}";
            var withoutInitializer =
                initializer is null ? ""
                : startsAsDefault
                    ? $", without '= {initializer}' (it starts as its [DefaultValue], which the generator initializes it to)"
                : outsideRange
                    ? $", without '= {initializer}', which is outside its [Range] (it starts as its default value, which the generator initializes it to)"
                : $", without '= {initializer}', and {(hasDefault ? changeDefault : $"with [DefaultValue({argument})]")}, which the generator initializes it to";
            if (declaration.Modifiers.Any(SyntaxKind.PartialKeyword))
            {
                partialFix =
                    initializer is null || startsAsDefault || argument is not null || outsideRange;
                if (initializer is not null)
                {
                    ctx.ReportDiagnostic(
                        Diagnostic.Create(
                            PartialInitializer,
                            initializer.GetLocation(),
                            property.Name,
                            startsAsDefault
                                    ? $"remove '= {initializer}' (it starts as its [DefaultValue], which the generator initializes it to)"
                                : argument is not null
                                    ? $"remove '= {initializer}', and {(hasDefault ? changeDefault : $"give it [DefaultValue({argument})]")}, which the generator initializes it to"
                                : outsideRange ? outside
                                : $"make it not partial, and {handWritten}"
                        )
                    );
                }
                return true;
            }
            var set = accessors.Accessors.FirstOrDefault(x =>
                x.IsKind(SyntaxKind.SetAccessorDeclaration)
            );
            if (
                set is not { Body: null, ExpressionBody: null }
                || GPropertyModel.ConstructOf(p.Attribute) == 2
            )
            {
                return false;
            }
            var partial =
                declaration.SyntaxTree.Options
                    is CSharpParseOptions { LanguageVersion: >= LanguageVersion.CSharp13 }
                && (initializer is null || startsAsDefault || argument is not null || outsideRange);
            partialFix = partial;
            var accessorList = string.Join(
                " ",
                accessors.Accessors.Select(x =>
                    (x.Modifiers.Count == 0 ? "" : x.Modifiers + " ") + x.Keyword.Text + ";"
                )
            );
            ctx.ReportDiagnostic(
                Diagnostic.Create(
                    AutoSetter,
                    declaration.Identifier.GetLocation(),
                    property.Name,
                    partial
                        ? $"declare it '{declaration.Modifiers} partial {type} {property.Name} {{ {accessorList} }}', which the generator implements, with notify{withoutInitializer}"
                        : handWritten
                )
            );
            return true;
        }

        // GI1223 of a [Range] that GLib doesn't take, which has no effect
        // (with what to write); GI1224 of one that it rejects, and makes no
        // property of: of a minimum greater than its maximum, or that
        // doesn't have the default value (its [DefaultValue], or 0)
        static void AnalyzeRange(
            SymbolAnalysisContext ctx,
            Context c,
            GPropertyModel p,
            bool partialFix
        )
        {
            var property = p.Symbol;
            if (
                p.Kind is not ParamKind kind
                || !p.IsRegistered
                || p.Range is not PropertyRange range
                || range.Attribute.ApplicationSyntaxReference?.GetSyntax(ctx.CancellationToken)
                    is not SyntaxNode syntax
            )
            {
                return;
            }
            var location = syntax.GetLocation();
            if (range.Problem is string problem)
            {
                ctx.ReportDiagnostic(
                    Diagnostic.Create(RangeIgnored, location, property.Name, problem)
                );
                return;
            }
            var minimum = PropertyRange.Literal(range.Minimum, kind);
            var maximum = PropertyRange.Literal(range.Maximum, kind);
            if (!range.IsValid)
            {
                ctx.ReportDiagnostic(
                    Diagnostic.Create(
                        RangeOrder,
                        location,
                        property.Name,
                        PropertyRange.Number(range.Minimum),
                        PropertyRange.Number(range.Maximum)
                    )
                );
                return;
            }
            // (not of one GI1214 reports)
            if (
                !TryDefaultValue(
                    c,
                    property,
                    out var hasDefault,
                    out var defaultValue,
                    out var defaultText
                ) || defaultValue is float.NaN or double.NaN
            )
            {
                return;
            }
            if (range.Contains(defaultValue, kind))
            {
                return;
            }
            var declaration = property
                .DeclaringSyntaxReferences.Select(x => x.GetSyntax(ctx.CancellationToken))
                .OfType<PropertyDeclarationSyntax>()
                .FirstOrDefault();
            // (of an initializer of a value in the range, that value)
            var initial =
                declaration?.Initializer?.Value is ExpressionSyntax initializer
                && c.ModelOf(declaration.SyntaxTree) is SemanticModel model
                    ? DefaultValueArgument(
                        model,
                        initializer,
                        property.Type,
                        ctx.CancellationToken,
                        p
                    )
                    : null;
            var below =
                (
                    defaultValue is null
                        ? 0d
                        : System.Convert.ToDouble(
                            defaultValue,
                            System.Globalization.CultureInfo.InvariantCulture
                        )
                ) < range.Minimum;
            var bound = initial ?? (below ? minimum : maximum);
            var give = hasDefault
                ? $"change its [DefaultValue] to [DefaultValue({bound})]"
                : $"give it [DefaultValue({bound})]";
            // (of one that isn't a construct property, that the generator
            // doesn't implement, nor implements by GI1220's or GI1221's fix,
            // the value it starts as, GI1222)
            var generated = partialFix;
            var fix =
                initial is not null ? $"{give}, of its initializer"
                : generated || p.IsConstruct ? give
                : $"{give}, and initialize it (or the field that its getter returns) to the same value, '= {bound}'";
            ctx.ReportDiagnostic(
                Diagnostic.Create(
                    RangeDefault,
                    location,
                    property.Name,
                    hasDefault ? defaultText : "the default of its type",
                    minimum,
                    maximum,
                    fix
                )
            );
        }

        // (a generic class, or one in one, whose code isn't generated, GI1005)
        static bool IsInGeneric(INamedTypeSymbol? type)
        {
            for (; type is not null; type = type.ContainingType)
            {
                if (type.IsGenericType)
                {
                    return true;
                }
            }
            return false;
        }

        // the [DefaultValue] of a property, as written, and its value, of the
        // property's type; has: false of none; false of one of another type,
        // of a string to convert or of an array (GI1214's)
        static bool TryDefaultValue(
            Context c,
            IPropertySymbol property,
            out bool has,
            out object? value,
            out string? text
        )
        {
            has = false;
            value = null;
            text = null;
            var attribute = Context.Attribute(property, c.DefaultValue);
            // (of CLong, CULong and Variant, whose ParamSpec's default value
            // the runtime gives always, GI1215: none)
            if (
                attribute is null
                || GTypeModel.ParamKindOf(property.Type)
                    is ParamKind.Long
                        or ParamKind.ULong
                        or ParamKind.Variant
            )
            {
                return true;
            }
            if (
                attribute.ConstructorArguments.Length != 1
                || attribute.ConstructorArguments[0].Kind == TypedConstantKind.Array
                || attribute.ConstructorArguments[0].Value is not null
                    && !SymbolEqualityComparer.Default.Equals(
                        attribute.ConstructorArguments[0].Type,
                        property.Type.WithNullableAnnotation(NullableAnnotation.None)
                    )
                || attribute.ApplicationSyntaxReference?.GetSyntax()
                    is not AttributeSyntax { ArgumentList.Arguments: { Count: 1 } arguments }
            )
            {
                return false;
            }
            has = true;
            value = attribute.ConstructorArguments[0].Value;
            text = arguments[0].Expression.ToString();
            return true;
        }

        // the argument of [DefaultValue] of an initializer's value, of a
        // property of the type, if it has one that GLib takes (GI1214,
        // GI1215): a constant (cast, of another type, as (long)5; of
        // default, its type's literal) or string.Empty ("")
        static string? DefaultValueArgument(
            SemanticModel? model,
            ExpressionSyntax expression,
            ITypeSymbol type,
            System.Threading.CancellationToken cancellationToken,
            GPropertyModel? p = null
        )
        {
            var plain = type.WithNullableAnnotation(NullableAnnotation.None);
            if (
                model?.GetOperation(expression, cancellationToken) is not IOperation operation
                || plain.TypeKind != TypeKind.Enum
                    && plain.SpecialType
                        is not (
                            SpecialType.System_Boolean
                            or SpecialType.System_SByte
                            or SpecialType.System_Byte
                            or SpecialType.System_Int32
                            or SpecialType.System_UInt32
                            or SpecialType.System_Int64
                            or SpecialType.System_UInt64
                            or SpecialType.System_Single
                            or SpecialType.System_Double
                            or SpecialType.System_String
                        )
            )
            {
                return null;
            }
            if (IsStringEmpty(operation))
            {
                return "\"\"";
            }
            if (
                !operation.ConstantValue.HasValue
                || operation.ConstantValue.Value is float.NaN or double.NaN
                || !IsEnumValue(plain, operation.ConstantValue.Value)
                // (nor outside its [Range], GI1224)
                || p is { Range.IsValid: true, Kind: ParamKind kind }
                    && !p.Range.Contains(operation.ConstantValue.Value, kind)
            )
            {
                return null;
            }
            if (
                expression
                is DefaultExpressionSyntax
                    or LiteralExpressionSyntax { RawKind: (int)SyntaxKind.DefaultLiteralExpression }
            )
            {
                // (not [DefaultValue(default)], which is ambiguous, CS0121)
                return plain.SpecialType switch
                {
                    SpecialType.System_String => "null",
                    SpecialType.System_Boolean => "false",
                    SpecialType.System_Int32 => "0",
                    _ => $"({plain.ToDisplayString()})0",
                };
            }
            if (
                operation.Type is null
                || SymbolEqualityComparer.Default.Equals(operation.Type, plain)
            )
            {
                return expression.ToString();
            }
            var name = plain.ToDisplayString();
            return expression is LiteralExpressionSyntax
                ? $"({name}){expression}"
                : $"({name})({expression})";
        }

        // (a value of the enum, or flags of its bits; of another type, true:
        // GI1214 reports the others)
        static bool IsEnumValue(ITypeSymbol type, object? value)
        {
            if (type is not INamedTypeSymbol { TypeKind: TypeKind.Enum })
            {
                return true;
            }
            var bits = value is null
                ? 0L
                : System.Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture);
            var values = type.GetMembers()
                .OfType<IFieldSymbol>()
                .Where(x => x.HasConstantValue)
                .Select(x =>
                    System.Convert.ToInt64(
                        x.ConstantValue,
                        System.Globalization.CultureInfo.InvariantCulture
                    )
                )
                .ToList();
            return type.GetAttributes()
                .Any(x => x.AttributeClass?.ToDisplayString() == "System.FlagsAttribute")
                ? (bits & ~values.Aggregate(0L, (x, y) => x | y)) == 0
                : values.Contains(bits);
        }

        // GI1222 of a property that the generator doesn't implement, nor
        // GI1220's fix, whose value a new object starts with (its
        // initializer, or that of the field its getter returns, or none: the
        // type's default) isn't its default value ([DefaultValue], or the
        // type's), which GLib takes for a new object's (g_object_new() of no
        // value, a reset, introspection) but sets of a construct property
        // only (GI1204's)
        static void AnalyzeStartValue(SymbolAnalysisContext ctx, Context c, GPropertyModel p)
        {
            var property = p.Symbol;
            if (
                p.Kind is null
                || !p.IsRegistered
                || p.IsConstruct
                || p.ImplementsInterfaceGProperty
                || property.IsOverride
                || property.IsAbstract
                || property.IsStatic
                || GTypeModel.AttributeOf(property.ContainingType, GTypeModel.GTypeAttribute)
                    is null
                || IsInGeneric(property.ContainingType)
                || property
                    .DeclaringSyntaxReferences.Select(x => x.GetSyntax(ctx.CancellationToken))
                    .OfType<PropertyDeclarationSyntax>()
                    .FirstOrDefault()
                    is not { } declaration
                || declaration.Modifiers.Any(SyntaxKind.PartialKeyword)
                || !TryDefaultValue(
                    c,
                    property,
                    out var hasDefault,
                    out var defaultValue,
                    out var defaultText
                )
                || !IsEnumValue(property.Type, defaultValue)
                // (GI1224's: a default value outside its [Range])
                || p is { Range.IsValid: true, Kind: ParamKind kind }
                    && defaultValue is not (float.NaN or double.NaN)
                    && !p.Range.Contains(defaultValue, kind)
                || c.ModelOf(declaration.SyntaxTree) is not SemanticModel model
            )
            {
                return;
            }
            // (of an auto property, its initializer; of one whose getter
            // returns a field of the class, the field's)
            EqualsValueClauseSyntax? clause;
            string? field = null;
            if (
                declaration.AccessorList is { } list
                && list.Accessors.All(x => x.Body is null && x.ExpressionBody is null)
            )
            {
                clause = declaration.Initializer;
            }
            else
            {
                var get = declaration.ExpressionBody?.Expression
                    ?? declaration.AccessorList?.Accessors.FirstOrDefault(x =>
                        x.IsKind(SyntaxKind.GetAccessorDeclaration)
                    ) switch
                    {
                        { ExpressionBody: { } body } => body.Expression,
                        { Body.Statements: { Count: 1 } statements } => (
                            statements[0] as ReturnStatementSyntax
                        )?.Expression,
                        _ => null,
                    };
                if (
                    get is null
                    || model.GetSymbolInfo(get, ctx.CancellationToken).Symbol
                        is not IFieldSymbol { IsStatic: false } backing
                    || !SymbolEqualityComparer.Default.Equals(
                        backing.ContainingType,
                        property.ContainingType
                    )
                    || backing
                        .DeclaringSyntaxReferences.FirstOrDefault()
                        ?.GetSyntax(ctx.CancellationToken)
                        is not VariableDeclaratorSyntax declarator
                )
                {
                    return;
                }
                field = backing.Name;
                clause = declarator.Initializer;
                // (of a field in another file of the partial class)
                if (c.ModelOf(declarator.SyntaxTree) is not SemanticModel fieldModel)
                {
                    return;
                }
                model = fieldModel;
            }
            // (of a constant, string.Empty or default(T); not another, of a
            // value not known here)
            object? start = null;
            string? argument = null;
            if (clause is not null)
            {
                if (
                    model.GetOperation(clause, ctx.CancellationToken)
                    is not ISymbolInitializerOperation { Value: { } value }
                )
                {
                    return;
                }
                argument = DefaultValueArgument(
                    model,
                    clause.Value,
                    property.Type,
                    ctx.CancellationToken,
                    p
                );
                if (value.ConstantValue.HasValue)
                {
                    start = value.ConstantValue.Value;
                }
                else if (IsStringEmpty(value))
                {
                    start = "";
                }
                else if (!IsTypeDefault(value))
                {
                    return;
                }
            }
            if (Equals(start, defaultValue) || IsDefault(start) && IsDefault(defaultValue))
            {
                return;
            }
            var of = field is null ? "it" : $"'{field}'";
            var initialize = $"initialize {of} to the same value, '= {defaultText}'";
            var giveDefault = hasDefault
                ? $"change its [DefaultValue] to [DefaultValue({argument})], {(field is null ? "of its initializer" : $"of '{field}''s")}"
                : $"give it [DefaultValue({argument})]";
            // (not '= null' of a reference that isn't nullable)
            var nullable =
                defaultValue is not null
                || !property.Type.IsReferenceType
                || property.Type.NullableAnnotation != NullableAnnotation.NotAnnotated;
            string fix;
            if (!hasDefault)
            {
                // (of a value outside its [Range], to start as the default
                // of its type, which GI1224 checks)
                var outsideRange =
                    argument is null
                    && clause is not null
                    && start is not null
                    && p is { Range.IsValid: true, Kind: ParamKind rangeKind }
                    && !p.Range.Contains(start, rangeKind);
                fix =
                    argument is not null ? giveDefault
                    : !outsideRange ? ""
                    : field is null ? $"remove '= {clause!.Value}', which is outside its [Range]"
                    : $"remove the initializer of '{field}', which is outside its [Range]";
            }
            else if (argument is null || start is null)
            {
                fix = nullable ? initialize : "";
            }
            else
            {
                fix = nullable ? $"{initialize}, or {giveDefault}" : giveDefault;
            }
            if (fix.Length == 0)
            {
                return;
            }
            ctx.ReportDiagnostic(
                Diagnostic.Create(
                    StartValue,
                    (clause?.Value ?? (SyntaxNode)declaration.Identifier.Parent!).GetLocation(),
                    property.Name,
                    clause?.Value.ToString() ?? "the default of its type",
                    hasDefault ? defaultText : "the default of its type",
                    fix
                )
            );
        }

        static bool IsObsoleteError(ISymbol symbol) =>
            symbol
                .GetAttributes()
                .Any(x =>
                    x.AttributeClass?.ToDisplayString() == "System.ObsoleteAttribute"
                    && x.ConstructorArguments.Length == 2
                    && x.ConstructorArguments[1].Value is true
                );

        // (a signal that the generated class init installs, of its event;
        // of a referenced assembly, whose analyzers checked its shape, of
        // its symbol, which has no syntax)
        internal static bool IsInstalled(
            GSignalModel signal,
            System.Threading.CancellationToken cancellationToken
        ) =>
            signal.InvalidTypes.Length == 0
            && (
                signal.Symbol.DeclaringSyntaxReferences.IsEmpty
                    ? signal.IsRegistered
                        && !signal.Symbol.IsStatic
                        && !signal.Symbol.IsAbstract
                        && !signal.Symbol.IsExtern
                    : IsSignalShape(signal, cancellationToken)
            );

        // (also one of a referenced assembly, whose accessors the compiler
        // generated)
        static bool IsFieldLikeOrCompiled(
            IEventSymbol @event,
            System.Threading.CancellationToken cancellationToken
        ) =>
            IsFieldLike(@event, cancellationToken)
            || @event.DeclaringSyntaxReferences.IsEmpty
                && @event
                    .AddMethod?.GetAttributes()
                    .Any(x =>
                        x.AttributeClass?.ToDisplayString()
                        == "System.Runtime.CompilerServices.CompilerGeneratedAttribute"
                    ) == true;

        // (a field-like event: not abstract, nor extern, nor partial, whose
        // other part has accessors)
        internal static bool IsFieldLike(
            IEventSymbol @event,
            System.Threading.CancellationToken cancellationToken
        ) =>
            !@event.IsAbstract
            && !@event.IsExtern
            && !@event.DeclaringSyntaxReferences.IsEmpty
            && @event.DeclaringSyntaxReferences.All(x =>
                x.GetSyntax(cancellationToken)
                    is VariableDeclaratorSyntax
                    {
                        Parent.Parent: EventFieldDeclarationSyntax declaration,
                    }
                && !declaration.Modifiers.Any(m => m.ValueText == "partial")
            );

        static void AnalyzeChainUp(OperationBlockAnalysisContext ctx, Context c)
        {
            if (
                ctx.OwningSymbol is not IMethodSymbol { IsOverride: true } method
                || !chainUpNames.Contains(method.Name)
                || ctx.OperationBlocks.IsEmpty
            )
            {
                return;
            }
            if (!GTypeModel.IsDefinedInCSharp(method.ContainingType))
            {
                // (GLib calls the overrides of a class defined in C# only; one
                // with only an inherited [GType] gets GI1101 instead)
                return;
            }
            var root = method.OverriddenMethod;
            while (root?.OverriddenMethod is not null)
            {
                root = root.OverriddenMethod;
            }
            if (
                root is null
                || !chainUp.TryGetValue(root.ContainingType.ToDisplayString(), out var of)
                || !of.Methods.Contains(root.Name)
            )
            {
                return;
            }
            var chains = ctx
                .OperationBlocks.SelectMany(x => x.DescendantsAndSelf())
                .OfType<IInvocationOperation>()
                .Any(x =>
                    x.Instance is IInstanceReferenceOperation
                    && !x.IsVirtual
                    && SymbolEqualityComparer.Default.Equals(
                        x.TargetMethod.OriginalDefinition,
                        method.OverriddenMethod!.OriginalDefinition
                    )
                );
            if (!chains)
            {
                // (base.X() of an abstract X() doesn't compile, CS0205: of the
                // class that re-abstracts it, the first of the abstract
                // overrides, whose overridden X() has the implementation)
                var overridden = method.OverriddenMethod!;
                var reabstracting = overridden;
                while (reabstracting.OverriddenMethod is { IsAbstract: true } abstractOverridden)
                {
                    reabstracting = abstractOverridden;
                }
                ctx.ReportDiagnostic(
                    overridden.IsAbstract
                        ? Diagnostic.Create(
                            NoChainUpAbstract,
                            method.Locations[0],
                            method.Name,
                            method.Name,
                            reabstracting.ContainingType.ToDisplayString(),
                            of.Library
                        )
                        : Diagnostic.Create(
                            NoChainUp,
                            method.Locations[0],
                            method.Name,
                            method.Name,
                            of.Library
                        )
                );
            }
        }

        // (as C# names it, e.g. IG<int>.P)
        static string InterfacePropertyName(IPropertySymbol property) =>
            property.ContainingType.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)
            + "."
            + property.Name;

        // the parent implements the interface's property by one that the
        // property overrides (the parent's rule, then)
        static bool ImplementedByParent(IPropertySymbol property, IPropertySymbol interfaceProperty)
        {
            if (
                property.ContainingType.BaseType?.FindImplementationForInterfaceMember(
                    interfaceProperty
                )
                is not IPropertySymbol parent
            )
            {
                return false;
            }
            for (var p = property.OverriddenProperty; p is not null; p = p.OverriddenProperty)
            {
                if (SymbolEqualityComparer.Default.Equals(p, parent))
                {
                    return true;
                }
            }
            return false;
        }

        // GI1212 of the interfaces' properties that a [GProperty] implements,
        // or null: of an interface without [GType], GLib has no property to
        // override, and the runtime overrides one of the name, if the
        // property has [GProperty], or registers its own, which a GType
        // interface of the name makes depend on the order of the interfaces;
        // of two GType interfaces, the runtime overrides the first with
        // [GProperty], by the order of Type.GetInterfaces(); not of what the
        // parent implements by the property that this one overrides, which is
        // the parent's
        static Diagnostic? InterfacesDiagnostic(GPropertyModel p)
        {
            var property = p.Symbol;
            var own = p
                .ImplementedProperties.Where(x => !ImplementedByParent(property, x))
                .ToList();
            if (
                own.FirstOrDefault(x => !GPropertyModel.IsGTypeInterface(x.ContainingType))
                is IPropertySymbol plain
            )
            {
                var descriptor = GTypeModel.GPropertyOf(property) is not null
                    ? property.ExplicitInterfaceImplementations.Length > 0
                        ? ExplicitlyImplementsPlainInterface
                        : ImplementsPlainInterface
                    : SymbolEqualityComparer.Default.Equals(p.InterfaceProperty, plain)
                        ? GPropertyOfPlainInterface
                        : ImplementsPlainInterface;
                return Diagnostic.Create(
                    descriptor,
                    property.Locations[0],
                    property.Name,
                    InterfacePropertyName(plain)
                );
            }
            var gtypeProperties = p
                .ImplementedProperties.Where(x =>
                    GPropertyModel.IsGTypeInterface(x.ContainingType)
                    && GTypeModel.GPropertyOf(x) is not null
                )
                // (one of the class's own first, to name)
                .OrderBy(x => own.Contains(x) ? 0 : 1)
                .ToList();
            if (gtypeProperties.Count > 1 && gtypeProperties.Any(own.Contains))
            {
                return Diagnostic.Create(
                    ImplementsTwoGTypeInterfaces,
                    property.Locations[0],
                    property.Name,
                    InterfacePropertyName(gtypeProperties[0]),
                    InterfacePropertyName(gtypeProperties[1])
                );
            }
            return null;
        }

        static void AnalyzeProperties(SymbolAnalysisContext ctx, Context c, GTypeModel model)
        {
            // (not two of the name of a registered one, registered or not:
            // GLib's set and get, and PropertyChanged, take one of a name)
            var names = new Dictionary<string, List<(IPropertySymbol Property, bool Registered)>>();
            AnalyzeInterfacePropertiesOfParents(ctx, model);
            foreach (var p in model.Properties)
            {
                var property = p.Symbol;

                // (GI1201 of a member of another shape)
                if (!p.IsInstance)
                {
                    ReportPropertyShape(ctx, p);
                    continue;
                }

                var name = p.Name;
                var registered = p.IsRegistered;
                if (!names.TryGetValue(name, out var same))
                {
                    names.Add(name, same = []);
                }
                same.Add((property, registered));

                if (ReportPropertyShape(ctx, p))
                {
                    continue;
                }

                if (!AnalyzeNotify(ctx, c, p, out var partialFix))
                {
                    AnalyzeStartValue(ctx, c, p);
                }
                AnalyzeRange(ctx, c, p, partialFix);

                if (!propertyName.IsMatch(name))
                {
                    ctx.ReportDiagnostic(
                        Diagnostic.Create(
                            PropertyName,
                            property.Locations[0],
                            name,
                            property.Name,
                            p.IsNameDerived
                                ? " (it is derived from the C# name: give another one, [GProperty(\"other-name\")])"
                                : ""
                        )
                    );
                }
                else if (
                    // (GI1212, GI1219 of one that overrides or implements)
                    property.OverriddenProperty
                        is null
                    && p.InterfaceProperty is null
                    && ParentPropertyOfName(model.Parent, name) is var (parents, owner)
                    // (a name given replaces the parent's property; but a
                    // property of another C# name may have the name of the
                    // parent's by chance, as the parent's isn't written; not
                    // if the class has one of the parent's C# name, as an
                    // override, a duplicate)
                    && (
                        p.IsNameDerived
                        || model
                            .Type.GetMembers(parents.Name)
                            .OfType<IPropertySymbol>()
                            .All(x => GPropertyModel.GObjectName(x) != name)
                            && GPropertyModel.Of(parents) is { IsNameDerived: true }
                    )
                )
                {
                    ctx.ReportDiagnostic(
                        Diagnostic.Create(
                            p.IsNameDerived
                                ? DerivedNameOfParentsProperty
                                : NameOfParentsDerivedProperty,
                            property.Locations[0],
                            property.Name,
                            name,
                            $"{owner.Name}.{parents.Name}",
                            property.ContainingType.Name
                        )
                    );
                }

                // (of an enum with [GType] of another underlying type than
                // int or uint too, next to GI1105 of the enum of source: GI1105
                // isn't reported everywhere (another assembly, generated code))
                if (p.Kind is null)
                {
                    ctx.ReportDiagnostic(
                        Diagnostic.Create(
                            PropertyType,
                            property.Locations[0],
                            property.Name,
                            property.Type.ToDisplayString()
                        )
                    );
                }
                // (of the ParamSpec that the runtime makes: not of an
                // override, nor of an implementation of a GType interface's
                // property, which GLib overrides by its name)
                else if (!p.ImplementsInterfaceGProperty && property.OverriddenProperty is null)
                {
                    AnalyzeDefaultValue(ctx, property, p.Kind.Value);
                }

                if (InterfacesDiagnostic(p) is Diagnostic interfaces)
                {
                    ctx.ReportDiagnostic(interfaces);
                    continue;
                }

                // (an override of a property of the parent or of a GType
                // interface has its flags, of its own [GProperty]: GLib
                // overrides it by its name, so it must be a GObject property:
                // the parent's with [GProperty], unless the class implements a
                // GType interface's by it)
                var ifaceGProperty = p.ImplementsInterfaceGProperty;
                var notGProperty =
                    !ifaceGProperty
                    && property.OverriddenProperty is IPropertySymbol overridden
                    && GPropertyModel.GObjectName(overridden) is null
                        ? overridden
                        : null;
                // (the property that declares it, of a parent's override:
                // giving the override [GProperty] would be GI1212 of it)
                while (notGProperty?.OverriddenProperty is IPropertySymbol root)
                {
                    notGProperty = root;
                }
                // (of a partial property that the generator implements, not
                // one whose implementing part the user wrote)
                var andPartial = GTypeClassGenerator.IsGeneratedPartial(property)
                    ? " and partial"
                    : "";
                if (notGProperty is not null)
                {
                    ctx.ReportDiagnostic(
                        Diagnostic.Create(
                            OverrideNotGProperty,
                            property.Locations[0],
                            property.Name,
                            notGProperty.ContainingType.Name + "." + notGProperty.Name,
                            // (a parent of this compilation, with [GType], can
                            // give it [GProperty]; a binding's or another
                            // assembly's can't)
                            notGProperty.Locations.Any(x => x.IsInSource)
                            && GTypeModel.AttributeOf(
                                notGProperty.ContainingType,
                                "GISharp.Runtime.GTypeAttribute"
                            )
                                is not null
                                ? $"remove [GProperty]{andPartial} from '{property.Name}', which then overrides it as a C# property only, or give '{notGProperty.ContainingType.Name}.{notGProperty.Name}' [GProperty]"
                                : $"remove [GProperty]{andPartial} from '{property.Name}', which then overrides it as a C# property only"
                        )
                    );
                }
                // (GI1213: GLib overrides it by its name, with its ParamSpec,
                // so its own name, Construct and [DefaultValue] have no effect)
                if (notGProperty is null && p.Original is IPropertySymbol original)
                {
                    AnalyzeOverride(ctx, p, original);
                }
                // (an override has the flags of the property that it
                // overrides; AnalyzeInitializer() reports GI1204)
                if (ifaceGProperty || property.OverriddenProperty is not null)
                {
                    continue;
                }
                // (GI1215: of another value, e.g. (GPropertyConstruct)3, the
                // runtime makes no construct property)
                if (
                    p.Attribute.NamedArguments.Any(x => x.Key == "Construct")
                    && GPropertyModel.ConstructOf(p.Attribute) is not (0 or 1 or 2)
                )
                {
                    ctx.ReportDiagnostic(
                        Diagnostic.Create(
                            ConstructNoEffect,
                            LocationOf(p.Attribute, property, ctx.CancellationToken),
                            property.Name,
                            ConstructName(GPropertyModel.ConstructOf(p.Attribute))
                        )
                    );
                }
                if (p.IsConstruct && property.SetMethod is null)
                {
                    ctx.ReportDiagnostic(
                        Diagnostic.Create(ConstructNoSetter, property.Locations[0], property.Name)
                    );
                }
            }

            foreach (var entry in names)
            {
                var same = entry.Value;
                if (
                    same.Count < 2
                    || !same.Any(x => x.Registered) && !InheritedNames(model).Contains(entry.Key)
                )
                {
                    continue;
                }
                foreach (var (property, _) in same.Skip(1))
                {
                    ctx.ReportDiagnostic(
                        Diagnostic.Create(
                            DuplicatePropertyName,
                            property.Locations[0],
                            property.Name,
                            entry.Key,
                            same[0].Property.Name,
                            GPropertyModel.Of(property) is { IsNameDerived: true }
                                ? ", derived from its C# name (give it another one, [GProperty(\"other-name\")])"
                                : ""
                        )
                    );
                }
            }
        }

        // GI1213: of what the property gives that GLib doesn't take of it: it
        // overrides the original by its name, with its ParamSpec (its
        // flags and default value, of the class that registers it)
        static void AnalyzeOverride(
            SymbolAnalysisContext ctx,
            GPropertyModel p,
            IPropertySymbol original
        )
        {
            var property = p.Symbol;
            var originalName = InterfacePropertyName(original);
            if (
                GTypeModel.AttributeOf(property, GTypeModel.GPropertyAttribute) is AttributeData own
            )
            {
                var location = LocationOf(own, property, ctx.CancellationToken);
                if (
                    GPropertyModel.NameOf(own) is string ownName
                    && ownName.Replace('_', '-') != p.Name
                )
                {
                    ctx.ReportDiagnostic(
                        Diagnostic.Create(
                            OverrideName,
                            location,
                            property.Name,
                            ownName,
                            originalName,
                            p.Name
                        )
                    );
                }
                // (of the GType interface's, or of the root's, which
                // registers it)
                var root = original;
                while (!p.ImplementsInterfaceGProperty && root.OverriddenProperty is not null)
                {
                    root = root.OverriddenProperty;
                }
                var registering = GTypeModel.AttributeOf(root, GTypeModel.GPropertyAttribute)
                    ?? GTypeModel.GPropertyOf(original)!;
                var construct = GPropertyModel.ConstructOf(own);
                var originalConstruct = GPropertyModel.ConstructOf(registering);
                if (
                    own.NamedArguments.Any(x => x.Key == "Construct")
                    && construct != originalConstruct
                )
                {
                    ctx.ReportDiagnostic(
                        Diagnostic.Create(
                            OverrideConstruct,
                            location,
                            property.Name,
                            ConstructName(construct),
                            originalName,
                            ConstructName(originalConstruct)
                        )
                    );
                }
            }
            if (
                GTypeModel.AttributeOf(property, "System.ComponentModel.DefaultValueAttribute")
                is AttributeData defaultValue
            )
            {
                ctx.ReportDiagnostic(
                    Diagnostic.Create(
                        OverrideDefaultValue,
                        LocationOf(defaultValue, property, ctx.CancellationToken),
                        property.Name,
                        originalName
                    )
                );
            }
        }

        // (of the attribute where it is applied, or of the property)
        static Location LocationOf(
            AttributeData attribute,
            IPropertySymbol property,
            System.Threading.CancellationToken cancellationToken
        ) =>
            attribute.ApplicationSyntaxReference?.GetSyntax(cancellationToken).GetLocation()
            ?? property.Locations[0];

        static string ConstructName(int value) =>
            value switch
            {
                0 => "No",
                1 => "Yes",
                2 => "Only",
                _ => "(GPropertyConstruct)" + value,
            };

        // GI1214: the default value of the ParamSpec that the runtime makes
        // for a property, by its [DefaultValue] (as ObjectClass), which GLib
        // takes of the property's type only (of an enum, a value of it; of
        // flags, of their bits); not of the ParamSpecs without one (of a
        // pointer, GType, boxed type or object)
        static void AnalyzeDefaultValue(
            SymbolAnalysisContext ctx,
            IPropertySymbol property,
            ParamKind kind
        )
        {
            if (kind is ParamKind.Pointer or ParamKind.GType or ParamKind.Boxed or ParamKind.Object)
            {
                // (GI1215: of these, GLib's ParamSpec has no default value)
                if (
                    GTypeModel.AttributeOf(property, "System.ComponentModel.DefaultValueAttribute")
                    is AttributeData ignored
                )
                {
                    ctx.ReportDiagnostic(
                        Diagnostic.Create(
                            DefaultValueNoEffect,
                            LocationOf(ignored, property, ctx.CancellationToken),
                            property.Name,
                            kind switch
                            {
                                ParamKind.Pointer => "a pointer",
                                ParamKind.GType => "a GType",
                                ParamKind.Boxed => "a boxed type",
                                _ => "an object",
                            }
                        )
                    );
                }
                return;
            }
            if (kind is ParamKind.Long or ParamKind.ULong or ParamKind.Variant)
            {
                // (GI1215: of these, the runtime gives 0 or null, of no
                // constant of the property's type that C# has)
                if (
                    GTypeModel.AttributeOf(property, "System.ComponentModel.DefaultValueAttribute")
                    is AttributeData ignored
                )
                {
                    ctx.ReportDiagnostic(
                        Diagnostic.Create(
                            DefaultValueFixed,
                            LocationOf(ignored, property, ctx.CancellationToken),
                            property.Name,
                            kind switch
                            {
                                ParamKind.Long => "a C long",
                                ParamKind.ULong => "a C unsigned long",
                                _ => "a Variant",
                            },
                            kind is ParamKind.Variant ? "null" : "0"
                        )
                    );
                }
                return;
            }
            var attribute = GTypeModel.AttributeOf(
                property,
                "System.ComponentModel.DefaultValueAttribute"
            );
            var location = attribute
                ?.ApplicationSyntaxReference?.GetSyntax(ctx.CancellationToken)
                .GetLocation()
                ?? property.Locations[0];
            var type = property.Type.WithNullableAnnotation(NullableAnnotation.None);
            object? value = null;
            if (attribute is not null)
            {
                if (attribute.ConstructorArguments.Length != 1)
                {
                    // ([DefaultValue(Type, string)], whose string its type's
                    // converter converts at run time, if it can)
                    ctx.ReportDiagnostic(
                        Diagnostic.Create(
                            DefaultValueConverted,
                            location,
                            property.Name,
                            type.ToDisplayString()
                        )
                    );
                    return;
                }
                var argument = attribute.ConstructorArguments[0];
                if (!argument.IsNull)
                {
                    if (
                        argument.Kind == TypedConstantKind.Array
                        || !(
                            kind is ParamKind.Enum or ParamKind.Flags
                                ? SymbolEqualityComparer.Default.Equals(argument.Type, type)
                                : DefaultValueSpecialType(kind) is var special
                                    && special != SpecialType.None
                                    && argument.Type?.SpecialType == special
                        )
                    )
                    {
                        ctx.ReportDiagnostic(
                            Diagnostic.Create(
                                DefaultValueType,
                                location,
                                property.Name,
                                argument.Type?.ToDisplayString(),
                                type.ToDisplayString()
                            )
                        );
                        return;
                    }
                    value = argument.Value;
                    // (g_param_spec_float() and g_param_spec_double() take
                    // a default value in [minimum, maximum] only)
                    if (value is float.NaN or double.NaN)
                    {
                        ctx.ReportDiagnostic(
                            Diagnostic.Create(DefaultValueNaN, location, property.Name)
                        );
                        return;
                    }
                }
            }
            if (kind is not (ParamKind.Enum or ParamKind.Flags))
            {
                return;
            }
            // (as uint, of an enum of int or uint)
            var bits = value is null
                ? 0u
                : unchecked(
                    (uint)
                        System.Convert.ToInt64(
                            value,
                            System.Globalization.CultureInfo.InvariantCulture
                        )
                );
            var values = type.GetMembers()
                .OfType<IFieldSymbol>()
                .Where(x => x.HasConstantValue)
                .Select(x =>
                    unchecked(
                        (uint)
                            System.Convert.ToInt64(
                                x.ConstantValue,
                                System.Globalization.CultureInfo.InvariantCulture
                            )
                    )
                )
                .ToList();
            var number = value is null
                ? "0"
                : System
                    .Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture)
                    .ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (kind == ParamKind.Enum && !values.Contains(bits))
            {
                ctx.ReportDiagnostic(
                    Diagnostic.Create(
                        DefaultValueEnum,
                        location,
                        property.Name,
                        number,
                        type.ToDisplayString()
                    )
                );
            }
            else if (
                kind == ParamKind.Flags
                && (bits & ~values.Aggregate(0u, (x, y) => x | y)) != 0
            )
            {
                ctx.ReportDiagnostic(
                    Diagnostic.Create(
                        DefaultValueFlags,
                        location,
                        property.Name,
                        number,
                        type.ToDisplayString()
                    )
                );
            }
        }

        // (the type of a constant default value of a ParamSpec, or none: of
        // CLong, CULong and Variant, of which there is no constant)
        static SpecialType DefaultValueSpecialType(ParamKind kind) =>
            kind switch
            {
                ParamKind.Boolean => SpecialType.System_Boolean,
                ParamKind.Char => SpecialType.System_SByte,
                ParamKind.UChar => SpecialType.System_Byte,
                ParamKind.Int => SpecialType.System_Int32,
                ParamKind.UInt => SpecialType.System_UInt32,
                ParamKind.Int64 => SpecialType.System_Int64,
                ParamKind.UInt64 => SpecialType.System_UInt64,
                ParamKind.Float => SpecialType.System_Single,
                ParamKind.Double => SpecialType.System_Double,
                ParamKind.String => SpecialType.System_String,
                _ => SpecialType.None,
            };

        // GI1219 of a GType interface that a class lists itself (not only
        // by a parent), one cause at a time:
        // - of one with GObject properties that a bound parent implements,
        //   by a property of its own (or of a parent defined in C#); of none,
        //   C# and GLib take the bound parent's, and of one with methods
        //   only, the class's;
        // - of one that a parent defined in C# implements, of a property
        //   of the class that implements one of its GObject properties
        //   without overriding the parent's (with new, or explicitly): the
        //   parent's doesn't see what GLib sets;
        // - else, for each GObject property of it, of a parent's property
        //   of its name (bound or C#, not an override: the one that
        //   declares the name), which g_object_class_override_property()
        //   takes before the interface's, so that C# and GLib read
        //   different properties;
        // - else of one that implements it and overrides a parent's GObject
        //   property of another name: one C# property of two GObject
        //   properties, of which the generator notifies one;
        // - else of one that it implements by an inherited property, which
        //   the generator doesn't override (GLib finds none).
        static void AnalyzeInterfacePropertiesOfParents(SymbolAnalysisContext ctx, GTypeModel model)
        {
            var type = model.Type;
            var inherited = type.BaseType?.AllInterfaces ?? ImmutableArray<INamedTypeSymbol>.Empty;
            foreach (var iface in model.Interfaces)
            {
                // (the interface that the class lists, of which iface is,
                // as written)
                var listed = type.Interfaces.FirstOrDefault(x =>
                    SymbolEqualityComparer.Default.Equals(x, iface)
                    || x.AllInterfaces.Contains(iface, SymbolEqualityComparer.Default)
                );
                if (listed is null)
                {
                    continue;
                }
                var properties = iface
                    .GetMembers()
                    .OfType<IPropertySymbol>()
                    .Select(x =>
                        (Property: x, Attribute: x.IsStatic ? null : GTypeModel.GPropertyOf(x))
                    )
                    .Where(x => x.Attribute is not null)
                    .Select(x =>
                        (
                            x.Property,
                            Name: GPropertyName.Of(
                                GPropertyModel.NameOf(x.Attribute!),
                                x.Property.Name
                            )
                        )
                    )
                    .ToList();
                if (properties.Count == 0)
                {
                    continue;
                }
                if (inherited.Contains(iface, SymbolEqualityComparer.Default))
                {
                    if (BoundParentImplementing(type.BaseType, iface) is { } bound)
                    {
                        var owner = properties
                            .Select(x =>
                                type.FindImplementationForInterfaceMember(
                                    x.Property
                                )?.ContainingType
                            )
                            .Where(x =>
                                x is { TypeKind: TypeKind.Class } && GTypeModel.IsDefinedInCSharp(x)
                            )
                            // (the class itself, if one is its own, which is
                            // to be removed then)
                            .OrderByDescending(x => SymbolEqualityComparer.Default.Equals(x, type))
                            .FirstOrDefault();
                        if (owner is null)
                        {
                            continue;
                        }
                        ctx.ReportDiagnostic(
                            Diagnostic.Create(
                                InterfaceOfBoundParent,
                                type.Locations[0],
                                type.Name,
                                iface.Name,
                                bound.Name,
                                string.Join(", ", properties.Select(x => $"'{x.Name}'")),
                                listed.Name,
                                owner.Name,
                                SymbolEqualityComparer.Default.Equals(owner, type)
                                    ? $", and remove the properties of '{type.Name}' that implement those of '{iface.Name}'"
                                    : ""
                            )
                        );
                        continue;
                    }
                    foreach (var (property, name) in properties)
                    {
                        if (
                            type.FindImplementationForInterfaceMember(property)
                                is not IPropertySymbol implementation
                            || !SymbolEqualityComparer.Default.Equals(
                                implementation.ContainingType,
                                type
                            )
                            || type.BaseType?.FindImplementationForInterfaceMember(property)
                                is not IPropertySymbol parent
                        )
                        {
                            continue;
                        }
                        var overrides = false;
                        for (
                            var o = implementation.OverriddenProperty;
                            o is not null;
                            o = o.OverriddenProperty
                        )
                        {
                            overrides |= SymbolEqualityComparer.Default.Equals(o, parent);
                        }
                        if (overrides)
                        {
                            continue;
                        }
                        var parentName = parent.ExplicitInterfaceImplementations.IsEmpty
                            ? $"{parent.ContainingType.Name}.{parent.Name}"
                            : $"{parent.ContainingType.Name}.{iface.Name}.{property.Name}";
                        var self = Self(type, iface, property, implementation);
                        ctx.ReportDiagnostic(
                            Diagnostic.Create(
                                InterfacePropertyOfImplementingParent,
                                implementation.Locations[0],
                                self,
                                InterfacePropertyName(property),
                                name,
                                parentName,
                                (parent.IsVirtual || parent.IsAbstract || parent.IsOverride)
                                && !parent.IsSealed
                                    ? $"declare it 'public override', of '{parentName}'"
                                    : $"don't implement '{listed.Name}' in '{type.Name}', and remove '{self}': '{type.Name}' then has the implementation of '{parentName}'"
                            )
                        );
                    }
                    continue;
                }
                foreach (var (property, name) in properties)
                {
                    // (of the property of the class that implements it, if
                    // it declares one, else of the class; none of a CS
                    // error, CS0535 or CS0738)
                    if (
                        type.FindImplementationForInterfaceMember(property)
                        is not IPropertySymbol implementation
                    )
                    {
                        continue;
                    }
                    var declared = SymbolEqualityComparer.Default.Equals(
                        implementation.ContainingType,
                        type
                    );
                    var self = declared ? Self(type, iface, property, implementation) : type.Name;
                    var location = declared ? implementation.Locations[0] : type.Locations[0];
                    // (of a property that overrides a parent's GObject
                    // property, of its name or another)
                    var overridden =
                        declared
                        && implementation.OverriddenProperty is { } o
                        && GPropertyModel.Of(o) is { IsRegistered: true, IsInstance: true }
                            ? o
                            : null;
                    if (ParentPropertyOfName(type.BaseType, name) is var (parent, owner))
                    {
                        var parentName = $"{owner.Name}.{parent.Name}";
                        ctx.ReportDiagnostic(
                            Diagnostic.Create(
                                InterfacePropertyOfParent,
                                location,
                                self,
                                InterfacePropertyName(property),
                                name,
                                parentName,
                                !SymbolEqualityComparer.Default.Equals(
                                        owner.ContainingAssembly,
                                        type.ContainingAssembly
                                    )
                                        ? $"don't implement '{listed.Name}' in a subclass of '{owner.Name}'"
                                    : overridden is not null
                                        ? $"give '{parentName}' another GObject name, by its [GProperty], and declare '{self}' with new, not override"
                                    : $"give '{parentName}' another GObject name, by its [GProperty]"
                            )
                        );
                        continue;
                    }
                    if (overridden is not null)
                    {
                        ctx.ReportDiagnostic(
                            Diagnostic.Create(
                                InterfacePropertyOverridesOther,
                                location,
                                self,
                                InterfacePropertyName(property),
                                name,
                                $"{overridden.ContainingType.Name}.{overridden.Name}",
                                GPropertyModel.Of(overridden)!.Name
                            )
                        );
                        continue;
                    }
                    // (by an inherited property of a class, which the
                    // generator doesn't override, of no GObject property of
                    // the name: GLib finds none; of a GObject property of
                    // another name, not by an override, as above)
                    if (!declared && implementation.ContainingType.TypeKind == TypeKind.Class)
                    {
                        var overridable =
                            (
                                implementation.IsVirtual
                                || implementation.IsAbstract
                                || implementation.IsOverride
                            )
                            && !implementation.IsSealed
                            && GPropertyModel.Of(implementation) is not { IsRegistered: true };
                        ctx.ReportDiagnostic(
                            Diagnostic.Create(
                                InterfacePropertyNotFound,
                                location,
                                type.Name,
                                InterfacePropertyName(property),
                                name,
                                $"{implementation.ContainingType.Name}.{implementation.Name}",
                                overridable
                                    ? $"override '{implementation.Name}' in '{type.Name}'"
                                    : $"declare the property '{property.Name}' in '{type.Name}', with new and the accessors of '{InterfacePropertyName(property)}'"
                            )
                        );
                    }
                }
            }
        }

        // (a property of the class that implements an interface's, as
        // written)
        static string Self(
            INamedTypeSymbol type,
            INamedTypeSymbol iface,
            IPropertySymbol property,
            IPropertySymbol implementation
        ) =>
            implementation.ExplicitInterfaceImplementations.IsEmpty
                ? $"{type.Name}.{implementation.Name}"
                : $"{type.Name}.{iface.Name}.{property.Name}";

        // (the nearest bound class, from from up, that implements iface)
        static INamedTypeSymbol? BoundParentImplementing(
            INamedTypeSymbol? from,
            INamedTypeSymbol iface
        )
        {
            for (var t = from; t is not null; t = t.BaseType)
            {
                if (
                    !GTypeModel.IsDefinedInCSharp(t)
                    && t.AllInterfaces.Contains(iface, SymbolEqualityComparer.Default)
                )
                {
                    return t;
                }
            }
            return null;
        }

        // (a parent's GObject property of the name, from from up, bound
        // classes too: its own, not an override (the one that declares the
        // name), or of a GType interface that it lists; of a class defined
        // in C#, one that the runtime installs, GI1201 and GI1202 else;
        // with the class that has it)
        static (IPropertySymbol Property, INamedTypeSymbol Owner)? ParentPropertyOfName(
            INamedTypeSymbol? from,
            string name
        )
        {
            for (var t = from; t is not null; t = t.BaseType)
            {
                var csharp = GTypeModel.IsDefinedInCSharp(t);
                foreach (var property in t.GetMembers().OfType<IPropertySymbol>())
                {
                    if (
                        !property.IsStatic
                        && GPropertyModel.Of(property) is { Original: null } p
                        && p.Name == name
                        && (!csharp || p.IsRegistered && p.IsInstance && p.Kind is not null)
                    )
                    {
                        return (property, t);
                    }
                }
                foreach (var iface in t.Interfaces.SelectMany(x => x.AllInterfaces.Add(x)))
                {
                    foreach (var property in iface.GetMembers().OfType<IPropertySymbol>())
                    {
                        if (
                            !property.IsStatic
                            && GTypeModel.GPropertyOf(property) is AttributeData attribute
                            && GPropertyModel.IsGTypeInterface(iface)
                            && GPropertyName.Of(GPropertyModel.NameOf(attribute), property.Name)
                                == name
                        )
                        {
                            return (property, t);
                        }
                    }
                }
            }
            return null;
        }

        // the GObject names of the properties that a class has from its
        // parents and its GType interfaces, by [GProperty] (not of a proxy's
        // properties: they have none)
        static HashSet<string> InheritedNames(GTypeModel model)
        {
            var names = new HashSet<string>();
            var members = model.Interfaces.SelectMany(x => x.GetMembers());
            for (var t = model.Parent; t is not null; t = t.BaseType)
            {
                members = members.Concat(t.GetMembers());
            }
            foreach (var property in members.OfType<IPropertySymbol>())
            {
                if (
                    !property.IsStatic
                    && !property.IsIndexer
                    && (
                        property.ContainingType.TypeKind == TypeKind.Interface
                        || property.DeclaredAccessibility == Accessibility.Public
                        || GPropertyModel.InterfacePropertyOf(property) is not null
                    )
                    && GPropertyModel.GObjectName(property) is string name
                )
                {
                    names.Add(name);
                }
            }
            return names;
        }

        // the property whose [GProperty] and [DefaultValue] make the ParamSpec
        // of a construct property of a class defined in C#, which GLib sets
        // while it creates the object, by the setter (GI1204): its own, the
        // one that it overrides, or a GType interface's that it implements
        static IPropertySymbol? ConstructPropertyOf(IPropertySymbol property, Context c)
        {
            var type = property.ContainingType;
            if (
                property.IsStatic
                || property.IsIndexer
                || !GTypeModel.IsObject(type)
                // (of a class with only an inherited [GType]: GI1101 instead)
                || !GTypeModel.IsDefinedInCSharp(type)
            )
            {
                return null;
            }
            if (GPropertyModel.Of(property) is not { IsRegistered: true } p)
            {
                return null;
            }
            var ifaceProperty = p.InterfaceProperty;
            if (p.ImplementsInterfaceGProperty)
            {
                // (GLib copies the flags of a GType interface's)
                return
                    GTypeModel.AttributeOf(ifaceProperty!.ContainingType, GTypeModel.GTypeAttribute)
                        is not null
                    && property.SetMethod is not null
                    && GPropertyModel.IsConstructAttribute(GTypeModel.GPropertyOf(ifaceProperty)!)
                    ? ifaceProperty
                    : null;
            }
            if (property.OverriddenProperty is IPropertySymbol parentProperty)
            {
                // (of the class that registers it: GLib overrides it, with
                // its flags, in the others)
                var root = parentProperty;
                while (root.OverriddenProperty is IPropertySymbol overridden)
                {
                    root = overridden;
                }
                return
                    GTypeModel.AttributeOf(root, GTypeModel.GPropertyAttribute)
                        is AttributeData rootAttribute
                    && GPropertyModel.IsConstructAttribute(rootAttribute)
                    ? root
                    : null;
            }
            return p.IsConstruct && property.SetMethod is not null ? property : null;
        }

        // GI1204: not of the default value (of [DefaultValue], or of the
        // type), which GLib sets the same
        static void AnalyzeInitializer(OperationAnalysisContext ctx, Context c)
        {
            var initializer = (IPropertyInitializerOperation)ctx.Operation;
            foreach (var property in initializer.InitializedProperties)
            {
                if (ConstructPropertyOf(property, c) is not IPropertySymbol constructProperty)
                {
                    continue;
                }
                var attribute = Context.Attribute(constructProperty, c.DefaultValue);
                // (as ObjectClass: of its type, as the property's, or null)
                // (not of [DefaultValue(Type, string)], which converts the
                // string at run time)
                if (
                    attribute is not null
                    && (
                        attribute.ConstructorArguments.Length != 1
                        || attribute.ConstructorArguments[0].Kind == TypedConstantKind.Array
                    )
                )
                {
                    continue;
                }
                var defaultValue = attribute?.ConstructorArguments.FirstOrDefault().Value;
                // (not of a value of another type, which ObjectClass can't
                // unbox as the property's)
                if (
                    defaultValue is not null
                    && !SymbolEqualityComparer.Default.Equals(
                        attribute!.ConstructorArguments[0].Type,
                        constructProperty.Type.WithNullableAnnotation(NullableAnnotation.None)
                    )
                )
                {
                    continue;
                }
                var constant = initializer.Value.ConstantValue;
                var same = (
                    constant.HasValue
                        && (
                            defaultValue is null
                                ? IsDefault(constant.Value)
                                : Equals(constant.Value, defaultValue)
                        )
                    || defaultValue is "" && IsStringEmpty(initializer.Value)
                    || defaultValue is null && IsTypeDefault(initializer.Value)
                );
                if (!same)
                {
                    ctx.ReportDiagnostic(
                        Diagnostic.Create(
                            ConstructInitializer,
                            initializer.Syntax.GetLocation(),
                            property.Name
                        )
                    );
                }
            }
        }

        // (the default of a type: null, false or 0)
        static bool IsDefault(object? value) =>
            value
                is null
                    or false
                    or '\0'
                    or (sbyte)0
                    or (byte)0
                    or (short)0
                    or (ushort)0
                    or 0
                    or 0u
                    or 0L
                    or 0ul
                    or 0f
                    or 0d
                    or 0m;

        // (default(T), or IntPtr.Zero, which are not constants)
        static bool IsTypeDefault(IOperation operation)
        {
            while (operation is IConversionOperation conversion)
            {
                operation = conversion.Operand;
            }
            return operation
                is IDefaultValueOperation
                    or IFieldReferenceOperation
                    {
                        Field:
                        {
                            Name: "Zero",
                            ContainingType.SpecialType: SpecialType.System_IntPtr
                                or SpecialType.System_UIntPtr,
                        },
                    };
        }

        // (string.Empty, which is not a constant)
        static bool IsStringEmpty(IOperation operation)
        {
            while (operation is IConversionOperation conversion)
            {
                operation = conversion.Operand;
            }
            return operation
                is IFieldReferenceOperation
                {
                    Field: { Name: "Empty", ContainingType.SpecialType: SpecialType.System_String },
                };
        }

        // the property of an interface that it implements (with
        // [GProperty], as ReflectionExtensions.TryGetMatchingInterfacePropertyInfo())
        static void AnalyzeEvents(SymbolAnalysisContext ctx, Context c, GTypeModel model)
        {
            // the signal names of the parents (of the [GSignal] events of the
            // classes defined in C# and of the proxies) and of the GType
            // interfaces, which GLib refuses again (as signal_id_lookup()
            // looks them up), as an override of one of their events
            var names = new Dictionary<string, IEventSymbol>();
            var others = new List<INamedTypeSymbol>();
            for (var t = model.Parent; t is not null; t = t.BaseType)
            {
                others.Add(t);
            }
            others.AddRange(model.Interfaces);
            foreach (var t in others)
            {
                // (as GetEvents(): public, static ones too)
                foreach (
                    var @event in t.GetMembers()
                        .OfType<IEventSymbol>()
                        .Where(x => x.DeclaredAccessibility == Accessibility.Public)
                )
                {
                    if (
                        GSignalModel.Of(@event) is GSignalModel parentSignal
                        && !names.ContainsKey(parentSignal.Name)
                    )
                    {
                        names.Add(parentSignal.Name, @event);
                    }
                }
            }

            foreach (var signal in model.Signals)
            {
                var @event = signal.Symbol;
                var attribute = signal.Attribute;
                if (!IsSignalShape(signal, ctx.CancellationToken))
                {
                    ctx.ReportDiagnostic(
                        Diagnostic.Create(SignalEvent, @event.Locations[0], @event.Name)
                    );
                    // (not registered if not public)
                    if (!signal.IsRegistered)
                    {
                        continue;
                    }
                }

                // (validated as it is, as Signal.ValidateName() does; then
                // canonical)
                var rawName = signal.RawName;
                var name = signal.Name;
                if (!signalName.IsMatch(rawName))
                {
                    // (of its own [GSignal], or of the event that it overrides)
                    var own =
                        GTypeModel.AttributeOf(@event, GTypeModel.GSignalAttribute) is not null;
                    ctx.ReportDiagnostic(
                        Diagnostic.Create(
                            SignalName,
                            (
                                own
                                    ? attribute
                                        .ApplicationSyntaxReference?.GetSyntax(
                                            ctx.CancellationToken
                                        )
                                        .GetLocation()
                                    : null
                            ) ?? @event.Locations[0],
                            rawName,
                            @event.Name
                        )
                    );
                }
                else if (names.TryGetValue(name, out var first))
                {
                    // (of one that implements a bound interface's event of
                    // the signal, which connects its handlers to the signal:
                    // that one goes, or, of an abstract one, which the class
                    // implements, it connects them too; any other, of
                    // another name, whatever else is reported of it, which
                    // is independent)
                    var implements =
                        first.ContainingType.TypeKind == TypeKind.Interface
                        && !GTypeModel.IsDefinedInCSharp(first.ContainingType)
                        && SymbolEqualityComparer.Default.Equals(
                            @event.ContainingType.FindImplementationForInterfaceMember(first),
                            @event
                        );
                    ctx.ReportDiagnostic(
                        Diagnostic.Create(
                            DuplicateSignalName,
                            @event.Locations[0],
                            @event.Name,
                            name,
                            first.ContainingType.Name + "." + first.Name,
                            !implements
                                    ? $"give '{@event.Name}' another signal name, by its [GSignal(\"…\")]"
                                : first.AddMethod is { IsAbstract: false }
                                    ? $"remove '{@event.Name}': '{first.ContainingType.Name}.{first.Name}', which it implements, connects the handlers added to it to the signal"
                                : $"remove its [GSignal], and give it the accessors 'add => AddEventSignalHandler(\"{name}\", value);' and 'remove => RemoveEventSignalHandler(\"{name}\", value);', which connect the handlers added to it to the signal, as '{first.ContainingType.Name}.{first.Name}', which it implements, has none"
                        )
                    );
                }
                else
                {
                    names.Add(name, @event);
                }

                foreach (var t in signal.InvalidTypes)
                {
                    ctx.ReportDiagnostic(
                        Diagnostic.Create(
                            SignalType,
                            @event.Locations[0],
                            @event.Name,
                            t.ToDisplayString()
                        )
                    );
                }

                // (G_SIGNAL_RUN_CLEANUP: GLib invokes the class closure,
                // which raises the event, in the cleanup stage, whose return
                // value it doesn't accumulate; of When, an EmissionStage; of
                // a signal that the runtime installs, not GI1208's)
                if (
                    signal.InvalidTypes.Length == 0
                    && @event.Type
                        is INamedTypeSymbol
                        {
                            DelegateInvokeMethod:
                            {
                                ReturnsVoid: false,
                                ReturnsByRef: false,
                                ReturnsByRefReadonly: false
                            } invoke,
                        }
                    && attribute.NamedArguments.FirstOrDefault(x => x.Key == "When").Value.Value
                        is 2
                )
                {
                    ctx.ReportDiagnostic(
                        Diagnostic.Create(
                            CleanupReturn,
                            @event.Locations[0],
                            @event.Name,
                            invoke.ReturnType.ToDisplayString()
                        )
                    );
                }
            }
        }

        // the GType names of the proxies and of the types that the runtime
        // registers of a referenced assembly, by its symbol, which the
        // compilations of a project share (as the IDE has them) while they
        // bind the reference alike: not one that resolves more or fewer of
        // the parents of its classes, whose registration depends on them
        // (RS1008: the table holds its keys weakly, and its values are
        // strings, so it keeps no compilation alive)
#pragma warning disable RS1008
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<
            IAssemblySymbol,
            Dictionary<string, string>
        > referenceNames = new();
#pragma warning restore RS1008

        static void ReportDuplicateNames(CompilationAnalysisContext ctx, Context c)
        {
            if (c.Names.IsEmpty)
            {
                return;
            }
            // (the names of the GTypes that GLib has: of the proxies of the
            // compilation, and of the proxies and the types that the runtime
            // registers of the references that reference GISharp, which only
            // they can have)
            var own = new Dictionary<string, INamedTypeSymbol>();
            AddProxies(
                ctx.Compilation.Assembly.GlobalNamespace,
                own,
                c,
                all: false,
                ctx.CancellationToken
            );
            var proxies = own.ToDictionary(x => x.Key, x => x.Value.ToDisplayString());
            var runtime = c.GType!.ContainingAssembly;
            foreach (var reference in ctx.Compilation.References)
            {
                if (
                    ctx.Compilation.GetAssemblyOrModuleSymbol(reference) is IAssemblySymbol assembly
                    && (
                        SymbolEqualityComparer.Default.Equals(assembly, runtime)
                        || assembly.Modules.Any(m =>
                            m.ReferencedAssemblySymbols.Any(x =>
                                SymbolEqualityComparer.Default.Equals(x, runtime)
                            )
                        )
                    )
                )
                {
                    var names = referenceNames.GetValue(assembly, _ =>
                    {
                        var found = new Dictionary<string, INamedTypeSymbol>();
                        AddProxies(
                            assembly.GlobalNamespace,
                            found,
                            c,
                            all: true,
                            ctx.CancellationToken
                        );
                        return found.ToDictionary(y => y.Key, y => y.Value.ToDisplayString());
                    });
                    foreach (var name in names)
                    {
                        if (!proxies.ContainsKey(name.Key))
                        {
                            proxies.Add(name.Key, name.Value);
                        }
                    }
                }
            }
            foreach (var entry in c.Names)
            {
                if (proxies.TryGetValue(entry.Key, out var proxy))
                {
                    foreach (var (type, location) in entry.Value)
                    {
                        ctx.ReportDiagnostic(
                            Diagnostic.Create(
                                DuplicateGTypeName,
                                location,
                                entry.Key,
                                type.ToDisplayString(),
                                proxy
                            )
                        );
                    }
                    continue;
                }
                if (glibNames.Contains(entry.Key))
                {
                    foreach (var (type, location) in entry.Value)
                    {
                        ctx.ReportDiagnostic(
                            Diagnostic.Create(
                                DuplicateGLibName,
                                location,
                                entry.Key,
                                type.ToDisplayString()
                            )
                        );
                    }
                    continue;
                }
                var types = entry
                    .Value.OrderBy(x => x.Type.ToDisplayString(), System.StringComparer.Ordinal)
                    .ToList();
                if (types.Count < 2)
                {
                    continue;
                }
                foreach (var (type, location) in types)
                {
                    var other = types.First(x =>
                        !SymbolEqualityComparer.Default.Equals(x.Type, type)
                    );
                    ctx.ReportDiagnostic(
                        Diagnostic.Create(
                            DuplicateGTypeName,
                            location,
                            entry.Key,
                            type.ToDisplayString(),
                            other.Type.ToDisplayString()
                        )
                    );
                }
            }
        }

        // (of the proxies, or also of the types that the runtime registers)
        static void AddProxies(
            INamespaceOrTypeSymbol container,
            Dictionary<string, INamedTypeSymbol> proxies,
            Context c,
            bool all,
            System.Threading.CancellationToken cancellationToken
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var member in container.GetMembers())
            {
                if (member is INamespaceSymbol ns)
                {
                    AddProxies(ns, proxies, c, all, cancellationToken);
                }
                else if (member is INamedTypeSymbol type)
                {
                    var name =
                        GTypeModel.AttributeOf(type, GTypeModel.GTypeAttribute)
                            is AttributeData attribute
                        && GTypeModel.IsProxy(attribute)
                            ? GTypeModel.GTypeName(type, attribute)
                        : all ? GTypeModel.RegisteredName(type)
                        : null;
                    if (name is not null && !proxies.ContainsKey(name))
                    {
                        proxies.Add(name, type);
                    }
                    AddProxies(type, proxies, c, all, cancellationToken);
                }
            }
        }
    }
}
