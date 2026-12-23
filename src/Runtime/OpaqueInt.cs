// SPDX-License-Identifier: MIT
// Copyright (c) 2017-2020 David Lechner <david@lechnology.com>

using System;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace GISharp.Runtime
{
    /// <summary>
    /// Wraps an integer in an Opaque.
    /// </summary>
    /// <remarks>
    /// This is the equivalent of GLib's GINT_TO_POINTER() and GPOINTER_TO_INT()
    /// macros.
    /// </remarks>
    public sealed class OpaqueInt : Opaque
    {
        static IntPtr DummyCopyFunc(IntPtr handle) => handle;

        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        static void DummyFreeFunc(IntPtr handle) { }

        // (the functions of an element of a container)
#pragma warning disable CA2255 // before a container of the type is used
        [ModuleInitializer]
#pragma warning restore CA2255
        internal static unsafe void RegisterOpaqueIntElementFunctions() =>
            GMarshal.AddElementFunctions(typeof(OpaqueInt), &DummyCopyFunc, &DummyFreeFunc);

        /// <summary>
        /// Gets the integer value.
        /// </summary>
        public int Value => (int)UnsafeHandle;

        /// <inheritdoc />
        public override IntPtr UnsafeHandle => handle;

        /// <summary>
        /// For internal runtime use only.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public OpaqueInt(IntPtr handle, Transfer ownership)
            : base(handle) { }

        static IntPtr New(int value)
        {
            return new IntPtr(value);
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="OpaqueInt"/> class.
        /// </summary>
        /// <param name="value">The value.</param>
        public OpaqueInt(int value)
            : this(New(value), Transfer.Full) { }

        /// <summary>
        /// Converts a pointer to an integer.
        /// </summary>
        public static implicit operator int(OpaqueInt instance)
        {
            return instance.Value;
        }

        /// <summary>
        /// Converts an integer to a pointer.
        /// </summary>
        public static implicit operator OpaqueInt(int value)
        {
            return new OpaqueInt(value);
        }

        /// <inheritdoc />
        public override string ToString()
        {
            return string.Format(CultureInfo.InvariantCulture, "[OpaqueInt: Value={0}]", Value);
        }

        /// <inheritdoc />
        public override bool Equals(object? obj)
        {
            if (obj is OpaqueInt other)
            {
                return Value == other.Value;
            }
            return base.Equals(obj);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            return Value.GetHashCode();
        }

        /// <inheritdoc />
#pragma warning disable CA2215 // the handle is the value, so it must not be zeroed
        protected override void Dispose(bool disposing)
#pragma warning restore CA2215
        {
            // there is nothing to free
        }
    }
}
