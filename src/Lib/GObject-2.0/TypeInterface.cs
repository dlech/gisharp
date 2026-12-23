// SPDX-License-Identifier: MIT
// Copyright (c) 2016-2021 David Lechner <david@lechnology.com>

using System;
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
        /// Gets the instance type
        /// </summary>
        public GType InstanceType
        {
            get
            {
                var ret = ((UnmanagedStruct*)UnsafeHandle)->GInstanceType;
                GC.KeepAlive(this);
                return ret;
            }
        }
    }
}
