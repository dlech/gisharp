// SPDX-License-Identifier: MIT

using GISharp.Lib.Gtk;
using NUnit.Framework;
using static System.Reflection.BindingFlags;
using Object = GISharp.Lib.GObject.Object;

namespace GISharp.Test.Gtk
{
    public class OwnershipTests
    {
        [SetUp]
        public void SetUp() => GtkDisplay.InitOrIgnore();

        static uint RefCount(Object obj) =>
            (uint)typeof(Object).GetProperty("RefCount", Instance | NonPublic)!.GetValue(obj)!;

        [Test]
        public void TestCreateInstanceOfWindow()
        {
            // a GtkWindow keeps a reference to itself (it sinks its own
            // floating one), which is not ours: GTK drops it when it is
            // destroyed, and ours is left (not freed under us)
#pragma warning disable GI1302 // (on purpose: the ownership of CreateInstance)
            using var window = Object.CreateInstance<Window>("title", "x");
#pragma warning restore GI1302
            using var expected = new Window();
            Assert.That(RefCount(window), Is.EqualTo(RefCount(expected)));
            window.Destroy();
            // (it releases its contents when idle, and has a reference until then)
            while (GISharp.Lib.GLib.MainContext.Default.Iteration(false)) { }
            Assert.That(RefCount(window), Is.EqualTo(1));
            Assert.That(window.Title, Is.EqualTo("x"));
            expected.Destroy();
        }
    }
}
