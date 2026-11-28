// SPDX-License-Identifier: MIT

using GISharp.Lib.GObject;
using GISharp.Lib.Gtk;
using NUnit.Framework;

namespace GISharp.Test.Gtk
{
    public class WidgetTypeTests
    {
        [Test]
        public void TestGTypes()
        {
            Assert.That(typeof(Widget).ToGType().Name, Is.EqualTo("GtkWidget"));
            Assert.That(typeof(Window).ToGType().Name, Is.EqualTo("GtkWindow"));
            Assert.That(
                typeof(ApplicationWindow).ToGType().Name,
                Is.EqualTo("GtkApplicationWindow")
            );
            Assert.That(typeof(Box).ToGType().Name, Is.EqualTo("GtkBox"));
            Assert.That(typeof(Label).ToGType().Name, Is.EqualTo("GtkLabel"));
            Assert.That(typeof(Button).ToGType().Name, Is.EqualTo("GtkButton"));
            // interfaces whose prerequisite is a class
            Assert.That(typeof(INative).ToGType().Name, Is.EqualTo("GtkNative"));
            Assert.That(typeof(IRoot).ToGType().Name, Is.EqualTo("GtkRoot"));
        }

        // (once: gtk_init_check() again after it failed crashes)
        static readonly System.Lazy<bool> isInitialized = new(Initialize.TryInit);

        static void InitOrIgnore()
        {
            // (widgets need a display)
            if (!isInitialized.Value)
            {
                Assert.Ignore("no display");
            }
        }

        [Test]
        public void TestWidgets()
        {
            InitOrIgnore();
            var label = new Label("text");
            Assert.That(label.LabelText, Is.EqualTo("text"));
            Assert.That(label.HasFocus, Is.False);

            var box = new Box(Orientation.Horizontal, 0);
            box.Append(label);
            Assert.That(label.Parent, Is.SameAs(box));

            var button = Button.NewWithMnemonic("_OK");
            Assert.That(button, Is.TypeOf<Button>());
            // (a constructor in C, so it returns a Widget)
            Assert.That(((Button)button).UseUnderline, Is.True);
        }

        [Test]
        public void TestWindow()
        {
            InitOrIgnore();
            var window = new Window();
            // the interfaces whose prerequisite is a class
            Assert.That(window, Is.InstanceOf<IRoot>());
            Assert.That(((INative)window).AsObject(), Is.SameAs(window));
            window.Destroy();
        }
    }
}
