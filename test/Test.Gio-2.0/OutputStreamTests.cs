// SPDX-License-Identifier: MIT
// Copyright (c) 2018-2021 David Lechner <david@lechnology.com>

using System;
using System.Buffers;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;
using GISharp.Lib.Gio;
using GISharp.Runtime;
using NUnit.Framework;
using static GISharp.TestHelpers;

namespace GISharp.Test.Gio
{
    public class OutputStreamTests
    {
        [Test]
        public void TestWrite()
        {
            using var stream = TestOutputStream.New();
            var buffer = new byte[10];
            var count = stream.Write(buffer);
            Assert.That(count, Is.EqualTo(10));
        }

        [Test]
        public void TestWriteAll()
        {
            using var stream = TestOutputStream.New();
            var buffer = new byte[10];
            stream.WriteAll(buffer, out var read);
            Assert.That(read, Is.EqualTo(10));
        }

        [Test]
        public void TestWriteAllAsync()
        {
            RunAsyncTest(async () =>
            {
                using var stream = TestOutputStream.New();
                var buffer = new byte[10];
                var count = await stream.WriteAllAsync(buffer);
                Assert.That(count, Is.EqualTo(10));
            });
        }

        [Test]
        public void TestSplice()
        {
            using var instream = TestInputStream.New();
            using var stream = TestOutputStream.New();
            var count = stream.Splice(instream, OutputStreamSpliceFlags.None);
            Assert.That(count, Is.EqualTo(0));
        }

        [Test]
        public void TestFlush()
        {
            using var stream = TestOutputStream.New();
            stream.Flush();
        }

        [Test]
        public void TestClose()
        {
            using var stream = TestOutputStream.New();
            stream.Close();
        }

        [Test]
        public void TestWritesync()
        {
            RunAsyncTest(async () =>
            {
                using var stream = TestOutputStream.New();
                var buffer = new byte[10];
                var count = await stream.WriteAsync(buffer);
                Assert.That(count, Is.EqualTo(10));
            });
        }

        [Test]
        public void TestWriteAsyncUnpinsBuffer()
        {
            RunAsyncTest(async () =>
            {
                using var stream = TestOutputStream.New();
                using var buffer = new PinCountingMemory(10);
                var count = await stream.WriteAsync(buffer.Memory);
                Assert.That(count, Is.EqualTo(10));
                Assert.That(buffer.PinCount, Is.EqualTo(1));
                Assert.That(buffer.UnpinCount, Is.EqualTo(1));
                // unpinned synchronously when the task completed (on the main
                // context, where this continues), not later on the thread pool
                Assert.That(buffer.UnpinThread, Is.EqualTo(Environment.CurrentManagedThreadId));
            });
        }

        sealed unsafe class PinCountingMemory(int length) : MemoryManager<byte>
        {
            readonly byte[] array = new byte[length];

            public int PinCount;
            public int UnpinCount;
            public int UnpinThread;

            public override Span<byte> GetSpan() => array;

            public override MemoryHandle Pin(int elementIndex = 0)
            {
                Interlocked.Increment(ref PinCount);
                var handle = GCHandle.Alloc(array, GCHandleType.Pinned);
                var pointer = (byte*)handle.AddrOfPinnedObject() + elementIndex;
                return new MemoryHandle(pointer, handle, this);
            }

            public override void Unpin()
            {
                UnpinThread = Environment.CurrentManagedThreadId;
                Interlocked.Increment(ref UnpinCount);
            }

            protected override void Dispose(bool disposing) { }
        }

        [Test]
        public void TestSpliceAsync()
        {
            RunAsyncTest(async () =>
            {
                using var instream = TestInputStream.New();
                using var stream = TestOutputStream.New();
                var actual = await stream.SpliceAsync(instream, OutputStreamSpliceFlags.None);
                // like TestSplice()
                Assert.That(actual, Is.EqualTo(0));
            });
        }

        [Test]
        public void TestFlushAsync()
        {
            RunAsyncTest(async () =>
            {
                using var stream = TestOutputStream.New();
                await stream.FlushAsync();
            });
        }

        [Test]
        public void TestCloseAsync()
        {
            RunAsyncTest(async () =>
            {
                using var stream = TestOutputStream.New();
                await stream.CloseAsync();
                Assert.That(stream.IsClosed, Is.True);
            });
        }
    }

    [GType]
    sealed class TestOutputStream : OutputStream
    {
        public static TestOutputStream New()
        {
            return CreateInstance<TestOutputStream>();
        }

        [EditorBrowsable(EditorBrowsableState.Never)]
        public TestOutputStream(IntPtr handle, Transfer ownership)
            : base(handle, ownership) { }

        protected override void DoCloseFn(Cancellable? cancellable = null) { }

        protected override void DoFlush(Cancellable? cancellable = null) { }

        protected override int DoSplice(
            InputStream source,
            OutputStreamSpliceFlags flags,
            Cancellable? cancellable = null
        )
        {
            return 0;
        }

        protected override int DoWriteFn(ReadOnlySpan<byte> buffer, Cancellable? cancellable = null)
        {
            return buffer.Length;
        }
    }
}
