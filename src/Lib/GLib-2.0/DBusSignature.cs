// SPDX-License-Identifier: MIT
// Copyright (c) 2016-2021 David Lechner <david@lechnology.com>

using System;
using System.ComponentModel;
using GISharp.Runtime;

namespace GISharp.Lib.GLib
{
    partial class DBusSignature
    {
        // (its factory: its constructor isn't registered by the generated
        // code, as it has no GType)
#pragma warning disable CA2255 // before an instance is wrapped
        [System.Runtime.CompilerServices.ModuleInitializer]
#pragma warning restore CA2255
        internal static void RegisterDBusSignatureFactory() =>
            Opaque.AddFactory(typeof(DBusSignature), static (handle, ownership) =>
                new DBusSignature(handle, ownership)
            );

        private static IntPtr Validate(string signature)
        {
            ArgumentNullException.ThrowIfNull(signature);
            if (!Variant.IsSignature(signature))
            {
                throw new ArgumentException("Not a valid signature.", nameof(signature));
            }
            return GMarshal.StringToUtf8Ptr(signature);
        }

        /// <summary>
        /// Creates a new D-bus signature.
        /// </summary>
        public DBusSignature(string signature)
            : this(Validate(signature), -1, Transfer.Full) { }

        /// <summary>
        /// For internal runtime use only.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public DBusSignature(IntPtr handle, int length, Transfer ownership)
            : base(handle, length, ownership) { }
    }
}
