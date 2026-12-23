// SPDX-License-Identifier: MIT
// Copyright (c) 2016-2020 David Lechner <david@lechnology.com>

using System;

namespace GISharp.Runtime
{
    /// <summary>
    /// This attribute is applied to types that need to interop with unmanaged
    /// glib code.
    /// </summary>
    /// <remarks>
    /// If <see cref="IsProxyForUnmanagedType"/> is true, then the type wraps an
    /// unmanaged type (a binding). Otherwise (the default), it is a type
    /// defined in C#, which the runtime registers with the GObject type
    /// system so that it can be used in unmanaged code.
    /// </remarks>
    [AttributeUsage(
        AttributeTargets.Class
            | AttributeTargets.Struct
            | AttributeTargets.Enum
            | AttributeTargets.Interface
    )]
    public sealed class GTypeAttribute : Attribute
    {
        /// <summary>
        /// The type name that is used in unmanged code.
        /// </summary>
        public string? Name { get; }

        /// <summary>
        /// Indicates if the type wraps a type implemented in unmanaged code,
        /// rather than one that the runtime registers with the GObject type
        /// system.
        /// </summary>
        /// <remarks>
        /// If you are creating a new type in managed code, leave it
        /// <c>false</c> (the default). If you are binding a type implemented
        /// in unmanaged code, set it to <c>true</c>.
        /// </remarks>
        public bool IsProxyForUnmanagedType { get; init; }

        /// <summary>
        /// Creates a new instance.
        /// </summary>
        /// <param name="name">The name that is registered with the GType system.
        /// </param>
        /// <remarks>
        /// If specified, this name will be used as the GType name. Otherwise
        /// a name will be generated from the fully qualified type name. If
        /// binding an unmanged type, this must be set to match the existing
        /// GType name.
        /// </remarks>
        public GTypeAttribute(string? name = null)
        {
            Name = name;
        }
    }
}
