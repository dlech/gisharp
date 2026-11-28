// SPDX-License-Identifier: MIT
// Copyright (c) 2016-2021 David Lechner <david@lechnology.com>

using System;
using System.ComponentModel;
using GISharp.Runtime;

namespace GISharp.Lib.GLib
{
    partial class DBusSignature
    {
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
