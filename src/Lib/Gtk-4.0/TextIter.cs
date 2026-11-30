// SPDX-License-Identifier: MIT
// Copyright (c) 2026 David Lechner <david@lechnology.com>

using System;
using System.ComponentModel;

namespace GISharp.Lib.Gtk
{
    partial struct TextIter : IEquatable<TextIter>
    {
        // (the first field is the GtkTextBTree of the buffer, which is NULL
        // in a default iter, which GTK would dereference)
        readonly bool IsDefault => dummy1 == IntPtr.Zero;

        /// <summary>
        /// For internal runtime use only: throws if an iter is the default
        /// one (not from a buffer, e.g. <c>default(TextIter)</c>, or the out
        /// iter of a method that returned <c>false</c>), which GTK would
        /// dereference (a crash).
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static void CheckValid(in TextIter iter, string paramName)
        {
            if (iter.IsDefault)
            {
                throw new ArgumentException(
                    "The iter is not from a buffer (it is the default one).",
                    paramName
                );
            }
        }

        /// <summary>
        /// Tests if this iter and <paramref name="other"/> point to the same
        /// position in the same buffer (see <see cref="Equal(in TextIter)"/>),
        /// or are both the default one.
        /// </summary>
        public readonly bool Equals(TextIter other) =>
            IsDefault || other.IsDefault
                ? IsDefault && other.IsDefault
                : dummy1 == other.dummy1 && Equal(other);

        /// <inheritdoc/>
        public override readonly bool Equals(object? obj) => obj is TextIter other && Equals(other);

        /// <summary>
        /// Gets a hash code of the buffer and the position (see
        /// <see cref="Equals(TextIter)"/>).
        /// </summary>
        /// <remarks>
        /// An iter is not valid after the buffer changes (and its position may
        /// be another one then), so it is not for a key of a dictionary (or a
        /// set) that is used across changes of the buffer.
        /// </remarks>
        public override readonly int GetHashCode() =>
            IsDefault ? 0 : HashCode.Combine(dummy1, Offset);

        /// <summary>
        /// Tests if two iters are equal (see <see cref="Equals(TextIter)"/>).
        /// </summary>
        public static bool operator ==(in TextIter left, in TextIter right) => left.Equals(right);

        /// <summary>
        /// Tests if two iters are not equal (see <see cref="Equals(TextIter)"/>).
        /// </summary>
        public static bool operator !=(in TextIter left, in TextIter right) => !left.Equals(right);
    }
}
