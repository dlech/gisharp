// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.Runtime
{
    public unsafe class CPtrArrayTests
    {
        [DllImport("glib-2.0", CallingConvention = CallingConvention.Cdecl)]
        static extern IntPtr g_strsplit(byte* str, byte* delimiter, int maxTokens);

        [DllImport("glib-2.0", CallingConvention = CallingConvention.Cdecl)]
        static extern IntPtr* g_malloc0(nuint size);

        [DllImport("glib-2.0", CallingConvention = CallingConvention.Cdecl)]
        static extern void g_free(IntPtr mem);

        // elements that record when they are freed instead of freeing anything
        class Counted : Opaque
        {
            public static readonly List<IntPtr> Freed = new();

            protected Counted(IntPtr handle, Transfer ownership)
                : base(handle, ownership) { }

            [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
            static void FreeElement(IntPtr element) => Freed.Add(element);

            public static unsafe void Register() =>
                GMarshal.AddElementFunctions(typeof(Counted), null, &FreeElement);
        }

        // inherits the free function of the base class
        sealed class DerivedCounted : Counted
        {
            DerivedCounted(IntPtr handle, Transfer ownership)
                : base(handle, ownership) { }
        }

        // no free function anywhere in the type hierarchy
        sealed class NotFreeable : Opaque
        {
            NotFreeable(IntPtr handle, Transfer ownership)
                : base(handle, ownership) { }
        }

        static IntPtr NewArray(params IntPtr[] elements)
        {
            var array = g_malloc0((nuint)(elements.Length * IntPtr.Size));
            for (var i = 0; i < elements.Length; i++)
            {
                array[i] = elements[i];
            }
            return (IntPtr)array;
        }

        [OneTimeSetUp]
        public void RegisterElementFunctions() => Counted.Register();

        [SetUp]
        public void SetUp()
        {
            Counted.Freed.Clear();
        }

        static IntPtr Split(string str)
        {
            fixed (byte* str_ = System.Text.Encoding.UTF8.GetBytes(str + "\0"))
            fixed (byte* delimiter_ = " \0"u8)
            {
                return g_strsplit(str_, delimiter_, 0);
            }
        }

        [Test]
        public void TestOwnedArrayOfStrings()
        {
            // a GStrv (array and strings owned by the caller), like the
            // arguments from GApplicationCommandLine
            using var array = new CPtrArray<Filename>(Split("a b c"), 3, Transfer.Full);
            Assert.That(array.Length, Is.EqualTo(3));
            Assert.That(array[1].ToString(), Is.EqualTo("b"));
            // Dispose() frees the strings too (run under valgrind/ASan to see
            // that nothing leaks; this checks that it doesn't crash)
        }

        [Test]
        public void TestDisposeFreesEachElementOnce()
        {
            var array = new CPtrArray<DerivedCounted>(
                NewArray(0x10, IntPtr.Zero, 0x20),
                3,
                Transfer.Full
            );
            array.Dispose();
            // the free function of the base class, skipping null elements
            Assert.That(Counted.Freed, Is.EqualTo(new IntPtr[] { 0x10, 0x20 }));

            array.Dispose();
            Assert.That(Counted.Freed, Has.Count.EqualTo(2));
        }

        [Test]
        public void TestTakeDataDoesNotFreeElements()
        {
            var array = new CPtrArray<Counted>(NewArray(0x10, 0x20), 2, Transfer.Full);
            var (handle, length) = array.TakeData();
            array.Dispose();
            Assert.That(Counted.Freed, Is.Empty);
            Assert.That(length, Is.EqualTo(2));
            g_free(handle);
        }

        [Test]
        public void TestOwnedArrayRequiresFreeFunction()
        {
            Assert.That(
                () => new CPtrArray<NotFreeable>(IntPtr.Zero, 0, Transfer.Full),
                Throws.TypeOf<NotSupportedException>()
            );
            // interfaces have no free function either
            Assert.That(
                () => new CPtrArray<IOpaque>(IntPtr.Zero, 0, Transfer.Full),
                Throws.TypeOf<NotSupportedException>()
            );
        }

        [Test]
        public void TestArrayMustOwnElements()
        {
            Assert.That(
                () => new CPtrArray<Counted>(IntPtr.Zero, 0, Transfer.Container),
                Throws.TypeOf<NotSupportedException>()
            );
            Assert.That(
                () => new CPtrArray<Counted>(IntPtr.Zero, 0, Transfer.None),
                Throws.TypeOf<NotSupportedException>()
            );
        }
    }
}
