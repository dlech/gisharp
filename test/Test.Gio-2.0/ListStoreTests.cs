// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using GISharp.Lib.Gio;
using GISharp.Lib.GObject;
using GISharp.Runtime;
using NUnit.Framework;
using Object = GISharp.Lib.GObject.Object;

namespace GISharp.Test.Gio
{
    [GType("TestListStoreItem")]
    sealed partial class ListStoreItem : Object
    {
        [GProperty("name")]
        [DefaultValue("")]
        public partial string Name { get; set; }
    }

    public class ListStoreTests
    {
        static ListStore NewStore(params string[] names)
        {
            var store = new ListStore(typeof(ListStoreItem).ToGType());
            foreach (var name in names)
            {
                store.Append(new ListStoreItem(new() { Name = name }));
            }
            return store;
        }

        static string Names(ListStore store) =>
            string.Join(
                " ",
                Enumerable
                    .Range(0, (int)store.NItems)
                    .Select(i => ((ListStoreItem)store.GetItem((uint)i)!).Name)
            );

        [Test]
        public void TestItems()
        {
            using var store = NewStore("a", "b");
            Assert.That(store.ItemType, Is.EqualTo(typeof(ListStoreItem).ToGType()));
            var item = new ListStoreItem(new() { Name = "c" });
            store.Insert(1, item);
            Assert.That(Names(store), Is.EqualTo("a c b"));
            Assert.That(store.GetItem(1), Is.SameAs(item));
            Assert.That(store.GetItem(3), Is.Null);
            Assert.That(store.TryFind(item, out var position), Is.True);
            Assert.That(position, Is.EqualTo(1));
            store.Remove(0);
            Assert.That(Names(store), Is.EqualTo("c b"));
            store.RemoveAll();
            Assert.That(store.NItems, Is.Zero);
        }

        [Test]
        public void TestItemsChanged()
        {
            using var store = NewStore("a", "b", "c");
            var changes = new List<(uint, uint, uint)>();
            store.ItemsChangedSignal += (model, position, removed, added) =>
            {
                Assert.That(model, Is.SameAs(store));
                changes.Add((position, removed, added));
            };
            store.Splice(
                1,
                2,
                new ListStoreItem(new() { Name = "x" }),
                new ListStoreItem(new() { Name = "y" }),
                new ListStoreItem(new() { Name = "z" })
            );
            Assert.That(Names(store), Is.EqualTo("a x y z"));
            store.Splice(0, 1);
            Assert.That(Names(store), Is.EqualTo("x y z"));
            // (an array of the class)
            ListStoreItem[] more = [new(new() { Name = "w" })];
            store.Splice(0, 0, more);
            Assert.That(Names(store), Is.EqualTo("w x y z"));
            Assert.That(changes, Is.EqualTo(new[] { (1u, 2u, 3u), (0u, 1u, 0u), (0u, 0u, 1u) }));
        }

        [Test]
        public void TestSort()
        {
            using var store = NewStore("b", "c", "a");
            store.Sort<ListStoreItem>((a, b) => string.CompareOrdinal(a.Name, b.Name));
            Assert.That(Names(store), Is.EqualTo("a b c"));
            var position = store.InsertSorted(new ListStoreItem(new() { Name = "bb" }), (a, b) =>
                string.CompareOrdinal(a.Name, b.Name)
            );
            Assert.That(position, Is.EqualTo(2));
            Assert.That(Names(store), Is.EqualTo("a b bb c"));
            Assert.Throws<ArgumentNullException>(() => store.Sort<ListStoreItem>(null!));
            Assert.Throws<ArgumentNullException>(() =>
                store.InsertSorted((ListStoreItem)store.GetItem(0)!, null!)
            );
        }

        // (items that are equal by the comparison: in the order in which
        // they came)
        [Test]
        public void TestSortOfEqualItems()
        {
            using var store = NewStore("b1", "a1", "b2", "a2", "a3");
            static int Compare(ListStoreItem a, ListStoreItem b) => a.Name[0] - b.Name[0];
            var changes = new List<(uint, uint, uint)>();
            store.ItemsChangedSignal += (_, position, removed, added) =>
                changes.Add((position, removed, added));
            store.Sort<ListStoreItem>(Compare);
            Assert.That(Names(store), Is.EqualTo("a1 a2 a3 b1 b2"));
            foreach (var (name, position) in new[] { ("a4", 3u), ("c1", 6u), ("01", 0u) })
            {
                var item = new ListStoreItem(new() { Name = name });
                Assert.That(store.InsertSorted(item, Compare), Is.EqualTo(position));
            }
            Assert.That(Names(store), Is.EqualTo("01 a1 a2 a3 a4 b1 b2 c1"));
            Assert.That(
                changes,
                Is.EqualTo(new[] { (0u, 5u, 5u), (3u, 0u, 1u), (6u, 0u, 1u), (0u, 0u, 1u) })
            );
        }

        // (as GLib, and not an exception, whatever the comparison returns)
        [Test]
        public void TestSortOfManyItems()
        {
            var random = new Random(1);
            var names = Enumerable.Range(0, 200).Select(_ => $"{random.Next(50):00}").ToArray();
            using var store = NewStore(names);
            store.Sort<ListStoreItem>((a, b) => string.CompareOrdinal(a.Name, b.Name));
            Assert.That(
                Names(store),
                Is.EqualTo(string.Join(" ", names.Order(StringComparer.Ordinal)))
            );
            store.Sort<ListStoreItem>((a, b) => 1);
            store.Sort<ListStoreItem>((a, b) => random.Next(-1, 2));
            Assert.That(Names(store).Split(' '), Is.EquivalentTo(names));
        }

        [Test]
        public void TestComparisonThatChangesStore()
        {
            using var store = NewStore("a", "b", "c");
            int Compare(ListStoreItem a, ListStoreItem b)
            {
                store.Remove(0);
                return 0;
            }
            Assert.That(
                () => store.Sort<ListStoreItem>(Compare),
                Throws.InvalidOperationException.With.Message.Contains("changed the store")
            );
            using var more = NewStore("a", "b", "c");
            using var item = new ListStoreItem(new() { Name = "d" });
            Assert.That(() => more.InsertSorted(item, (a, b) =>
                    {
                        more.RemoveAll();
                        return -1;
                    }), Throws.InvalidOperationException.With.Message.Contains("changed the store"));
        }

        sealed class ComparisonException : Exception { }

        // (the caller gets the exception, and no other handler of the store)
        [Test]
        public void TestComparisonThatThrows()
        {
            using var store = NewStore("e", "d", "c", "b", "a");
            var changes = 0;
            store.ItemsChangedSignal += (_, _, _, _) => changes++;
            var calls = 0;
            int Compare(ListStoreItem a, ListStoreItem b) =>
                ++calls == 2
                    ? throw new ComparisonException()
                    : string.CompareOrdinal(b.Name, a.Name);
            Assert.Throws<ComparisonException>(() => store.Sort<ListStoreItem>(Compare));
            calls = 0;
            using var item = new ListStoreItem(new() { Name = "cc" });
            Assert.Throws<ComparisonException>(() => store.InsertSorted(item, Compare));
            Assert.That(Names(store), Is.EqualTo("e d c b a"));
            Assert.That(changes, Is.Zero);
        }

        // (GLib logs a critical of each, and changes nothing)
        [Test]
        public void TestWrongArguments()
        {
            Assert.Throws<ArgumentException>(() => new ListStore(GType.String));
            using var store = NewStore("a", "b");
            using var other = new SimpleAction("other", null);
            var ex = Assert.Throws<ArgumentException>(() => store.Append(other));
            Assert.That(
                ex!.Message,
                Does.StartWith(
                    "The items of this ListStore are of type 'TestListStoreItem', not 'GSimpleAction'"
                )
            );
            Assert.Throws<ArgumentException>(() => store.Insert(0, other));
            Assert.Throws<ArgumentException>(() => store.InsertSorted<Object>(other, (a, b) => 0));
            using var item = new ListStoreItem();
            Assert.Throws<ArgumentException>(() => store.Splice(0, 0, item, other));
            Assert.Throws<ArgumentNullException>(() => store.Splice(0, 0, item, null!));
            Assert.Throws<ArgumentNullException>(() => store.TryFind(null!, out _));
            Assert.Throws<ArgumentOutOfRangeException>(() => store.Insert(3, item));
            Assert.Throws<ArgumentOutOfRangeException>(() => store.Remove(2));
            Assert.Throws<ArgumentOutOfRangeException>(() => store.Splice(3, 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => store.Splice(1, 2));
            Assert.Throws<ArgumentOutOfRangeException>(() => store.Splice(1, uint.MaxValue));
            Assert.That(Names(store), Is.EqualTo("a b"));
        }

        [System.Runtime.CompilerServices.MethodImpl(
            System.Runtime.CompilerServices.MethodImplOptions.NoInlining
        )]
        static WeakReference AddItem(ListStore store)
        {
            var item = new ListStoreItem(new() { Name = "kept" });
            store.Splice(0, 0, item);
            return new(item);
        }

        // (the store keeps its items, and only while they are in it)
        [Test]
        public void TestItemLifetime()
        {
            using var store = NewStore();
            var item = AddItem(store);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            Assert.That(item.IsAlive, Is.True);
            Assert.That(Names(store), Is.EqualTo("kept"));
            store.Remove(0);
            for (var i = 0; i < 5 && item.IsAlive; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
            Assert.That(item.IsAlive, Is.False);
        }
    }
}
