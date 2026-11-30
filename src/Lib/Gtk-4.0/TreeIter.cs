// SPDX-License-Identifier: MIT
// Copyright (c) 2026 David Lechner <david@lechnology.com>

using System;

namespace GISharp.Lib.Gtk
{
    partial struct TreeIter
    {
        /// <summary>
        /// A unique stamp to catch invalid iterators (for an implementation
        /// of <see cref="ITreeModel"/>).
        /// </summary>
        public int Stamp
        {
            readonly get => stamp;
            set => stamp = value;
        }

        /// <summary>
        /// Model-specific data (for an implementation of
        /// <see cref="ITreeModel"/>).
        /// </summary>
        public IntPtr UserData
        {
            readonly get => userData;
            set => userData = value;
        }

        /// <inheritdoc cref="UserData"/>
        public IntPtr UserData2
        {
            readonly get => userData2;
            set => userData2 = value;
        }

        /// <inheritdoc cref="UserData"/>
        public IntPtr UserData3
        {
            readonly get => userData3;
            set => userData3 = value;
        }
    }
}
