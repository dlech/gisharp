// SPDX-License-Identifier: MIT

using GISharp.Lib.Gdk;
using GISharp.Lib.GLib;
using GISharp.Lib.GObject;
using GISharp.Lib.Gtk;
using NUnit.Framework;

namespace GISharp.Test.Gtk
{
    // (by emitting the signals, since GTK has no public way to make events)
    public class InputControllerTests
    {
        [SetUp]
        public void SetUp() => GtkDisplay.InitOrIgnore();

        [Test]
        public void TestCallbackActionNeedsCallback()
        {
            Assert.That(
                () => new CallbackAction((ShortcutFunc)null!),
                Throws.ArgumentNullException
            );
            // (none with properties: it would have no callback)
            Assert.That(
                typeof(CallbackAction).GetConstructor([typeof(CallbackAction.ConstructProperties)]),
                Is.Null
            );
        }

        [Test]
        public void TestKey()
        {
            var controller = new EventControllerKey();
            new Label("a").AddController(controller);
            var keys = new System.Collections.Generic.List<(uint, uint, ModifierType)>();
            controller.KeyPressedSignal += (sender, keyval, keycode, state) =>
            {
                Assert.That(sender, Is.SameAs(controller));
                keys.Add((keyval, keycode, state));
                return keyval == Key.Escape;
            };
            var pressed = Signal.Lookup<EventControllerKey>("key-pressed");
            Assert.That(
                controller.Emit<bool>(pressed, default, Key.Escape, 9u, ModifierType.ControlMask),
                Is.True
            );
            Assert.That(
                controller.Emit<bool>(pressed, default, Key.a, 38u, default(ModifierType)),
                Is.False
            );
            Assert.That(
                keys,
                Is.EqualTo(
                    new[] { (Key.Escape, 9u, ModifierType.ControlMask), (Key.a, 38u, default) }
                )
            );
            var released = 0u;
            controller.KeyReleasedSignal += (_, keyval, _, _) => released = keyval;
            controller.Emit(
                Signal.Lookup<EventControllerKey>("key-released"),
                default,
                Key.a,
                38u,
                default(ModifierType)
            );
            Assert.That(released, Is.EqualTo(Key.a));
        }

        [Test]
        public void TestMotionAndFocus()
        {
            var motion = new EventControllerMotion();
            var at = (0.0, 0.0);
            var left = false;
            motion.EnterSignal += (_, x, y) => at = (x, y);
            motion.MotionSignal += (_, x, y) => at = (x, y);
            motion.LeaveSignal += _ => left = true;
            motion.Emit(Signal.Lookup<EventControllerMotion>("enter"), default, 1.0, 2.0);
            Assert.That(at, Is.EqualTo((1.0, 2.0)));
            motion.Emit(Signal.Lookup<EventControllerMotion>("motion"), default, 3.0, 4.0);
            Assert.That(at, Is.EqualTo((3.0, 4.0)));
            motion.Emit(Signal.Lookup<EventControllerMotion>("leave"), default);
            Assert.That(left, Is.True);
            Assert.That(motion.ContainsPointer, Is.False);

            var focus = new EventControllerFocus();
            var entered = false;
            focus.EnterSignal += _ => entered = true;
            focus.Emit(Signal.Lookup<EventControllerFocus>("enter"), default);
            Assert.That(entered, Is.True);
            Assert.That((focus.ContainsFocus, focus.IsFocus), Is.EqualTo((false, false)));
        }

        [Test]
        public void TestScroll()
        {
            var scroll = new EventControllerScroll(EventControllerScrollFlags.Vertical);
            Assert.That(scroll.Flags, Is.EqualTo(EventControllerScrollFlags.Vertical));
            var delta = (0.0, 0.0);
            scroll.ScrollSignal += (_, dx, dy) =>
            {
                delta = (dx, dy);
                return true;
            };
            var signal = Signal.Lookup<EventControllerScroll>("scroll");
            Assert.That(scroll.Emit<bool>(signal, default, 0.0, -1.0), Is.True);
            Assert.That(delta, Is.EqualTo((0.0, -1.0)));
        }

        [Test]
        public void TestGestures()
        {
            var drag = new GestureDrag();
            var offset = (0.0, 0.0);
            drag.DragUpdateSignal += (_, x, y) => offset = (x, y);
            drag.Emit(Signal.Lookup<GestureDrag>("drag-update"), default, 5.0, 6.0);
            Assert.That(offset, Is.EqualTo((5.0, 6.0)));
            Assert.That(drag.TryGetOffset(out _, out _), Is.False);

            var press = new GestureLongPress { DelayFactor = 1.5 };
            Assert.That(press.DelayFactor, Is.EqualTo(1.5));
            var pressed = (0.0, 0.0);
            press.PressedSignal += (_, x, y) => pressed = (x, y);
            press.Emit(Signal.Lookup<GestureLongPress>("pressed"), default, 7.0, 8.0);
            Assert.That(pressed, Is.EqualTo((7.0, 8.0)));
        }

        [Test]
        public void TestCallbackAction()
        {
            var label = new Label("a");
            Widget? called = null;
            string? argument = null;
            var action = new CallbackAction(
                (widget, args) =>
                {
                    called = widget;
                    argument = (string)args!;
                    return true;
                }
            );
            using var text = new Variant("x");
            Assert.That(action.Activate(default, label, text), Is.True);
            Assert.That(called, Is.SameAs(label));
            Assert.That(argument, Is.EqualTo("x"));

            var shortcuts = new ShortcutController();
            shortcuts.AddShortcut(new Shortcut(ShortcutTrigger.ParseString("<Control>k"), action));
            label.AddController(shortcuts);
        }

        [Test]
        public void TestDropTargetAsync()
        {
            using var formats = new ContentFormats(["text/plain"]);
            var target = new DropTargetAsync(formats, DragAction.Copy);
            Assert.That(target.Actions, Is.EqualTo(DragAction.Copy));
            Assert.That(target.Formats?.ContainMimeType("text/plain"), Is.True);
            new Label("a").AddController(target);
        }
    }
}
