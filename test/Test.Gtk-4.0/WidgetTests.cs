// SPDX-License-Identifier: MIT
// Copyright (c) 2020-2021 David Lechner <david@lechnology.com>

using GISharp.Lib.GLib;
using GISharp.Lib.GObject;
using GISharp.Lib.Gtk;
using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.Gtk
{
    public class WidgetTests
    {
        [SetUp]
        public void SetUp() => GtkDisplay.InitOrIgnore();

        [Test]
        public void TestClipboardReadValueAsync()
        {
            var clipboard = GISharp.Lib.Gdk.Display.Default!.Clipboard;
            var text = new Value(GType.String, "text");
            clipboard.Set(text);
            text.Unset();
            // (converted in the callback, before GTK frees the GValue)
            var task = clipboard.ReadValueAsync(GType.String, 0);
            for (var i = 0; i < 1000 && !task.IsCompleted; i++)
            {
                MainContext.Default.Iteration(false);
            }
            Assert.That(task.Result, Is.EqualTo("text"));
        }

        [Test]
        public void TestDropSignalValue()
        {
            // (the handler gets the value of the drop converted, not a Value
            // that GTK unsets after the emission)
            var target = new DropTarget(GType.String, GISharp.Lib.Gdk.DragAction.Copy);
            object? dropped = null;
            target.DropSignal += (_, value, _, _) =>
            {
                dropped = value;
                return true;
            };
            var drop = Signal.Lookup<DropTarget>("drop");
            var text = new Value(GType.String, "text");
            var ret = target.Emit<bool>(drop, default, text, 1.0, 2.0);
            text.Unset();
            Assert.That(ret, Is.True);
            Assert.That(dropped, Is.EqualTo("text"));
        }

        [Test]
        public void TestEmitWithDeclaredTypes()
        {
            var label = new Label(null);
            var directionChanged = Signal.Lookup<Widget>("direction-changed");
            TextDirection? previous = null;
            label.DirectionChangedSignal += (_, d) => previous = d;
            // (an int for a GtkTextDirection parameter, of the declared type)
            label.Emit(directionChanged, default, 1);
            Assert.That(previous, Is.EqualTo(TextDirection.Ltr));
            // (a wrong argument, after which the values are freed)
            Assert.That(() => label.Emit(directionChanged, default, "x"), Throws.ArgumentException);
            // (the return value is of the declared type, gboolean; of a
            // button, which a label without a mnemonic would warn of)
            var mnemonicActivate = Signal.Lookup<Widget>("mnemonic-activate");
            var button = new Button();
            Assert.That(button.Emit<object>(mnemonicActivate, default, false), Is.TypeOf<bool>());
        }

        [Test]
        public void TestCssClassesProperty()
        {
            // (GtkWidget:css-classes is a GStrv)
            var label = new Label(null);
            label.SetProperty("css-classes", new[] { "a", "b" });
            Assert.That(label.GetProperty("css-classes"), Is.EqualTo(new[] { "a", "b" }));
        }

        [Test]
        public void TextDirectionGType()
        {
            var gtype = typeof(TextDirection).ToGType();
            Assert.That(gtype.Name, Is.EqualTo("GtkTextDirection"));
        }

        [Test]
        public void PickFlagsGType()
        {
            var gtype = typeof(PickFlags).ToGType();
            Assert.That(gtype.Name, Is.EqualTo("GtkPickFlags"));
        }

        [Test]
        public void OverflowGType()
        {
            var gtype = typeof(Overflow).ToGType();
            Assert.That(gtype.Name, Is.EqualTo("GtkOverflow"));
        }

        [Test]
        public void SizeRequestModeGType()
        {
            var gtype = typeof(SizeRequestMode).ToGType();
            Assert.That(gtype.Name, Is.EqualTo("GtkSizeRequestMode"));
        }

        [Test]
        public void AlignGType()
        {
            var gtype = typeof(Align).ToGType();
            Assert.That(gtype.Name, Is.EqualTo("GtkAlign"));
        }
    }
}
