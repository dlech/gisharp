// SPDX-License-Identifier: MIT

using System;
using System.Runtime.CompilerServices;
using GISharp.Lib.Gio;
using GISharp.Lib.GLib;
using GISharp.Lib.GObject;
using GISharp.Lib.Gtk;
using NUnit.Framework;
using ListStore = GISharp.Lib.Gio.ListStore;

namespace GISharp.Test.Gtk
{
    public class ListViewTests
    {
        [SetUp]
        public void SetUp() => GtkDisplay.InitOrIgnore();

        // (Adjustments as items: any object is one)
        static ListStore NewStore(int count)
        {
            var store = new ListStore(typeof(Adjustment).ToGType());
            for (var i = 0; i < count; i++)
            {
                store.Append(new Adjustment(i, 0, 100, 1, 1, 1));
            }
            return store;
        }

        [Test]
        public void TestSingleSelection()
        {
            using var store = NewStore(3);
            using var selection = new SingleSelection(store);
            Assert.That(selection.Model, Is.SameAs(store));
            Assert.That(selection.NItems, Is.EqualTo(3));
            Assert.That(selection.Selected, Is.Zero);
            var changes = new System.Collections.Generic.List<(uint, uint)>();
            selection.SelectionChangedSignal += (model, position, nItems) =>
            {
                Assert.That(model, Is.SameAs(selection));
                changes.Add((position, nItems));
            };
            selection.Selected = 2;
            Assert.That(selection.SelectedItem, Is.SameAs(store.GetItem(2)));
            Assert.That(changes, Is.EqualTo(new[] { (0u, 3u) }));
            Assert.That(selection.IsSelected(2), Is.True);
        }

        [Test]
        public void TestMultiSelection()
        {
            using var store = NewStore(5);
            using var selection = new MultiSelection(store);
            Assert.That(selection.SelectRange(1, 3, true), Is.True);
            Assert.That(selection.UnselectItem(2), Is.True);
            using var selected = selection.GetSelection();
            Assert.That(selected.Size, Is.EqualTo(2));
            Assert.That((selected.GetNth(0), selected.GetNth(1)), Is.EqualTo((1u, 3u)));
            Assert.That((selected.Minimum, selected.Maximum), Is.EqualTo((1u, 3u)));
        }

        [Test]
        public void TestNoSelection()
        {
            using var store = NewStore(2);
            using var selection = new NoSelection(store);
            Assert.That(selection.SelectItem(0, true), Is.False);
            Assert.That(selection.IsSelected(0), Is.False);
            Assert.That(selection.GetItem(1), Is.SameAs(store.GetItem(1)));
        }

        // (Copy() is a new set, not a reference to this one)
        [Test]
        public void TestBitsetCopy()
        {
            using var set = new Bitset(2, 3);
            using var copy = set.Copy();
            Assert.That(copy.Equals(set), Is.True);
            copy.Remove(3);
            Assert.That((set.Size, copy.Size), Is.EqualTo((3ul, 2ul)));
            Assert.That(set.Contains(3), Is.True);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference[] MakeView(ListStore store)
        {
            var factory = new SignalListItemFactory();
            var selection = new SingleSelection(store);
            var view = new ListView(selection, factory);
            Assert.That(view.Model, Is.SameAs(selection));
            Assert.That(view.Factory, Is.SameAs(factory));
            Assert.That(view.Orientation, Is.EqualTo(Orientation.Vertical));
            return [new(view), new(selection), new(factory)];
        }

        // (the constructors of the view and of the selection take the
        // references that they are given, of new ones: none is leaked)
        [Test]
        public void TestLifetime()
        {
            using var store = NewStore(2);
            var made = MakeView(store);
            for (var i = 0; i < 10; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                while (MainContext.Default.Iteration(false)) { }
            }
            Assert.That(made, Has.All.Property(nameof(WeakReference.IsAlive)).False);
            Assert.That(store.NItems, Is.EqualTo(2));
            Assert.That(((Adjustment)store.GetItem(1)!).Value, Is.EqualTo(1));
        }
    }
}
