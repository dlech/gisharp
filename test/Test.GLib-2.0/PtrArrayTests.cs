// SPDX-License-Identifier: MIT
// Copyright (c) 2015-2021 David Lechner <david@lechnology.com>

using System;
using System.Runtime.InteropServices;
using GISharp.Lib.GLib;
using GISharp.Lib.GObject;
using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.GLib
{
    public class PtrArrayTests : IListTests<PtrArray<OpaqueInt>, OpaqueInt>
    {
        public PtrArrayTests()
            : base(GetItemAt, 0, 1, 2, 3, 4) { }

        // (the factories of closed generic containers, by their static
        // constructors, and of the hand-written types, by their module
        // initializers: not by reflection)
        [NUnit.Framework.Test]
        public void TestFactories()
        {
            foreach (
                var type in new[]
                {
                    // (the closed generic containers that a binding names)
                    typeof(Strv<Utf8>),
                    typeof(Strv<ByteString>),
                    typeof(WeakList<ParamSpec>),
                    typeof(Variant),
                    typeof(DBusObjectPath),
                    typeof(DBusSignature),
                    // (generated, without a GType)
                    typeof(OptionContext),
                    typeof(VariantIter),
                }
            )
            {
                Assert.That(Opaque.TryGetFactory(type, out var factory), Is.True, type.ToString());
            }
            Assert.That(Strv.FromStrings(typeof(Strv<Utf8>), ["a", "b"]), Is.TypeOf<Strv<Utf8>>());
        }

        // (of a closed generic container that nothing registers, the error
        // that names the registration, even once one is made: not by its
        // static constructor, which NativeAOT can't promise to run)
        [NUnit.Framework.Test]
        public void TestUnregisteredContainer()
        {
            using var array = new PtrArray<OpaqueInt>();
            Assert.That(
                () => Opaque.GetInstance<PtrArray<OpaqueInt>>(array.UnsafeHandle, Transfer.None),
                Throws
                    .TypeOf<NotSupportedException>()
                    .With.Message.Contains(
                        "Opaque.AddFactory(typeof(GISharp.Lib.GLib.PtrArray<GISharp.Runtime.OpaqueInt>), static (handle, ownership) => new GISharp.Lib.GLib.PtrArray<GISharp.Runtime.OpaqueInt>(handle, ownership))"
                    )
            );
            Assert.That(() => Strv.FromStrings(typeof(Strv<Utf8>), ["a"]), Throws.Nothing);
        }

        static OpaqueInt GetItemAt(PtrArray<OpaqueInt> array, int index)
        {
            var dataPtr = Marshal.ReadIntPtr(array.UnsafeHandle);
            var data = Marshal.ReadIntPtr(dataPtr, IntPtr.Size * index);
            return Opaque.GetInstance<OpaqueInt>(data, Transfer.None);
        }

        [Test]
        public void TestConstructor()
        {
            Assert.That(
                () => new PtrArray<OpaqueInt>(-1),
                Throws.TypeOf<ArgumentOutOfRangeException>()
            );
        }

        [Test]
        public void TestRemoveFast()
        {
            using var a = new PtrArray<OpaqueInt>();
            Assume.That(a.Count, Is.EqualTo(0));

            Assert.That(a.RemoveFast(_(0)), Is.False);
            Assert.That(a.Count, Is.EqualTo(0));

            a.Add(_(1));
            Assume.That(a.Count, Is.EqualTo(1));

            Assert.That(a.RemoveFast(_(0)), Is.False);
            Assert.That(a.Count, Is.EqualTo(1));
            Assert.That(a.RemoveFast(_(1)), Is.True);
            Assert.That(a.Count, Is.EqualTo(0));

            a.Add(_(1));
            a.Add(_(2));
            a.Add(_(3));
            a.Add(_(4));
            Assume.That(a.Count, Is.EqualTo(4));

            Assert.That(a.RemoveFast(_(0)), Is.False);
            Assert.That(a.Count, Is.EqualTo(4));
            Assert.That(a.RemoveFast(_(2)), Is.True);
            Assert.That(a.Count, Is.EqualTo(3));
            Assert.That(GetItemAt(a, 0), Is.EqualTo(_(1)));
            Assert.That(GetItemAt(a, 1), Is.EqualTo(_(4)));
            Assert.That(GetItemAt(a, 2), Is.EqualTo(_(3)));

            a.Dispose();
            Assert.That(() => a.RemoveFast(_(0)), Throws.TypeOf<ObjectDisposedException>());
        }

        [Test]
        public void TestRemoveAtFast()
        {
            using var a = new PtrArray<OpaqueInt> { _(1) };
            Assume.That(a.Count, Is.EqualTo(1));

            a.RemoveAtFast(0);
            Assert.That(a.Count, Is.EqualTo(0));

            a.Add(_(1));
            a.Add(_(2));
            a.Add(_(3));
            a.Add(_(4));
            Assume.That(a.Count, Is.EqualTo(4));

            a.RemoveAtFast(1);
            Assert.That(a.Count, Is.EqualTo(3));
            Assert.That(GetItemAt(a, 0), Is.EqualTo(_(1)));
            Assert.That(GetItemAt(a, 1), Is.EqualTo(_(4)));
            Assert.That(GetItemAt(a, 2), Is.EqualTo(_(3)));

            Assert.That(() => a.RemoveAtFast(-1), Throws.TypeOf<ArgumentOutOfRangeException>());
            Assert.That(() => a.RemoveAtFast(3), Throws.TypeOf<ArgumentOutOfRangeException>());

            a.Dispose();
            Assert.That(() => a.RemoveAtFast(0), Throws.TypeOf<ObjectDisposedException>());
        }

        [Test]
        public void TestRemoveRange()
        {
            using var a = new PtrArray<OpaqueInt> { _(1), _(2), _(3), _(4), _(5), _(6) };
            Assume.That(a.Count, Is.EqualTo(6));

            a.RemoveRange(0, 0);
            Assert.That(a.Count, Is.EqualTo(6));

            a.RemoveRange(1, 2);
            Assert.That(a.Count, Is.EqualTo(4));
            Assert.That(GetItemAt(a, 0), Is.EqualTo(_(1)));
            Assert.That(GetItemAt(a, 1), Is.EqualTo(_(4)));
            Assert.That(GetItemAt(a, 2), Is.EqualTo(_(5)));
            Assert.That(GetItemAt(a, 3), Is.EqualTo(_(6)));

            Assert.That(() => a.RemoveRange(-1, 0), Throws.TypeOf<ArgumentOutOfRangeException>());
            Assert.That(() => a.RemoveRange(0, -1), Throws.TypeOf<ArgumentOutOfRangeException>());
            Assert.That(() => a.RemoveRange(3, 4), Throws.TypeOf<ArgumentException>());

            a.Dispose();
            Assert.That(() => a.RemoveRange(0, 0), Throws.TypeOf<ObjectDisposedException>());
        }

        [Test]
        public void TestSort()
        {
            using var a = new PtrArray<OpaqueInt> { _(3), _(1), _(2) };
            Assume.That(GetItemAt(a, 0), Is.EqualTo(_(3)));
            Assume.That(GetItemAt(a, 1), Is.EqualTo(_(1)));
            Assume.That(GetItemAt(a, 2), Is.EqualTo(_(2)));

            a.Sort((x, y) => x.Value - y.Value);
            Assert.That(GetItemAt(a, 0), Is.EqualTo(_(1)));
            Assert.That(GetItemAt(a, 1), Is.EqualTo(_(2)));
            Assert.That(GetItemAt(a, 2), Is.EqualTo(_(3)));

            a.Dispose();
            Assert.That(() => a.Sort((x, y) => 0), Throws.TypeOf<ObjectDisposedException>());
        }

        [Test]
        public void TestSetSize()
        {
            using var a = new PtrArray<OpaqueInt>();
            Assume.That(a.Count, Is.EqualTo(0));

            a.SetSize(5);
            Assert.That(a.Count, Is.EqualTo(5));

            a.Dispose();
            Assert.That(() => a.SetSize(0), Throws.TypeOf<ObjectDisposedException>());
        }

        [Test]
        public void TestGType()
        {
            var gtype = typeof(PtrArray<OpaqueInt>).ToGType();
            Assert.That(gtype, Is.Not.EqualTo(GType.Invalid));
            Assert.That(gtype.Name, Is.EqualTo("GPtrArray"));
        }

        static OpaqueInt _(int value)
        {
            return new OpaqueInt(value);
        }

        [Test]
        public void TestSubclassElements()
        {
            // Filename uses the copy and free functions of ByteString
            using var array = new PtrArray<Filename>();
            array.Add("a");
            Assert.That(array[0].ToString(), Is.EqualTo("a"));
        }

        static readonly System.Action<PtrArray<Utf8>>[] changes =
        [
            x => x.Clear(),
            x => x.RemoveAt(1),
            x =>
            {
                for (var i = 0; i < 100; i++)
                {
                    x.Add(new Utf8("more"));
                }
            },
        ];

        [Test]
        public void TestChangeWhileEnumeratingUnownedArray([Range(0, 2)] int change)
        {
            // (a ref struct, so not in lambdas)
            using var array = new PtrArray<Utf8> { new Utf8("one"), new Utf8("two") };
            UnownedCPtrArray<Utf8> unowned = array;
            var enumerator = unowned.GetEnumerator();
            Assert.That(enumerator.MoveNext(), Is.True);
            changes[change](array);
            var thrown = 0;
            try
            {
                unowned[0].ToString();
            }
            catch (System.InvalidOperationException)
            {
                thrown++;
            }
            try
            {
                enumerator.MoveNext();
            }
            catch (System.InvalidOperationException)
            {
                thrown++;
            }
            Assert.That(thrown, Is.EqualTo(2));
        }

        [Test]
        public void TestReplaceWhileEnumeratingUnownedArray()
        {
            // (with room for one more: the setter adds the new item first)
            using var array = new PtrArray<Utf8>(10) { new Utf8("one"), new Utf8("two") };
            var seen = new System.Collections.Generic.List<string>();
            foreach (var item in (UnownedCPtrArray<Utf8>)array)
            {
                seen.Add(item.ToString());
                array[1] = new Utf8("three");
            }
            Assert.That(seen, Is.EqualTo(new[] { "one", "three" }));
        }

        [Test]
        public void TestPassUnownedArrayOfChangedArray()
        {
            // (a ref struct, so not in lambdas)
            var array = new PtrArray<Utf8> { new Utf8("one"), new Utf8("two") };
            UnownedCPtrArray<Utf8> unowned = array;
            using (var variant = new Variant(unowned))
            {
                Assert.That(variant.IsContainer);
            }
            var thrown = new System.Collections.Generic.List<System.Type>();
            void Try(UnownedCPtrArray<Utf8> unowned)
            {
                try
                {
                    using var variant = new Variant(unowned);
                }
                catch (System.InvalidOperationException ex)
                {
                    thrown.Add(ex.GetType());
                }
            }
            array.Clear();
            Try(unowned);
            array.Dispose();
            Try(unowned);
            Assert.That(
                thrown,
                Is.EqualTo(
                    new[]
                    {
                        typeof(System.InvalidOperationException),
                        typeof(System.ObjectDisposedException),
                    }
                )
            );
        }
    }
}
