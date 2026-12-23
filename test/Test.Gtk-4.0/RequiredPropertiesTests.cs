// SPDX-License-Identifier: MIT

using System;
using GISharp.Lib.Gdk;
using GISharp.Lib.Gtk;
using NUnit.Framework;

// (by GLib's names, with '_', which the check of required properties takes)
#pragma warning disable GI1302

namespace GISharp.Test.Gtk
{
    // the classes whose objects GTK aborts the process of without some
    // properties: an exception instead, which names them
    public class RequiredPropertiesTests
    {
        [SetUp]
        public void SetUp() => GtkDisplay.InitOrIgnore();

        [Test]
        public void TestNamedAction()
        {
            var ex = Assert.Throws<ArgumentException>(() => new NamedAction(new() { }));
            Assert.That(
                ex!.Message,
                Does.StartWith(
                    "A 'GtkNamedAction' can't be created without 'action-name' (ActionName)"
                )
            );
            // (nor of an empty one)
            Assert.Throws<ArgumentException>(() => new NamedAction(new() { ActionName = "" }));
            Assert.Throws<ArgumentException>(() =>
                GISharp.Lib.GObject.Object.CreateInstance<NamedAction>(
                    "action-name",
                    new GISharp.Runtime.Filename("")
                )
            );
            using var action = new NamedAction(new() { ActionName = "app.quit" });
            // (by GLib's name, with '_')
            using var byGLibName = GISharp.Lib.GObject.Object.CreateInstance<NamedAction>(
                "action_name",
                "app.quit"
            );
            Assert.That(byGLibName.ActionName, Is.EqualTo("app.quit"));
            Assert.That(action.ActionName, Is.EqualTo("app.quit"));
        }

        [Test]
        public void TestStackPage()
        {
            var ex = Assert.Throws<ArgumentException>(() => new StackPage(new() { }));
            Assert.That(
                ex!.Message,
                Does.StartWith("A 'GtkStackPage' can't be created without 'child' (Child)")
            );
            var label = new Label("page");
            using var page = new StackPage(new() { Child = label });
            Assert.That(page.Child, Is.SameAs(label));
        }

        [Test]
        public void TestClipboard()
        {
            var ex = Assert.Throws<ArgumentException>(() => new Clipboard(new() { }));
            Assert.That(
                ex!.Message,
                Does.StartWith("A 'GdkClipboard' can't be created without 'display' (Display)")
            );
            using var clipboard = new Clipboard(new() { Display = Display.Default! });
            Assert.That(clipboard.Display, Is.SameAs(Display.Default));
        }

        [Test]
        public void TestMemoryTexture()
        {
            var ex = Assert.Throws<ArgumentException>(() => new MemoryTexture(new() { }));
            Assert.That(
                ex!.Message,
                Does.StartWith("A 'GdkMemoryTexture' can't be created by its properties")
            );
        }
    }
}
