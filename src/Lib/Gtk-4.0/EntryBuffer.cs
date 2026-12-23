// SPDX-License-Identifier: MIT

using System;
using GISharp.Runtime;

namespace GISharp.Lib.Gtk
{
    unsafe partial class EntryBuffer
    {
        /// <summary>
        /// Creates a new buffer.
        /// </summary>
        /// <param name="text">
        /// the text, or <c>null</c> for none
        /// </param>
        public EntryBuffer(string? text = null)
            : this((IntPtr)New(text, -1), Transfer.Full) { }

        /// <summary>
        /// Inserts text at a position.
        /// </summary>
        /// <param name="position">
        /// the position, in characters (code points, not UTF-16 code units);
        /// one after the end is the end
        /// </param>
        /// <param name="text">
        /// the text
        /// </param>
        /// <returns>
        /// the number of characters that were inserted, which is less than
        /// those of <paramref name="text"/> if there would be more than
        /// <see cref="MaxLength"/>, or than GTK's limit of 65534 bytes in all
        /// </returns>
        public uint InsertText(uint position, string text)
        {
            ArgumentNullException.ThrowIfNull(text);
            using var utf8 = new Utf8(text);
            var ret = gtk_entry_buffer_insert_text(
                (UnmanagedStruct*)UnsafeHandle,
                position,
                (byte*)utf8.UnsafeHandle,
                -1
            );
            GMarshal.PopUnhandledException();
            GC.KeepAlive(this);
            return ret;
        }
    }
}
