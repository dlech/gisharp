// SPDX-License-Identifier: MIT
// Copyright (c) 2016-2021 David Lechner <david@lechnology.com>

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Reflection;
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

        /// <summary>
        /// Gets the GType of this type.
        /// </summary>
        public GType GType => *(GType*)UnsafeHandle;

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
        /// Registers a virtual method (<paramref name="create"/> is not
        /// used)
        /// </summary>
        /// <param name="offset">
        /// The offset to the virtual function pointer in <see cref="UnmanagedStruct"/>
        /// </param>
        /// <param name="create">not used</param>
        protected internal static void RegisterVirtualMethod<T>(
            int offset,
            Func<MethodInfo, T> create
        )
            where T : Delegate => RegisterVirtualMethod<T>(offset);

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
