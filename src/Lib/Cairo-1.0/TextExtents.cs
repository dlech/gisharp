// SPDX-License-Identifier: MIT

namespace GISharp.Lib.Cairo
{
    /// <summary>
    /// The size of text (see <see cref="Context.GetTextExtents"/>)
    /// </summary>
    public readonly struct TextExtents
    {
        /// <summary>
        /// The distance from the start to the left side of what is drawn
        /// </summary>
        public readonly double XBearing;

        /// <summary>
        /// The distance from the baseline to the top of what is drawn (negative
        /// above it)
        /// </summary>
        public readonly double YBearing;

        /// <summary>
        /// The width of what is drawn
        /// </summary>
        public readonly double Width;

        /// <summary>
        /// The height of what is drawn
        /// </summary>
        public readonly double Height;

        /// <summary>
        /// The horizontal distance to where text after it starts
        /// </summary>
        public readonly double XAdvance;

        /// <summary>
        /// The vertical distance to where text after it starts
        /// </summary>
        public readonly double YAdvance;
    }
}
