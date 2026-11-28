// SPDX-License-Identifier: MIT
// Copyright (c) 2019-2021 David Lechner <david@lechnology.com>

using System;
using System.Linq;
using System.Runtime.CompilerServices;
using GISharp.Lib.GLib;
using NUnit.Framework;

namespace GISharp.Test.GLib
{
    public class VariantTypeTests
    {
        [Test]
        public void TestIsMaybe()
        {
            using (var vt = VariantType.Int32)
            {
                Assert.That(vt.IsMaybe, Is.False);
            }

            using (var vt = VariantType.Maybe)
            {
                Assert.That(vt.IsMaybe, Is.True);
            }
        }

        [Test]
        public void TestIsArray()
        {
            using (var vt = VariantType.Int32)
            {
                Assert.That(vt.IsArray, Is.False);
            }

            using (var vt = VariantType.Array)
            {
                Assert.That(vt.IsArray, Is.True);
            }
        }

        [Test]
        public void TestIsTuple()
        {
            using (var vt = VariantType.Int32)
            {
                Assert.That(vt.IsTuple, Is.False);
            }

            using (var vt = VariantType.Tuple)
            {
                Assert.That(vt.IsTuple, Is.True);
            }
        }

        [Test]
        public void TestIsDictEntry()
        {
            using (var vt = VariantType.Int32)
            {
                Assert.That(vt.IsDictEntry, Is.False);
            }

            using (var vt = VariantType.DictionaryEntry)
            {
                Assert.That(vt.IsDictEntry, Is.True);
            }
        }

        [Test]
        public void TestIsVariant()
        {
            using (var vt = VariantType.Int32)
            {
                Assert.That(vt.IsVariant, Is.False);
            }

            using (var vt = VariantType.Variant)
            {
                Assert.That(vt.IsVariant, Is.True);
            }
        }

        [Test]
        public void TestEqual()
        {
            using var a = VariantType.Int32;
            using var b = new VariantType("i");
            Assert.That(a, Is.EqualTo(b));
            Assert.That(a == b, Is.True);
            Assert.That(a != b, Is.False);
        }

        [Test]
        public void TestIsSubtypeOf()
        {
            using var array = VariantType.Array;
            using var stringArray = VariantType.StringArray;
            Assert.That(stringArray.IsSubtypeOf(array), Is.True);
            Assert.That(array.IsSubtypeOf(stringArray), Is.False);
        }

        [Test]
        public void TestNewMaybe()
        {
            using var element = VariantType.String;
            using var vt = VariantType.NewMaybe(element);
            Assert.That(vt.ToString(), Is.EqualTo("ms"));
        }

        [Test]
        public void TestNewArray()
        {
            using var element = VariantType.String;
            using var vt = VariantType.NewArray(element);
            Assert.That(vt.ToString(), Is.EqualTo("as"));
        }

        [Test]
        public void TestNewTuple()
        {
            using var a = VariantType.String;
            using var b = VariantType.Variant;
            using var vt = VariantType.NewTuple(a, b);
            Assert.That(vt.ToString(), Is.EqualTo("(sv)"));
        }

        [Test]
        public void TestNewDictEntry()
        {
            using var key = VariantType.String;
            using var value = VariantType.Variant;
            using var vt = VariantType.NewDictEntry(key, value);
            Assert.That(vt.ToString(), Is.EqualTo("{sv}"));
        }

        [Test]
        public void TestElement()
        {
            using (var vt = VariantType.Int32)
            {
                Assert.That(() => vt.Element, Throws.InvalidOperationException);
            }

            using (var any = VariantType.Any)
            using (var vt = VariantType.Array)
            using (var element = vt.Element)
            {
                Assert.That(element, Is.EqualTo(any));
            }

            using (var any = VariantType.Any)
            using (var vt = VariantType.Maybe)
            using (var element = vt.Element)
            {
                Assert.That(element, Is.EqualTo(any));
            }
        }

        [Test]
        public void TestNItems()
        {
            using (var vt = VariantType.Int32)
            {
                Assert.That(() => vt.ItemCount, Throws.InvalidOperationException);
            }

            using (var vt = VariantType.Tuple)
            {
                Assert.That(() => vt.ItemCount, Throws.InvalidOperationException);
            }

            using (var vt = VariantType.Unit)
            {
                Assert.That(vt.ItemCount, Is.Zero);
            }

            using (var basic = VariantType.Basic)
            using (var any = VariantType.Any)
            using (var vt = VariantType.DictionaryEntry)
            {
                Assert.That(vt.ItemCount, Is.EqualTo(2));
            }
        }

        [Test]
        public void TestFirstNext()
        {
            using (var vt = VariantType.Int32)
            {
                Assert.That(() => vt.Items.Any(), Throws.InvalidOperationException);
            }

            using (var vt = VariantType.Tuple)
            {
                Assert.That(() => vt.Items.Any(), Throws.InvalidOperationException);
            }

            using (var vt = VariantType.Unit)
            {
                Assert.That(vt.Items.Count(), Is.Zero);
            }

            using (var basic = VariantType.Basic)
            using (var any = VariantType.Any)
            using (var vt = VariantType.DictionaryEntry)
            {
                var items = vt.Items.ToArray();
                Assert.That(items.Length, Is.EqualTo(2));
                Assert.That(items[0], Is.EqualTo(basic));
                Assert.That(items[1], Is.EqualTo(any));
            }
        }

        [Test]
        public void TestKey()
        {
            using (var vt = VariantType.Int32)
            {
                Assert.That(() => vt.Key, Throws.InvalidOperationException);
            }

            using (var basic = VariantType.Basic)
            using (var vt = VariantType.DictionaryEntry)
            {
                Assert.That(vt.Key, Is.EqualTo(basic));
            }
        }

        [Test]
        public void TestValue()
        {
            using (var vt = VariantType.Int32)
            {
                Assert.That(() => vt.Value, Throws.InvalidOperationException);
            }

            using (var any = VariantType.Any)
            using (var vt = VariantType.DictionaryEntry)
            {
                Assert.That(vt.Value, Is.EqualTo(any));
            }
        }

        [Test]
        public void TestNullString()
        {
            // a string that may not be null
            Assert.That(
                () => VariantType.StringIsValid(null!),
                Throws.ArgumentNullException.With.Property("ParamName").EqualTo("typeString")
            );
        }

        [Test]
        public void TestTryStringScan()
        {
            Assert.That(Scan("(ii)rest"), Is.EqualTo((true, "rest")));
            Assert.That(Scan("(ii"), Is.EqualTo((false, (string?)null)));

            // endptr points into the scanned string, so nothing may free it
            // (this crashed when the finalizer of endptr freed it)
            GC.Collect();
            GC.WaitForPendingFinalizers();

            [MethodImpl(MethodImplOptions.NoInlining)]
            static (bool, string?) Scan(string str)
            {
                var ok = VariantType.TryStringScan(str, null, out var endptr);
                return (ok, ok ? (string?)endptr : null);
            }
        }
    }
}
