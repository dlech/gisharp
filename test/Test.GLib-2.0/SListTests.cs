// SPDX-License-Identifier: MIT
// Copyright (c) 2015-2021 David Lechner <david@lechnology.com>

using System;
using System.Linq;
using GISharp.Lib.GLib;
using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.GLib
{
    public class SListTests
    {
        [Test]
        public void TestConstructor()
        {
            using var list = new WeakSList<OpaqueInt>();
            Assert.That(list, Is.Not.Null);
        }

        [Test]
        public void TestAppend()
        {
            using var list = new WeakSList<OpaqueInt?>();
            Assume.That(list.Length, Is.EqualTo(0));
            list.Append(null);
            Assert.That(list.Length, Is.EqualTo(1));
        }

        [Test]
        public void TestPrepend()
        {
            using var list = new WeakSList<OpaqueInt?>();
            Assume.That(list.Length, Is.EqualTo(0));
            list.Prepend(null);
            Assert.That(list.Length, Is.EqualTo(1));
        }

        [Test]
        public void TestInsert()
        {
            using var list = new WeakSList<OpaqueInt?>();
            Assume.That(list.Length, Is.EqualTo(0));
            list.Insert(null, 0);
            Assert.That(list.Length, Is.EqualTo(1));
        }

        [Test]
        public void TestInsertBefore()
        {
            using var list = new WeakSList<OpaqueInt?>();
            Assume.That(list.Length, Is.EqualTo(0));
            list.InsertBefore(null, null);
            Assert.That(list.Length, Is.EqualTo(1));
        }

        [Test]
        public void TestInsertSorted()
        {
            static int compareFunc(OpaqueInt a, OpaqueInt b) => a.Value.CompareTo(b.Value);
            using var list = new WeakSList<OpaqueInt>();
            Assume.That(list.Length, Is.EqualTo(0));
            list.InsertSorted(new OpaqueInt(1), compareFunc);
            Assert.That(list.Length, Is.EqualTo(1));

            // check that it actually sorts items
            list.InsertSorted(new OpaqueInt(3), compareFunc);
            list.InsertSorted(new OpaqueInt(2), compareFunc);
            Assert.That(list.Length, Is.EqualTo(3));
            Assert.That(list[0].Value, Is.EqualTo(1));
            Assert.That(list[1].Value, Is.EqualTo(2));
            Assert.That(list[2].Value, Is.EqualTo(3));
        }

        [Test]
        public void TestRemove()
        {
            using var list = new WeakSList<OpaqueInt?>();
            list.Append(null);
            Assume.That(list.Length, Is.EqualTo(1));
            list.Remove(null);
            Assert.That(list.Length, Is.EqualTo(0));
        }

        [Test]
        public void TestRemoveAll()
        {
            using var list = new WeakSList<OpaqueInt?>();
            list.Append(null);
            Assume.That(list.Length, Is.EqualTo(1));
            list.RemoveAll(null);
            Assert.That(list.Length, Is.EqualTo(0));
        }

        [Test]
        public void TestCopy()
        {
            using var list = new WeakSList<OpaqueInt?>();
            list.Append(null);
            Assume.That(list.Length, Is.EqualTo(1));
            var newList = list.Copy();
            Assert.That(list.Length, Is.EqualTo(1));
            Assert.That(newList.Length, Is.EqualTo(1));
        }

        [Test]
        public void TestForeach()
        {
            using var list = new WeakSList<OpaqueInt?>();
            list.Append(new OpaqueInt(0));
            list.Append(new OpaqueInt(1));
            list.Append(new OpaqueInt(2));
            var callbackCount = 0;
            list.Foreach(x =>
            {
                Assert.That(x!.Value, Is.EqualTo(callbackCount));
                callbackCount++;
            });
            Assert.That(callbackCount, Is.EqualTo(3));
        }

        [Test]
        public void TestReverse()
        {
            using var list = new WeakSList<OpaqueInt>();
            list.Prepend(new OpaqueInt(1));
            list.Prepend(new OpaqueInt(2));
            Assume.That(list.Length, Is.EqualTo(2));
            Assume.That(list[0].UnsafeHandle, Is.EqualTo((IntPtr)2));
            Assume.That(list[1].UnsafeHandle, Is.EqualTo((IntPtr)1));
            list.Reverse();
            Assert.That(list.Length, Is.EqualTo(2));
            Assume.That(list[0].UnsafeHandle, Is.EqualTo((IntPtr)1));
            Assume.That(list[1].UnsafeHandle, Is.EqualTo((IntPtr)2));
        }

        [Test]
        public void TestSort()
        {
            var compareFuncWasCalled = false;
            int compareFunc(OpaqueInt a, OpaqueInt b)
            {
                compareFuncWasCalled = true;
                return a.UnsafeHandle.ToInt32().CompareTo(b.UnsafeHandle.ToInt32());
            }
            using var list = new WeakSList<OpaqueInt>();
            list.Prepend(new OpaqueInt(1));
            list.Prepend(new OpaqueInt(2));
            Assume.That(list.Length, Is.EqualTo(2));
            Assume.That(list[0].UnsafeHandle, Is.EqualTo((IntPtr)2));
            Assume.That(list[1].UnsafeHandle, Is.EqualTo((IntPtr)1));
            list.Sort(compareFunc);
            Assert.That(compareFuncWasCalled);
            Assert.That(list.Length, Is.EqualTo(2));
            Assume.That(list[0].UnsafeHandle, Is.EqualTo((IntPtr)1));
            Assume.That(list[1].UnsafeHandle, Is.EqualTo((IntPtr)2));
        }

        [Test]
        public void TestConcat()
        {
            using var list1 = new WeakSList<OpaqueInt?>();
            using var list2 = new WeakSList<OpaqueInt?>();
            list1.Append(null);
            Assume.That(list1.Length, Is.EqualTo(1));
            list2.Append(null);
            list2.Append(null);
            Assume.That(list2.Length, Is.EqualTo(2));
            list1.Concat(list2);
            Assert.That(list1.Length, Is.EqualTo(3));
            Assert.That(list2.Length, Is.EqualTo(0));
        }

        [Test]
        public void TestEnumerator()
        {
            // check that callback is called
            using var list = new WeakSList<OpaqueInt>();
            list.Append(new OpaqueInt(1));
            list.Append(new OpaqueInt(2));
            list.Append(new OpaqueInt(3));
            int i = 1;
            foreach (var n in list)
            {
                Assert.That(n.Value, Is.EqualTo(i++));
            }
        }

        [Test]
        public void TestIndex()
        {
            using var list = new WeakSList<OpaqueInt>();
            list.Append(new OpaqueInt(1));
            list.Append(new OpaqueInt(2));
            list.Append(new OpaqueInt(3));
            list.Append(new OpaqueInt(4));
            // check that finding an item returns the index
            var index = list.IndexOf(new OpaqueInt(3));
            Assert.That(index, Is.EqualTo(2));
            // check that not finding an item returns -1
            index = list.IndexOf(new OpaqueInt(5));
            Assert.That(index, Is.EqualTo(-1));
        }

        [Test]
        public void TestStrongConstructor()
        {
            using var list = new SList<Utf8>();
            Assert.That(list.Length, Is.EqualTo(0));
        }

        [Test]
        public void TestStrongListOwnsElements()
        {
            using var s = new Utf8("test");
            using (var list = new SList<Utf8>())
            {
                list.Append(s);
                list.Prepend(s);
                list.Insert(s, 1);
                Assert.That(list.Length, Is.EqualTo(3));
                Assert.That((string)list[0], Is.EqualTo("test"));
            }
            // the list freed its own copies, not the caller's string
            Assert.That((string)s, Is.EqualTo("test"));
        }

        [Test]
        public void TestStrongListRemove()
        {
            using var v = new Variant(1);
            using (var list = new SList<Variant>())
            {
                list.Append(v);
                list.Append(v);
                list.Append(v);
                list.Remove(v);
                Assert.That(list.Length, Is.EqualTo(2));
                list.RemoveAll(v);
                Assert.That(list.Length, Is.EqualTo(0));
            }
            // the list only released the references it owned
            Assert.That((int)v, Is.EqualTo(1));
        }

        [Test]
        public void TestStrongListNull()
        {
            using var list = new SList<OpaqueInt?>();
            list.Append(null);
            Assert.That(list.Length, Is.EqualTo(1));
        }

        [Test]
        public void TestStrongListInsertAndConcat()
        {
            using var v = new Variant(1);
            using (var list = new SList<Variant>())
            {
                list.InsertBefore(null, v);
                list.InsertSorted(v, (a, b) => ((int)a).CompareTo((int)b));
                using (var list2 = new SList<Variant>())
                {
                    list2.Append(v);
                    // moves the elements of list2 to list
                    list.Concat(list2);
                }
                Assert.That(list.Length, Is.EqualTo(3));
            }
            // the lists only released the references they owned
            Assert.That((int)v, Is.EqualTo(1));
        }

        [Test]
        public void TestStrongListOfSubclass()
        {
            // Filename uses the copy and free functions of ByteString
            using var list = new SList<Filename>();
            list.Append("a");
            list.Append("b");
            Assert.That(list.Select(f => f.ToString()), Is.EqualTo(new[] { "a", "b" }));
        }

        [Test]
        public void TestEnumeratorsAreOnlyEqualToThemselves()
        {
            using var v = new Variant(1);
            using var list = new SList<Variant>();
            list.Append(v);
            // both at the same node
            using var e1 = ((System.Collections.Generic.IEnumerable<Variant>)list).GetEnumerator();
            using var e2 = ((System.Collections.Generic.IEnumerable<Variant>)list).GetEnumerator();
            Assert.That(e1.MoveNext() && e2.MoveNext(), Is.True);
            Assert.That(e1, Is.Not.EqualTo(e2));
            Assert.That(e1, Is.EqualTo(e1));
        }

        [Test]
        public void TestHashCodeDoesNotChangeWhenListChanges()
        {
            using var list = new SList<Variant>();
            var hashCode = list.GetHashCode();
            using var v = new Variant(1);
            list.Append(v);
            Assert.That(list.GetHashCode(), Is.EqualTo(hashCode));
            using var other = new SList<Variant>();
            Assert.That(list, Is.Not.EqualTo(other));
        }

        [Test]
        public void TestEnumeratorKeepsList([Values] bool isWeak)
        {
            // (e.g. foreach over the return value of a method)
            [System.Runtime.CompilerServices.MethodImpl(
                System.Runtime.CompilerServices.MethodImplOptions.NoInlining
            )]
            static System.Collections.IEnumerator enumerate(
                bool isWeak,
                out System.WeakReference reference
            )
            {
                SList list = isWeak ? new WeakSList<Variant>() : new SList<Variant>();
                reference = new System.WeakReference(list);
                return ((System.Collections.Generic.IEnumerable<Variant>)list).GetEnumerator();
            }

            var enumerator = enumerate(isWeak, out var reference);
            System.GC.Collect();
            System.GC.WaitForPendingFinalizers();
            Assert.That(reference.IsAlive, Is.True);
            System.GC.KeepAlive(enumerator);
        }

        [Test]
        public void TestDisposeWhileEnumerating([Values] bool isWeak)
        {
            using var one = new Variant(1);
            using var two = new Variant(2);
            SList list;
            if (isWeak)
            {
                var weak = new WeakSList<Variant>();
                weak.Append(one);
                weak.Append(two);
                list = weak;
            }
            else
            {
                var strong = new SList<Variant>();
                strong.Append(one);
                strong.Append(two);
                list = strong;
            }
            var enumerator = ((System.Collections.IEnumerable)list).GetEnumerator();
            Assert.That(enumerator.MoveNext(), Is.True);
            Assert.That(enumerator.Current, Is.EqualTo(one));
            list.Dispose();
            Assert.That(() => enumerator.Current, Throws.TypeOf<System.ObjectDisposedException>());
            Assert.That(enumerator.MoveNext, Throws.TypeOf<System.ObjectDisposedException>());
        }

        [Test]
        public void TestRemoveAllWhileEnumerating()
        {
            // (a list that became empty is not a disposed one)
            using var one = new Variant(1);
            using var two = new Variant(2);
            using var list = new WeakSList<Variant>();
            list.Append(one);
            list.Append(two);
            var count = 0;
            foreach (var item in list)
            {
                list.Remove(item!);
                count++;
            }
            Assert.That(count, Is.EqualTo(2));
            Assert.That(list, Is.Empty);
        }

        [Test]
        public void TestEnumerateWhileDisposing()
        {
            // (e.g. by a callback that freeing an element runs)
            var element = new ElementWithFreeCallback();
            var list = new SList<ElementWithFreeCallback>();
            list.Append(element);
            list.Append(element);
            using var enumerator = (
                (System.Collections.Generic.IEnumerable<ElementWithFreeCallback>)list
            ).GetEnumerator();
            var thrown = 0;
            ElementWithFreeCallback.OnFree = () =>
            {
                try
                {
                    enumerator.MoveNext();
                }
                catch (System.ObjectDisposedException)
                {
                    thrown++;
                }
            };
            try
            {
                list.Dispose();
            }
            finally
            {
                ElementWithFreeCallback.OnFree = null;
            }
            Assert.That(thrown, Is.EqualTo(2));
        }

        static readonly Variant[] items = [new(1), new(2), new(3), new(4)];

        static WeakSList<Variant> NewWeakList(params int[] indexes)
        {
            var list = new WeakSList<Variant>();
            foreach (var i in indexes)
            {
                list.Append(items[i]);
            }
            return list;
        }

        static System.Collections.Generic.IEnumerator<Variant> GetEnumerator(
            System.Collections.Generic.IEnumerable<Variant> list
        ) => list.GetEnumerator();

        static readonly System.Action<WeakSList<Variant>>[] changes =
        [
            // (the next one, another one, the current one and another one)
            x => x.Remove(items[1]),
            x => x.Remove(items[2]),
            x =>
            {
                x.Remove(items[0]);
                x.Remove(items[1]);
            },
            x => x.RemoveAll(items[1]),
            x => x.Reverse(),
            x => x.Sort((a, b) => 0),
            x =>
            {
                using var other = new WeakSList<Variant>();
                other.Concat(x);
            },
            x => new WeakSList<Variant>(x.Take(), Transfer.Container).Dispose(),
        ];

        [Test]
        public void TestChangeWhileEnumerating([Range(0, 7)] int change)
        {
            using var list = NewWeakList(0, 1, 2);
            using var enumerator = GetEnumerator(list);
            Assert.That(enumerator.MoveNext(), Is.True);
            changes[change](list);
            Assert.That(
                () => enumerator.Current,
                Throws.TypeOf<System.InvalidOperationException>()
            );
            Assert.That(enumerator.MoveNext, Throws.TypeOf<System.InvalidOperationException>());
            // (starts again with what is left)
            enumerator.Reset();
            var count = 0;
            while (enumerator.MoveNext())
            {
                count++;
            }
            Assert.That(count, Is.EqualTo(list.Length));
        }

        [Test]
        public void TestRemoveBeforeEnumerating()
        {
            using var list = NewWeakList(0, 1);
            using var enumerator = GetEnumerator(list);
            list.Remove(items[0]);
            Assert.That(enumerator.MoveNext, Throws.TypeOf<System.InvalidOperationException>());
        }

        [Test]
        public void TestRemoveCurrentWhileEnumerating([Values] bool isAll)
        {
            using var list = NewWeakList(0, 1, 2, 3);
            var seen = new System.Collections.Generic.List<Variant>();
            foreach (var item in list)
            {
                seen.Add(item!);
                if (item == items[1] || item == items[3])
                {
                    if (isAll)
                    {
                        list.RemoveAll(item);
                    }
                    else
                    {
                        list.Remove(item);
                    }
                }
            }
            Assert.That(seen, Is.EqualTo(items));
            Assert.That(list, Is.EqualTo(new[] { items[0], items[2] }));
        }

        [Test]
        public void TestRemoveDuplicatesWhileEnumerating()
        {
            // (it removes the next one too)
            using var list = NewWeakList(0, 0, 1);
            using var enumerator = GetEnumerator(list);
            Assert.That(enumerator.MoveNext(), Is.True);
            list.RemoveAll(items[0]);
            Assert.That(enumerator.MoveNext, Throws.TypeOf<System.InvalidOperationException>());
            // (the first of them is not the current one)
            using var list2 = NewWeakList(0, 0, 1);
            using var enumerator2 = GetEnumerator(list2);
            enumerator2.MoveNext();
            enumerator2.MoveNext();
            list2.Remove(items[0]);
            Assert.That(enumerator2.MoveNext, Throws.TypeOf<System.InvalidOperationException>());
        }

        [Test]
        public void TestAddWhileEnumerating()
        {
            using var list = NewWeakList(0, 1);
            using var enumerator = (SListEnumerator<Variant>)GetEnumerator(list);
            enumerator.MoveNext();
            enumerator.MoveNext();
            list.InsertBefore(enumerator, items[2]);
            list.Append(items[3]);
            list.Prepend(items[3]);
            Assert.That(enumerator.Current, Is.EqualTo(items[1]));
            Assert.That(enumerator.MoveNext, Throws.Nothing);
            Assert.That(
                list,
                Is.EqualTo(new[] { items[3], items[0], items[2], items[1], items[3] })
            );
        }

        [Test]
        public void TestInsertBeforeRemovedItem()
        {
            using var list = NewWeakList(0, 1);
            using var enumerator = (SListEnumerator<Variant>)GetEnumerator(list);
            enumerator.MoveNext();
            list.Remove(items[0]);
            Assert.That(
                () => list.InsertBefore(enumerator, items[2]),
                Throws.TypeOf<System.InvalidOperationException>()
            );
        }

        [Test]
        public void TestInsertBeforeItemOfAnotherList()
        {
            using var list = NewWeakList(0, 1);
            using var other = NewWeakList(2);
            using var enumerator = (SListEnumerator<Variant>)GetEnumerator(list);
            enumerator.MoveNext();
            Assert.That(
                () => other.InsertBefore(enumerator, items[3]),
                Throws.ArgumentException.With.Property("ParamName").EqualTo("sibling")
            );
            Assert.That(other, Is.EqualTo(new[] { items[2] }));
        }
    }
}
