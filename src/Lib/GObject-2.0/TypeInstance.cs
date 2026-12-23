// SPDX-License-Identifier: MIT
// Copyright (c) 2016-2021 David Lechner <david@lechnology.com>

using System;
using System.ComponentModel;
using GISharp.Runtime;

namespace GISharp.Lib.GObject
{
    unsafe partial class TypeInstance
    {
        /// <summary>
        /// Gets the <see cref="GType"/> for this instance.
        /// </summary>
        public GType GetGType()
        {
            var typeInstance = (UnmanagedStruct*)UnsafeHandle;
            var ret = typeInstance->GClass->GType;
            GC.KeepAlive(this);
            return ret;
        }

        /// <summary>
        /// Gets the <see cref="TypeClass"/> for this instance.
        /// </summary>
        public TypeClass GetTypeClass() => TypeClass.Get(GetGType());

        /// <summary>
        /// For internal runtime use only: gets a proxy of the most derived
        /// class of an instance that has a managed type (the resolver of a
        /// library's fundamental type).
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        protected static TypeInstance? GetInstanceOfActualType(IntPtr handle, Transfer ownership)
        {
            if (handle == IntPtr.Zero)
            {
                return null;
            }
            var type = ((UnmanagedStruct*)handle)->GClass->GType;
            while (true)
            {
                if (
                    TypeExtensions.TryToType(type, out var managedType)
                    && GTypeRegistry.TryGet(managedType, out var entry)
                    && entry.Factory is not null
                )
                {
                    return (TypeInstance?)entry.Factory(handle, ownership);
                }
                type = type.Parent;
                if (type == GType.Invalid)
                {
                    throw new NotSupportedException("no managed type for this instance");
                }
            }
        }
    }
}
