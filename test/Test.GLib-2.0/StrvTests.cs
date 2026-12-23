// SPDX-License-Identifier: MIT

using System;
using System.Runtime.CompilerServices;
using GISharp.Lib.GLib;
using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.GLib
{
    public class StrvTests
    {
        static WeakReference owner = null!;

        // (arrays of which only the unowned array is left)
        [MethodImpl(MethodImplOptions.NoInlining)]
        static UnownedZeroTerminatedCPtrArray<Utf8> GetArrayOfStrv()
        {
            var strv = new Strv<Utf8>("one", "two");
            owner = new WeakReference(strv);
            return strv;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static UnownedCPtrArray<Utf8> GetArrayOfPtrArray()
        {
            var array = new PtrArray<Utf8> { new Utf8("one"), new Utf8("two") };
            owner = new WeakReference(array);
            return array;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void Collect()
        {
            for (var i = 0; i < 3; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
        }

        [Test]
        public void TestToStringArray()
        {
            using var strv = new Strv<Utf8>("a", "ü");
            Assert.That(strv.ToStringArray(), Is.EqualTo(new[] { "a", "ü" }));
            UnownedZeroTerminatedCPtrArray<Utf8> array = strv;
            Assert.That(array.ToStringArray(), Is.EqualTo(new[] { "a", "ü" }));
            // (NULL)
            Assert.That(default(UnownedZeroTerminatedCPtrArray<Utf8>).ToStringArray(), Is.Empty);
        }

        [Test]
        public void TestUnownedArrayKeepsItsOwner()
        {
            // (else a temporary Strv can be finalized while its strings are used)
            var array = GetArrayOfStrv();
            Collect();
            Assert.That(owner.IsAlive, Is.True);
            var strings = new System.Collections.Generic.List<string>();
            foreach (var s in array)
            {
                strings.Add(s.ToString());
            }
            Assert.That(strings, Is.EqualTo(new[] { "one", "two" }));
            GC.KeepAlive(array.Owner);
        }

        [Test]
        public void TestUnownedArrayWithLengthKeepsItsOwner()
        {
            var array = GetArrayOfStrv().ToUnownedCPtrArray();
            Collect();
            Assert.That(owner.IsAlive, Is.True);
            Assert.That(array[1].ToString(), Is.EqualTo("two"));
            GC.KeepAlive(array.Owner);

            var ptrArray = GetArrayOfPtrArray();
            Collect();
            Assert.That(owner.IsAlive, Is.True);
            Assert.That(ptrArray[1].ToString(), Is.EqualTo("two"));
            GC.KeepAlive(ptrArray.Owner);
        }
    }
}
