// SPDX-License-Identifier: MIT
// Copyright (c) 2016-2021 David Lechner <david@lechnology.com>

using System;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using GISharp.Lib.GLib;
using GISharp.Runtime;
using static System.Reflection.BindingFlags;

namespace GISharp.Lib.GObject
{
    unsafe partial class ObjectClass
    {
        // (managed type, GObject property name) -> property
        static readonly ConcurrentDictionary<(Type, string), PropertyInfo?> propertyInfos = new();

        // (managed type, GObject property name, set) -> whether it is set
        // (or got) by the generated code of the class that declares it
        static readonly ConcurrentDictionary<(Type, string, bool), bool> generatedAccess = new();

        /// <summary>
        /// Gets whether a GObject property of an object of a type is set (or
        /// got) by the code of the source generator: the class that declares
        /// its managed property (the most derived one) has its own
        /// TrySetGProperty() (or TryGetGProperty()). Else, its generated code
        /// would be that of a parent (e.g. for a property of the same name
        /// that the class hides), and it is set by reflection.
        /// </summary>
        static bool IsGeneratedAccess(Type type, string name, bool set) =>
            generatedAccess.GetOrAdd((type, name, set), static key =>
            {
                var declaringType = TryGetPropertyInfo(key.Item1, key.Item2)?.DeclaringType;
                if (declaringType is null || declaringType.IsInterface)
                {
                    return false;
                }
                var method = declaringType.GetMethod(
                    key.Item3 ? "TrySetGProperty" : "TryGetGProperty",
                    Instance | NonPublic,
                    [typeof(string), typeof(Value).MakeByRefType()]
                );
                return method?.DeclaringType == declaringType;
            });

        /// <summary>
        /// Gets the managed property of a type for a GObject property.
        /// </summary>
        /// <remarks>
        /// The property spec can't hold the managed property itself: the spec
        /// of an interface property is shared by every class implementing it.
        /// </remarks>
        internal static PropertyInfo GetPropertyInfo(Type type, string name) =>
            TryGetPropertyInfo(type, name)
            ?? throw new ArgumentException(
                $"Could not find matching property for \"{name}\" in type {type.FullName}",
                nameof(type)
            );

        /// <summary>
        /// Gets the managed property of a type for a GObject property, if it
        /// has one (e.g. a proxy for an object whose class has no managed type
        /// doesn't have the properties of that class).
        /// </summary>
        internal static PropertyInfo? TryGetPropertyInfo(Type type, string name) =>
            propertyInfos.GetOrAdd((type, name.Replace('_', '-')), static key =>
                FindPropertyInfo(key.Item1, key.Item2)
            );

        // a GObject property, declared with GPropertyAttribute directly or
        // by the interface property it implements
        static bool IsGProperty(PropertyInfo info) =>
            info.GetCustomAttribute<GPropertyAttribute>(true) is not null
            || info.TryGetMatchingInterfacePropertyInfo()
                ?.GetCustomAttribute<GPropertyAttribute>(true)
                is not null;

        static readonly ConcurrentDictionary<PropertyInfo, string> propertyNames = new();

        /// <summary>
        /// Gets the name of a managed property for PropertyChanged: the name
        /// of the interface property for an explicit implementation (e.g.
        /// "Enabled", not "GISharp.Lib.Gio.IAction.Enabled").
        /// </summary>
        internal static string GetPropertyName(PropertyInfo info) =>
            propertyNames.GetOrAdd(info, static info =>
                info.TryGetMatchingInterfacePropertyInfo()?.Name ?? info.Name
            );

        static PropertyInfo? FindPropertyInfo(Type type, string name)
        {
            // the most derived one
            for (var t = type; t is not null; t = t.BaseType)
            {
                var prop = t.GetProperties(
                        System.Reflection.BindingFlags.Public
                            | System.Reflection.BindingFlags.NonPublic
                            | System.Reflection.BindingFlags.Instance
                            | System.Reflection.BindingFlags.DeclaredOnly
                    )
                    .Where(p => IsGProperty(p) && p.TryGetGPropertyName() == name)
                    .ToList();
                if (prop.Count > 1)
                {
                    var ambiguity = $"More than one property for \"{name}\" in type {t.FullName}";
                    throw new ArgumentException(ambiguity, nameof(type));
                }
                if (prop.Count == 1)
                {
                    return prop[0];
                }
            }
            // a property of an interface with a default implementation (e.g.
            // of a proxy; if several interfaces have one with the name, any)
            return type.GetInterfaces()
                .SelectMany(i => i.GetProperties())
                .FirstOrDefault(p => IsGProperty(p) && p.TryGetGPropertyName() == name);
        }

        /// <summary>
        /// Gets the type info for registering a managed class with the GObject
        /// type system.
        /// </summary>
        /// <returns>The type info.</returns>
        /// <param name="type">The managed type to register.</param>
        internal static TypeInfo GetTypeInfo(Type type)
        {
            var parentGType = type.BaseType?.ToGType()
                ?? throw new ArgumentException("class without base type", nameof(type));
            parentGType.Query(out var parentTypeQuery);
            var ret = new TypeInfo(
                (ushort)parentTypeQuery.ClassSize,
                classInit: &InitManagedClass,
                classData: (IntPtr)GCHandle.Alloc(type),
                instanceSize: (ushort)parentTypeQuery.InstanceSize
            );

            return ret;
        }

        // the functions that register the classes defined in C# with GLib, by
        // their generated code
        static readonly ConcurrentDictionary<Type, System.Func<GType>> managedClasses = new();

        /// <summary>
        /// For generated code only: adds a class defined in C# to
        /// <see cref="GTypeRegistry"/>, when its assembly is loaded.
        /// <paramref name="register"/> registers it with GLib, which
        /// <see cref="TypeExtensions.ToGType(Type)"/> calls once, when the
        /// runtime first needs its GType.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static void AddManagedClass(
            string name,
            Type type,
            System.Func<GType> register,
            Func<IntPtr, Transfer, IOpaque>? factory
        )
        {
            managedClasses.TryAdd(type, register);
            // (the registry's GetGType gets the GType, registering it if
            // needed, as of a binding)
            GTypeRegistry.Register(name, type, () => type.ToGType(), factory);
        }

        // the function that registers a class defined in C# with GLib, by its
        // generated code
        internal static bool TryGetManagedClass(
            Type type,
            [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out System.Func<GType>? register
        ) => managedClasses.TryGetValue(type, out register);

        /// <summary>
        /// For generated code only: registers a class defined in C#. Its
        /// class init sets its constructor, set_property and get_property to
        /// the runtime's, which create the C# object and set and get its
        /// properties, and then calls <paramref name="classInit"/> with the
        /// class struct, which installs the class's properties, signals and
        /// virtual methods.
        /// </summary>
        /// <remarks>
        /// (A delegate, not a function pointer, so that the generated code
        /// needs no unsafe code.)
        /// </remarks>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static GType RegisterManaged(string name, GType parent, Action<IntPtr> classInit)
        {
            parent.Query(out var parentTypeQuery);
            var info = new TypeInfo(
                (ushort)parentTypeQuery.ClassSize,
                classInit: &ManagedClassInit,
                // (never freed: GLib keeps a static type's class data)
                classData: (IntPtr)GCHandle.Alloc(classInit),
                instanceSize: (ushort)parentTypeQuery.InstanceSize
            );
            var gtype = TypeExtensions.RegisterStatic(parent, name, info, default);
            if (gtype == GType.Invalid)
            {
                throw new GTypeException($"GLib didn't register the class '{name}'");
            }
            return gtype;
        }

        /// <summary>
        /// For generated code only: adds a GType interface to a class defined
        /// in C# (<paramref name="type"/>, of GType <paramref name="gtype"/>),
        /// whose interface init calls <paramref name="interfaceInit"/> with
        /// the interface struct, which installs its virtual methods.
        /// </summary>
        /// <exception cref="ArgumentException">
        /// The class lacks a prerequisite of the interface.
        /// </exception>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static void AddManagedInterface(
            Type type,
            GType gtype,
            GType interfaceGType,
            Action<IntPtr> interfaceInit
        )
        {
            using (var prerequisites = TypeInterface.Prerequisites(interfaceGType))
            {
                foreach (var p in prerequisites)
                {
                    if (!gtype.IsA(p) && !p.ToType().IsAssignableFrom(type))
                    {
                        throw new ArgumentException(
                            $"Type {type.FullName} is missing prerequisite {p} of {interfaceGType}",
                            nameof(type)
                        );
                    }
                }
            }
            TypeExtensions.AddInterfaceStatic(
                gtype,
                interfaceGType,
                new InterfaceInfo(
                    &ManagedInterfaceInit,
                    null,
                    // (never freed, as the class data)
                    (IntPtr)GCHandle.Alloc(interfaceInit)
                )
            );
        }

        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        static void ManagedInterfaceInit(TypeInterface.UnmanagedStruct* iface, IntPtr data)
        {
            try
            {
                var init = (Action<IntPtr>)GCHandle.FromIntPtr(data).Target!;
                init((IntPtr)iface);
            }
            catch (Exception ex)
            {
                GMarshal.PushUnhandledException(ex);
            }
        }

        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        static void ManagedClassInit(TypeClass.UnmanagedStruct* class_, IntPtr data)
        {
            try
            {
                SetManagedVirtualMethods((UnmanagedStruct*)class_);
                var init = (Action<IntPtr>)GCHandle.FromIntPtr(data).Target!;
                init((IntPtr)class_);
            }
            catch (Exception ex)
            {
                GMarshal.PushUnhandledException(ex);
            }
        }

        // (the constructor, set_property and get_property of a class defined
        // in C#)
        static void SetManagedVirtualMethods(UnmanagedStruct* gClass)
        {
            Unsafe.Write(&gClass->Constructor, (IntPtr)managedClassConstructor);
            Unsafe.Write(
                &gClass->SetProperty,
                (IntPtr)
                    (delegate* unmanaged[Cdecl]<
                        Object.UnmanagedStruct*,
                        uint,
                        Value*,
                        ParamSpec.UnmanagedStruct*,
                        void>)
                        &ManagedClassSetProperty
            );
            Unsafe.Write(
                &gClass->GetProperty,
                (IntPtr)
                    (delegate* unmanaged[Cdecl]<
                        Object.UnmanagedStruct*,
                        uint,
                        Value*,
                        ParamSpec.UnmanagedStruct*,
                        void>)
                        &ManagedClassGetProperty
            );
        }

        /// <summary>
        /// For generated code only: installs a property of a class defined in
        /// C#, in its class init.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static void InstallManagedProperty(
            IntPtr classStruct,
            uint propertyId,
            ParamSpec pspec
        )
        {
            g_object_class_install_property(
                (UnmanagedStruct*)classStruct,
                propertyId,
                (ParamSpec.UnmanagedStruct*)pspec.UnsafeHandle
            );
            GMarshal.PopUnhandledException();
            GC.KeepAlive(pspec);
        }

        /// <summary>
        /// For generated code only: overrides a property of a parent or an
        /// interface by its name, in the class init of a class defined in C#.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static void OverrideManagedProperty(IntPtr classStruct, uint propertyId, string name)
        {
            var name_ = (byte*)Marshal.StringToCoTaskMemUTF8(name);
            try
            {
                g_object_class_override_property((UnmanagedStruct*)classStruct, propertyId, name_);
                GMarshal.PopUnhandledException();
            }
            finally
            {
                Marshal.FreeCoTaskMem((IntPtr)name_);
            }
        }

        /// <summary>
        /// For generated code only: registers a signal of a class defined in
        /// C#, in its class init, whose class closure calls
        /// <paramref name="callback"/> with the instance and the parameters,
        /// read as <paramref name="parameterTypes"/>.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static void NewManagedSignal(
            IntPtr classStruct,
            string name,
            SignalFlags flags,
            Func<object?[], object?> callback,
            Type?[] parameterTypes,
            GType returnType,
            GType[] parameterGTypes
        )
        {
            Signal.ValidateName(name);
            Signal.Newv(
                name,
                ((TypeClass.UnmanagedStruct*)classStruct)->GType,
                flags,
                new Closure(callback, parameterTypes),
                null,
                null,
                returnType,
                parameterGTypes
            );
        }

        /// <summary>
        /// For generated code only: what the callback of
        /// <see cref="NewManagedSignal"/> returns when the event has no
        /// handler, which leaves the return value alone (as a C class closure
        /// without a class handler).
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static object ManagedSignalNoReturnValue => Closure.NoReturnValue;

        internal static WeakCPtrArray<ParamSpec> ListProperties(UnmanagedStruct* oclass_)
        {
            uint nProperties_;
            var ret_ = g_object_class_list_properties(oclass_, &nProperties_);
            GMarshal.PopUnhandledException();
            var ret = new WeakCPtrArray<ParamSpec>(
                (IntPtr)ret_,
                (int)nProperties_,
                Transfer.Container
            );
            return ret;
        }

        // the default value of the ParamSpec of a property, which GLib takes of
        // the property's type only: of an enum, a value of it; of flags, of
        // their bits (not of the ParamSpecs without one: of a pointer, GType,
        // boxed type or object)
        static void CheckDefaultValue(PropertyInfo info, object? value, GType gtype)
        {
            var fundamental = gtype.Fundamental;
            var expected =
                gtype == GType.Type ? null
                : fundamental == GType.Boolean ? typeof(bool)
                : fundamental == GType.Char ? typeof(sbyte)
                : fundamental == GType.UChar ? typeof(byte)
                : fundamental == GType.Int ? typeof(int)
                : fundamental == GType.UInt ? typeof(uint)
                : fundamental == GType.Long ? typeof(CLong)
                : fundamental == GType.ULong ? typeof(CULong)
                : fundamental == GType.Int64 ? typeof(long)
                : fundamental == GType.UInt64 ? typeof(ulong)
                : fundamental == GType.Float ? typeof(float)
                : fundamental == GType.Double ? typeof(double)
                : fundamental == GType.String ? typeof(string)
                : fundamental == GType.Variant ? typeof(Variant)
                : fundamental == GType.Enum || fundamental == GType.Flags ? info.PropertyType
                : null;
            if (expected is null)
            {
                return;
            }
            var property = $"{info.DeclaringType}.{info.Name}";
            if (value is not null && value.GetType() != expected)
            {
                throw new GTypeException(
                    $"The [DefaultValue] of the property {property} is a {value.GetType()}, not a {expected}: the default value of a property must be of its type"
                );
            }
            if (fundamental == GType.Enum)
            {
                var enumValue = value ?? System.Enum.ToObject(expected, 0);
                if (!System.Enum.IsDefined(expected, enumValue))
                {
                    throw new GTypeException(
                        $"The default value of the property {property}, {Convert.ToInt64(enumValue, CultureInfo.InvariantCulture)}, is not a value of the enum {expected}: GLib makes no property of it"
                    );
                }
            }
            else if (fundamental == GType.Flags && value is not null)
            {
                var mask = 0u;
                foreach (var x in System.Enum.GetValuesAsUnderlyingType(expected))
                {
                    mask |= Bits(x);
                }
                if ((Bits(value) & ~mask) != 0)
                {
                    throw new GTypeException(
                        $"The default value of the property {property}, {Convert.ToInt64(value, CultureInfo.InvariantCulture)}, has bits that no value of the flags {expected} has: GLib makes no property of it"
                    );
                }
            }

            static uint Bits(object x) =>
                unchecked((uint)Convert.ToInt64(x, CultureInfo.InvariantCulture));
        }

        /// <summary>
        /// ClassInit callback for managed classes.
        /// </summary>
        /// <param name="gClass_">Pointer to <see cref="UnmanagedStruct"/>.</param>
        /// <param name="classData_">Pointer to user data from <see cref="TypeInfo"/>.</param>
        /// <remarks>
        /// This takes care of overriding the methods to make the managed type
        /// interop with the GObject type system.
        /// </remarks>
        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        static void InitManagedClass(TypeClass.UnmanagedStruct* gClass_, IntPtr classData_)
        {
            try
            {
                var gClass = (UnmanagedStruct*)gClass_;
                var gtype = gClass->GTypeClass.GType;
                var type = (Type)GCHandle.FromIntPtr(classData_).Target!;

                // override virtual methods

                Unsafe.Write(&gClass->Constructor, (IntPtr)managedClassConstructor);
                Unsafe.Write(
                    &gClass->SetProperty,
                    (IntPtr)
                        (delegate* unmanaged[Cdecl]<
                            Object.UnmanagedStruct*,
                            uint,
                            Value*,
                            ParamSpec.UnmanagedStruct*,
                            void>)
                            &ManagedClassSetProperty
                );
                Unsafe.Write(
                    &gClass->GetProperty,
                    (IntPtr)
                        (delegate* unmanaged[Cdecl]<
                            Object.UnmanagedStruct*,
                            uint,
                            Value*,
                            ParamSpec.UnmanagedStruct*,
                            void>)
                            &ManagedClassGetProperty
                );

                // Install Properties

                uint propId = 1; // propId 0 is used internally, so we start with 1
                // public properties, and explicit implementations of the
                // properties of interfaces (e.g. IAction.Enabled)
                var propInfos = type.GetProperties()
                    .Concat(
                        type.GetProperties(
                                System.Reflection.BindingFlags.NonPublic
                                    | System.Reflection.BindingFlags.Instance
                            )
                            .Where(p => p.TryGetMatchingInterfacePropertyInfo() is not null)
                    );
                foreach (var propInfo in propInfos)
                {
                    GPropertyAttribute? gPropertyAttr =
                        propInfo.GetCustomAttribute<GPropertyAttribute>(true);
                    if (gPropertyAttr is null)
                    {
                        // maybe the property is declared in an interface
                        gPropertyAttr = propInfo
                            .TryGetMatchingInterfacePropertyInfo()
                            ?.GetCustomAttribute<GPropertyAttribute>(true);
                        if (gPropertyAttr is null)
                        {
                            // only register properties with [GProperty] attribute
                            continue;
                        }
                    }

                    if (propInfo.DeclaringType != type)
                    {
                        // only register properties declared in this type or in interfaces
                        continue;
                    }

                    var name = propInfo.TryGetGPropertyName();
                    if (name is null)
                    {
                        // this property is not to be registered with the GObject type system
                        continue;
                    }
                    // TODO: localize strings for nick and blurb
                    var nick = propInfo.GetCustomAttribute<DisplayNameAttribute>(true)?.DisplayName
                        ?? name;
                    var blurb = propInfo.GetCustomAttribute<DescriptionAttribute>(true)?.Description
                        ?? nick;
                    var defaultValue = propInfo
                        .GetCustomAttribute<DefaultValueAttribute>(true)
                        ?.Value;

                    // setup the flags

                    var flags = default(ParamFlags);

                    if (propInfo.CanRead)
                    {
                        flags |= ParamFlags.Readable;
                    }
                    if (propInfo.CanWrite)
                    {
                        flags |= ParamFlags.Writable;
                    }
                    // Construct properties are set while GLib creates the
                    // object, when GetInstance() gets its C# object (the
                    // one that Object(PropertyValues) is creating, or a new
                    // one for one that C creates), whose field initializers
                    // have run, but not its constructor bodies.
                    if (propInfo.CanWrite)
                    {
                        if (gPropertyAttr.Construct == GPropertyConstruct.Yes)
                        {
                            flags |= ParamFlags.Construct;
                        }
                        else if (gPropertyAttr.Construct == GPropertyConstruct.Only)
                        {
                            flags |= ParamFlags.ConstructOnly;
                        }
                    }

                    // Always explicit notify. Setting properties from managed code
                    // must manually call notify, so if a property was set via
                    // unmanaged code, it would result in double notification if
                    // ExplicitNotify was not set.
                    flags |= ParamFlags.ExplicitNotify;

                    if (propInfo.GetCustomAttribute<ObsoleteAttribute>(true) is not null)
                    {
                        flags |= ParamFlags.Deprecated;
                    }

                    var methodInfo = propInfo.GetAccessors(true).First();
                    if (
                        methodInfo.GetBaseDefinition() != methodInfo
                        // (not a property of a plain C# interface)
                        || propInfo
                            .TryGetMatchingInterfacePropertyInfo()
                            ?.GetCustomAttribute<GPropertyAttribute>(true)
                            is not null
                    )
                    {
                        // if this type did not declare the property, the we know
                        // we are overriding a property from a base class or
                        // interface: GLib overrides it by its name, with its
                        // ParamSpec (not one of this property's, nor of its
                        // [DefaultValue])
                        var name_ = (byte*)Marshal.StringToCoTaskMemUTF8(name);
                        g_object_class_override_property(gClass, propId, name_);
                        Marshal.FreeCoTaskMem((IntPtr)name_);
                        GMarshal.PopUnhandledException();
                        propId++;
                        continue;
                    }

                    // create the pspec instance based on type

                    ParamSpec pspec;
                    // TODO: Need to create special boxed type for non-GType objects
                    var propertyGType = propInfo.PropertyType.ToGType();
                    var fundamentalGType = propertyGType.Fundamental;
                    CheckDefaultValue(propInfo, defaultValue, propertyGType);
                    if (propertyGType == GType.Type)
                    {
                        // (GType's own GType is a gpointer: of any type)
                        pspec = new ParamSpecGType(name, nick, blurb, GType.None, flags);
                    }
                    else if (fundamentalGType == GType.Boolean)
                    {
                        pspec = new ParamSpecBoolean(
                            name,
                            nick,
                            blurb,
                            (bool)(defaultValue ?? default(bool)),
                            flags
                        );
                    }
                    else if (fundamentalGType == GType.Boxed)
                    {
                        pspec = new ParamSpecBoxed(name, nick, blurb, propertyGType, flags);
                    }
                    else if (fundamentalGType == GType.Char)
                    {
                        pspec = new ParamSpecChar(
                            name,
                            nick,
                            blurb,
                            sbyte.MinValue,
                            sbyte.MaxValue,
                            (sbyte)(defaultValue ?? default(sbyte)),
                            flags
                        );
                    }
                    else if (fundamentalGType == GType.UChar)
                    {
                        pspec = new ParamSpecUChar(
                            name,
                            nick,
                            blurb,
                            byte.MinValue,
                            byte.MaxValue,
                            (byte)(defaultValue ?? default(byte)),
                            flags
                        );
                    }
                    else if (fundamentalGType == GType.Double)
                    {
                        pspec = new ParamSpecDouble(
                            name,
                            nick,
                            blurb,
                            double.MinValue,
                            double.MaxValue,
                            (double)(defaultValue ?? default(double)),
                            flags
                        );
                    }
                    else if (fundamentalGType == GType.Float)
                    {
                        pspec = new ParamSpecFloat(
                            name,
                            nick,
                            blurb,
                            float.MinValue,
                            float.MaxValue,
                            (float)(defaultValue ?? default(float)),
                            flags
                        );
                    }
                    else if (fundamentalGType == GType.Enum)
                    {
                        pspec = new ParamSpecEnum(
                            name,
                            nick,
                            blurb,
                            propertyGType,
                            (System.Enum)defaultValue!,
                            flags
                        );
                    }
                    else if (fundamentalGType == GType.Flags)
                    {
                        pspec = new ParamSpecFlags(
                            name,
                            nick,
                            blurb,
                            propertyGType,
                            (System.Enum)defaultValue!,
                            flags
                        );
                    }
                    else if (fundamentalGType == GType.Int)
                    {
                        pspec = new ParamSpecInt(
                            name,
                            nick,
                            blurb,
                            int.MinValue,
                            int.MaxValue,
                            (int)(defaultValue ?? default(int)),
                            flags
                        );
                    }
                    else if (fundamentalGType == GType.UInt)
                    {
                        pspec = new ParamSpecUInt(
                            name,
                            nick,
                            blurb,
                            uint.MinValue,
                            uint.MaxValue,
                            (uint)(defaultValue ?? default(uint)),
                            flags
                        );
                    }
                    else if (fundamentalGType == GType.Int64)
                    {
                        pspec = new ParamSpecInt64(
                            name,
                            nick,
                            blurb,
                            long.MinValue,
                            long.MaxValue,
                            (long)(defaultValue ?? default(long)),
                            flags
                        );
                    }
                    else if (fundamentalGType == GType.UInt64)
                    {
                        pspec = new ParamSpecUInt64(
                            name,
                            nick,
                            blurb,
                            ulong.MinValue,
                            ulong.MaxValue,
                            (ulong)(defaultValue ?? default(ulong)),
                            flags
                        );
                    }
                    else if (fundamentalGType == GType.Long)
                    {
                        pspec = new ParamSpecLong(
                            name,
                            nick,
                            blurb,
                            new CLong(int.MinValue),
                            new CLong(int.MaxValue),
                            (CLong)(defaultValue ?? default(CLong)),
                            flags
                        );
                    }
                    else if (fundamentalGType == GType.ULong)
                    {
                        pspec = new ParamSpecULong(
                            name,
                            nick,
                            blurb,
                            new CULong(uint.MinValue),
                            new CULong(uint.MaxValue),
                            (CULong)(defaultValue ?? default(CULong)),
                            flags
                        );
                    }
                    else if (fundamentalGType == GType.Object)
                    {
                        pspec = new ParamSpecObject(name, nick, blurb, propertyGType, flags);
                    }
                    // TODO: do we need this one?
                    //                else if (fundamentalGType == GType.Param) {
                    //                    pspec = new ParamSpecParam (name, nick, blurb, ?, flags);
                    //                }
                    else if (fundamentalGType == GType.Pointer)
                    {
                        pspec = new ParamSpecPointer(name, nick, blurb, flags);
                    }
                    else if (fundamentalGType == GType.String)
                    {
                        pspec = new ParamSpecString(
                            name,
                            nick,
                            blurb,
                            (string?)defaultValue,
                            flags
                        );
                    }
                    else if (fundamentalGType == GType.Variant)
                    {
                        // TODO: need to pass variant type using attribute?
                        // for now, always using any type
                        var variantType = VariantType.Any;
                        pspec = new ParamSpecVariant(
                            name,
                            nick,
                            blurb,
                            variantType,
                            defaultValue is null ? null : (Variant)defaultValue,
                            flags
                        );
                    }
                    else
                    {
                        throw new GTypeException($"unhandled GType: {propertyGType}");
                    }

                    var pspec_ = (ParamSpec.UnmanagedStruct*)pspec.UnsafeHandle;
                    g_object_class_install_property(gClass, propId, pspec_);
                    GMarshal.PopUnhandledException();
                    GC.KeepAlive(pspec);
                    propId++;
                }

                foreach (var eventInfo in type.GetEvents())
                {
                    if (eventInfo.DeclaringType != type)
                    {
                        // only register events declared in this type
                        continue;
                    }

                    var signalAttr = eventInfo.GetCustomAttribute<GSignalAttribute>(true);
                    if (signalAttr is null)
                    {
                        // events without SignalAttribute are not installed
                        continue;
                    }

                    // figure out the name

                    var name = signalAttr.Name ?? eventInfo.Name;
                    Signal.ValidateName(name);

                    // figure out the flags

                    var flags = default(SignalFlags);

                    flags |= signalAttr.When switch
                    {
                        EmissionStage.First => SignalFlags.RunFirst,
                        EmissionStage.Cleanup => SignalFlags.RunCleanup,
                        _ => SignalFlags.RunLast,
                    };

                    if (signalAttr.IsNoRecurse)
                    {
                        flags |= SignalFlags.NoRecurse;
                    }

                    if (signalAttr.IsDetailed)
                    {
                        flags |= SignalFlags.Detailed;
                    }

                    if (signalAttr.IsAction)
                    {
                        flags |= SignalFlags.Action;
                    }

                    if (signalAttr.IsNoHooks)
                    {
                        flags |= SignalFlags.NoHooks;
                    }

                    if (eventInfo.GetCustomAttribute<ObsoleteAttribute>(true) is not null)
                    {
                        flags |= SignalFlags.Deprecated;
                    }

                    // figure out the parameter types

                    var methodInfo = eventInfo.EventHandlerType!.GetMethod("Invoke")!;
                    var returnGType = methodInfo.ReturnType.ToGType();
                    var parameters = methodInfo.GetParameters();
                    var parameterGTypes = new GType[parameters.Length];
                    for (int i = 0; i < parameters.Length; i++)
                    {
                        parameterGTypes[i] = parameters[i].ParameterType.ToGType();
                    }

                    // create a closure that will be called when the signal is emitted

                    var fieldInfo = type.GetField(eventInfo.Name, Instance | NonPublic)!;

                    // (its parameters as declared, after the instance)
                    Type?[] closureTypes = [null, .. parameters.Select(x => x.ParameterType)];
                    var closure = new Closure(
                        (p) =>
                        {
                            // (the arguments are of the declared types: e.g.
                            // a Utf8, or a PtrArray<T> of a GPtrArray)
                            if (fieldInfo.GetValue(p[0]) is not MulticastDelegate eventDelegate)
                            {
                                // (the event has no handler: the signal is
                                // emitted all the same, e.g. from C; as a C
                                // class closure without a class handler, it
                                // leaves the return value alone, e.g. that of
                                // a handler that ran before it)
                                return Closure.NoReturnValue;
                            }
                            return eventDelegate.DynamicInvoke(p.Skip(1).ToArray())!;
                        },
                        closureTypes
                    );

                    // register the signal

                    Signal.Newv(
                        name,
                        gtype,
                        flags,
                        closure,
                        null,
                        null,
                        returnGType,
                        parameterGTypes
                    );
                }

                foreach (var method in type.GetMethods(Instance | NonPublic))
                {
                    if (method.DeclaringType != type)
                    {
                        continue;
                    }
                    var baseMethod = method.GetBaseDefinition();
                    var attr = baseMethod.GetCustomAttribute<GVirtualMethodAttribute>();
                    if (attr is null)
                    {
                        // this is not a GType virtual method
                        continue;
                    }
                    InstallVirtualMethodOverload((IntPtr)gClass, attr.DelegateType, method);
                }
            }
            catch (Exception ex)
            {
                GMarshal.PushUnhandledException(ex);
            }
        }

        // have to keep a pointer to ManagedClassConstructor since we use it for
        // comparison later, otherwise we run into CS8909.
        // https://stackoverflow.com/q/66630082/1976323
        static readonly delegate* unmanaged[Cdecl]<
            GType,
            uint,
            ObjectConstructParam*,
            Object.UnmanagedStruct*> managedClassConstructor = &ManagedClassConstructor;

        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        static Object.UnmanagedStruct* ManagedClassConstructor(
            GType type_,
            uint nConstructProperties_,
            ObjectConstructParam* constructProperties_
        )
        {
            Object.UnmanagedStruct* handle_ = null;
            try
            {
                // find the first unmanaged type ancestor (indicated by not having
                // ManagedClassConstructor overload) and chain up to that constructor
                // to create the new unmanaged object instance
                var parentClass = (UnmanagedStruct*)g_type_class_peek(type_);
                GMarshal.PopUnhandledException();
                for (; ; )
                {
                    parentClass = (UnmanagedStruct*)g_type_class_peek_parent(
                        &parentClass->GTypeClass
                    );
                    GMarshal.PopUnhandledException();
#pragma warning disable CS8909
                    if (parentClass->Constructor != managedClassConstructor)
                    {
                        break;
                    }
#pragma warning restore CS8909
                }
                // with the construct properties (e.g. the name of a
                // GThemedIcon), which the unmanaged ancestor sets
                handle_ = parentClass->Constructor(
                    type_,
                    nConstructProperties_,
                    constructProperties_
                );

                // then create the managed component of the class - the managed
                // constructor will attach the managed instance to the unmanaged
                // instance via qdata so we don't need to do anything with the
                // managed instance here
                Object.GetInstance((IntPtr)handle_, Transfer.None);

                return handle_;
            }
            catch (Exception ex)
            {
                // (its C# object can't be made, e.g. an initializer threw:
                // GLib gets NULL, so the new object is released here, not
                // left with nothing that can free it; before the exception
                // is pushed, which GLib calls on the way would pop)
                if (handle_ is not null)
                {
                    try
                    {
                        Object.ReleaseNew(handle_, Object.GetOwnershipOfNew(handle_));
                    }
                    catch (Exception releaseEx)
                    {
                        ex = new AggregateException(ex, releaseEx);
                    }
                }
                GMarshal.PushUnhandledException(ex);
                return default;
            }
        }

        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        static void ManagedClassSetProperty(
            Object.UnmanagedStruct* obj_,
            uint propertyId,
            Value* value,
            ParamSpec.UnmanagedStruct* pspec_
        )
        {
            try
            {
                var obj = Object.GetInstance((IntPtr)obj_, Transfer.None)!;
                var pspec = ParamSpec.GetInstance((IntPtr)pspec_, Transfer.None)!;

                // (by the code of the source generator, else by reflection)
                var name = pspec.Name;
                if (
                    IsGeneratedAccess(obj.GetType(), name, set: true)
                    && obj.TrySetGProperty(name, ref *value)
                )
                {
                    return;
                }
                var propInfo = GetPropertyInfo(obj.GetType(), pspec.Name);
                propInfo.SetValue(obj, value->Get(propInfo.PropertyType));
            }
            catch (Exception ex)
            {
                GMarshal.PushUnhandledException(ex);
            }
        }

        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        static void ManagedClassGetProperty(
            Object.UnmanagedStruct* obj_,
            uint propertyId,
            Value* value,
            ParamSpec.UnmanagedStruct* pspec_
        )
        {
            try
            {
                var obj = Object.GetInstance((IntPtr)obj_, Transfer.None)!;
                var pspec = ParamSpec.GetInstance((IntPtr)pspec_, Transfer.None)!;

                // (by the code of the source generator, else by reflection)
                var name = pspec.Name;
                if (
                    IsGeneratedAccess(obj.GetType(), name, set: false)
                    && obj.TryGetGProperty(name, ref *value)
                )
                {
                    return;
                }
                var propInfo = GetPropertyInfo(obj.GetType(), pspec.Name);
                value->Set(propInfo.GetValue(obj));
            }
            catch (Exception ex)
            {
                GMarshal.PushUnhandledException(ex);
            }
        }
    }
}
