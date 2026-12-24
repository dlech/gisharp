// SPDX-License-Identifier: MIT
// Copyright (c) 2020-2021 David Lechner <david@lechnology.com>

using System.Linq;
using GISharp.Lib.Gio;
using GISharp.Lib.GObject;
using GISharp.Lib.Gtk;
using NUnit.Framework;

namespace GISharp.Test.Gtk
{
    public class SorterTests
    {
        [Test]
        public void SorterOrderGType()
        {
            var gtype = typeof(SorterOrder).ToGType();
            Assert.That(gtype.Name, Is.EqualTo("GtkSorterOrder"));
        }

        [Test]
        public void SorterChangeGType()
        {
            var gtype = typeof(SorterChange).ToGType();
            Assert.That(gtype.Name, Is.EqualTo("GtkSorterChange"));
        }

        [Test]
        public void TestMultiSorter()
        {
            using var length = new CustomSorter(
                (a, b) => ((StringObject)a).String.Length - ((StringObject)b).String.Length
            );
            using var alphabet = new CustomSorter(
                (a, b) => string.CompareOrdinal(((StringObject)a).String, ((StringObject)b).String)
            );
            using var sorter = new MultiSorter();
            sorter.Append(length);
            sorter.Append(alphabet);
            using var strings = new StringList(["bb", "b", "aa", "a"]);
            using var sorted = new SortListModel(strings, sorter);
            string GetItems() =>
                string.Join(
                    " ",
                    Enumerable
                        .Range(0, (int)sorted.NItems)
                        .Select(x => ((StringObject)sorted.GetItem((uint)x)!).String)
                );
            Assert.That(GetItems(), Is.EqualTo("a b aa bb"));
            sorter.Remove(0);
            Assert.That(sorter.NItems, Is.EqualTo(1));
            Assert.That(GetItems(), Is.EqualTo("a aa b bb"));
        }
    }
}
