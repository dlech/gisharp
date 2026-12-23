// SPDX-License-Identifier: MIT
// Copyright (c) 2016-2021 David Lechner <david@lechnology.com>

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using GISharp.Runtime;

namespace GISharp.Lib.GObject
{
    unsafe partial class TypeClass
    {
        /// <summary>
        /// A dictionary mapping virtual method delegate types to their offsets
        /// in Struct.
        /// </summary>
        static readonly Dictionary<Type, int> virtualMethods = new();

        // the GTypes of the classes defined in C#, which ObjectClass
        // registers (their virtual methods call C#'s)
        static readonly ConcurrentDictionary<GType, bool> managedTypes = new();

        // of the GType of an instance, the class whose virtual methods a base
        // method calls, see InheritedVirtualMethod()
        static readonly ConcurrentDictionary<GType, GType> inheritedFrom = new();

        /// <summary>
        /// Records the GType of a class defined in C#, whose class init
        /// installs its overrides of virtual methods: an override's call of
        /// the base method calls the implementation of the nearest class not
        /// defined in C#, see <see cref="GetInheritedVirtualMethod{T}(IntPtr)"/>.
        /// </summary>
        internal static void AddManagedType(GType type) => managedTypes.TryAdd(type, true);

        /// <summary>
        /// Gets the GType of this type.
        /// </summary>
        public GType GType
        {
            get
            {
                var ret = *(GType*)UnsafeHandle;
                GC.KeepAlive(this);
                return ret;
            }
        }

        /// <summary>
        /// For internal runtime use only.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        protected TypeClass(IntPtr handle, Transfer ownership)
            : base(handle)
        {
            if (ownership == Transfer.None)
            {
                var gtype = *(GType*)handle;
                g_type_class_ref(gtype);
                GMarshal.PopUnhandledException();
            }
        }

        /// <summary>
        /// Marshals an unmanged pointer to a managed object.
        /// </summary>
        public static new T? GetInstance<T>(IntPtr handle, Transfer ownership)
            where T : TypeClass
        {
            if (handle == IntPtr.Zero)
            {
                return null;
            }

            var gtype = ((UnmanagedStruct*)handle)->GType;
            var type = gtype.GetGTypeStruct();
            return (T)Activator.CreateInstance(type, handle, ownership)!;
        }

        /// <summary>
        /// Gets the type class for the given GType.
        /// </summary>
        public static T GetInstance<T>(GType type)
            where T : TypeClass
        {
            if (!type.IsClassed)
            {
                throw new ArgumentException("GType is not classed", nameof(type));
            }
            var handle = g_type_class_ref(type);
            GMarshal.PopUnhandledException();
            var ret = GetInstance<T>((IntPtr)handle, Transfer.Full)!;
            return ret;
        }

        /// <summary>
        /// Gets the type class for the given GType.
        /// </summary>
        public static TypeClass Get(GType type)
        {
            return GetInstance<TypeClass>(type);
        }

        [ModuleInitializer]
        internal static void RegisterTypeResolver()
        {
            RegisterTypeResolver<TypeClass>(GetInstance<TypeClass>);
        }

        /// <summary>
        /// Registers a virtual method, of its unmanaged delegate type
        /// <typeparamref name="T"/>, for <see cref="GetUnmanagedVirtualMethod{T}(GType)"/>
        /// </summary>
        /// <param name="offset">
        /// The offset to the virtual function pointer in <see cref="UnmanagedStruct"/>
        /// </param>
        protected internal static void RegisterVirtualMethod<T>(int offset)
            where T : Delegate
        {
            virtualMethods.Add(typeof(T), offset);
        }

        /// <summary>
        /// For generated code only: the virtual method that a base method of
        /// a binding calls, of the class of an instance, or, if it or one of
        /// its parents is defined in C#, of the parent of the furthest of
        /// those (whose implementations call C#'s overrides, which call this
        /// one): as C calls the parent class's, e.g. an override of
        /// DoConstructed() of a subclass of GtkWindow, by base.DoConstructed(),
        /// calls GtkWindow's (not GObject's, of the class that declares it).
        /// </summary>
        /// <param name="instance">The instance (a GTypeInstance).</param>
        /// <exception cref="NotSupportedException">
        /// That class has no implementation of it (its pointer is NULL).
        /// </exception>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static T GetInheritedVirtualMethod<T>(IntPtr instance)
            where T : Delegate
        {
            var ptr = InheritedVirtualMethod(instance, typeof(T), out var type);
            if (ptr == IntPtr.Zero)
            {
                throw new NotSupportedException(
                    $"The class '{type.Name}' has no implementation of the virtual method of {typeof(T)} (its pointer is NULL): there is none to call"
                );
            }
            return Marshal.GetDelegateForFunctionPointer<T>(ptr);
        }

        /// <summary>
        /// For generated code only: the virtual method that a base method of
        /// a binding calls, as <see cref="GetInheritedVirtualMethod{T}(IntPtr)"/>,
        /// if there is one: a base method of a virtual method without results
        /// (no return value, error or by-reference parameter) does nothing
        /// without one, as C checks the parent class's pointer.
        /// </summary>
        /// <param name="instance">The instance (a GTypeInstance).</param>
        /// <param name="method">The virtual method, if its pointer is not NULL.</param>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static bool TryGetInheritedVirtualMethod<T>(
            IntPtr instance,
            [NotNullWhen(true)] out T? method
        )
            where T : Delegate
        {
            var ptr = InheritedVirtualMethod(instance, typeof(T), out _);
            method = ptr == IntPtr.Zero ? null : Marshal.GetDelegateForFunctionPointer<T>(ptr);
            return method is not null;
        }

        static IntPtr InheritedVirtualMethod(IntPtr instance, Type method, out GType type)
        {
            // (G_TYPE_FROM_INSTANCE(): its g_class's g_type; then the parent
            // of the furthest class defined in C#: a class defined in C, a
            // subclass of one defined in C#, may inherit the implementations
            // that call C#'s overrides, which would call this again; its
            // classes are registered before it, so it doesn't change)
            type = inheritedFrom.GetOrAdd(**(GType**)instance, static instanceType =>
            {
                var from = instanceType;
                for (var t = instanceType; t != GType.Invalid; t = t.Parent)
                {
                    if (managedTypes.ContainsKey(t))
                    {
                        from = t.Parent;
                    }
                }
                return from;
            });
            // (the instance's class refs those of its parents)
            var class_ = g_type_class_peek(type);
            GMarshal.PopUnhandledException();
            return Marshal.ReadIntPtr((IntPtr)class_, virtualMethods[method]);
        }

        /// <summary>
        /// Gets a delegate for the unmanaged virtual function pointer.
        /// </summary>
        public static T? GetUnmanagedVirtualMethod<T>(GType type)
            where T : Delegate
        {
            var class_ = g_type_class_ref(type);
            GMarshal.PopUnhandledException();
            try
            {
                var ptr = Marshal.ReadIntPtr((IntPtr)class_, virtualMethods[typeof(T)]);
                if (ptr == IntPtr.Zero)
                {
                    return default;
                }
                return Marshal.GetDelegateForFunctionPointer<T>(ptr);
            }
            finally
            {
                g_type_class_unref(class_);
            }
        }
    }
}
