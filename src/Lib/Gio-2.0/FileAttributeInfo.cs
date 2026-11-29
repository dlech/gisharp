// SPDX-License-Identifier: MIT
// Copyright (c) 2018-2019,2021 David Lechner <david@lechnology.com>

using System.Runtime.InteropServices;
using GISharp.Runtime;

namespace GISharp.Lib.Gio
{
    unsafe partial struct FileAttributeInfo
    {
        private FileAttributeInfo(byte* name, FileAttributeType type, FileAttributeInfoFlags flags)
        {
            this.name = name;
            this.type = type;
            this.flags = flags;
        }

        /// <summary>
        /// Gets a copy of an info of a <see cref="FileAttributeInfoList"/>
        /// that does not point to the name of the list, which is freed with
        /// the list, but to an interned string, which is never freed (so each
        /// name is kept for the life of the process, once).
        /// </summary>
        internal FileAttributeInfo CopyFromList() => new(g_intern_string(name), type, flags);

        [DllImport("glib-2.0", CallingConvention = CallingConvention.Cdecl)]
        private static extern byte* g_intern_string(byte* @string);

        /// <summary>
        /// Gets the name of the attribute.
        /// </summary>
        public unsafe string Name =>
            System.Runtime.InteropServices.Marshal.PtrToStringUTF8((System.IntPtr)name)!;
    }
}
