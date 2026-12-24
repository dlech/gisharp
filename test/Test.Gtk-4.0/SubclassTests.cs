// SPDX-License-Identifier: MIT

using System;
using GISharp.Lib.Gio;
using GISharp.Lib.GObject;
using GISharp.Lib.Gtk;
using GISharp.Runtime;
using NUnit.Framework;
using static System.Reflection.BindingFlags;
using Object = GISharp.Lib.GObject.Object;

namespace GISharp.Test.Gtk
{
    // classes defined in C#, made with new
    public partial class SubclassTests
    {
        [SetUp]
        public void SetUp() => GtkDisplay.InitOrIgnore();

        static uint RefCount(Object obj) =>
            (uint)typeof(Object).GetProperty("RefCount", Instance | NonPublic)!.GetValue(obj)!;

        [Test]
        public void TestNew()
        {
            // (through the ConstructProperties of its parent: an object of its
            // own GType, with the parent's properties, and its own argument)
            using var window = new TestWindow("x", 7);
            Assert.That(window.GetGType(), Is.EqualTo(typeof(TestWindow).ToGType()));
            Assert.That(window.Title, Is.EqualTo("x"));
            Assert.That(window.Number, Is.EqualTo(7));
            Assert.That(Object.GetInstance(window.UnsafeHandle, Transfer.None), Is.SameAs(window));
            // (a GtkWindow keeps a reference to itself, as with new Window())
            using var expected = new Window();
            Assert.That(RefCount(window), Is.EqualTo(RefCount(expected)));
            window.Destroy();
            expected.Destroy();
            // (it releases its contents when idle, and has a reference until then)
            while (GISharp.Lib.GLib.MainContext.Default.Iteration(false)) { }
            Assert.That(RefCount(window), Is.EqualTo(1));
        }

        [Test]
        public void TestNewWithConstructorOfParent()
        {
            // (base() is gtk_window_new(), which makes a GtkWindow, not one of
            // this class)
            var toplevels = Window.Toplevels.NItems;
            Assert.That(() => new TestWrongWindow(0), Throws.InvalidOperationException);
            // (GTK keeps that window, a toplevel, until it is destroyed, which
            // GObject can't do: not to leave it to other tests)
            Assert.That(Window.Toplevels.NItems, Is.EqualTo(toplevels + 1));
            using var window = (Window)Window.Toplevels.GetItem(toplevels)!;
            Assert.That(window, Is.Not.InstanceOf<TestWrongWindow>());
            window.Destroy();
        }

        [Test]
        public void TestConstructProperties()
        {
            // (its own, generated: with its own property, and its parent's)
            using var window = new TestWindowWithLevel(new() { Title = "y", Level = 3 });
            Assert.That(window.Title, Is.EqualTo("y"));
            Assert.That(window.Level, Is.EqualTo(3));
            Assert.That(window.GetProperty("level"), Is.EqualTo(3));
            window.Destroy();
        }

        [GType]
        sealed partial class TestWindowWithLevel : Window
        {
            [GProperty("level", Construct = GPropertyConstruct.Only)]
            public int Level { get; set; }
        }

        [GType]
        sealed partial class TestWindow : Window
        {
            public int Number { get; }

            public TestWindow(string title, int number)
                : this(new ConstructProperties { Title = title })
            {
                Number = number;
            }
        }

        // (which the analyzer reports)
#pragma warning disable GI1102
        [GType]
        sealed partial class TestWrongWindow : Window
        {
            public TestWrongWindow(int _)
                : base() { }
        }
#pragma warning restore GI1102
    }
}
