// SPDX-License-Identifier: MIT
// Copyright (c) 2016-2021 David Lechner <david@lechnology.com>

using System;
using System.ComponentModel;
using GISharp.Runtime;

namespace GISharp.Lib.GLib
{
    partial class DBusObjectPath
    {
        // (its factory: its constructor isn't registered by the generated
        // code, as it has no GType)
#pragma warning disable CA2255 // before an instance is wrapped
        [System.Runtime.CompilerServices.ModuleInitializer]
#pragma warning restore CA2255
        internal static void RegisterDBusObjectPathFactory() =>
            Opaque.AddFactory(typeof(DBusObjectPath), static (handle, ownership) =>
                new DBusObjectPath(handle, ownership)
            );

        private static IntPtr Validate(string path)
        {
            ArgumentNullException.ThrowIfNull(path);
            if (!Variant.IsObjectPath(path))
            {
                throw new ArgumentException("Not a valid object path.", nameof(path));
            }
            return GMarshal.StringToUtf8Ptr(path);
        }

        /// <summary>
        /// Creates a new D-Bus object path.
        /// </summary>
        public DBusObjectPath(string path)
            : this(Validate(path), -1, Transfer.Full) { }

        /// <summary>
        /// For internal runtime use only.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public DBusObjectPath(IntPtr handle, int length, Transfer ownership)
            : base(handle, length, ownership) { }
    }
}
