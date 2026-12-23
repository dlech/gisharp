// SPDX-License-Identifier: MIT
// Copyright (c) 2015-2021 David Lechner <david@lechnology.com>

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Threading;
using GISharp.Lib.GLib;
using GISharp.Runtime;
using static System.Reflection.BindingFlags;

namespace GISharp.Lib.GObject
{
    unsafe partial class TypeExtensions
    {
        static readonly Quark managedTypeQuark = Quark.FromString(
            "gisharp-gtype-managed-type-quark"
        );
        static readonly Dictionary<Type, GType> typeMap = new();
        static readonly object mapLock = new();

        // GTypes without a managed type of their own (see GetNearestType()),
        // valid as long as no managed type could have become available: no
        // type was registered by generated code or mapped, and no assembly was
        // loaded. (A type defined later in an already loaded dynamic assembly
        // isn't found.)
        static readonly Dictionary<GType, NearestType> nearestTypes = new();
        static int typesVersion;

        readonly record struct NearestType(Type Type, int TypesVersion, int RegistryVersion);

        // GType names of the types with a GTypeAttribute in each loaded
        // assembly that isn't dynamic, indexed the first time it is searched
        static readonly Dictionary<Assembly, Dictionary<string, Type>> gtypeNames = new();

        /// <summary>
        /// Adds bidirectional mapping of type/GType
        /// </summary>
        /// <remarks>
        /// must be called with mapLock held.
        /// </remarks>
        static void Add(GType gtype, Type type)
        {
            g_type_set_qdata(gtype, managedTypeQuark, (IntPtr)GCHandle.Alloc(type));
            typeMap.Add(type, gtype);
            Interlocked.Increment(ref typesVersion);
        }

        static TypeExtensions()
        {
            // lock-free: this can run while the loading thread holds locks of
            // the runtime that code holding mapLock could need
            AppDomain.CurrentDomain.AssemblyLoad += (_, _) =>
                Interlocked.Increment(ref typesVersion);

            // add the built-in fundamental types
            lock (mapLock)
            {
                Add(GType.None, typeof(void));
                Add(GType.Interface, typeof(GInterface<>));
                Add(GType.Char, typeof(sbyte));
                Add(GType.UChar, typeof(byte));
                Add(GType.Boolean, typeof(bool));
                Add(GType.Int, typeof(int));
                Add(GType.UInt, typeof(uint));
                Add(GType.Long, typeof(CLong));
                Add(GType.ULong, typeof(CULong));
                Add(GType.Int64, typeof(long));
                Add(GType.UInt64, typeof(ulong));
                Add(GType.Enum, typeof(System.Enum));
                // Flags is special-cased in lookup
                g_type_set_qdata(
                    GType.Flags,
                    managedTypeQuark,
                    (IntPtr)GCHandle.Alloc(typeof(System.Enum))
                );
                Add(GType.Float, typeof(float));
                Add(GType.Double, typeof(double));
                Add(GType.String, typeof(ByteString));
                // strings are a bit ambiguous as to character encoding
                typeMap.Add(typeof(string), GType.String);
                typeMap.Add(typeof(Utf8), GType.String);
                typeMap.Add(typeof(Filename), GType.String);
                Add(GType.Pointer, typeof(IntPtr));
                Add(GType.Boxed, typeof(Boxed));
                Add(GType.Param, typeof(ParamSpec));
                Add(GType.Object, typeof(Object));
                Add(GType.Type, typeof(GType));
                Add(GType.Variant, typeof(Variant));
            }
        }

        /// <summary>
        /// Registers <paramref name="typeName"/> as the name of a new static
        /// type derived from <paramref name="parentType"/>.
        /// </summary>
        /// <returns>The new type identifier.</returns>
        /// <param name="parentType">Type from which this type will be derived.</param>
        /// <param name="typeName">The name of the new type.</param>
        /// <param name="info"><see cref="TypeInfo"/> structure for this type.</param>
        /// <param name="flags">Bitwise combination of <see cref="TypeFlags"/> values.</param>
        internal static GType RegisterStatic(
            GType parentType,
            string typeName,
            TypeInfo info,
            TypeFlags flags
        )
        {
            using var typeNameUtf8 = typeName.ToUtf8();
            var typeName_ = (byte*)typeNameUtf8.UnsafeHandle;
            // making a copy of info in unmanged memory that will never be freed
            var info_ = (TypeInfo*)Marshal.AllocCoTaskMem(sizeof(TypeInfo));
            *info_ = info;
            var ret = g_type_register_static(parentType, typeName_, info_, flags);
            GMarshal.PopUnhandledException();

            return ret;
        }

        static void MapPropertyInfo(GType gtype, Type type)
        {
            // type registration has not been completed here, so have to get the
            // object class the hard way by not using our nice wrapper class
            var @class = (ObjectClass.UnmanagedStruct*)TypeClass.g_type_class_ref(gtype);
            GMarshal.PopUnhandledException();
            try
            {
                foreach (var pspec in ObjectClass.ListProperties(@class))
                {
                    // throws if there is more than one (but there may be none:
                    // a property of a wrapped type is not generated if its
                    // type is not, e.g. GdkTexture:color-state)
                    ObjectClass.TryGetPropertyInfo(type, pspec.Name);
                }
            }
            finally
            {
                TypeClass.g_type_class_unref(&@class->GTypeClass);
            }
        }

        /// <summary>
        /// Register the specified type with the GObject type system.
        /// </summary>
        /// <param name="type">Type.</param>
        /// <remarks>
        /// This is meant to be called from that static constructor of a type.
        /// </remarks>
        static GType Register(Type type)
        {
            lock (mapLock)
            {
                if (typeMap.ContainsKey(type))
                {
                    throw new ArgumentException("This type is already registered.", nameof(type));
                }

                var gtypeAttribute = type.GetCustomAttributes()
                    .OfType<GTypeAttribute>()
                    .SingleOrDefault();
                if (gtypeAttribute is null)
                {
                    throw new ArgumentException(
                        $"Type '{type}' is missing GType attribute. Boxed<T> can be used for manged types."
                    );
                }

                if (gtypeAttribute.IsProxyForUnmanagedType)
                {
                    GType gtype;
                    // a generic type with the GType of its parent
                    var isParentGType = false;
                    if (GTypeRegistry.TryGet(type, out var entry) && entry.GetGType is not null)
                    {
                        gtype = entry.GetGType();
                    }
                    // (of a generic type, as PtrArray<T>, by the registry's
                    // getter of its parent's GType)
                    else if (
                        type.IsGenericType
                        && type.BaseType != typeof(Boxed)
                        && type.BaseType is Type parent
                        && GTypeRegistry.TryGet(parent, out var parentEntry)
                        && parentEntry.GetGType is not null
                    )
                    {
                        gtype = parentEntry.GetGType();
                        isParentGType = true;
                    }
                    // (of one in the registry without a getter, whose GType
                    // GLib registers itself, as the ParamSpecs that GObject
                    // registers when it initializes, or GVariant: by its name,
                    // without the reflection below, which NativeAOT's trimming
                    // breaks)
                    else if (
                        entry is not null
                        && GType.FromName(entry.Name) is var named
                        && named != GType.Invalid
                    )
                    {
                        gtype = named;
                    }
                    else
                    {
                        // enums and interfaces can't have method implementations,
                        // so we need to find the associated static type for the
                        // actual implementation.
                        var implementationType = type;
                        if (type.IsEnum)
                        {
                            // Error domain enums have "Domain" suffix for extensions class.
                            var suffix = type.CustomAttributes.Any(x =>
                                x.AttributeType == typeof(GErrorDomainAttribute)
                            )
                                ? "Domain"
                                : "Extensions";
                            implementationType = type.Assembly.GetType(type.FullName + suffix)
                                ?? implementationType;
                        }
                        else if (type.IsGenericType && type.BaseType != typeof(Boxed))
                        {
                            implementationType = type.BaseType
                                ?? throw new ArgumentException(
                                    "generic type without base type",
                                    nameof(type)
                                );
                            isParentGType = true;
                        }
                        var gtypeField = implementationType.GetField("_GType", Static | NonPublic);
                        if (gtypeField is null)
                        {
                            var message =
                                $"Could not find _GType field for {implementationType.FullName}.";
                            throw new ArgumentException(message, nameof(type));
                        }
                        gtype = (GType)gtypeField.GetValue(null)!;
                    }
                    if (gtype == GType.Invalid)
                    {
                        throw new InvalidOperationException(
                            "Something bad happend while registering wrapped type."
                        );
                    }

                    if (gtype.Fundamental == GType.Object)
                    {
                        MapPropertyInfo(gtype, type);
                    }

                    if (isParentGType)
                    {
                        // (a subclass defined in C# of a proxy class, or a
                        // generic boxed proxy, as PtrArray<T> or Strv<T>) it
                        // maps to the GType, but the GType keeps its own
                        // managed type: its objects aren't of this type, and
                        // a boxed value is of any T (Value reads it as the
                        // declared type, see Value.Get(Type), and a GStrv
                        // without one as a string array)
                        typeMap.Add(type, gtype);
                    }
                    else
                    {
                        Add(gtype, type);
                    }

                    return gtype;
                }

                if (type.IsClass)
                {
                    if (!type.IsSubclassOf(typeof(Object)))
                    {
                        var message = string.Format(
                            CultureInfo.InvariantCulture,
                            "Class does not inherit from {0}",
                            typeof(Object).FullName
                        );
                        throw new ArgumentException(message, nameof(type));
                    }
                    if (ObjectClass.TryGetManagedClass(type, out var register))
                    {
                        // (registered by its generated code, of
                        // GTypeClassGenerator, with its class init and
                        // interface init)
                        try
                        {
                            // (its parent first: the parent's class init can
                            // need this class, e.g. as the type of a property,
                            // and so register it, before register() would)
                            FromType(type.BaseType!);
                            if (failedTypes.TryGetValue(type, out var failed))
                            {
                                failed.Throw();
                            }
                            if (typeMap.TryGetValue(type, out var registered))
                            {
                                return registered;
                            }
                            var generatedGType = register();
                            // (mapped before its class init, which
                            // MapPropertyInfo() runs: the ParamSpec of a
                            // property of the class's own type gets its GType)
                            Add(generatedGType, type);
                            if (IsParentInClassInit(type))
                            {
                                // (e.g. the type of a property of its parent:
                                // a class init now would copy the parent's
                                // class before its class init installed all of
                                // its properties, and GLib aborts the process
                                // when it installs the next one)
                                deferredClassInits.Add(type);
                                return generatedGType;
                            }
                            ClassInit(generatedGType, type);
                            // (the subclasses that its class init needed)
                            RunDeferredClassInits();
                            return generatedGType;
                        }
                        catch (Exception ex)
                        {
                            if (failedTypes.TryGetValue(type, out var recorded))
                            {
                                // (recorded during its registration, e.g. as
                                // a deferred subclass of a parent that failed:
                                // its own failure, each time, not the
                                // parent's exception)
                                if (ReferenceEquals(recorded.SourceException, ex))
                                {
                                    throw;
                                }
                                recorded.Throw();
                            }
                            var failure = Fail(type, ex);
                            if (ReferenceEquals(failure, ex))
                            {
                                throw;
                            }
                            throw failure;
                        }
                    }
                    // (a class defined in C# is registered by its generated
                    // code only)
                    throw new ArgumentException(
                        $"The class '{type}' has no registration generated by GISharp.Analyzers: a class defined in C# needs [GType] of its own (not only a parent's), and must be partial and not generic (GI1001, GI1005, GI1101)",
                        nameof(type)
                    );
                }
                if (type.IsEnum)
                {
                    var gtypeName = type.GetGTypeName();
                    var underlyingType = type.GetEnumUnderlyingType();
                    if (underlyingType != typeof(int) && underlyingType != typeof(uint))
                    {
                        throw new ArgumentException("GType enums must be int/uint", nameof(type));
                    }
                    // (of its generated registration, by its assembly and
                    // GType name, which the module's initializer added:
                    // FromType() ran it)
                    if (
                        !managedEnums.TryGetValue(
                            (AssemblyKey(type.Module), gtypeName),
                            out var values
                        )
                    )
                    {
                        throw new ArgumentException(
                            $"The enum '{type}' has no registration generated by GISharp.Analyzers: an enum defined in C# needs [GType] (of a valid GType name, GI1103), must be of int or uint (GI1105) and not in a generic type (GI1113), and its project must use GISharp.Analyzers (or its GType is needed in a module initializer of its assembly, which can run before the generated one)",
                            nameof(type)
                        );
                    }
                    var count = values.Values.Length;
                    if (!values.IsFlags)
                    {
                        var valuesMem = (void*)
                            Marshal.AllocCoTaskMem(sizeof(EnumValue) * (count + 1));
                        var gtypeValues = new Span<EnumValue>(valuesMem, count + 1);
                        for (int i = 0; i < count; i++)
                        {
                            gtypeValues[i] = new EnumValue(
                                values.Values[i],
                                values.Names[i],
                                values.Nicks[i]
                            );
                        }
                        // zero termination
                        gtypeValues[count] = default;
                        var gtype = Enum.RegisterStatic(
                            gtypeName,
                            new UnownedZeroTerminatedCArray<EnumValue>(valuesMem)
                        );
                        if (gtype == GType.Invalid)
                        {
                            throw new InvalidOperationException(
                                "Something bad happend while registering enum."
                            );
                        }

                        Add(gtype, type);

                        return gtype;
                    }
                    else
                    {
                        var valuesMem = (void*)
                            Marshal.AllocCoTaskMem(sizeof(FlagsValue) * (count + 1));
                        var gtypeValues = new Span<FlagsValue>(valuesMem, count + 1);
                        for (int i = 0; i < count; i++)
                        {
                            // (the bits of an int-based enum's value, e.g. int.MinValue)
                            gtypeValues[i] = new FlagsValue(
                                unchecked((uint)values.Values[i]),
                                values.Names[i],
                                values.Nicks[i]
                            );
                        }
                        // zero termination
                        gtypeValues[count] = default;
                        var gtype = Flags.RegisterStatic(
                            gtypeName,
                            new UnownedZeroTerminatedCArray<FlagsValue>(valuesMem)
                        );
                        if (gtype == GType.Invalid)
                        {
                            throw new InvalidOperationException(
                                "Something bad happend while registering flags."
                            );
                        }

                        Add(gtype, type);

                        return gtype;
                    }
                }
            }
            throw new NotImplementedException();
        }

        // the values of an enum or flags type with [GType] defined in C#:
        // their values, names and nicks
        sealed record ManagedEnum(bool IsFlags, int[] Values, string[] Names, string[] Nicks);

        // the enums defined in C# with [GType], by their module and GType
        // name, of their generated code (which can't name a private or
        // file-local enum, but can its GType name, which the runtime has of
        // the type; and its module, as GI1104 is of one compilation only)
        // (by the name of the assembly, not by the Module object, which
        // NativeAOT doesn't keep one of: the generated code's isn't the
        // enum's; a string doesn't keep a collectible AssemblyLoadContext
        // from unloading)
        static readonly System.Collections.Concurrent.ConcurrentDictionary<
            (string, string),
            ManagedEnum
        > managedEnums = new();

        static string AssemblyKey(Module module) => module.Assembly.FullName ?? string.Empty;

        // (the module initializer of an enum's module, which adds its
        // generated registration, and which CoreCLR runs only when code of
        // the module first runs: not yet, of an assembly of enums only; not
        // under mapLock, as the module initializer can take it, on another
        // thread; once it ran, a no-op)
        static void RunModuleInitializer(Type type) =>
            RuntimeHelpers.RunModuleConstructor(type.Module.ModuleHandle);

        /// <summary>
        /// For generated code only: the values of an enum (or flags, of
        /// <paramref name="isFlags"/>) with <see cref="GTypeAttribute"/>
        /// defined in C#, by its module and GType name, which the runtime
        /// registers with GLib when it first needs its GType.
        /// </summary>
        [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
        public static void AddManagedEnum(
            Module module,
            string name,
            bool isFlags,
            int[] values,
            string[] names,
            string[] nicks
        )
        {
            ArgumentNullException.ThrowIfNull(module);
            ArgumentNullException.ThrowIfNull(name);
            ArgumentNullException.ThrowIfNull(values);
            ArgumentNullException.ThrowIfNull(names);
            ArgumentNullException.ThrowIfNull(nicks);
            if (names.Length != values.Length || nicks.Length != values.Length)
            {
                throw new ArgumentException("one name and one nick of each value");
            }
            // (of two of a name in a module, GI1104, the first, as GLib
            // registers a name once)
            managedEnums.TryAdd((AssemblyKey(module), name), new(isFlags, values, names, nicks));
        }

        // the classes defined in C# whose registration (or class init)
        // failed, by its exception
        static readonly Dictionary<Type, ExceptionDispatchInfo> failedTypes = [];

        // the classes defined in C# whose class init runs now (on the thread
        // that holds mapLock), and those registered during it whose class
        // init waits for that of their parent (see Register())
        static readonly HashSet<Type> classInits = [];
        static readonly System.Collections.Generic.List<Type> deferredClassInits = [];

        static bool IsParentInClassInit(Type type)
        {
            for (var t = type.BaseType; t is not null; t = t.BaseType)
            {
                if (classInits.Contains(t))
                {
                    return true;
                }
            }
            return false;
        }

        static void ClassInit(GType gtype, Type type)
        {
            classInits.Add(type);
            try
            {
                MapPropertyInfo(gtype, type);
            }
            finally
            {
                classInits.Remove(type);
            }
        }

        // the class init of the deferred classes whose parents' class init
        // has finished (a failure is that class's, recorded for its later
        // uses)
        static void RunDeferredClassInits()
        {
            while (deferredClassInits.Find(t => !IsParentInClassInit(t)) is Type type)
            {
                deferredClassInits.Remove(type);
                try
                {
                    ClassInit(typeMap[type], type);
                }
                catch (Exception ex)
                {
                    Fail(type, ex);
                }
            }
        }

        // records the failure of the registration (or class init) of a class
        // defined in C#, and returns the exception to throw (GLib keeps the
        // class, initialized without what failed, or its GType name: each
        // later use fails the same)
        static Exception Fail(Type type, Exception ex)
        {
            var failure = ex;
            if (FailedTypeOf(ex) is Type other)
            {
                // (by the failure of another class that it needs, which is
                // that class's)
                failure = NeedsFailed(type, other, ex);
            }
            failedTypes.Add(type, ExceptionDispatchInfo.Capture(failure));
            // (a deferred subclass, whose class init would copy the failed
            // class)
            foreach (var subclass in deferredClassInits.FindAll(t => t.IsSubclassOf(type)))
            {
                deferredClassInits.Remove(subclass);
                failedTypes.Add(
                    subclass,
                    ExceptionDispatchInfo.Capture(NeedsFailed(subclass, type, failure))
                );
            }
            return failure;
        }

        static GTypeException NeedsFailed(Type type, Type other, Exception ex) =>
            new(
                $"The class '{type}' failed: it needs '{other}' (e.g. as its parent, or as the type of a property), which failed",
                ex
            );

        // the class whose failure is the exception, or one that it wraps
        static Type? FailedTypeOf(Exception exception)
        {
            for (var e = exception; e is not null; e = e.InnerException)
            {
                foreach (var (type, failure) in failedTypes)
                {
                    if (ReferenceEquals(failure.SourceException, e))
                    {
                        return type;
                    }
                }
            }
            return null;
        }

        internal static GType FromType(Type type)
        {
            if (TryGetMapped(type, out var gtype))
            {
                return gtype;
            }
            // (of an enum not registered yet: outside mapLock)
            if (type.IsEnum)
            {
                RunModuleInitializer(type);
            }
            lock (mapLock)
            {
                if (TryGetMapped(type, out gtype))
                {
                    return gtype;
                }
                return Register(type);
            }
        }

        // (its GType, if it is registered; its failure, if that failed)
        static bool TryGetMapped(Type type, out GType gtype)
        {
            lock (mapLock)
            {
                if (failedTypes.TryGetValue(type, out var failure))
                {
                    failure.Throw();
                }
                if (typeMap.TryGetValue(type, out gtype))
                {
                    if (gtype == GType.Enum && type.GetCustomAttributes<FlagsAttribute>().Any())
                    {
                        // special case for Flags vs. Enum
                        gtype = GType.Flags;
                    }
                    return true;
                }
                return false;
            }
        }

        /// <summary>
        /// Gets the corresponding managed type for a GType.
        /// </summary>
        /// <remarks>
        /// For an object (or param spec) whose class has no managed type (e.g.
        /// a class private to its library), this is the type that wraps it:
        /// the managed type of the nearest parent, or of an interface that the
        /// class implements (with a nested proxy class).
        /// </remarks>
        /// <exception cref="GTypeException">
        /// There is no managed type for the GType.
        /// </exception>
        public static Type ToType(this GType gtype)
        {
            if (!TryToType(gtype, out var type))
            {
                var message = $"Could not find type for GType '{gtype.Name}' in loaded assemblies.";
                throw new GTypeException(message);
            }
            return type;
        }

        internal static bool TryToType(GType gtype, [NotNullWhen(true)] out Type? type)
        {
            lock (mapLock)
            {
                type = default;
                var data = g_type_get_qdata(gtype, managedTypeQuark);
                GMarshal.PopUnhandledException();

                if (data == IntPtr.Zero)
                {
                    var registryVersion = GTypeRegistry.Version;
                    var typesVersionBefore = Volatile.Read(ref typesVersion);
                    if (
                        nearestTypes.TryGetValue(gtype, out var nearest)
                        && nearest.TypesVersion == Volatile.Read(ref typesVersion)
                        && nearest.RegistryVersion == registryVersion
                    )
                    {
                        type = nearest.Type;
                        return true;
                    }
                    // generated bindings register their types when code in
                    // their assembly first runs
                    if (
                        gtype.Name is string gtypeName
                        && GTypeRegistry.TryGet(gtypeName, out var entry)
                    )
                    {
                        Register(entry.Type);
                        type = entry.Type;
                        return true;
                    }

                    // types declared elsewhere (e.g. hand-written proxies)
                    type = FindDeclaredType(gtype.Name);
                    if (type is null)
                    {
                        // e.g. an object whose class is private to its
                        // library, but not enums, boxed types or interfaces,
                        // where the parent's type is no use
                        if (
                            gtype.IsClassed
                            && gtype.IsInstantiatable
                            && gtype.Parent != GType.Invalid
                        )
                        {
                            if (GetNearestType(gtype) is not Type nearestType)
                            {
                                return false;
                            }
                            // The versions from before the lookups, so that it
                            // is looked up again if anything changed meanwhile
                            // (including the types that the lookup itself maps,
                            // which costs one more lookup).
                            nearestTypes[gtype] = new NearestType(
                                nearestType,
                                typesVersionBefore,
                                registryVersion
                            );
                            type = nearestType;
                            return true;
                        }
                        return false;
                    }
                    Register(type);
                }
                else
                {
                    var handle = (GCHandle)data;
                    type = (Type)handle.Target!;
                }

                return true;
            }
        }

        /// <summary>
        /// Finds a type with a <see cref="GTypeAttribute"/> for the GType name
        /// in the loaded assemblies. Must hold mapLock.
        /// </summary>
        static Type? FindDeclaredType(string? name)
        {
            if (name is null)
            {
                return null;
            }
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (asm.IsDynamic || asm.IsCollectible)
                {
                    // types can be added later (or the assembly unloaded), so
                    // no index
                    var type = (
                        asm.IsDynamic ? asm.DefinedTypes : asm.ExportedTypes
                    ).FirstOrDefault(t =>
                        !t.IsGenericTypeDefinition
                        && t.GetCustomAttributes<GTypeAttribute>().Any(a => a.Name == name)
                    );
                    if (type is not null)
                    {
                        return type;
                    }
                    continue;
                }
                if (!gtypeNames.TryGetValue(asm, out var names))
                {
                    names = new Dictionary<string, Type>();
                    foreach (var t in asm.ExportedTypes)
                    {
                        // (not a generic type: [GType] is inherited, so it
                        // would be found by its parent's name)
                        if (t.IsGenericTypeDefinition)
                        {
                            continue;
                        }
                        foreach (var a in t.GetCustomAttributes<GTypeAttribute>())
                        {
                            if (a.Name is string n)
                            {
                                names.TryAdd(n, t);
                            }
                        }
                    }
                    gtypeNames.Add(asm, names);
                }
                if (names.TryGetValue(name, out var found))
                {
                    return found;
                }
            }
            return null;
        }

        /// <summary>
        /// Gets the managed type for a GType that doesn't have one of its own,
        /// e.g. a class that is private to its library (GLocalFile): the type
        /// of the nearest parent, or the proxy of an interface the type
        /// implements that the parent doesn't, if that loses nothing. Only one
        /// proxy can wrap an object, so of several such interfaces this takes
        /// the most derived one (e.g. ILoadableIcon rather than IIcon), or the
        /// first in the order of g_type_interfaces() if they are unrelated (the
        /// others are available through views, see Object.GetView()).
        /// </summary>
        static Type? GetNearestType(GType gtype)
        {
            if (!TryToType(gtype.Parent, out var parentType))
            {
                return null;
            }
            // the class of the parent's proxy if the parent is wrapped by an
            // interface proxy itself
            var parentClass = parentType.IsInterface
                ? parentType.GetNestedType("Proxy", NonPublic)?.BaseType ?? typeof(Object)
                : parentType;

            var candidates = new System.Collections.Generic.List<Type>();
            uint nInterfaces;
            var interfaces = g_type_interfaces(gtype, &nInterfaces);
            try
            {
                for (var i = 0; i < nInterfaces; i++)
                {
                    if (!TryToType(interfaces[i], out var interfaceType))
                    {
                        // an interface without a managed type
                        continue;
                    }
                    if (interfaceType.IsAssignableFrom(parentType))
                    {
                        continue;
                    }
                    if (parentType.IsInterface && !parentType.IsAssignableFrom(interfaceType))
                    {
                        // the proxy would lose the parent's interface
                        continue;
                    }
                    // the generated proxy derives from the interface's
                    // prerequisite class, which must not be less than the
                    // parent
                    var proxyBase = interfaceType.GetNestedType("Proxy", NonPublic)?.BaseType;
                    if (proxyBase is null || !parentClass.IsAssignableFrom(proxyBase))
                    {
                        continue;
                    }
                    if (
                        !GTypeRegistry.TryGet(interfaceType, out var entry) || entry.Factory is null
                    )
                    {
                        continue;
                    }
                    candidates.Add(interfaceType);
                }
            }
            finally
            {
                GMarshal.Free((IntPtr)interfaces);
            }

            return candidates.FirstOrDefault(c =>
                !candidates.Any(other => other != c && c.IsAssignableFrom(other))
            ) ?? parentType;
        }

        /// <summary>
        /// Adds the static @interface_type to @instantiable_type.
        /// The information contained in the #GInterfaceInfo structure
        /// pointed to by @info is used to manage the relationship.
        /// </summary>
        /// <param name="instanceType">
        /// #GType value of an instantiable type
        /// </param>
        /// <param name="interfaceType">
        /// #GType value of an interface type
        /// </param>
        /// <param name="info">
        /// #GInterfaceInfo structure for this
        ///        (@instance_type, @interface_type) combination
        /// </param>
        internal static void AddInterfaceStatic(
            GType instanceType,
            GType interfaceType,
            InterfaceInfo info
        )
        {
            // making a copy of info in unmanged memory that will never be freed
            var info_ = (InterfaceInfo*)Marshal.AllocCoTaskMem(sizeof(InterfaceInfo));
            *info_ = info;

            g_type_add_interface_static(instanceType, interfaceType, info_);
            GMarshal.PopUnhandledException();
        }

        /// <summary>
        /// Gets the managed type for a the GType class.
        /// </summary>
        [return: DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)]
        public static Type GetGTypeStruct(this Type type)
        {
            Type gtypeStructType;
            var gtypeStructAttr = type.GetCustomAttribute<GTypeStructAttribute>(true);
            if (gtypeStructAttr is null)
            {
                if (type.IsEnum)
                {
                    // GTypeStructAttribute is not needed on Enums/Flags
                    var flagsAttr = type.GetCustomAttribute<FlagsAttribute>();
                    if (flagsAttr is null)
                    {
                        gtypeStructType = typeof(EnumClass);
                    }
                    else
                    {
                        gtypeStructType = typeof(FlagsClass);
                    }
                }
                else
                {
                    var message = $"Type '{type.FullName}' does not have have GTypeStructAttribute";
                    throw new ArgumentException(message, nameof(type));
                }
            }
            else
            {
                gtypeStructType = gtypeStructAttr.GTypeStruct;
            }

            if (gtypeStructType is null)
            {
                throw new ArgumentException(
                    $"Type '{type.FullName}' does not specify GTypeStruct",
                    nameof(type)
                );
            }

            return gtypeStructType;
        }

        /// <summary>
        /// Gets the managed type for a the GType class.
        /// </summary>
        [return: DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)]
        public static Type GetGTypeStruct(this GType type)
        {
            var managedType = type.ToType();
            // a class without a managed type that is wrapped by the proxy of
            // an interface (see GetNearestType()) has the class struct of its
            // nearest parent with a managed type
            while (managedType.IsInterface && type.IsClassed && type.Parent != GType.Invalid)
            {
                type = type.Parent;
                managedType = type.ToType();
            }
            return managedType.GetGTypeStruct();
        }

        /// <summary>
        /// Gets the <see cref="GType"/> for the managed type.
        /// </summary>
        /// <returns>
        /// The <see cref="GType"/> or <see cref="GType.Invalid"/> if the type
        /// is not registered.
        /// </returns>
        /// <param name="type">Type.</param>
        /// <exception cref="ArgumentException">
        /// Thrown if <paramref name="type"/> is not decorated with <see cref="GTypeAttribute"/>
        /// </exception>
        public static GType ToGType(this Type type)
        {
            return FromType(type);
        }

        /// <summary>
        /// Gets the <see cref="GType"/> for the managed object: of its type, or
        /// of the unmanaged instance for a proxy (whose type has no GType).
        /// </summary>
        /// <returns>
        /// The <see cref="GType"/> or <see cref="GType.Invalid"/> if the type
        /// is not registered.
        /// </returns>
        /// <param name="obj">Type.</param>
        /// <exception cref="ArgumentException">
        /// Thrown if the Type of <paramref name="obj"/> is not decorated with
        /// <see cref="GTypeAttribute"/> (and it isn't a proxy)
        /// </exception>
        /// <exception cref="ObjectDisposedException">
        /// <paramref name="obj"/> is a disposed proxy
        /// </exception>
        public static GType GetGType(this object obj)
        {
            var type = obj.GetType();
            lock (mapLock)
            {
                if (typeMap.TryGetValue(type, out var gtype))
                {
                    if (gtype == GType.Enum && type.IsDefined(typeof(FlagsAttribute), false))
                    {
                        // special case for Flags vs. Enum
                        return GType.Flags;
                    }
                    return gtype;
                }
            }
            // a proxy for an object whose class has no managed type (proxies
            // don't declare a GType of their own)
            if (obj is TypeInstance instance && !declaresGType.GetOrAdd(type, DeclaresGType))
            {
                return instance.GetGType();
            }
            return FromType(type);
        }

        static readonly System.Collections.Concurrent.ConcurrentDictionary<
            Type,
            bool
        > declaresGType = new();

        static bool DeclaresGType(Type type) =>
            type.IsDefined(typeof(GTypeAttribute), inherit: false);
    }
}
