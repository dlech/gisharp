// SPDX-License-Identifier: MIT

using System;
using System.Runtime.InteropServices;
using GISharp.Lib.Gdk;
using GISharp.Lib.Gtk;
using NUnit.Framework;

namespace GISharp.Test.Gtk
{
    public class OverlayTests
    {
        // (its GskTransform isn't bound)
        [DllImport("gtk-4", CallingConvention = CallingConvention.Cdecl)]
        static extern void gtk_widget_allocate(
            IntPtr widget,
            int width,
            int height,
            int baseline,
            IntPtr transform
        );

        [SetUp]
        public void SetUp() => GtkDisplay.InitOrIgnore();

        [Test]
        public void TestGetChildPositionSignal()
        {
            var child = new Label("a");
            var overlay = new Overlay { Child = new Label("b") };
            overlay.AddOverlay(child);
            overlay.GetChildPositionSignal += (_, widget, out allocation) =>
            {
                Assert.That(widget, Is.SameAs(child));
                allocation = new Rectangle(5, 6, 70, 80);
                return true;
            };
            // (GTK gives the child the position that the handler sets)
            overlay.Measure(Orientation.Horizontal, -1, out _, out _, out _, out _);
            overlay.Measure(Orientation.Vertical, -1, out _, out _, out _, out _);
            gtk_widget_allocate(overlay.UnsafeHandle, 200, 200, -1, 0);
            GC.KeepAlive(overlay);
            Assert.That((child.Width, child.Height), Is.EqualTo((70, 80)));
        }
    }
}
