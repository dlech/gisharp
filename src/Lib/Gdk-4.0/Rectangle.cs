// SPDX-License-Identifier: MIT
// Copyright (c) 2026 David Lechner <david@lechnology.com>

using System;

namespace GISharp.Lib.Gdk
{
    partial struct Rectangle : IEquatable<Rectangle>
    {
        /// <summary>
        /// Creates a new rectangle.
        /// </summary>
        public Rectangle(int x, int y, int width, int height)
        {
            this.x = x;
            this.y = y;
            this.width = width;
            this.height = height;
        }

        /// <summary>
        /// Gets or sets the X coordinate of the top left corner.
        /// </summary>
        public int X
        {
            readonly get => x;
            set => x = value;
        }

        /// <summary>
        /// Gets or sets the Y coordinate of the top left corner.
        /// </summary>
        public int Y
        {
            readonly get => y;
            set => y = value;
        }

        /// <summary>
        /// Gets or sets the width.
        /// </summary>
        public int Width
        {
            readonly get => width;
            set => width = value;
        }

        /// <summary>
        /// Gets or sets the height.
        /// </summary>
        public int Height
        {
            readonly get => height;
            set => height = value;
        }

        readonly bool IEquatable<Rectangle>.Equals(Rectangle other) => Equals(in other);

        /// <inheritdoc/>
        public override readonly int GetHashCode() => HashCode.Combine(x, y, width, height);

        /// <inheritdoc/>
        public override readonly string ToString() => $"({x}, {y}) {width}×{height}";
    }
}
