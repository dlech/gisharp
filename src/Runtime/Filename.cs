// SPDX-License-Identifier: MIT
// Copyright (c) 2021 David Lechner <david@lechnology.com>

using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace GISharp.Runtime
{
    /// <summary>
    /// Unmanaged string in file system encoding.
    /// </summary>
    public sealed unsafe class Filename : ByteString
    {
        /// <summary>
        /// For internal runtime use only.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public Filename(IntPtr handle, Transfer ownership)
            : this(handle, -1, ownership) { }

        // (its factory, as it has no GType)
#pragma warning disable CA2255 // before an instance is wrapped
        [ModuleInitializer]
#pragma warning restore CA2255
        internal static void RegisterFilenameFactory() =>
            Opaque.AddFactory(typeof(Filename), static (handle, ownership) =>
                new Filename(handle, ownership)
            );

        /// <summary>
        /// For internal runtime use only.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public Filename(IntPtr handle, int length, Transfer ownership)
            : base(handle, length, ownership) { }

        [DllImport("glib-2.0", CallingConvention = CallingConvention.Cdecl)]
        private static extern byte* g_filename_from_utf8(
            IntPtr utf8string,
            nint len,
            nuint* bytesRead,
            nuint* bytesWritten,
            IntPtr* error
        );

        private static byte* NewFromManaged(string filename)
        {
            // (g_filename_from_utf8() crashes for NULL)
            ArgumentNullException.ThrowIfNull(filename);
            var utf8 = Marshal.StringToCoTaskMemUTF8(filename);
            try
            {
                // (no callbacks, so no exceptions to pop: in a callback, that
                // would throw one that is to be thrown when the unmanaged
                // call returns)
                var ret = g_filename_from_utf8(utf8, -1, null, null, null);
                if (ret == null)
                {
                    throw new ArgumentException(
                        "Could not convert to a file name. Use GISharp.Lib.GLib.FilenameExtensions.FromUtf8() to get a more detailed error.",
                        nameof(filename)
                    );
                }
                return ret;
            }
            finally
            {
                Marshal.FreeCoTaskMem(utf8);
            }
        }

        /// <summary>
        /// Creates a new file name from a managed UTF-16 string.
        /// </summary>
        /// <exception cref="ArgumentNullException">
        /// <paramref name="filename"/> is <c>null</c>.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// <paramref name="filename"/> can't be converted to a file name.
        /// </exception>
        public Filename(string filename)
            : this((IntPtr)NewFromManaged(filename), Transfer.Full) { }

        /// <summary>
        /// Converts a managed UTF-16 string to an unmanaged string with OS
        /// filename encoding.
        /// </summary>
        /// <exception cref="ArgumentNullException">
        /// <paramref name="str"/> is <c>null</c>.
        /// </exception>
        /// <exception cref="ArgumentException">
        /// <paramref name="str"/> can't be converted to a file name.
        /// </exception>
        public static implicit operator Filename(string str)
        {
            ArgumentNullException.ThrowIfNull(str);
            return new(str);
        }

        [DllImport("glib-2.0", CallingConvention = CallingConvention.Cdecl)]
        private static extern byte* g_filename_display_name(byte* filename);

        /// <inheritdoc/>
        public override string ToString()
        {
            var filename_ = (byte*)UnsafeHandle;
            var ret_ = g_filename_display_name(filename_);
            GC.KeepAlive(this);
            using var utf8 = new Utf8((IntPtr)ret_, Transfer.Full);
            return utf8;
        }
    }
}
