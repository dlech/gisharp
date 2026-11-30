// SPDX-License-Identifier: MIT
// Copyright (c) 2026 David Lechner <david@lechnology.com>

using System;
using System.Runtime.InteropServices;
using System.Text;
using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.Runtime
{
    public unsafe class TemporaryUtf8BytesTests
    {
        [TestCase("")]
        [TestCase("ascii")]
        [TestCase("é中\U0001F600")]
        public void TestPointer(string value)
        {
            // (a slice, which is not null-terminated)
            var bytes = Encoding.UTF8.GetBytes(value + "TAIL");
            using var copy = new TemporaryUtf8Bytes(
                bytes.AsSpan(0, bytes.Length - 4),
                stackalloc byte[TemporaryUtf8Bytes.BufferSize]
            );
            // (also "" for an empty one, not NULL)
            Assert.That(copy.Pointer == null, Is.False);
            Assert.That(Marshal.PtrToStringUTF8((IntPtr)copy.Pointer), Is.EqualTo(value));
        }

        [Test]
        public void TestInBuffer()
        {
            // (a small one is copied to the buffer)
            Span<byte> buffer = stackalloc byte[TemporaryUtf8Bytes.BufferSize];
            using var copy = new TemporaryUtf8Bytes("abc"u8, buffer);
            fixed (byte* buffer_ = buffer)
            {
                Assert.That(copy.Pointer == buffer_, Is.True);
            }
            Assert.That(buffer[..4].SequenceEqual("abc\0"u8), Is.True);
        }

        [Test]
        public void TestDefaultSpan()
        {
            using var copy = new TemporaryUtf8Bytes(
                default,
                stackalloc byte[TemporaryUtf8Bytes.BufferSize]
            );
            Assert.That(copy.Pointer == null, Is.False);
            Assert.That(*copy.Pointer, Is.Zero);
        }

        [Test]
        public void TestLongerThanBuffer()
        {
            // copied to unmanaged memory instead of the buffer
            var bytes = Encoding.UTF8.GetBytes(
                "é" + new string('x', TemporaryUtf8Bytes.BufferSize * 2)
            );
            Span<byte> buffer = stackalloc byte[TemporaryUtf8Bytes.BufferSize];
            using var copy = new TemporaryUtf8Bytes(bytes, buffer);
            var native = new ReadOnlySpan<byte>(copy.Pointer, bytes.Length + 1);
            Assert.That(native[..^1].SequenceEqual(bytes), Is.True);
            Assert.That(native[^1], Is.Zero);
            fixed (byte* buffer_ = buffer)
            {
                Assert.That(copy.Pointer == buffer_, Is.False);
            }
        }

        [Test]
        public void TestExactlyBuffer()
        {
            // (the null fits in the buffer only if the bytes are shorter)
            var bytes = new byte[TemporaryUtf8Bytes.BufferSize];
            bytes.AsSpan().Fill((byte)'x');
            Span<byte> buffer = stackalloc byte[TemporaryUtf8Bytes.BufferSize];
            using var copy = new TemporaryUtf8Bytes(bytes, buffer);
            Assert.That(copy.Pointer[bytes.Length], Is.Zero);
            fixed (byte* buffer_ = buffer)
            {
                Assert.That(copy.Pointer == buffer_, Is.False);
            }
        }

        [Test]
        public void TestDisposeTwice()
        {
            // longer than the buffer, so that Dispose() frees it
            var copy = new TemporaryUtf8Bytes(
                new byte[TemporaryUtf8Bytes.BufferSize * 40],
                stackalloc byte[TemporaryUtf8Bytes.BufferSize]
            );
            copy.Dispose();
            Assert.That(copy.Pointer == null, Is.True);
            copy.Dispose();
        }

        [Test]
        public void TestDefault()
        {
            var copy = default(TemporaryUtf8Bytes);
            Assert.That(copy.Pointer == null, Is.True);
            copy.Dispose();
        }
    }
}
