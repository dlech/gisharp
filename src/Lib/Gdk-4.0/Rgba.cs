// SPDX-License-Identifier: MIT

using System;
using GISharp.Runtime;

namespace GISharp.Lib.Gdk
{
    unsafe partial class Rgba
    {
        /// <summary>
        /// Creates a new color.
        /// </summary>
        /// <param name="red">
        /// the red part, from 0 to 1
        /// </param>
        /// <param name="green">
        /// the green part, from 0 to 1
        /// </param>
        /// <param name="blue">
        /// the blue part, from 0 to 1
        /// </param>
        /// <param name="alpha">
        /// the opacity, from 0 to 1 (opaque)
        /// </param>
        public Rgba(float red, float green, float blue, float alpha = 1)
            : this(New(red, green, blue, alpha), Transfer.Full) { }

        static IntPtr New(float red, float green, float blue, float alpha)
        {
            var rgba = new UnmanagedStruct
            {
                Red = red,
                Green = green,
                Blue = blue,
                Alpha = alpha,
            };
            var ret_ = gdk_rgba_copy(&rgba);
            GMarshal.PopUnhandledException();
            return (IntPtr)ret_;
        }

        /// <summary>
        /// The red part, from 0 to 1
        /// </summary>
        public float Red
        {
            get
            {
                var ret = ((UnmanagedStruct*)UnsafeHandle)->Red;
                GC.KeepAlive(this);
                return ret;
            }
        }

        /// <summary>
        /// The green part, from 0 to 1
        /// </summary>
        public float Green
        {
            get
            {
                var ret = ((UnmanagedStruct*)UnsafeHandle)->Green;
                GC.KeepAlive(this);
                return ret;
            }
        }

        /// <summary>
        /// The blue part, from 0 to 1
        /// </summary>
        public float Blue
        {
            get
            {
                var ret = ((UnmanagedStruct*)UnsafeHandle)->Blue;
                GC.KeepAlive(this);
                return ret;
            }
        }

        /// <summary>
        /// The alpha part, from 0 to 1 (opaque)
        /// </summary>
        public float Alpha
        {
            get
            {
                var ret = ((UnmanagedStruct*)UnsafeHandle)->Alpha;
                GC.KeepAlive(this);
                return ret;
            }
        }
    }
}
