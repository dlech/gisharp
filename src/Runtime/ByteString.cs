// SPDX-License-Identifier: MIT
// Copyright (c) 2018-2021 David Lechner <david@lechnology.com>

using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;

namespace GISharp.Runtime
{
    /// <summary>
    /// Zero-terminated string with unspecified character encoding.
    /// </summary>
    [GType("gchararray", IsProxyForUnmanagedType = true)]
    public unsafe class ByteString : Opaque, IEquatable<ByteString>
    {
        private protected int length;

        /// <summary>
        /// Gets the length of the string in bytes.
        /// </summary>
        /// <seealso cref="Utf8.LengthInCharacters"/>
        public int Length
        {
            get
            {
                if (length < 0)
                {
                    length = new ReadOnlySpan<byte>(
                        (byte*)UnsafeHandle,
                        int.MaxValue
                    ).IndexOf<byte>(0);
                    GC.KeepAlive(this);
                }
                return length;
            }
        }

        /// <summary>
        /// For internal runtime use only.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public ByteString(IntPtr handle, Transfer ownership)
            : this(handle, -1, ownership) { }

        // (its factory, as it has no GType)
#pragma warning disable CA2255 // before an instance is wrapped
        [ModuleInitializer]
#pragma warning restore CA2255
        internal static void RegisterByteStringFactory() =>
            Opaque.AddFactory(typeof(ByteString), static (handle, ownership) =>
                new ByteString(handle, ownership)
            );

        private static byte* NewManaged(byte[] source)
        {
            var ret = (byte*)GMarshal.Alloc(source.Length + 1);
            Marshal.Copy(source, 0, (IntPtr)ret, source.Length);
            ret[source.Length] = 0;
            return ret;
        }

        /// <summary>
        /// Makes a copy of <paramref name="source"/> in unmanaged memory and
        /// adds a zero-terminator byte.
        /// </summary>
        /// <remarks>
        /// <paramref name="source"/> should not include any 0 bytes.
        /// </remarks>
        /// <param name="source">The source to copy.</param>
        public ByteString(byte[] source)
            : this((IntPtr)NewManaged(source), source.Length, Transfer.Full) { }

        /// <summary>
        /// For internal runtime use only.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public ByteString(IntPtr handle, int length, Transfer ownership)
            : base(handle)
        {
            if (ownership != Transfer.Full)
            {
                this.handle = (IntPtr)g_strdup((byte*)handle);
            }
            this.length = length;
        }

        [DllImport("glib-2.0", CallingConvention = CallingConvention.Cdecl)]
        static extern byte* g_strdup(byte* ptr);

        [DllImport("glib-2.0", CallingConvention = CallingConvention.Cdecl)]
        static extern void g_free(IntPtr mem);

        // copies elements of containers (e.g. List<Filename>)
        static IntPtr CopyElement(IntPtr str) => (IntPtr)g_strdup((byte*)str);

        // frees elements of containers (e.g. CPtrArray<Filename>)
        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        static void FreeElement(IntPtr mem) => g_free(mem);

        // (the functions of an element of a container, of Filename too)
#pragma warning disable CA2255 // before a container of the type is used
        [ModuleInitializer]
#pragma warning restore CA2255
        internal static void RegisterByteStringElementFunctions() =>
            GMarshal.AddElementFunctions(typeof(ByteString), &CopyElement, &FreeElement);

        /// <inheritdoc/>
        protected override void Dispose(bool disposing)
        {
            if (handle != IntPtr.Zero)
            {
                GMarshal.Free(handle);
            }
            base.Dispose(disposing);
        }

        [DllImport("glib-2.0", CallingConvention = CallingConvention.Cdecl)]
        static extern int g_strcmp0(byte* str1, byte* str2);

        [DllImport("glib-2.0", CallingConvention = CallingConvention.Cdecl)]
        static extern uint g_str_hash(byte* v);

        /// <inheritdoc/>
        public bool Equals(ByteString? other)
        {
            if (ReferenceEquals(this, other))
            {
                return true;
            }
            // disposed strings are only equal to themselves
            if (other is null || handle == IntPtr.Zero || other.handle == IntPtr.Zero)
            {
                return false;
            }
            var ret_ = g_strcmp0((byte*)handle, (byte*)other.handle);
            GC.KeepAlive(this);
            GC.KeepAlive(other);
            return ret_ == 0;
        }

        /// <inheritdoc/>
        public override bool Equals(object? obj) => Equals(obj as ByteString);

        /// <inheritdoc/>
        public override int GetHashCode()
        {
            // Equal strings must have equal hash codes, so hash the contents.
            // Computed once so that it doesn't change on Dispose(), like
            // Opaque.GetHashCode(). The high bits mark it as computed.
            var cached = Volatile.Read(ref hashCode);
            if (cached == 0)
            {
                var hash = handle == IntPtr.Zero ? 0 : g_str_hash((byte*)handle);
                GC.KeepAlive(this);
                Interlocked.CompareExchange(ref hashCode, (1L << 32) | hash, 0);
                cached = Volatile.Read(ref hashCode);
            }
            return unchecked((int)cached);
        }

        long hashCode;
    }
}
