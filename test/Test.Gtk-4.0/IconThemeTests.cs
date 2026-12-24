// SPDX-License-Identifier: MIT
// Copyright (c) 2020-2021 David Lechner <david@lechnology.com>

using GISharp.Lib.GLib;
using GISharp.Lib.GObject;
using GISharp.Lib.Gtk;
using NUnit.Framework;

namespace GISharp.Test.Gtk
{
    public class IconThemeTests
    {
        [Test]
        public void TestIcons()
        {
            GtkDisplay.InitOrIgnore();
            var display = Lib.Gdk.Display.Default!;
            var theme = IconTheme.GetForDisplay(display);
            Assert.That(theme.Display, Is.SameAs(display));
            Assert.That(theme.HasIcon("no-such-icon"), Is.False);
            // (GTK has it in its resources)
            Assert.That(theme.HasIcon("window-close-symbolic"), Is.True);
            using var icon = theme.LookupIcon(
                "window-close-symbolic",
                (string[]?)null,
                16,
                1,
                TextDirection.Ltr,
                0
            );
            Assert.That($"{icon.IconName}", Is.EqualTo("window-close-symbolic"));
            using var other = new IconTheme();
            Assert.That(other.SearchPath, Is.Not.Null);
        }

        [Test]
        public void IconLookupFlagsGType()
        {
            var gtype = typeof(IconLookupFlags).ToGType();
            Assert.That(gtype.Name, Is.EqualTo("GtkIconLookupFlags"));
        }

        [Test]
        public void IconThemeErrorGType()
        {
            var gtype = typeof(IconThemeError).ToGType();
            Assert.That(gtype.Name, Is.EqualTo("GtkIconThemeError"));
        }

        [Test]
        public void IconThemeErrorQuark()
        {
            Assert.That(
                IconThemeError.NotFound.GetGErrorDomain(),
                Is.EqualTo(IconThemeErrorDomain.Quark)
            );
        }
    }
}
