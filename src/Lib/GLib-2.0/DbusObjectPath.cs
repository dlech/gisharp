// SPDX-License-Identifier: MIT
// Copyright (c) 2016-2021 David Lechner <david@lechnology.com>

using System;
using System.ComponentModel;
using GISharp.Runtime;

namespace GISharp.Lib.GLib
{
    partial class DBusObjectPath
    {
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
