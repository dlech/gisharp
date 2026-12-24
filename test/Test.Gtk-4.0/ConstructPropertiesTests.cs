// SPDX-License-Identifier: MIT

using GISharp.Lib.Gtk;
using NUnit.Framework;

namespace GISharp.Test.Gtk
{
    // new T(new() { ... }): the properties of a class, its ancestors and its
    // interfaces
    public class ConstructPropertiesTests
    {
        [SetUp]
        public void SetUp() => GtkDisplay.InitOrIgnore();

        [Test]
        public void TestAncestors()
        {
            // (of Label, Widget)
            using var label = new Label(
                new()
                {
                    LabelText = "text",
                    Xalign = 0.25f,
                    MarginTop = 6,
                }
            );
            Assert.That(label.LabelText, Is.EqualTo("text"));
            Assert.That(label.Xalign, Is.EqualTo(0.25f));
            Assert.That(label.MarginTop, Is.EqualTo(6));
            // (a GtkWidget is floating: owned once, as by the other constructors)
            Assert.That(label.IsFloating, Is.False);
        }

        [Test]
        public void TestInterface()
        {
            // (orientation is a property of GtkOrientable)
            using var box = new Box(new() { Orientation = Orientation.Vertical, Spacing = 6 });
            Assert.That(box.GetOrientation(), Is.EqualTo(Orientation.Vertical));
            Assert.That(box.Spacing, Is.EqualTo(6));
        }

        [Test]
        public void TestOtherConstructorOfOneArgument()
        {
            // (null and a string are still Label(string? str))
            using var empty = new Label(null);
            using var label = new Label("text");
            Assert.That(empty.LabelText, Is.Empty);
            Assert.That(label.LabelText, Is.EqualTo("text"));
        }

        [Test]
        public void TestWindow()
        {
            // (a GtkWindow keeps a reference to itself, which is not ours, as
            // with new Window(): after Destroy(), ours is left)
            using var window = new Window(new() { Title = "x" });
            using var expected = new Window();
            Assert.That(RefCount(window), Is.EqualTo(RefCount(expected)));
            window.Destroy();
            expected.Destroy();
            // (it releases its contents when idle, and has a reference until then)
            while (GISharp.Lib.GLib.MainContext.Default.Iteration(false)) { }
            Assert.That(RefCount(window), Is.EqualTo(1));
            Assert.That(window.Title, Is.EqualTo("x"));
        }

        static uint RefCount(GISharp.Lib.GObject.Object obj) =>
            (uint)
                typeof(GISharp.Lib.GObject.Object)
                    .GetProperty(
                        "RefCount",
                        System.Reflection.BindingFlags.Instance
                            | System.Reflection.BindingFlags.NonPublic
                    )!
                    .GetValue(obj)!;

        [Test]
        public void TestBaseNullOfSubclass()
        {
            // (it compiles: base(null) is TextBuffer(TextTagTable? table), not
            // the constructor that ConstructProperties chains through)
            Assert.That(typeof(SubBuffer).BaseType, Is.EqualTo(typeof(TextBuffer)));
        }

        sealed class SubBuffer : TextBuffer
        {
            public SubBuffer()
                : base(null) { }

            public SubBuffer(System.IntPtr handle, GISharp.Runtime.Transfer ownership)
                : base(handle, ownership) { }
        }

        [Test]
        public void TestStrings()
        {
            // (construct-only, not readable, an array of strings)
            using var filter = new FileFilter(
                new() { Name = "Text", Patterns = ["*.txt", "*.md"] }
            );
            Assert.That(filter.Name, Is.EqualTo("Text"));
            using var variant = filter.ToGvariant();
            Assert.That(variant.Print(false), Does.Contain("*.txt").And.Contain("*.md"));
        }
    }
}
