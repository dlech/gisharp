// SPDX-License-Identifier: MIT
// Copyright (c) 2016-2021 David Lechner <david@lechnology.com>

using System;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using GISharp.Runtime;

namespace GISharp.Lib.GObject
{
    unsafe partial class TypeInterface
    {
        /// <summary>
        /// Registers a virtual method
        /// </summary>
        /// <param name="offset">
        /// The offset to the virtual function pointer in <see cref="UnmanagedStruct"/>
        /// </param>
        /// <param name="create">
        /// The unmanged delegate factory create method
        /// </param>
        protected static void RegisterVirtualMethod<T>(int offset, Func<MethodInfo, T> create)
            where T : Delegate
        {
            TypeClass.RegisterVirtualMethod(offset, create);
        }

        /// <summary>
        /// Gets the instance type
        /// </summary>
        public GType InstanceType => ((UnmanagedStruct*)UnsafeHandle)->GInstanceType;

    }
}
