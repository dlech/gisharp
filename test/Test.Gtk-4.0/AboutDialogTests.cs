// SPDX-License-Identifier: MIT
// Copyright (c) 2020-2021 David Lechner <david@lechnology.com>

using System;
using GISharp.Lib.GLib;
using GISharp.Lib.GObject;
using GISharp.Lib.Gtk;
using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.Gtk
{
    public class AboutDialogTests
    {
        [Test]
        public void TestAddCreditSection()
        {
            GtkDisplay.InitOrIgnore();
            var dialog = new AboutDialog();
            dialog.AddCreditSection("Tested by", ["Ada"]);
            // (as before there was a string[])
            using var strv = new Strv<Utf8>("Bob");
            dialog.AddCreditSection("Built by", strv);
        }

        [Test]
        public void TestStringArrayProperties()
        {
            GtkDisplay.InitOrIgnore();
            var dialog = new AboutDialog();
            check(() => dialog.Authors, x => dialog.Authors = x, "authors");
            check(() => dialog.Artists, x => dialog.Artists = x, "artists");
            check(() => dialog.Documenters, x => dialog.Documenters = x, "documenters");

            void check(System.Func<string[]?> get, Action<string[]?> set, string name)
            {
                Assert.That(get(), Is.Null);
                string[] names = ["Ada", "Zoë", "山田", ""];
                set(names);
                Assert.That(get(), Is.EqualTo(names));
                Assert.That(dialog.GetProperty(name), Is.EqualTo(names));
                // (a copy)
                var copy = get()!;
                copy[0] = "Bob";
                Assert.That(get(), Is.EqualTo(names));
                set(copy);
                Assert.That(get()![0], Is.EqualTo("Bob"));
                set([]);
                Assert.That(get(), Is.Empty);
                Assert.That(() => set(["a", null!]), Throws.ArgumentException);
                set(null);
                Assert.That(get(), Is.Null);
            }
        }

        [Test]
        public void LicenseGType()
        {
            var gtype = typeof(License).ToGType();
            Assert.That(gtype.Name, Is.EqualTo("GtkLicense"));
        }
    }
}
