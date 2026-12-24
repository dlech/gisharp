// SPDX-License-Identifier: MIT

using System;
using System.Numerics;
using System.Runtime.InteropServices;
using GISharp.Runtime;

namespace GISharp.Lib.Gtk
{
    unsafe partial class Widget
    {
        // (a graphene_point_t is two floats, as a Vector2)
        [DllImport("gtk-4", CallingConvention = CallingConvention.Cdecl)]
        private static extern Runtime.Boolean gtk_widget_compute_point(
            UnmanagedStruct* widget,
            UnmanagedStruct* target,
            Vector2* point,
            Vector2* outPoint
        );

        /// <summary>
        /// Translates a point in the coordinates of this widget to the
        /// coordinates of <paramref name="target"/>.
        /// </summary>
        /// <remarks>
        /// GTK does this with the precision of a <see cref="float"/>.
        /// </remarks>
        /// <param name="target">
        /// the widget whose coordinates to translate to
        /// </param>
        /// <param name="x">
        /// the horizontal position in this widget
        /// </param>
        /// <param name="y">
        /// the vertical position in this widget
        /// </param>
        /// <param name="targetX">
        /// the horizontal position in <paramref name="target"/>
        /// </param>
        /// <param name="targetY">
        /// the vertical position in <paramref name="target"/>
        /// </param>
        /// <returns>
        /// <c>false</c> if the widgets have no common ancestor (e.g. if they
        /// are in two windows), and the position is (0, 0) then
        /// </returns>
        public bool TryComputePoint(
            Widget target,
            double x,
            double y,
            out double targetX,
            out double targetY
        )
        {
            var widget_ = (UnmanagedStruct*)UnsafeHandle;
            var target_ = (UnmanagedStruct*)target.UnsafeHandle;
            var point = new Vector2((float)x, (float)y);
            var outPoint = default(Vector2);
            var ret_ = gtk_widget_compute_point(widget_, target_, &point, &outPoint);
            GMarshal.PopUnhandledException();
            GC.KeepAlive(this);
            GC.KeepAlive(target);
            targetX = outPoint.X;
            targetY = outPoint.Y;
            return ret_.IsTrue();
        }
    }
}
