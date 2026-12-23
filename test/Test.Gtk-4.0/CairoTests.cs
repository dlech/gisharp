// SPDX-License-Identifier: MIT

using System;
using System.Runtime.InteropServices;
using GISharp.Lib.Cairo;
using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.Gtk
{
    public class CairoTests
    {
        const string cairo = "libcairo.so.2";

        [DllImport(cairo)]
        static extern IntPtr cairo_image_surface_create(int format, int width, int height);

        [DllImport(cairo)]
        static extern IntPtr cairo_image_surface_get_data(IntPtr surface);

        [DllImport(cairo)]
        static extern int cairo_image_surface_get_stride(IntPtr surface);

        [DllImport(cairo)]
        static extern void cairo_surface_flush(IntPtr surface);

        [DllImport(cairo)]
        static extern void cairo_surface_destroy(IntPtr surface);

        [DllImport(cairo)]
        static extern IntPtr cairo_create(IntPtr surface);

        [DllImport(cairo)]
        static extern uint cairo_get_reference_count(IntPtr cr);

        IntPtr surface;
        Context cr = null!;

        [SetUp]
        public void SetUp()
        {
            surface = cairo_image_surface_create(0, 20, 20); // (ARGB32)
            cr = Opaque.GetInstance<Context>(cairo_create(surface), Transfer.Full);
        }

        [TearDown]
        public void TearDown()
        {
            cr.Dispose();
            cairo_surface_destroy(surface);
        }

        uint PixelAt(int x, int y)
        {
            cairo_surface_flush(surface);
            return (uint)
                Marshal.ReadInt32(
                    cairo_image_surface_get_data(surface)
                        + y * cairo_image_surface_get_stride(surface)
                        + 4 * x
                );
        }

        [Test]
        public void TestDraw()
        {
            cr.SetSourceRgb(0, 0, 1);
            cr.Paint();
            cr.SetSourceRgba(1, 0, 0, 1);
            cr.Rectangle(5, 5, 10, 10);
            cr.Fill();
            Assert.That(PixelAt(0, 0), Is.EqualTo(0xff0000ff));
            Assert.That(PixelAt(10, 10), Is.EqualTo(0xffff0000));

            cr.Save();
            cr.Translate(10, 0);
            cr.Scale(2, 2);
            cr.SetSourceRgb(0, 1, 0);
            cr.LineWidth = 1;
            cr.MoveTo(0, 0.5);
            cr.LineTo(5, 0.5);
            cr.Stroke();
            cr.Restore();
            Assert.That(PixelAt(15, 0), Is.EqualTo(0xff00ff00));
            Assert.That(PixelAt(5, 0), Is.EqualTo(0xff0000ff));
            Assert.That(cr.LineWidth, Is.EqualTo(2));

            cr.Rectangle(0, 0, 1, 1);
            cr.Clip();
            cr.Operator = Operator.Clear;
            cr.Paint();
            Assert.That(PixelAt(0, 0), Is.Zero);
            Assert.That(PixelAt(1, 1), Is.EqualTo(0xff0000ff));
        }

        [Test]
        public void TestProperties()
        {
            cr.LineCap = LineCap.Round;
            cr.LineJoin = LineJoin.Bevel;
            cr.MiterLimit = 3;
            cr.FillRule = FillRule.EvenOdd;
            cr.Antialias = Antialias.None;
            cr.Tolerance = 0.5;
            Assert.That(cr.LineCap, Is.EqualTo(LineCap.Round));
            Assert.That(cr.LineJoin, Is.EqualTo(LineJoin.Bevel));
            Assert.That(cr.MiterLimit, Is.EqualTo(3));
            Assert.That(cr.FillRule, Is.EqualTo(FillRule.EvenOdd));
            Assert.That(cr.Antialias, Is.EqualTo(Antialias.None));
            Assert.That(cr.Tolerance, Is.EqualTo(0.5));
            Assert.That(cr.Operator, Is.EqualTo(Operator.Over));
        }

        [Test]
        public void TestPath()
        {
            Assert.That(cr.TryGetCurrentPoint(out _, out _), Is.False);
            cr.MoveTo(1, 2);
            cr.RelLineTo(3, 4);
            Assert.That(cr.TryGetCurrentPoint(out var x, out var y), Is.True);
            Assert.That((x, y), Is.EqualTo((4.0, 6.0)));
            cr.ClosePath();
            cr.TryGetCurrentPoint(out x, out y);
            Assert.That((x, y), Is.EqualTo((1.0, 2.0)));
            cr.NewPath();
            Assert.That(cr.TryGetCurrentPoint(out _, out _), Is.False);
            cr.Arc(10, 10, 5, 0, Math.PI);
            cr.TryGetCurrentPoint(out x, out y);
            Assert.That(x, Is.EqualTo(5).Within(0.01));
            // (dashes of 5, from the left)
            cr.NewPath();
            cr.SetDash([5]);
            cr.MoveTo(0, 1);
            cr.LineTo(20, 1);
            cr.Stroke();
            Assert.That(PixelAt(2, 0), Is.EqualTo(0xff000000));
            Assert.That(PixelAt(7, 0), Is.Zero);
        }

        [Test]
        public void TestText()
        {
            cr.SelectFontFace("sans-serif", FontSlant.Normal, FontWeight.Bold);
            cr.SetFontSize(12);
            var one = cr.GetTextExtents("ä");
            var two = cr.GetTextExtents("ää");
            Assert.That(one.XAdvance, Is.GreaterThan(0));
            Assert.That(two.XAdvance, Is.EqualTo(2 * one.XAdvance).Within(1));
            cr.MoveTo(0, 15);
            cr.ShowText("ä");
            cr.TryGetCurrentPoint(out var x, out _);
            Assert.That(x, Is.EqualTo(one.XAdvance).Within(0.01));
            Assert.That(() => cr.ShowText(null!), Throws.ArgumentNullException);
        }

        [Test]
        public void TestError()
        {
            Assert.That(() => cr.Restore(), Throws.InvalidOperationException);
        }

        [Test]
        public void TestReferences()
        {
            var handle = cr.UnsafeHandle;
            Assert.That(cairo_get_reference_count(handle), Is.EqualTo(1));
            using (Opaque.GetInstance<Context>(handle, Transfer.None))
            {
                Assert.That(cairo_get_reference_count(handle), Is.EqualTo(2));
            }
            Assert.That(cairo_get_reference_count(handle), Is.EqualTo(1));
        }
    }
}
