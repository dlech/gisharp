// SPDX-License-Identifier: MIT

using GISharp.Lib.Gio;
using GISharp.Lib.GObject;
using GISharp.Lib.Gtk;
using GISharp.Runtime;
using NUnit.Framework;
using Object = GISharp.Lib.GObject.Object;

namespace GISharp.Test.Gtk
{
    // an override's call of the base method (as GI1107 asks) calls the
    // parent class's implementation, as C does, not the one of the class
    // that declares the virtual method
    public partial class VirtualMethodTests
    {
        [SetUp]
        public void SetUp() => GtkDisplay.InitOrIgnore();

        [GType]
        sealed partial class ConstructedWindow : Window
        {
            public int Constructed;

            protected override void DoConstructed()
            {
                base.DoConstructed();
                Constructed++;
            }
        }

        [Test]
        public void TestBaseOfBoundParent()
        {
            // (gtk_window_constructed() adds the window to the toplevels)
            var toplevels = Window.Toplevels.NItems;
            using var window = new ConstructedWindow();
            Assert.That(window.Constructed, Is.EqualTo(1));
            Assert.That(Window.Toplevels.NItems, Is.EqualTo(toplevels + 1));
            window.Destroy();
            Assert.That(Window.Toplevels.NItems, Is.EqualTo(toplevels));
        }

        [GType]
        partial class DisposingBox : Box
        {
            public int Disposed;

            protected override void DoDispose()
            {
                Disposed++;
                base.DoDispose();
            }
        }

        [GType]
        sealed partial class DisposingBoxOfBox : DisposingBox
        {
            public int DisposedToo;

            protected override void DoDispose()
            {
                DisposedToo++;
                base.DoDispose();
            }
        }

        [Test]
        public void TestBaseOfParentDefinedInCSharp()
        {
            // (the parent's override, then gtk_box_dispose(), which unparents
            // its children)
            using var box = new DisposingBoxOfBox();
            using var child = new Label("x");
            box.Append(child);
            box.RunDispose();
            Assert.That(box.DisposedToo, Is.EqualTo(1));
            Assert.That(box.Disposed, Is.EqualTo(1));
            Assert.That(child.Parent, Is.Null);
        }

        [GType]
        sealed partial class MeasuredEntry : Entry
        {
            protected override void DoMeasure(
                Orientation orientation,
                int forSize,
                out int minimum,
                out int natural,
                out int minimumBaseline,
                out int naturalBaseline
            ) =>
                base.DoMeasure(
                    orientation,
                    forSize,
                    out minimum,
                    out natural,
                    out minimumBaseline,
                    out naturalBaseline
                );
        }

        [Test]
        public void TestBaseWithResults()
        {
            // (GtkEntry's measure, not GtkWidget's, which gives another size
            // and a GTK warning of the baseline)
            using var entry = new MeasuredEntry();
            using var expected = new Entry();
            entry.SetProperty("text", "a text of some width");
            expected.SetProperty("text", "a text of some width");
            entry.Measure(Orientation.Horizontal, -1, out var min, out var nat, out _, out _);
            expected.Measure(Orientation.Horizontal, -1, out var eMin, out var eNat, out _, out _);
            Assert.That((min, nat), Is.EqualTo((eMin, eNat)));
            entry.Measure(Orientation.Vertical, -1, out min, out nat, out var b, out _);
            expected.Measure(Orientation.Vertical, -1, out eMin, out eNat, out var eB, out _);
            Assert.That((min, nat, b), Is.EqualTo((eMin, eNat, eB)));
        }

        [GType]
        sealed partial class Notifying : Object
        {
            [GProperty]
            public partial int Number { get; set; }

            public int Notified;

            protected override void DoNotify(ParamSpec pspec)
            {
                Notified++;
                base.DoNotify(pspec);
            }
        }

        [Test]
        public void TestBaseOfNoImplementation()
        {
            // (GObject has no notify: the base method does nothing, as C checks
            // the parent class's pointer)
            using var obj = new Notifying();
            var notified = 0;
            obj.NotifySignal += (_, _) => notified++;
            obj.Notify("Number");
            Assert.That(obj.Notified, Is.EqualTo(1));
            Assert.That(notified, Is.EqualTo(1));
        }

        [GType]
        sealed partial class SeekingStream : FileInputStream
        {
            protected override void DoSeek(
                long offset,
                GISharp.Lib.GLib.SeekType type,
                Cancellable? cancellable = null
            ) => base.DoSeek(offset, type, cancellable);

            public void Seek(long offset) => DoSeek(offset, GISharp.Lib.GLib.SeekType.Current);
        }

        [Test]
        public void TestBaseOfNoImplementationWithError()
        {
            // (GFileInputStream has no seek, which C reports by an error,
            // G_IO_ERROR_NOT_SUPPORTED: not a success)
            using var stream = new SeekingStream();
            Assert.That(() => stream.Seek(10), Throws.InstanceOf<System.NotSupportedException>());
        }
    }
}
