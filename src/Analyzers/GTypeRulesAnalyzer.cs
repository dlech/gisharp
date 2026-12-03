// SPDX-License-Identifier: MIT

using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text.RegularExpressions;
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

        internal static readonly DiagnosticDescriptor WrongBaseConstructor = new(
            "GI1102",
            "A constructor of a class defined in C# must chain to base(PropertyValues)",
            "This constructor of '{0}' chains to '{1}', which creates an object of the parent's GType (or none); chain to base(PropertyValues), as base(PropertyValues.Empty), or to another constructor of '{0}'",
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
            "The GType name '{0}' of '{1}' is also the name of '{2}': GLib registers only one of them",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true,
            customTags: WellKnownDiagnosticTags.CompilationEnd
        );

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

        internal static readonly DiagnosticDescriptor NoChainUp = new(
            "GI1107",
            "An override of a virtual method of Object must chain up",
            "'{0}' should call base.{1}(): GLib needs the parent's implementation",
            Category,
            DiagnosticSeverity.Warning,
            isEnabledByDefault: true
        );

        // (of an override of a method that a parent re-abstracts, which no
        // override can call)
        internal static readonly DiagnosticDescriptor NoChainUpAbstract = new(
            "GI1107",
            "An override of a virtual method of Object must chain up",
            "'{0}' cannot call base.{1}(), which '{2}' makes abstract: GLib needs the implementation of {1}() that '{2}' overrides",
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

        internal static readonly DiagnosticDescriptor ParameterlessConstructorBody = new(
            "GI1110",
            "The constructor of a class defined in C# that can be called without arguments should do nothing",
            "The constructor of '{0}' that can be called without arguments does work that is skipped for an object that GLib creates (as GtkBuilder does); do it in DoConstructed(), or initialize members where they are declared",
            Category,
            DiagnosticSeverity.Warning,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor PropertyNotRegistered = new(
            "GI1201",
            "A property with [GProperty] must be public",
            "'{0}' has [GProperty], but it is not registered: only public properties and explicit implementations of the properties of an interface are",
            Category,
            DiagnosticSeverity.Warning,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor PropertyType = new(
            "GI1202",
            "The type of a property with [GProperty] must have a GType",
            "The type '{1}' of the property '{0}' has no GType that a property can have: it must be a subclass of Object, an enum or a boxed type with [GType], or one of bool, sbyte, byte, int, uint, long, ulong, float, double, CLong, CULong, string, IntPtr, GType and Variant",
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
            "The property '{0}' has the GObject name '{1}', as '{2}' has",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor SignalEvent = new(
            "GI1206",
            "An event with [GSignal] must be a public field-like instance event",
            "The event '{0}' has [GSignal], but it is not a public field-like instance event (with no add and remove accessors), which GLib's signal calls",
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
            "The parameter and return types of a signal must have a GType",
            "The type '{1}' of the signal '{0}' has no GType (or is by reference): it must be a type with [GType] or one of void, bool, sbyte, byte, int, uint, long, ulong, float, double, CLong, CULong, string, IntPtr, GType, Object, ParamSpec and Variant",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor PropertyName = new(
            "GI1209",
            "A GObject property name must be valid",
            "The GObject name '{0}' of the property '{1}' is not valid: it must start with a letter, followed by letters, digits, '-' and '_'",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor DuplicateSignalName = new(
            "GI1210",
            "A signal name must be unique in the class and its parents",
            "The event '{0}' has the signal name '{1}', as '{2}' has",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor OverrideNotGProperty = new(
            "GI1212",
            "A property with [GProperty] can only override a GObject property",
            "'{0}' overrides or implements '{1}', which is not a GObject property (with [GProperty], of a parent or of an interface with [GType]): GLib overrides it by its name, and finds none",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor OverrideName = new(
            "GI1213",
            "A property with [GProperty] must override a GObject property by its name",
            "'{0}' has the GObject name '{1}', but it overrides or implements '{2}', whose GObject name is '{3}': GLib overrides a property by its name, and finds none",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor PropertyKind = new(
            "GI1211",
            "A property with [GProperty] must be an instance property, not an indexer",
            "'{0}' has [GProperty], but it is static or an indexer, which GLib can't get or set",
            Category,
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        [
            NoGType,
            WrongBaseConstructor,
            WrappingConstructor,
            HandleConstructorNotWrapping,
            InvalidGTypeName,
            DuplicateGTypeName,
            EnumType,
            NoImplementationInterface,
            NoChainUp,
            NoChainUpAbstract,
            NotObject,
            ParentNoGType,
            ParameterlessConstructorBody,
            PropertyNotRegistered,
            PropertyType,
            ConstructNoSetter,
            ConstructInitializer,
            DuplicatePropertyName,
            SignalEvent,
            SignalName,
            SignalType,
            PropertyName,
            DuplicateSignalName,
            PropertyKind,
            OverrideNotGProperty,
            OverrideName,
        ];

        // the virtual methods of Object whose overrides must chain up
        static readonly ImmutableHashSet<string> chainUp = ImmutableHashSet.Create(
            "DoConstructed",
            "DoDispose",
            "DoFinalize"
        );

        // as GType.AssertGTypeName() (\z: $ matches before a final newline)
        static readonly Regex gtypeName = new("^[A-Za-z_][0-9A-Za-z_\\-\\+]{2,}\\z");

        // as Signal.ValidateName(), and GLib's g_signal_is_valid_name()
        static readonly Regex signalName = new("^[a-zA-Z](?:[a-zA-Z0-9_]*|[a-zA-Z0-9-]*)\\z");

        // as GLib's g_param_spec_is_valid_name()
        static readonly Regex propertyName = new("^[A-Za-z][A-Za-z0-9_-]*\\z");

        // the types that TypeExtensions maps to a GType that a signal can
        // have, other than the special types and the ones with [GType] (not
        // the abstract Boxed or Enum, of an abstract value type)
        static readonly ImmutableHashSet<string> mappedTypes = ImmutableHashSet.Create(
            "System.Runtime.InteropServices.CLong",
            "System.Runtime.InteropServices.CULong",
            "GISharp.Runtime.ByteString",
            "GISharp.Runtime.Utf8",
            "GISharp.Runtime.Filename",
            "GISharp.Runtime.GType",
            "GISharp.Lib.GObject.ParamSpec",
            "GISharp.Lib.GObject.Object",
            "GISharp.Lib.GLib.Variant"
        );

        // the types that a property can have, other than the special types,
        // and the subclasses of Object, enums and boxed types with [GType]:
        // the ones whose fundamental GType InitManagedClass() has a ParamSpec
        // for (not GInterface, GParam, or the abstract Boxed or Enum)
        static readonly ImmutableHashSet<string> propertyTypes = ImmutableHashSet.Create(
            "System.Runtime.InteropServices.CLong",
            "System.Runtime.InteropServices.CULong",
            "GISharp.Runtime.ByteString",
            "GISharp.Runtime.Utf8",
            "GISharp.Runtime.Filename",
            "GISharp.Runtime.GType",
            "GISharp.Lib.GObject.Object",
            "GISharp.Lib.GLib.Variant"
        );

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

            public readonly INamedTypeSymbol? Boxed = compilation.GetTypeByMetadataName(
                "GISharp.Runtime.Boxed"
            );
            public readonly INamedTypeSymbol? Object = compilation.GetTypeByMetadataName(
                "GISharp.Lib.GObject.Object"
            );
            public readonly INamedTypeSymbol? GType = compilation.GetTypeByMetadataName(
                "GISharp.Runtime.GTypeAttribute"
            );
            public readonly INamedTypeSymbol? GProperty = compilation.GetTypeByMetadataName(
                "GISharp.Runtime.GPropertyAttribute"
            );
            public readonly INamedTypeSymbol? GSignal = compilation.GetTypeByMetadataName(
                "GISharp.Runtime.GSignalAttribute"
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

            public bool IsObject(ITypeSymbol type)
            {
                for (var t = type.BaseType; t is not null; t = t.BaseType)
                {
                    if (SymbolEqualityComparer.Default.Equals(t, Object))
                    {
                        return true;
                    }
                }
                return false;
            }

            // (with [GType], not a proxy for an unmanaged type)
            public bool IsDefinedInCSharp(ITypeSymbol type) =>
                Attribute(type, GType) is AttributeData attribute && !IsProxy(attribute);

            // the [GType] of its nearest parent that has one, if the runtime
            // registers a subclass of Object without [GType] of its own by it
            // (the attribute is inherited): one defined in C# without a name
            // (by a proxy's, it finds no GType of its own; by a name, it
            // registers the name again)
            public AttributeData? InheritedGType(ITypeSymbol type)
            {
                if (Attribute(type, GType) is not null || !IsObject(type))
                {
                    return null;
                }
                for (var t = type.BaseType; t is not null; t = t.BaseType)
                {
                    if (Attribute(t, GType) is AttributeData attribute)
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
            public bool IsRegisteredInCSharp(ITypeSymbol type) =>
                IsDefinedInCSharp(type) || InheritedGType(type) is not null;

            // its own, or of a property that it overrides (as the runtime gets
            // it: the attribute is inherited)
            public AttributeData? GPropertyOf(IPropertySymbol property)
            {
                for (var p = property; p is not null; p = p.OverriddenProperty)
                {
                    if (Attribute(p, GProperty) is AttributeData attribute)
                    {
                        return attribute;
                    }
                }
                return null;
            }

            public AttributeData? GSignalOf(IEventSymbol @event)
            {
                for (var e = @event; e is not null; e = e.OverriddenEvent)
                {
                    if (Attribute(e, GSignal) is AttributeData attribute)
                    {
                        return attribute;
                    }
                }
                return null;
            }

            public bool IsObjectConstructor(IMethodSymbol constructor) =>
                constructor.Parameters.Length == 0
                && SymbolEqualityComparer.Default.Equals(constructor.ContainingType, Object);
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
                start.RegisterCompilationEndAction(ctx => ReportDuplicateNames(ctx, c));
            });
        }

        static void AnalyzeType(SymbolAnalysisContext ctx, Context c)
        {
            var type = (INamedTypeSymbol)ctx.Symbol;
            var attribute = Context.Attribute(type, c.GType);
            var inherited = false;
            if (attribute is null)
            {
                if (type.TypeKind != TypeKind.Class || !c.IsObject(type))
                {
                    return;
                }
                // (registered by the [GType] of a parent: Object(PropertyValues)
                // still refuses to create it, unless it is abstract)
                attribute = c.InheritedGType(type);
                inherited = attribute is not null;
                // (members to register, or the constructor that the compiler
                // declares, or a primary constructor, by an implicit base() to
                // Object(), which refuses a subclass, or to one that creates
                // an object, which Object(PropertyValues) refuses)
                if (
                    !inherited && NeedsGType(type, c)
                    || !(inherited && type.IsAbstract)
                        // (an inherited primary constructor for a handle gets
                        // GI1102 instead, as an explicit one)
                        && !(
                            inherited
                            && IsPrimaryHandleConstructor(type)
                            && HasParentHandleConstructor(type, c, ctx.CancellationToken)
                        )
                        && ImplicitBaseConstructor(type, c) is IMethodSymbol target
                        && (CreatesObject(target, c) || c.IsObjectConstructor(target))
                )
                {
                    ctx.ReportDiagnostic(Diagnostic.Create(NoGType, type.Locations[0], type.Name));
                }
                if (attribute is null)
                {
                    return;
                }
            }
            if (IsProxy(attribute))
            {
                return;
            }

            var location = inherited
                ? type.Locations[0]
                : attribute
                    .ApplicationSyntaxReference?.GetSyntax(ctx.CancellationToken)
                    .GetLocation()
                    ?? type.Locations[0];
            if (GTypeName(type, attribute) is string name)
            {
                if (!gtypeName.IsMatch(name))
                {
                    ctx.ReportDiagnostic(
                        Diagnostic.Create(InvalidGTypeName, location, name, type.Name)
                    );
                }
                else
                {
                    c.Names.GetOrAdd(name, _ => new()).Add((type, location));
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
                return;
            }

            if (type.TypeKind != TypeKind.Class || !c.IsObject(type))
            {
                ctx.ReportDiagnostic(Diagnostic.Create(NotObject, type.Locations[0], type.Name));
                return;
            }

            // (registering the class registers its parent, by its own
            // [GType], or a parent's that it inherits, or, of a generic class
            // without [GType] of a proxy, by the proxy's GType)
            for (
                var t = type.BaseType;
                t is not null && !SymbolEqualityComparer.Default.Equals(t, c.Object);
                t = t.BaseType
            )
            {
                if (
                    Context.Attribute(t, c.GType) is null
                    && c.InheritedGType(t) is null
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
            AnalyzeImplicitConstructor(ctx, c, type, inherited);
            AnalyzeProperties(ctx, c, type);
            AnalyzeEvents(ctx, c, type);
        }

        // (a subclass of Object without [GType] with members to register,
        // not overrides, which are used by the object's type;
        // AnalyzeConstructor() reports one whose constructor creates an
        // object of its GType)
        static bool NeedsGType(INamedTypeSymbol type, Context c) =>
            type.GetMembers()
                .Any(x =>
                    x switch
                    {
                        IPropertySymbol p => !p.IsOverride && c.GPropertyOf(p) is not null,
                        IEventSymbol e => !e.IsOverride && c.GSignalOf(e) is not null,
                        _ => false,
                    }
                );

        // the name that GTypeExtensions.GetGTypeName() gives it: of
        // [GType], or of Type.ToString() (e.g. "Ns-Outer+Inner"), or null
        // for a generic type (GI1005)
        static string? GTypeName(INamedTypeSymbol type, AttributeData attribute) =>
            attribute.ConstructorArguments.FirstOrDefault().Value as string
            ?? (GTypeClassGenerator.IsGeneric(type) ? null : RuntimeGTypeName(type));

        // the name that GTypeExtensions.GetGTypeName() gives a class without
        // a name in [GType] (its own, or one that it inherits): of its
        // Type.ToString() (e.g. "Ns.Outer`1+Inner[System.Int32]" as
        // "Ns-Outer--of--1+InnerSystem-Int32"), with System.Int32 for a type
        // parameter (as of some type argument of a valid name)
        static string RuntimeGTypeName(INamedTypeSymbol type) =>
            RuntimeTypeName(type)
                .Replace('.', '-')
                .Replace("[]", "--Array--")
                .Replace("`", "--of--")
                .Replace("[", "")
                .Replace("]", "");

        // (a generic class without [GType] of a proxy, or one nested in a
        // generic class, a generic type to the runtime, which takes the
        // GType of its parent's _GType, as TypeExtensions.Register(); not of
        // a parent without [GType], which has no _GType of its own)
        static bool IsGenericOfProxy(INamedTypeSymbol type, Context c) =>
            Context.Attribute(type, c.GType) is null
            && GTypeClassGenerator.IsGeneric(type)
            && type.BaseType is INamedTypeSymbol parent
            && IsProxyClass(parent, c);

        // (with [GType] of its own, for an unmanaged type)
        static bool IsProxyClass(INamedTypeSymbol type, Context c) =>
            Context.Attribute(type, c.GType) is AttributeData attribute && IsProxy(attribute);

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
                if (!c.IsRegisteredInCSharp(t))
                {
                    if (
                        SymbolEqualityComparer.Default.Equals(t, c.Object)
                        || IsProxyClass(t, c)
                        || IsGenericOfProxy(t, c)
                    )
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
                    Context.Attribute(t, c.GType)?.ConstructorArguments.FirstOrDefault().Value
                    as string;
                var name = explicitName ?? RuntimeGTypeName(t);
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

        // as TypeExtensions.CheckImplementationInterfaces()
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

        static bool Implements(INamedTypeSymbol type, INamedTypeSymbol iface) =>
            type.AllInterfaces.Any(x =>
                SymbolEqualityComparer.Default.Equals(
                    x.OriginalDefinition,
                    iface.OriginalDefinition
                )
            );

        // (as TypeExtensions.IsInherited(): implemented by the parent class,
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
            INamedTypeSymbol type,
            bool inherited
        )
        {
            // (also of a class that isn't partial, with GI1001: making it
            // partial doesn't fix it if no constructors are generated for it,
            // e.g. for a primary constructor, or for a generic class; of a
            // class registered by a parent's [GType], only to a constructor
            // for a handle, whose proxies GLib makes by its own too)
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
                    needsGType: inherited && !type.IsAbstract
                );
            }
            else if (!inherited && !CreatesObject(target, c))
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
                || !c.IsObject(type)
            )
            {
                return;
            }
            var attribute = Context.Attribute(type, c.GType);
            if (attribute is not null && IsProxy(attribute))
            {
                return;
            }
            var body = (IConstructorBodyOperation)ctx.Operation;
            // (GLib creates an object by the constructor for a handle, and
            // runs no other one, so the one with PropertyValues is reported
            // too; one with parameters to pass is for what only C# can pass;
            // a class without [GType] of its own gets GI1101 instead, unless
            // only a subclass calls the constructor; of a generic class too,
            // where it declares a constructor for a handle by which GLib
            // creates an object of it (g_object_new(): a public one) or of a
            // subclass (one that is not private, of a class that is not
            // sealed; none is generated for a generic class); not of a class
            // whose GType GLib can't register, so creates no object of; of a
            // partial constructor, the declaration has the default values)
            var declared = constructor.PartialDefinitionPart ?? constructor;
            if (
                GTypeClassGenerator.IsCallableWithoutArguments(declared)
                && !GTypeClassGenerator.IsHandleConstructor(declared)
                && (
                    !GTypeClassGenerator.IsGeneric(type)
                    || type.InstanceConstructors.Any(x =>
                        GTypeClassGenerator.IsHandleConstructor(x)
                        && (
                            x.DeclaredAccessibility == Accessibility.Public
                            || !type.IsSealed && x.DeclaredAccessibility != Accessibility.Private
                        )
                    )
                )
                && body.Syntax is ConstructorDeclarationSyntax
                && (
                    body.BlockBody is not null && DoesWork(body.BlockBody)
                    || body.ExpressionBody is not null
                )
                && (
                    c.IsDefinedInCSharp(type)
                    || c.InheritedGType(type) is not null
                        && (type.IsAbstract || IsSubclassOnly(constructor))
                )
                && CanRegister(type, c)
            )
            {
                ctx.ReportDiagnostic(
                    Diagnostic.Create(
                        ParameterlessConstructorBody,
                        constructor.Locations[0],
                        type.Name
                    )
                );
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
                    && (attribute is not null || c.InheritedGType(type) is not null)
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
                    && (attribute is not null || c.InheritedGType(type) is not null)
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
                    && c.InheritedGType(type) is not null
                    && ChainedParentConstructor(target, c, ctx.CancellationToken, out _)
                        is IMethodSymbol next
                    && (CreatesObject(next, c) || c.IsObjectConstructor(next))
                )
                {
                    ctx.ReportDiagnostic(Diagnostic.Create(NoGType, location, type.Name));
                }
                return;
            }
            if (
                attribute is null
                && c.InheritedGType(type) is not null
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
                && c.InheritedGType(type) is not null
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
                var inherited = c.InheritedGType(type) is not null;
                var subclassOnly = type.IsAbstract || IsSubclassOnly(constructor);
                if (
                    (CreatesObject(target, c) || c.IsObjectConstructor(target))
                    && !(inherited && subclassOnly && !c.IsObjectConstructor(target))
                    && !(!inherited && NeedsGType(type, c))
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

        // (a statement that does something: not an empty one, a block of
        // those, a return without a value, a local function, a local
        // declared without a value, or a label on one of those)
        static bool DoesWork(IOperation operation) =>
            operation switch
            {
                IEmptyOperation or ILocalFunctionOperation => false,
                IReturnOperation { ReturnedValue: null } => false,
                IBlockOperation block => block.Operations.Any(DoesWork),
                ILabeledOperation labeled => labeled.Operation is { } x && DoesWork(x),
                IVariableDeclarationGroupOperation group => group.Declarations.Any(x =>
                    x.Initializer is not null || x.Declarators.Any(y => y.Initializer is not null)
                ),
                _ => true,
            };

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
                && (SymbolEqualityComparer.Default.Equals(t, c.Object) || c.IsObject(t))
            || (
                c.IsRegisteredInCSharp(constructor.ContainingType)
                && !GTypeClassGenerator.IsHandleConstructor(constructor)
            );

        static void AnalyzeChainUp(OperationBlockAnalysisContext ctx, Context c)
        {
            if (
                ctx.OwningSymbol is not IMethodSymbol { IsOverride: true } method
                || !chainUp.Contains(method.Name)
                || ctx.OperationBlocks.IsEmpty
            )
            {
                return;
            }
            if (!c.IsRegisteredInCSharp(method.ContainingType))
            {
                // (GLib calls the overrides of a class defined in C# only)
                return;
            }
            var root = method.OverriddenMethod;
            while (root?.OverriddenMethod is not null)
            {
                root = root.OverriddenMethod;
            }
            if (!SymbolEqualityComparer.Default.Equals(root?.ContainingType, c.Object))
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
                            reabstracting.ContainingType.ToDisplayString()
                        )
                        : Diagnostic.Create(
                            NoChainUp,
                            method.Locations[0],
                            method.Name,
                            method.Name
                        )
                );
            }
        }

        static void AnalyzeProperties(SymbolAnalysisContext ctx, Context c, INamedTypeSymbol type)
        {
            // (FindPropertyInfo() refuses two with the name of a registered
            // one, registered or not)
            var names = new Dictionary<string, List<(IPropertySymbol Property, bool Registered)>>();
            foreach (var property in type.GetMembers().OfType<IPropertySymbol>())
            {
                var ifaceProperty = InterfaceProperty(property, c);
                var attribute = c.GPropertyOf(property)
                    ?? (ifaceProperty is null ? null : c.GPropertyOf(ifaceProperty));
                if (attribute is null)
                {
                    continue;
                }

                if (property.IsStatic || property.IsIndexer)
                {
                    ctx.ReportDiagnostic(
                        Diagnostic.Create(PropertyKind, property.Locations[0], property.Name)
                    );
                    continue;
                }

                // (canonical, as GLib has it)
                var name = (
                    attribute.ConstructorArguments.FirstOrDefault().Value as string
                    ?? ifaceProperty?.Name
                    ?? property.Name
                ).Replace('_', '-');
                // (as ObjectClass: public, or non-public with a matching
                // property of an interface)
                var registered =
                    property.DeclaredAccessibility == Accessibility.Public
                    || ifaceProperty is not null;
                if (!names.TryGetValue(name, out var same))
                {
                    names.Add(name, same = []);
                }
                same.Add((property, registered));

                if (!registered)
                {
                    ctx.ReportDiagnostic(
                        Diagnostic.Create(
                            PropertyNotRegistered,
                            property.Locations[0],
                            property.Name
                        )
                    );
                    continue;
                }

                if (!propertyName.IsMatch(name))
                {
                    ctx.ReportDiagnostic(
                        Diagnostic.Create(PropertyName, property.Locations[0], name, property.Name)
                    );
                }

                if (!IsPropertyType(property.Type, c))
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

                // (an override of a property of the parent or of an interface
                // has its flags, of its own [GProperty]: GLib overrides it by
                // its name, so it must be a GObject property: the parent's
                // with [GProperty], unless the class implements an interface's
                // by it, or an interface's with [GType])
                var ifaceGProperty = IsInterfaceGProperty(property, ifaceProperty, c);
                var notGProperty = ifaceGProperty
                    ? Context.Attribute(ifaceProperty!.ContainingType, c.GType) is null
                        ? ifaceProperty
                        : null
                    : property.OverriddenProperty is IPropertySymbol overridden
                    && GObjectName(overridden, c) is null
                        ? overridden
                        : null;
                if (notGProperty is not null)
                {
                    ctx.ReportDiagnostic(
                        Diagnostic.Create(
                            OverrideNotGProperty,
                            property.Locations[0],
                            property.Name,
                            notGProperty.ContainingType.Name + "." + notGProperty.Name
                        )
                    );
                }
                // (by its name: of its own [GProperty], which wins)
                var original = ifaceGProperty ? ifaceProperty : property.OverriddenProperty;
                if (
                    notGProperty is null
                    && original is not null
                    && GObjectName(original, c) is string originalName
                    && originalName != name
                )
                {
                    ctx.ReportDiagnostic(
                        Diagnostic.Create(
                            OverrideName,
                            property.Locations[0],
                            property.Name,
                            name,
                            original.ContainingType.Name + "." + original.Name,
                            originalName
                        )
                    );
                }
                // (an override has the flags of the property that it
                // overrides; AnalyzeInitializer() reports GI1204)
                if (ifaceGProperty || property.OverriddenProperty is not null)
                {
                    continue;
                }
                if (IsConstruct(attribute) && property.SetMethod is null)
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
                    || !same.Any(x => x.Registered) && !InheritedNames(type, c).Contains(entry.Key)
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
                            same[0].Property.Name
                        )
                    );
                }
            }
        }

        // the GObject names of the properties that a class has from its
        // parents and its GType interfaces, by [GProperty] (not of a proxy's
        // properties: they have none)
        static HashSet<string> InheritedNames(INamedTypeSymbol type, Context c)
        {
            var names = new HashSet<string>();
            var members = type
                .AllInterfaces.Where(x =>
                    Context.Attribute(x.OriginalDefinition, c.GType) is not null
                )
                .SelectMany(x => x.GetMembers());
            for (var t = type.BaseType; t is not null; t = t.BaseType)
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
                        || InterfaceProperty(property, c) is not null
                    )
                    && GObjectName(property, c) is string name
                )
                {
                    names.Add(name);
                }
            }
            return names;
        }

        static bool IsConstruct(AttributeData attribute) =>
            attribute.NamedArguments.FirstOrDefault(x => x.Key == "Construct").Value.Value
                is int value
            && value != 0;

        // the canonical GObject name of a property with [GProperty] (of its
        // own, of a property that it overrides, or of an interface's that it
        // implements), as ReflectionExtensions.TryGetGPropertyName()
        static string? GObjectName(IPropertySymbol property, Context c)
        {
            var ifaceProperty = InterfaceProperty(property, c);
            var attribute = c.GPropertyOf(property)
                ?? (ifaceProperty is null ? null : c.GPropertyOf(ifaceProperty));
            return attribute is null
                ? null
                : (
                    attribute.ConstructorArguments.FirstOrDefault().Value as string
                    ?? ifaceProperty?.Name
                    ?? property.Name
                ).Replace('_', '-');
        }

        // (that it implements an interface's GObject property by: not a plain
        // interface's if it overrides the parent's GObject property, which
        // GLib overrides by its name)
        static bool IsInterfaceGProperty(
            IPropertySymbol property,
            IPropertySymbol? ifaceProperty,
            Context c
        ) =>
            ifaceProperty is not null
            && c.GPropertyOf(ifaceProperty) is not null
            && !(
                Context.Attribute(ifaceProperty.ContainingType, c.GType) is null
                && property.OverriddenProperty is IPropertySymbol parentGProperty
                && GObjectName(parentGProperty, c) is not null
            );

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
                || !c.IsObject(type)
                || !c.IsRegisteredInCSharp(type)
            )
            {
                return null;
            }
            var ifaceProperty = InterfaceProperty(property, c);
            var attribute = c.GPropertyOf(property)
                ?? (ifaceProperty is null ? null : c.GPropertyOf(ifaceProperty));
            if (
                attribute is null
                || property.DeclaredAccessibility != Accessibility.Public && ifaceProperty is null
            )
            {
                return null;
            }
            if (IsInterfaceGProperty(property, ifaceProperty, c))
            {
                // (GLib copies the flags of a GType interface's)
                return
                    Context.Attribute(ifaceProperty!.ContainingType, c.GType) is not null
                    && property.SetMethod is not null
                    && IsConstruct(c.GPropertyOf(ifaceProperty)!)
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
                    Context.Attribute(root, c.GProperty) is AttributeData rootAttribute
                    && IsConstruct(rootAttribute)
                    ? root
                    : null;
            }
            return IsConstruct(attribute) && property.SetMethod is not null ? property : null;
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
        static IPropertySymbol? InterfaceProperty(IPropertySymbol property, Context c)
        {
            foreach (var explicitImplementation in property.ExplicitInterfaceImplementations)
            {
                return explicitImplementation;
            }
            // (of a GType interface first: GLib overrides it by its name)
            var ifaces = property.ContainingType.AllInterfaces.OrderBy(x =>
                Context.Attribute(x.OriginalDefinition, c.GType) is null
            );
            foreach (var iface in ifaces)
            {
                foreach (var member in iface.GetMembers().OfType<IPropertySymbol>())
                {
                    // (or a property that overrides it: GetInterfaceMap()
                    // has the override)
                    var implementation =
                        property.ContainingType.FindImplementationForInterfaceMember(member);
                    if (Context.Attribute(member, c.GProperty) is null || implementation is null)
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

        static void AnalyzeEvents(SymbolAnalysisContext ctx, Context c, INamedTypeSymbol type)
        {
            // the signal names of the parents (of the [GSignal] events of the
            // classes defined in C# and of the proxies) and of the GType
            // interfaces, which GLib refuses again (as signal_id_lookup()
            // looks them up), as an override of one of their events
            var names = new Dictionary<string, IEventSymbol>();
            var others = new List<INamedTypeSymbol>();
            for (var t = type.BaseType; t is not null; t = t.BaseType)
            {
                others.Add(t);
            }
            others.AddRange(
                type.AllInterfaces.Where(x =>
                    Context.Attribute(x.OriginalDefinition, c.GType) is not null
                )
            );
            foreach (var t in others)
            {
                // (as GetEvents(): public, static ones too)
                foreach (
                    var @event in t.GetMembers()
                        .OfType<IEventSymbol>()
                        .Where(x => x.DeclaredAccessibility == Accessibility.Public)
                )
                {
                    if (c.GSignalOf(@event) is AttributeData parentAttribute)
                    {
                        var parentName = SignalNameOf(@event, parentAttribute);
                        if (!names.ContainsKey(parentName))
                        {
                            names.Add(parentName, @event);
                        }
                    }
                }
            }

            foreach (var @event in type.GetMembers().OfType<IEventSymbol>())
            {
                var attribute = c.GSignalOf(@event);
                if (attribute is null)
                {
                    continue;
                }
                // (with a field of its name, which the signal's closure gets:
                // not partial, whose implementation has accessors)
                var fieldLike = @event.DeclaringSyntaxReferences.Any(x =>
                    x.GetSyntax(ctx.CancellationToken)
                        is VariableDeclaratorSyntax
                        {
                            Parent.Parent: EventFieldDeclarationSyntax declaration,
                        }
                    && !declaration.Modifiers.Any(m => m.ValueText == "partial")
                );
                if (
                    @event.DeclaredAccessibility != Accessibility.Public
                    || @event.IsStatic
                    || @event.IsAbstract
                    || !fieldLike
                )
                {
                    ctx.ReportDiagnostic(
                        Diagnostic.Create(SignalEvent, @event.Locations[0], @event.Name)
                    );
                    // (not registered if not public)
                    if (@event.DeclaredAccessibility != Accessibility.Public)
                    {
                        continue;
                    }
                }

                // (validated as it is, as Signal.ValidateName() does; then
                // canonical)
                var rawName =
                    attribute.ConstructorArguments.FirstOrDefault().Value as string ?? @event.Name;
                var name = SignalNameOf(@event, attribute);
                if (!signalName.IsMatch(rawName))
                {
                    // (of its own [GSignal], or of the event that it overrides)
                    var own = Context.Attribute(@event, c.GSignal) is not null;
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
                    ctx.ReportDiagnostic(
                        Diagnostic.Create(
                            DuplicateSignalName,
                            @event.Locations[0],
                            @event.Name,
                            name,
                            first.ContainingType.Name + "." + first.Name
                        )
                    );
                }
                else
                {
                    names.Add(name, @event);
                }

                if (@event.Type is not INamedTypeSymbol { DelegateInvokeMethod: { } invoke })
                {
                    continue;
                }
                var types = new List<ITypeSymbol>();
                if (invoke.RefKind != RefKind.None || !MapsToGType(invoke.ReturnType, c))
                {
                    types.Add(invoke.ReturnType);
                }
                types.AddRange(
                    invoke
                        .Parameters.Where(p => p.RefKind != RefKind.None || !MapsToGType(p.Type, c))
                        .Select(p => p.Type)
                );
                foreach (var t in types)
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
            }
        }

        // (canonical, as GLib has it: GLib looks a signal up by it)
        static string SignalNameOf(IEventSymbol @event, AttributeData attribute) =>
            (
                attribute.ConstructorArguments.FirstOrDefault().Value as string ?? @event.Name
            ).Replace('_', '-');

        // as ObjectClass.InitManagedClass(), which makes a ParamSpec of the
        // fundamental GType of the property's type
        static bool IsPropertyType(ITypeSymbol type, Context c)
        {
            switch (type.SpecialType)
            {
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
                return false;
            }
            var definition = named.OriginalDefinition;
            if (GenericProxyBase(definition, c) is INamedTypeSymbol proxyBase)
            {
                return IsPropertyType(proxyBase, c);
            }
            if (propertyTypes.Contains(definition.ToDisplayString()))
            {
                return true;
            }
            if (c.InheritedGType(definition) is not null)
            {
                // (one without [GType] of its own has its parent's, inherited)
                return true;
            }
            if (Context.Attribute(definition, c.GType) is null)
            {
                return false;
            }
            return definition.TypeKind switch
            {
                TypeKind.Enum => true,
                TypeKind.Struct => true,
                TypeKind.Class => c.IsObject(definition) || IsBoxed(definition, c),
                _ => false,
            };
        }

        // (a subclass of Boxed: its fundamental GType is GBoxed)
        static bool IsBoxed(INamedTypeSymbol type, Context c)
        {
            for (var t = type.BaseType; t is not null; t = t.BaseType)
            {
                if (SymbolEqualityComparer.Default.Equals(t, c.Boxed))
                {
                    return true;
                }
            }
            return false;
        }

        // as TypeExtensions.ToGType(), which registers a type with [GType],
        // and g_signal_newv() (not of an abstract value type)
        static bool MapsToGType(ITypeSymbol type, Context c)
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
                || SymbolEqualityComparer.Default.Equals(named.OriginalDefinition, c.Boxed)
            )
            {
                // (Boxed has [GType] of the abstract GBoxed)
                return false;
            }
            // (a subclass of Object without [GType] of its own has its
            // parent's, which is inherited)
            return mappedTypes.Contains(named.OriginalDefinition.ToDisplayString())
                || Context.Attribute(named.OriginalDefinition, c.GType) is not null
                || c.InheritedGType(named.OriginalDefinition) is not null
                || GenericProxyBase(named.OriginalDefinition, c) is not null;
        }

        // the parent of a generic type without [GType] of its own (e.g.
        // Strv<T>, of Strv), whose GType TypeExtensions.Register() gives it:
        // of a proxy's [GType], inherited, not Boxed's
        static INamedTypeSymbol? GenericProxyBase(INamedTypeSymbol definition, Context c) =>
            definition.IsGenericType
            && Context.Attribute(definition, c.GType) is null
            && definition.BaseType?.OriginalDefinition is INamedTypeSymbol parent
            && !SymbolEqualityComparer.Default.Equals(parent, c.Boxed)
            && Context.Attribute(parent, c.GType) is AttributeData attribute
            && IsProxy(attribute)
                ? parent
                : null;

        // the GType names of the types with [GType] of a referenced
        // assembly (to the names of the types), by the reference, which the
        // compilations of a project share (as the IDE has them)
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<
            MetadataReference,
            Dictionary<string, string>
        > referenceNames = new();

        static void ReportDuplicateNames(CompilationAnalysisContext ctx, Context c)
        {
            if (c.Names.IsEmpty)
            {
                return;
            }
            // (the names of the GTypes that GLib has: of the proxies of the
            // compilation, and of the types with [GType] of the references
            // that reference GISharp, which only they can have)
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
                    var names = referenceNames.GetValue(reference, _ =>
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

        // (of the proxies, or all the types with [GType])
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
                    if (
                        Context.Attribute(type, c.GType) is AttributeData attribute
                        && (IsProxy(attribute) || all)
                        && GTypeName(type, attribute) is string name
                        && !proxies.ContainsKey(name)
                    )
                    {
                        proxies.Add(name, type);
                    }
                    AddProxies(type, proxies, c, all, cancellationToken);
                }
            }
        }

        static bool IsProxy(AttributeData attribute) =>
            attribute.NamedArguments.Any(x =>
                x.Key == "IsProxyForUnmanagedType" && x.Value.Value is true
            );
    }
}
