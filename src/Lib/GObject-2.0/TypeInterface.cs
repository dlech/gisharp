// SPDX-License-Identifier: MIT
// Copyright (c) 2016-2021 David Lechner <david@lechnology.com>

using System;
using System.Reflection;
using GISharp.Runtime;

namespace GISharp.Lib.GObject
{
    unsafe partial class TypeInterface
    {
        /// <summary>
        /// Registers a virtual method, of its unmanaged delegate type
        /// <typeparamref name="T"/>, for
        /// <see cref="TypeClass.GetUnmanagedVirtualMethod{T}(GType)"/>
        /// </summary>
        /// <param name="offset">
        /// The offset to the virtual function pointer in <see cref="UnmanagedStruct"/>
        /// </param>
        protected static void RegisterVirtualMethod<T>(int offset)
            where T : Delegate
        {
            TypeClass.RegisterVirtualMethod<T>(offset);
        }

        /// <summary>
        /// Registers a virtual method (<paramref name="create"/> is not
        /// used)
        /// </summary>
        /// <param name="offset">
        /// The offset to the virtual function pointer in <see cref="UnmanagedStruct"/>
        /// </param>
        /// <param name="create">not used</param>
        protected static void RegisterVirtualMethod<T>(int offset, Func<MethodInfo, T> create)
            where T : Delegate => TypeClass.RegisterVirtualMethod<T>(offset);

        /// <summary>
        /// Gets the instance type
        /// </summary>
        public GType InstanceType => ((UnmanagedStruct*)UnsafeHandle)->GInstanceType;
    }
}
