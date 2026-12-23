// SPDX-License-Identifier: MIT
// Copyright (c) 2026 David Lechner <david@lechnology.com>

namespace GISharp.Lib.Gtk
{
    partial struct CssLocation
    {
        /// <summary>
        /// Gets the number of bytes parsed since the beginning.
        /// </summary>
        public int Bytes
        {
            readonly get => checked((int)bytes);
            init => bytes = checked((nuint)value);
        }

        /// <summary>
        /// Gets the number of characters parsed since the beginning.
        /// </summary>
        public int Chars
        {
            readonly get => checked((int)chars);
            init => chars = checked((nuint)value);
        }

        /// <summary>
        /// Gets the number of full lines that have been parsed, so the line
        /// that an editor shows is one more.
        /// </summary>
        public int Lines
        {
            readonly get => checked((int)lines);
            init => lines = checked((nuint)value);
        }

        /// <summary>
        /// Gets the number of bytes parsed since the last line break.
        /// </summary>
        public int LineBytes
        {
            readonly get => checked((int)lineBytes);
            init => lineBytes = checked((nuint)value);
        }

        /// <summary>
        /// Gets the number of characters parsed since the last line break.
        /// </summary>
        public int LineChars
        {
            readonly get => checked((int)lineChars);
            init => lineChars = checked((nuint)value);
        }
    }
}
