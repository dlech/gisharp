// SPDX-License-Identifier: MIT

using System;
using System.Runtime.InteropServices;
using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.Runtime
{
    public unsafe class CArrayTests
    {
        // (struct mallinfo2 of glibc)
        [StructLayout(LayoutKind.Sequential)]
        struct MallInfo
        {
            public nuint Arena;
            public nuint OrdBlks;
            public nuint SmBlks;
            public nuint HBlks;
            public nuint HBlkHd;
            public nuint USmBlks;
            public nuint FSmBlks;
            public nuint UOrdBlks;
            public nuint FOrdBlks;
            public nuint KeepCost;
        }

        [DllImport("libc.so.6", CallingConvention = CallingConvention.Cdecl)]
        static extern MallInfo mallinfo2();

        static ZeroTerminatedCArray<int> NewArray(int length)
        {
            var data = (int*)GMarshal.Alloc0((length + 1) * sizeof(int));
            for (var i = 0; i < length; i++)
            {
                data[i] = i + 1;
            }
            return new ZeroTerminatedCArray<int>((IntPtr)data, length, Transfer.Full);
        }

        [Test]
        public void TestZeroTerminatedArrayIsFreed([Values] bool isDisposed)
        {
            nuint before;
            try
            {
                before = mallinfo2().UOrdBlks;
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
            {
                Assert.Ignore("needs mallinfo2() of glibc");
                return;
            }
            // (40 MB)
            for (var i = 0; i < 1000; i++)
            {
                var array = NewArray(10000);
                if (isDisposed)
                {
                    array.Dispose();
                }
            }
            GC.Collect();
            GC.WaitForPendingFinalizers();
            Assert.That((long)mallinfo2().UOrdBlks - (long)before, Is.LessThan(20_000_000));
        }

        [Test]
        public void TestEnumerateZeroTerminatedArray()
        {
            using var array = NewArray(3);
            var sum = 0;
            foreach (var item in array)
            {
                sum += item;
            }
            Assert.That(sum, Is.EqualTo(6));
        }

        [Test]
        public void TestDisposeWhileEnumeratingZeroTerminatedArray()
        {
            // (a ref struct, so not in lambdas)
            var array = NewArray(3);
            var enumerator = array.GetEnumerator();
            Assert.That(enumerator.MoveNext(), Is.True);
            array.Dispose();
            var thrown = 0;
            try
            {
                _ = enumerator.Current;
            }
            catch (ObjectDisposedException)
            {
                thrown++;
            }
            try
            {
                enumerator.MoveNext();
            }
            catch (ObjectDisposedException)
            {
                thrown++;
            }
            Assert.That(thrown, Is.EqualTo(2));
        }

        [Test]
        public void TestPinDisposedZeroTerminatedArray()
        {
            var array = NewArray(3);
            fixed (int* array_ = array)
            {
                Assert.That(array_[2], Is.EqualTo(3));
            }
            array.Dispose();
            Assert.That(
                () => array.GetPinnableReference(),
                Throws.TypeOf<ObjectDisposedException>()
            );
        }
    }
}
