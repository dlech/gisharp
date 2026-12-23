// SPDX-License-Identifier: MIT

using System;
using System.Linq;
using GISharp.Lib.Cairo;
using GISharp.Lib.GLib;
using GISharp.Lib.Gtk;
using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.Gtk
{
    public class DrawingAreaTests
    {
        [SetUp]
        public void SetUp() => GtkDisplay.InitOrIgnore();

        [Test]
        public void TestDrawFunc()
        {
            Context? context = null;
            var size = (0, 0);
            var area = new DrawingArea { ContentWidth = 30, ContentHeight = 20 };
            area.SetDrawFunc(
                (sender, cr, width, height) =>
                {
                    Assert.That(sender, Is.SameAs(area));
                    context = cr;
                    size = (width, height);
                    cr.SetSourceRgb(1, 0, 0);
                    cr.Paint();
                }
            );
            var window = new Window { Child = area };
            window.Present();
            var end = System.DateTime.UtcNow.AddSeconds(20);
            while (context is null)
            {
                Assert.That(System.DateTime.UtcNow, Is.LessThan(end), "not drawn");
                MainContext.Default.Iteration(false);
            }
            Assert.That(size.Item1, Is.GreaterThanOrEqualTo(30));
            Assert.That(size.Item2, Is.GreaterThanOrEqualTo(20));
            // (only for the call)
            Assert.That(() => context.Paint(), Throws.InstanceOf<ObjectDisposedException>());
            area.SetDrawFunc(null);
            window.Destroy();
        }

        [TestCase(false)]
        [TestCase(true)]
        public void TestDrawFuncThrows(bool both)
        {
            var secondCalled = false;
            var first = new DrawingArea { ContentWidth = 10, ContentHeight = 10 };
            var second = new DrawingArea { ContentWidth = 10, ContentHeight = 10 };
            first.SetDrawFunc((_, _, _, _) => throw new InvalidOperationException("first"));
            second.SetDrawFunc(
                (_, _, _, _) =>
                {
                    secondCalled = true;
                    if (both)
                    {
                        throw new InvalidOperationException("second");
                    }
                }
            );
            var box = new Box(Orientation.Horizontal, 0);
            box.Append(first);
            box.Append(second);
            var window = new Window { Child = box };
            window.Present();
            var end = System.DateTime.UtcNow.AddSeconds(20);
            Exception? thrown = null;
            while (thrown is null)
            {
                Assert.That(System.DateTime.UtcNow, Is.LessThan(end), "not drawn");
                try
                {
                    MainContext.Default.Iteration(false);
                }
                catch (UnhandledException ex)
                {
                    thrown = ex.InnerException;
                }
            }
            first.SetDrawFunc(null);
            second.SetDrawFunc(null);
            window.Destroy();
            // (each of them once)
            Assert.That(secondCalled, Is.True);
            var all = thrown is AggregateException many
                ? [.. many.InnerExceptions]
                : new[] { thrown };
            Assert.That(
                all.Select(x => (x.GetType(), x.Message)),
                Is.EqualTo(
                    (both ? new[] { "first", "second" } : ["first"]).Select(x =>
                        (typeof(InvalidOperationException), x)
                    )
                )
            );
        }
    }
}
