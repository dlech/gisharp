// SPDX-License-Identifier: MIT
// Copyright (c) 2018-2021 David Lechner <david@lechnology.com>

using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace GISharp.Lib.Gio
{
    unsafe partial class FileAttributeInfoList : IReadOnlyList<FileAttributeInfo>
    {
        /// <summary>
        /// Gets the <see cref="FileAttributeInfo"/> at the specified index.
        /// </summary>
        /// <remarks>
        /// The info is a copy, which is valid after the list is freed, since
        /// its name is an interned string, which is kept for the life of the
        /// process.
        /// </remarks>
        public FileAttributeInfo this[int index]
        {
            get
            {
                if (index < 0 || index >= Count)
                {
                    throw new ArgumentOutOfRangeException(nameof(index));
                }
                var infos_ = ((UnmanagedStruct*)UnsafeHandle)->Infos;
                var info = infos_[index].CopyFromList();
                // (the list must not be freed while the name is copied)
                GC.KeepAlive(this);
                return info;
            }
        }

        /// <summary>
        /// Gets the file attribute with the name <paramref name="name"/> from
        /// the list.
        /// </summary>
        /// <param name="name">
        /// the name of the attribute to look up.
        /// </param>
        /// <param name="result">
        /// the <see cref="FileAttributeInfo"/> for <paramref name="name"/>,
        /// or <c>default</c> if one is not found.
        /// </param>
        /// <returns>
        /// <c>true</c> if an attribute is found, otherwise <c>false</c>.
        /// </returns>
        /// <remarks>
        /// The info is a copy, which is valid after the list is freed, since
        /// its name is an interned string, which is kept for the life of the
        /// process.
        /// </remarks>
        public bool TryLookup(string name, out FileAttributeInfo result)
        {
            ArgumentNullException.ThrowIfNull(name);
            var name_ = (byte*)Marshal.StringToCoTaskMemUTF8(name);
            try
            {
                var ret_ = g_file_attribute_info_list_lookup((UnmanagedStruct*)UnsafeHandle, name_);
                result = ret_ is null ? default : ret_->CopyFromList();
                GC.KeepAlive(this);
                return ret_ is not null;
            }
            finally
            {
                Marshal.FreeCoTaskMem((IntPtr)name_);
            }
        }

        /// <summary>
        /// the number of values in the list.
        /// </summary>
        public int Count
        {
            get
            {
                var ret = ((UnmanagedStruct*)UnsafeHandle)->NInfos;
                GC.KeepAlive(this);
                return ret;
            }
        }

        private IEnumerator<FileAttributeInfo> GetEnumerator()
        {
            for (int i = 0; i < Count; i++)
            {
                yield return this[i];
            }
        }

        IEnumerator<FileAttributeInfo> IEnumerable<FileAttributeInfo>.GetEnumerator() =>
            GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
