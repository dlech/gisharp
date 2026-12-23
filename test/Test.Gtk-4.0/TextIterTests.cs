// SPDX-License-Identifier: MIT
// Copyright (c) 2020-2021 David Lechner <david@lechnology.com>

using GISharp.Lib.GObject;
using GISharp.Lib.Gtk;
using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.Gtk
{
    public class TextIterTests
    {
        [Test]
        public void TextSearchFlagsGType()
        {
            var gtype = typeof(TextSearchFlags).ToGType();
            Assert.That(gtype.Name, Is.EqualTo("GtkTextSearchFlags"));
        }

        // (a boxed TextIter is read into a box of the generated registration,
        // not one made by reflection)
        [Test]
        public void TestStructFactory()
        {
            Assert.That(GTypeRegistry.TryNewStruct(typeof(TextIter), out var iter), Is.True);
            Assert.That(iter, Is.TypeOf<TextIter>());
            Assert.That(GTypeRegistry.TryNewStruct(typeof(TreeIter), out var tree), Is.True);
        }
    }
}
