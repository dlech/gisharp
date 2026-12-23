// SPDX-License-Identifier: MIT
// Copyright (c) 2016-2020 David Lechner <david@lechnology.com>

using System;
using System.Diagnostics.CodeAnalysis;

namespace GISharp.Runtime
{
    /// <summary>
    /// Attribute for decorating classes that wrap a GType struct.
    /// </summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Interface, Inherited = true)]
    public sealed class GTypeStructAttribute : Attribute
    {
        /// <summary>
        /// The glib type struct that is used to declare this class in unmanaged
        /// code.
        /// </summary>
        // (of its constructors, which TypeClass.GetInstance() calls: kept by
        // NativeAOT's trimming of each type that an attribute names)
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)]
        public Type GTypeStruct { get; }

        /// <summary>
        /// Creates a new instance.
        /// </summary>
        public GTypeStructAttribute(
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)]
                Type gtypeStruct
        )
        {
            GTypeStruct = gtypeStruct;
        }
    }
}
