// SPDX-License-Identifier: MIT
// Copyright (c) 2020-2021 David Lechner <david@lechnology.com>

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
        public void LicenseGType()
        {
            var gtype = typeof(License).ToGType();
            Assert.That(gtype.Name, Is.EqualTo("GtkLicense"));
        }
    }
}
