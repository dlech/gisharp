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
            clipboard.Set(GType.String, "text");
            // (converted in the callback, before GTK frees the GValue)
            var task = clipboard.ReadValueAsync(GType.String, 0);
            for (var i = 0; i < 1000 && !task.IsCompleted; i++)
            {
                MainContext.Default.Iteration(false);
            }
            Assert.That(task.Result, Is.EqualTo("text"));
        }

        [Test]
        public void TestDisplaySetting()
        {
            var display = GISharp.Lib.Gdk.Display.Default!;
            // (as the low level one, which the backend may not have)
            var expected = new Value(GType.Int);
            var hasSetting = display.GetSetting("gtk-double-click-time", ref expected);
            Assert.That(
                display.TryGetSetting<int>("gtk-double-click-time", out var time),
                Is.EqualTo(hasSetting)
            );
            Assert.That(
                display.TryGetSetting("gtk-double-click-time", GType.Int, out var value),
                Is.EqualTo(hasSetting)
            );
            if (hasSetting)
            {
                Assert.That(time, Is.EqualTo(expected.Get<int>()));
                Assert.That(value, Is.EqualTo(time));
            }
            expected.Unset();
            Assert.That(display.TryGetSetting<int>("not-a-setting", out _), Is.False);
            Assert.That(display.TryGetSetting<int?>("not-a-setting", out _), Is.False);
            Assert.That(
                () => display.TryGetSetting<object>("not-a-setting", out _),
                Throws.ArgumentException
            );
            var uninitialized = default(Value);
            Assert.That(
                () => display.GetSetting("gtk-double-click-time", ref uninitialized),
                Throws.ArgumentException
            );
        }

        [Test]
        public void TestBuilderValueFromString()
        {
            var builder = new Builder();
            Assert.That(builder.ValueFromStringType(GType.Int, "5"), Is.EqualTo(5));
            var label = new Label(null);
            using var labelClass = TypeClass.GetInstance<ObjectClass>(label.GetGType());
            var pspec = labelClass.FindProperty("selectable")!;
            Assert.That(builder.ValueFromString(pspec, "true"), Is.EqualTo(true));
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
        public void TestEmitWithManagedValueForGValue()
        {
            // (the managed value itself for a parameter that is a GValue, as
            // the handler gets it)
            var target = new DropTarget(GType.String, GISharp.Lib.Gdk.DragAction.Copy);
            object? dropped = null;
            target.DropSignal += (_, value, _, _) =>
            {
                dropped = value;
                return true;
            };
            var drop = Signal.Lookup<DropTarget>("drop");
            object? emit(object value)
            {
                dropped = null;
                Assert.That(target.Emit<bool>(drop, default, value, 1.0, 2.0), Is.True);
                return dropped;
            }

            Assert.That(emit("text"), Is.EqualTo("text"));
            Assert.That(emit(5), Is.EqualTo(5));
            Assert.That(emit(Orientation.Vertical), Is.EqualTo(Orientation.Vertical));
            Assert.That(emit(new[] { "a", "b" }), Is.EqualTo(new[] { "a", "b" }));
            var file = GISharp.Lib.Gio.IFile.NewForPath("/x");
            Assert.That(emit(file), Is.SameAs(file));
            var label = new Label(null);
            Assert.That(emit(label), Is.SameAs(label));
            label.GetColor(out var rgba);
            Assert.That(emit(rgba), Is.EqualTo(rgba));
            // (its contents)
            using var owned = new OwnedValue(typeof(GISharp.Lib.Gio.IFile).ToGType(), file);
            Assert.That(emit(owned), Is.SameAs(file));
            // (a GValue that holds a GValue)
            using var nested = new OwnedValue(typeof(Value).ToGType(), "text");
            Assert.That(emit(nested), Is.EqualTo("text"));
            // (a type without a GType)
            Assert.That(
                () => emit((short)5),
                Throws.ArgumentException.With.Message.StartsWith(
                    "Can't set a System.Int16 to a value of GValue, since it has no GType"
                )
            );
            // (the example of doc/articles/gvalue.md)
            using var attributes = new OwnedValue(GType.FromName("PangoAttrList"), null);
            Assert.That(attributes.ToString(), Is.EqualTo("OwnedValue(PangoAttrList)"));
            using var number = new OwnedValue(GType.Int, (short)5);
            Assert.That(emit(number), Is.EqualTo(5));
        }

        [Test]
        public void TestValueOfFundamentalType()
        {
            // (a GtkExpression isn't an object)
            var gtype = typeof(StringObject).ToGType();
            using var expression = new PropertyExpression(gtype, null, "string");
            var value = new Value(typeof(Expression).ToGType(), expression);
            using (var got = (PropertyExpression)value.Get()!)
            {
                Assert.That(got.UnsafeHandle, Is.EqualTo(expression.UnsafeHandle));
                Assert.That(got.Pspec.Name.ToString(), Is.EqualTo("string"));
            }
            value.Set(null);
            Assert.That(value.Get(), Is.Null);
            value.Set(expression);
            Assert.That(value.Get(), Is.Not.Null);
            Assert.That(() => value.Set("text"), Throws.InstanceOf<GTypeException>());
            Assert.That(
                () => value.Set(StringType.GetProperty()),
                Throws.ArgumentException.With.Message.Contains("GParamString")
            );
            value.Unset();
        }

        static class StringType
        {
            public static ParamSpec GetProperty() =>
                ((ObjectClass)new Label("").GetTypeClass()).FindProperty("label")!;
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
        public void TestNewTypes()
        {
            // (types of the parameters of signals, e.g. GtkDropTarget::accept)
            Assert.That(typeof(GISharp.Lib.Gdk.Drag).ToGType().Name, Is.EqualTo("GdkDrag"));
            Assert.That(typeof(GISharp.Lib.Gdk.Drop).ToGType().Name, Is.EqualTo("GdkDrop"));
            Assert.That(
                typeof(GISharp.Lib.Gdk.EventSequence).ToGType().Name,
                Is.EqualTo("GdkEventSequence")
            );
            Assert.That(typeof(TextMark).ToGType().Name, Is.EqualTo("GtkTextMark"));
            Assert.That(typeof(Tooltip).ToGType().Name, Is.EqualTo("GtkTooltip"));
        }

        [Test]
        public void TestCssClassesProperty()
        {
            // (GtkWidget:css-classes is a GStrv)
            var label = new Label(null);
            label.SetProperty("css-classes", new[] { "a", "b" });
            Assert.That(label.GetProperty("css-classes"), Is.EqualTo(new[] { "a", "b" }));

            label.CssClasses = ["ü"];
            Assert.That(label.CssClasses, Is.EqualTo(new[] { "ü" }));
            label.CssClasses = [.. label.CssClasses, "d"];
            Assert.That(label.HasCssClass("d"), Is.True);
            // (a copy)
            label.CssClasses[0] = "e";
            Assert.That(label.HasCssClass("e"), Is.False);
            label.CssClasses = [];
            Assert.That(label.CssClasses, Is.Empty);
            Assert.That(() => label.CssClasses = null!, Throws.ArgumentNullException);
        }

        [Test]
        public void TestAccelsForAction()
        {
            using var app = new Application(null, default);
            app.SetAccelsForAction("win.new", ["<Control>n", "<Control>t"]);
            Assert.That(
                app.GetAccelsForAction("win.new").ToStringArray(),
                Is.EqualTo(new[] { "<Control>n", "<Control>t" })
            );
            // (none, as before with a default array)
            app.SetAccelsForAction("win.new", []);
            Assert.That(app.GetAccelsForAction("win.new"), Is.Empty);
        }

        [Test]
        public void TestObjectsOfBuilder()
        {
            const string Ui =
                "<interface><object class='GtkLabel' id='a'/><object class='GtkLabel' id='b'/></interface>";
            using var builder = new Builder();
            builder.AddObjectsFromString(Ui, ["a"]);
            Assert.That(builder.GetObject("a"), Is.Not.Null);
            Assert.That(builder.GetObject("b"), Is.Null);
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

        [Test]
        public void TestLabelEllipsizeAndWrapMode()
        {
            using var label = new Label("text")
            {
                Ellipsize = Lib.Pango.EllipsizeMode.Middle,
                WrapMode = Lib.Pango.WrapMode.WordChar,
            };
            Assert.That(label.Ellipsize, Is.EqualTo(Lib.Pango.EllipsizeMode.Middle));
            Assert.That(label.GetProperty("ellipsize"), Is.EqualTo(Lib.Pango.EllipsizeMode.Middle));
            Assert.That(label.WrapMode, Is.EqualTo(Lib.Pango.WrapMode.WordChar));
            Assert.That(label.GetProperty("wrap-mode"), Is.EqualTo(Lib.Pango.WrapMode.WordChar));
        }

        [Test]
        public void TestAddTickCallback()
        {
            using var child = new Label("text");
            using var window = new Window { Child = child };
            Assert.That(child.FrameClock, Is.Null);
            window.Present();
            var times = new System.Collections.Generic.List<long>();
            child.AddTickCallback(
                (widget, clock) =>
                {
                    Assert.That(widget, Is.SameAs(child));
                    Assert.That(clock, Is.SameAs(child.FrameClock));
                    times.Add(clock.FrameTime);
                    return times.Count < 3;
                }
            );
            while (times.Count < 3)
            {
                MainContext.Default.Iteration(true);
            }
            Assert.That(times, Is.Ordered.Ascending);

            var hasRun = false;
            var id = child.AddTickCallback(
                (_, _) =>
                {
                    hasRun = true;
                    return true;
                }
            );
            child.RemoveTickCallback(id);
            var count = 0;
            child.AddTickCallback((_, _) => ++count < 2);
            while (count < 2)
            {
                MainContext.Default.Iteration(true);
            }
            Assert.That(hasRun, Is.False);
            // (not again after they returned false)
            Assert.That(times, Has.Count.EqualTo(3));
            window.Destroy();
        }

        [Test]
        public void TestTryComputePoint()
        {
            using var child = new Label("text")
            {
                MarginStart = 10,
                MarginTop = 20,
                Halign = Align.Start,
                Valign = Align.Start,
            };
            using var box = new Box(Orientation.Vertical, 0);
            box.Append(child);
            using var window = new Window { Child = box };
            window.Present();
            while (child.Width == 0)
            {
                GISharp.Lib.GLib.MainContext.Default.Iteration(true);
            }
            Assert.That(child.TryComputePoint(box, 1.5, 2, out var x, out var y));
            Assert.That((x, y), Is.EqualTo((11.5, 22.0)));
            Assert.That(box.TryComputePoint(child, x, y, out x, out y));
            Assert.That((x, y), Is.EqualTo((1.5, 2.0)));

            using var other = new Label("other");
            Assert.That(child.TryComputePoint(other, 1, 2, out x, out y), Is.False);
            Assert.That((x, y), Is.EqualTo((0.0, 0.0)));
        }
    }
}
