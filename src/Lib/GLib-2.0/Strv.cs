// SPDX-License-Identifier: MIT
// Copyright (c) 2018-2021 David Lechner <david@lechnology.com>

using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using GISharp.Runtime;

namespace GISharp.Lib.GLib
{
    unsafe partial class Strv
    {
        /// <summary>
        /// For internal runtime use only: a new <paramref name="type"/>, a
        /// <see cref="Strv{T}"/>, of <paramref name="strings"/>.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static Strv FromStrings(Type type, string[] strings)
        {
            ArgumentNullException.ThrowIfNull(type);
            // (of the element types that GISharp defines, not by
            // reflection, which NativeAOT can break)
            return type == typeof(Strv<Utf8>) ? new Strv<Utf8>(strings)
                : type == typeof(Strv<Filename>) ? new Strv<Filename>(strings)
                : type == typeof(Strv<ByteString>) ? new Strv<ByteString>(strings)
                : type == typeof(Strv<DBusObjectPath>) ? new Strv<DBusObjectPath>(strings)
                : type == typeof(Strv<DBusSignature>) ? new Strv<DBusSignature>(strings)
                : throw new NotSupportedException(
                    $"GISharp can't make a '{type}' of strings: only a Strv<T> of Utf8, Filename, ByteString, DBusObjectPath or DBusSignature"
                );
        }

        private protected int length;

        /// <summary>
        /// Gets the length of the array, not including the zero-termination.
        /// </summary>
        /// <remarks>
        /// If the length is not already known, it will be determined by iterating the array.
        /// </remarks>
        public int Length
        {
            get
            {
                if (length < 0)
                {
                    length = (int)g_strv_length((UnmanagedStruct*)UnsafeHandle);
                    GMarshal.PopUnhandledException();
                }
                GC.KeepAlive(this);
                return length;
            }
        }

        /// <summary>
        /// For internal runtime use only.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        protected Strv(IntPtr handle, Transfer ownership)
            : this(handle, -1, ownership) { }

        /// <summary>
        /// For internal runtime use only.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        protected Strv(IntPtr handle, int length, Transfer ownership)
            : base(handle)
        {
            if (ownership != Transfer.Full)
            {
                this.handle = IntPtr.Zero;
                GC.SuppressFinalize(this);
                throw new NotSupportedException();
            }

            this.length = length;
        }

        /// <summary>
        /// Gets a ref to the unmanaged pointer.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public unsafe ref readonly IntPtr GetPinnableReference()
        {
            return ref Unsafe.AsRef<IntPtr>((void*)UnsafeHandle);
        }
    }

    /// <include file="Strv.xmldoc" path="declaration/member[@name='Strv']/*" />
    public sealed unsafe class Strv<T> : Strv, IEnumerable<T>
        where T : ByteString
    {
        /// <summary>
        /// For internal runtime use only.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public Strv(IntPtr handle, int length, Transfer ownership)
            : base(handle, length, ownership) { }

        /// <summary>
        /// For internal runtime use only.
        /// </summary>
        /// <remarks>
        /// (by which GISharp wraps a handle, e.g. of a GStrv property: its
        /// length is counted when needed)
        /// </remarks>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public Strv(IntPtr handle, Transfer ownership)
            : base(handle, ownership) { }

        private static byte** NewFromManaged(byte[][] source)
        {
            // allocate the array
            var ret = (byte**)GMarshal.Alloc(IntPtr.Size * (source.Length + 1));

            // copy each bytestring
            for (int i = 0; i < source.Length; i++)
            {
                ret[i] = (byte*)GMarshal.Alloc(source[i].Length + 1);
                Marshal.Copy(source[i], 0, (IntPtr)ret[i], source[i].Length);
                // null termination for bytestring
                ret[i][source[i].Length] = 0;
            }

            // null termination for array
            ret[source.Length] = null;

            return ret;
        }

        /// <summary>
        /// Creates a new unmanaged string array.
        /// </summary>
        public Strv(params byte[][] value)
            : this((IntPtr)NewFromManaged(value), value.Length, Transfer.Full) { }

        static IntPtr* NewFromManaged(string[] value)
        {
            if (value.Any(s => s is null))
            {
                throw new ArgumentException("All array elements must be non-null.", nameof(value));
            }
            // (each before the array is allocated: one may not be a file name)
            var strings = value.Select(NewElement).ToArray();
            var strv_ = (IntPtr*)GMarshal.Alloc((value.Length + 1) * IntPtr.Size);
            for (int i = 0; i < value.Length; i++)
            {
                strv_[i] = strings[i].Take();
            }
            strv_[value.Length] = IntPtr.Zero;
            return strv_;
        }

        static ByteString NewElement(string value) =>
            typeof(T) == typeof(Filename) ? new Filename(value) : new Utf8(value);

        /// <summary>
        /// Creates a new unmanaged string array.
        /// </summary>
        /// <remarks>
        /// Strings will be converted to the encoding of file names if the type
        /// parameter is <see cref="Filename"/>, and to UTF-8 otherwise.
        /// </remarks>
        public Strv(params string[] value)
            : this((IntPtr)NewFromManaged(value), value.Length, Transfer.Full) { }

        /// <summary>
        /// Gets a managed copy of the strings.
        /// </summary>
        public string[] ToStringArray()
        {
            var strings = new string[Length];
            for (var i = 0; i < strings.Length; i++)
            {
                var string_ = ((IntPtr*)UnsafeHandle)[i];
                if (typeof(T) == typeof(Filename))
                {
                    using var filename = new Filename(string_, Transfer.None);
                    strings[i] = filename.ToString();
                }
                else
                {
                    strings[i] = Marshal.PtrToStringUTF8(string_)!;
                }
            }
            GC.KeepAlive(this);
            return strings;
        }

        /// <summary>
        /// Converts <see cref="Strv{T}"/> to <see cref="UnownedZeroTerminatedCPtrArray{T}"/>.
        /// </summary>
        public static implicit operator UnownedZeroTerminatedCPtrArray<T>(Strv<T> strv)
        {
            return new UnownedZeroTerminatedCPtrArray<T>(
                strv.UnsafeHandle,
                strv.length,
                Transfer.None,
                strv
            );
        }

        /// <summary>
        /// Converts <see cref="Strv{T}"/> to <see cref="UnownedCPtrArray{T}"/>.
        /// </summary>
        public static explicit operator UnownedCPtrArray<T>(Strv<T> strv)
        {
            return new UnownedCPtrArray<T>(new((void*)strv.UnsafeHandle, strv.Length), strv);
        }

        IEnumerator<T> GetIEnumerator()
        {
            // (the handle each time: the array can be disposed in between)
            IntPtr str_;
            for (
                var i = 0;
                (str_ = Marshal.ReadIntPtr(UnsafeHandle, i * IntPtr.Size)) != IntPtr.Zero;
                i++
            )
            {
                var str = GetInstance<T>(str_, Transfer.None);
                yield return str;
            }
            GC.KeepAlive(this);
        }

        IEnumerator<T> IEnumerable<T>.GetEnumerator() => GetIEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetIEnumerator();
    }
}
