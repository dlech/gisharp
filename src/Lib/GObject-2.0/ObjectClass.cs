// SPDX-License-Identifier: MIT
// Copyright (c) 2016-2021 David Lechner <david@lechnology.com>

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using GISharp.Lib.GLib;
using GISharp.Runtime;
using static System.Reflection.BindingFlags;

namespace GISharp.Lib.GObject
{
    unsafe partial class ObjectClass
    {
        // the names of the managed properties of a type's GObject
        // properties, by their generated code (weakly of the type, which a
        // collectible AssemblyLoadContext can unload)
        static readonly ConditionalWeakTable<
            Type,
            Dictionary<string, string>
        > managedPropertyNames = new();

        /// <summary>
        /// For generated code only: adds the names of the managed properties
        /// of the GObject properties that a type declares (for
        /// <see cref="System.ComponentModel.INotifyPropertyChanged"/>; of an
        /// explicit implementation, the name of the interface property).
        /// </summary>
        /// <param name="type">The managed type.</param>
        /// <param name="names">The GObject property names.</param>
        /// <param name="managedNames">The names of their managed
        /// properties, in the same order.</param>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static void AddPropertyNames(Type type, string[] names, string[] managedNames)
        {
            ArgumentNullException.ThrowIfNull(type);
            ArgumentNullException.ThrowIfNull(names);
            ArgumentNullException.ThrowIfNull(managedNames);
            if (names.Length != managedNames.Length)
            {
                throw new ArgumentException(
                    "There must be one managed name for each name",
                    nameof(managedNames)
                );
            }
            var map = new Dictionary<string, string>(names.Length, StringComparer.Ordinal);
            for (var i = 0; i < names.Length; i++)
            {
                map[names[i]] = managedNames[i];
            }
            managedPropertyNames.AddOrUpdate(type, map);
        }

        /// <summary>
        /// Gets the name of the managed property of a GObject property of a
        /// type, its own or of the nearest parent that declares one, if
        /// there is one (by its generated code: see
        /// <see cref="AddPropertyNames"/>).
        /// </summary>
        internal static string? TryGetPropertyName(Type type, string name)
        {
            for (var t = type; t is not null; t = t.BaseType)
            {
                if (
                    managedPropertyNames.TryGetValue(t, out var map)
                    && map.TryGetValue(name, out var managedName)
                )
                {
                    return managedName;
                }
            }
            return null;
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
            // (under the lock that TryGetManagedClass() takes: the registry's
            // GetGType, or another thread's ToGType(), gets the function once
            // the name is decided, never the register function of a name
            // that a binding took in between)
            lock (managedClasses)
            {
                // (GI1104, of a type of another assembly, or suppressed: the
                // type registered first keeps the name)
                managedClasses[type] = GTypeRegistry.TryRegister(
                    name,
                    type,
                    () => type.ToGType(),
                    factory,
                    out var other
                )
                    ? register
                    : DuplicateName(other);
            }

            System.Func<GType> DuplicateName(GTypeRegistry.Entry other)
            {
                var message =
                    $"The GType name '{name}' of '{type}' is also the name of '{other.Type}': GLib registers a name only once (GI1104)";
                return () => throw new GTypeException(message);
            }
        }

        // the types whose GTypes the class init of a class defined in C# needs,
        // by its generated code (see TypeExtensions.FromType())
        static readonly ConcurrentDictionary<Type, Type[]> managedClassInitTypes = new();

        /// <summary>
        /// For generated code only: adds a class defined in C# to
        /// <see cref="GTypeRegistry"/>, as
        /// <see cref="AddManagedClass(string, Type, System.Func{GType}, Func{IntPtr, Transfer, IOpaque}?)"/>,
        /// with the types whose GTypes its class init needs (of its
        /// properties, its signals and its interfaces), whose module
        /// initializers <see cref="TypeExtensions.ToGType(Type)"/> runs
        /// before it registers the class.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static void AddManagedClass(
            string name,
            Type type,
            System.Func<GType> register,
            Func<IntPtr, Transfer, IOpaque>? factory,
            Type[] classInitTypes
        )
        {
            ArgumentNullException.ThrowIfNull(type);
            ArgumentNullException.ThrowIfNull(classInitTypes);
            managedClassInitTypes[type] = classInitTypes;
            AddManagedClass(name, type, register, factory);
        }

        // (of a class defined in C#, see AddManagedClass())
        internal static Type[] GetClassInitTypes(Type type) =>
            managedClassInitTypes.TryGetValue(type, out var types) ? types : [];

        // the number of managedClasses that RegisterManagedClasses() registered
        static int registeredCount;

        // RegisterManagedClasses() on the thread (of a class init that it
        // runs, which can call it, e.g. by setting a template)
        [ThreadStatic]
        static bool registering;

        /// <summary>
        /// Registers with GLib each class defined in C# (of an assembly in
        /// use, whose module initializer has run) that GLib doesn't know yet,
        /// so that GLib finds it by its GType name, as GtkBuilder does of a
        /// UI definition. The Gtk binding calls it before a builder parses
        /// one, or a class sets its template.
        /// </summary>
        /// <remarks>
        /// <para>
        /// A class that fails to register is skipped: its error is thrown
        /// when it is used, as before. GtkBuilder's error of it ("Invalid
        /// object type", "Invalid property", "Invalid signal") ends with it.
        /// </para>
        /// <para>
        /// Registering a class also runs its class init, so the first call
        /// runs the class init of every class defined in C# of the
        /// assemblies in use, not only of those that the UI definition
        /// names. A class whose class init throws (which a suppressed or
        /// missed analyzer error allows) is still known to GLib by its
        /// GType name, so GtkBuilder creates it, and GLib logs criticals
        /// (as "Custom constructor … returned NULL") instead of reporting
        /// an invalid object type. This is a known limit.
        /// </para>
        /// </remarks>
        public static void RegisterManagedClasses()
        {
            if (registering || managedClasses.Count == Volatile.Read(ref registeredCount))
            {
                return;
            }
            registering = true;
            try
            {
                Type[] types;
                lock (managedClasses)
                {
                    types = [.. managedClasses.Keys];
                }
                foreach (var type in types)
                {
                    try
                    {
                        type.ToGType();
                    }
#pragma warning disable CA1031 // (its own error, when it is used)
                    catch (System.Exception) { }
#pragma warning restore CA1031
                }
                Volatile.Write(ref registeredCount, types.Length);
            }
            finally
            {
                registering = false;
            }
        }

        // the function that registers a class defined in C# with GLib, by its
        // generated code
        internal static bool TryGetManagedClass(
            Type type,
            [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out System.Func<GType>? register
        )
        {
            lock (managedClasses)
            {
                return managedClasses.TryGetValue(type, out register);
            }
        }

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
        public static GType RegisterManaged(string name, GType parent, Action<IntPtr> classInit) =>
            RegisterManaged(name, parent, classInit, default);

        /// <summary>
        /// For generated code only: as
        /// <see cref="RegisterManaged(string, GType, Action{IntPtr})"/>, with
        /// the flags of the type, e.g. <see cref="TypeFlags.Abstract"/> of
        /// an abstract class, of which GLib then creates no object.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static GType RegisterManaged(
            string name,
            GType parent,
            Action<IntPtr> classInit,
            TypeFlags flags
        )
        {
            parent.Query(out var parentTypeQuery);
            var info = new TypeInfo(
                (ushort)parentTypeQuery.ClassSize,
                classInit: &ManagedClassInit,
                // (never freed: GLib keeps a static type's class data)
                classData: (IntPtr)GCHandle.Alloc(classInit),
                instanceSize: (ushort)parentTypeQuery.InstanceSize
            );
            var gtype = TypeExtensions.RegisterStatic(parent, name, info, flags);
            if (gtype == GType.Invalid)
            {
                throw new GTypeException($"GLib didn't register the class '{name}'");
            }
            TypeClass.AddManagedType(gtype);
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
            var pending = GMarshal.BeginCallback();
            try
            {
                var init = (Action<IntPtr>)GCHandle.FromIntPtr(data).Target!;
                init((IntPtr)iface);
            }
            catch (Exception ex)
            {
                GMarshal.PushUnhandledException(ex);
            }
            finally
            {
                GMarshal.EndCallback(pending);
            }
        }

        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        static void ManagedClassInit(TypeClass.UnmanagedStruct* class_, IntPtr data)
        {
            var pending = GMarshal.BeginCallback();
            try
            {
                var gClass = (UnmanagedStruct*)class_;
                SetManagedVirtualMethods(gClass);
                var dispose = (IntPtr)gClass->Dispose;
                var init = (Action<IntPtr>)GCHandle.FromIntPtr(data).Target!;
                init((IntPtr)class_);
                if ((IntPtr)gClass->Dispose != dispose)
                {
                    // (this class overrides DoDispose())
                    Unsafe.Write(
                        &gClass->Dispose,
                        (IntPtr)
                            (delegate* unmanaged[Cdecl]<Object.UnmanagedStruct*, void>)
                                &ManagedClassDispose
                    );
                }
            }
            catch (Exception ex)
            {
                GMarshal.PushUnhandledException(ex);
            }
            finally
            {
                GMarshal.EndCallback(pending);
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
        ) => InstallManagedProperty(classStruct, propertyId, pspec, null);

        /// <summary>
        /// For generated code only: installs a property of a class defined in
        /// C#, in its class init, whose name is derived from its C# name,
        /// <paramref name="derivedFrom"/>, with a warning if a parent has one
        /// of the name (which GISharp.Analyzers reports only of a parent's
        /// that C# has).
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static void InstallManagedProperty(
            IntPtr classStruct,
            uint propertyId,
            ParamSpec pspec,
            string? derivedFrom
        )
        {
            if (derivedFrom is not null)
            {
                var name_ = (byte*)Marshal.StringToCoTaskMemUTF8(pspec.Name);
                var existing = g_object_class_find_property((UnmanagedStruct*)classStruct, name_);
                Marshal.FreeCoTaskMem((IntPtr)name_);
                if (existing is not null)
                {
                    // (no exception: a later version of a library may add a
                    // property of the name)
                    Log.Warning(
                        $"The property '{derivedFrom}' of a class defined in C# has the GObject name '{pspec.Name}', derived from its C# name, which a parent has too: it replaces the parent's for GLib. Give it a name of its own: [GProperty(\"other-name\")]"
                    );
                }
            }
            g_object_class_install_property(
                (UnmanagedStruct*)classStruct,
                propertyId,
                (ParamSpec.UnmanagedStruct*)pspec.UnsafeHandle
            );
            GMarshal.PopUnhandledException();
            GC.KeepAlive(pspec);
        }

        // (of the unmanaged class, null for no property: an ObjectClass can
        // be finalized before an object that uses it, in whose finalizer
        // this is called)
        internal static ParamSpec.UnmanagedStruct* FindProperty(
            UnmanagedStruct* class_,
            string name
        )
        {
            using var nameCopy = new TemporaryUtf8(name, stackalloc byte[TemporaryUtf8.BufferSize]);
            return g_object_class_find_property(class_, nameCopy.Pointer);
        }

        // the message of a name that is no property's
        internal static string NoSuchProperty(UnmanagedStruct* class_, string name)
        {
            // (e.g. nameof(MaxValue) for "max-value")
            var derived = GPropertyName.Derive(name);
            var hint =
                derived != name && FindProperty(class_, derived) is not null
                    ? $": the GObject name of the property is \"{derived}\""
                    : "";
            return $"No such property \"{name}\"{hint}";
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
            // (g_signal_newv() takes a reference of its own)
            using var closure = new Closure(callback, parameterTypes);
            var id = Signal.Newv(
                name,
                ((TypeClass.UnmanagedStruct*)classStruct)->GType,
                flags,
                closure,
                null,
                null,
                returnType,
                parameterGTypes
            );
            if (id == 0)
            {
                // (g_signal_newv() refused it, with a critical, e.g. of a
                // name that a parent's signal has, of which a binding may
                // declare no event)
                throw new ArgumentException(
                    $"GLib didn't install the signal '{name}' (see its critical): e.g. a parent or an interface already has a signal of the name: give the event's [GSignal] another name"
                );
            }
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
            // (a floating reference stays floating, see Object.BeginNew())
            var outer = Object.BeginNew(type_);
            var pending = GMarshal.BeginCallback();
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
            finally
            {
                GMarshal.EndCallback(pending);
                Object.EndNew(outer);
            }
        }

        // (of a property that the generated TrySetGProperty() or
        // TryGetGProperty() doesn't set or get)
        static InvalidOperationException NoGeneratedAccess(
            Object obj,
            string name,
            string access
        ) =>
            new(
                $"GLib can't {access} the property '{name}' of '{obj.GetType()}': the code that GISharp.Analyzers generates for its class doesn't {access} it (its accessor can't be used, as of a type that is obsolete as an error or experimental; or the class has its own TrySetGProperty() or TryGetGProperty() that doesn't)"
            );

        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        static void ManagedClassDispose(Object.UnmanagedStruct* obj_)
        {
            var pending = GMarshal.BeginCallback();
            try
            {
                // If the C# object was collected (which dropped the last
                // reference), this makes a new one. Its reference would keep
                // the object, until it is collected and all this starts again.
                var isNew = Object.GetExistingInstance((IntPtr)obj_) is null;
                var obj = Object.GetInstance<Object>((IntPtr)obj_, Transfer.None)!;
                try
                {
                    obj.DoDispose();
                }
                finally
                {
                    if (isNew)
                    {
                        obj.DisposeNew();
                    }
                }
            }
            catch (Exception ex)
            {
                GMarshal.PushUnhandledException(ex);
            }
            finally
            {
                GMarshal.EndCallback(pending);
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
            var pending = GMarshal.BeginCallback();
            try
            {
                var obj = Object.GetInstance((IntPtr)obj_, Transfer.None)!;
                var pspec = ParamSpec.GetInstance((IntPtr)pspec_, Transfer.None)!;

                // (by the code of the source generator only, not by
                // reflection, which NativeAOT can break)
                var name = pspec.Name;
                if (!obj.TrySetGProperty(name, ref *value))
                {
                    throw NoGeneratedAccess(obj, name, "set");
                }
            }
            catch (Exception ex)
            {
                GMarshal.PushUnhandledException(ex);
            }
            finally
            {
                GMarshal.EndCallback(pending);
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
            var pending = GMarshal.BeginCallback();
            try
            {
                var obj = Object.GetInstance((IntPtr)obj_, Transfer.None)!;
                var pspec = ParamSpec.GetInstance((IntPtr)pspec_, Transfer.None)!;

                // (by the code of the source generator only, not by
                // reflection, which NativeAOT can break)
                var name = pspec.Name;
                if (!obj.TryGetGProperty(name, ref *value))
                {
                    throw NoGeneratedAccess(obj, name, "get");
                }
            }
            catch (Exception ex)
            {
                GMarshal.PushUnhandledException(ex);
            }
            finally
            {
                GMarshal.EndCallback(pending);
            }
        }
    }
}
