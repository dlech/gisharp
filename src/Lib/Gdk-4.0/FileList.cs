// SPDX-License-Identifier: MIT

using System;
using System.Linq;
using GISharp.Lib.Gio;
using GISharp.Lib.GLib;
using GISharp.Runtime;

namespace GISharp.Lib.Gdk
{
    unsafe partial class FileList
    {
        static UnmanagedStruct* NewFromArray(IFile[] files)
        {
            ArgumentNullException.ThrowIfNull(files);
            if (files.Contains(null!))
            {
                throw new ArgumentException("All files must be non-null.", nameof(files));
            }
            if (files.Length == 0)
            {
                // (an empty list is NULL in GDK)
                throw new ArgumentException("Must have at least one file.", nameof(files));
            }
            var array = files.Select(x => x.UnsafeHandle).ToArray();
            UnmanagedStruct* ret_;
            fixed (IntPtr* files_ = array)
            {
                ret_ = gdk_file_list_new_from_array(
                    (Gio.File.UnmanagedStruct**)files_,
                    (nuint)array.Length
                );
            }
            GMarshal.PopUnhandledException();
            GC.KeepAlive(files);
            return ret_;
        }

        /// <summary>
        /// Creates a new list of files.
        /// </summary>
        /// <param name="files">
        /// the files (at least one), in the order of the list
        /// </param>
        [Since("4.8")]
        public FileList(params IFile[] files)
            : this((IntPtr)NewFromArray(files), Transfer.Full) { }

        /// <summary>
        /// Gets the files of the list, e.g. the ones that are dropped on a
        /// <c>GtkDropTarget</c> for the type of <see cref="FileList"/>.
        /// </summary>
        /// <value>
        /// a new array: changing it doesn't change the list
        /// </value>
        [Since("4.6")]
        public IFile[] Files
        {
            get
            {
                var ret_ = gdk_file_list_get_files((UnmanagedStruct*)UnsafeHandle);
                GMarshal.PopUnhandledException();
                using var list = new WeakSList<IFile>((IntPtr)ret_, Transfer.Container);
                var ret = list.ToArray();
                GC.KeepAlive(this);
                return ret;
            }
        }
    }
}
