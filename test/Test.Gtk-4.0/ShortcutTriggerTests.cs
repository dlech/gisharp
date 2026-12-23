// SPDX-License-Identifier: MIT

using GISharp.Lib.Gdk;
using GISharp.Lib.Gtk;
using NUnit.Framework;

namespace GISharp.Test.Gtk
{
    public class ShortcutTriggerTests
    {
        [SetUp]
        public void SetUp() => GtkDisplay.InitOrIgnore();

        // (the guint of the hash function is any 32 bits: of the Escape key,
        // negative as an int)
        [Test]
        public void TestHashCode()
        {
            static ShortcutTrigger create() => new KeyvalTrigger(0xff1b, ModifierType.ControlMask);
            Assert.That(create().GetHashCode(), Is.Negative);
            Assert.That(create().GetHashCode(), Is.EqualTo(create().GetHashCode()));
        }
    }
}
