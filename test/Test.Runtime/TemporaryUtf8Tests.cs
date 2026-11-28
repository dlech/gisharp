// SPDX-License-Identifier: MIT
// Copyright (c) 2026 David Lechner <david@lechnology.com>

using System;
using System.Runtime.InteropServices;
using System.Text;
using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.Runtime
{
    public unsafe class TemporaryUtf8Tests
    {
        [TestCase(null)]
        [TestCase("")]
        [TestCase("ascii")]
        [TestCase("é中\U0001F600")]
        public void TestPointer(string? value)
        {
            using var copy = new TemporaryUtf8(value, stackalloc byte[TemporaryUtf8.BufferSize]);
            Assert.That(copy.Pointer == null, Is.EqualTo(value is null));
            Assert.That(Marshal.PtrToStringUTF8((IntPtr)copy.Pointer), Is.EqualTo(value));
        }

        [Test]
        public void TestLongerThanBuffer()
        {
            // copied to unmanaged memory instead of the buffer
            var value = "é" + new string('x', TemporaryUtf8.BufferSize * 2);
            Span<byte> buffer = stackalloc byte[TemporaryUtf8.BufferSize];
            using var copy = new TemporaryUtf8(value, buffer);
            var bytes = Encoding.UTF8.GetBytes(value);
            var native = new ReadOnlySpan<byte>(copy.Pointer, bytes.Length + 1);
            Assert.That(native[..^1].SequenceEqual(bytes), Is.True);
            Assert.That(native[^1], Is.Zero);
            fixed (byte* buffer_ = buffer)
            {
                Assert.That(copy.Pointer == buffer_, Is.False);
            }
        }

        [Test]
        public void TestDisposeTwice()
        {
            // longer than the buffer, so that Dispose() frees it
            var copy = new TemporaryUtf8(
                new string('x', TemporaryUtf8.BufferSize * 40),
                stackalloc byte[TemporaryUtf8.BufferSize]
            );
            copy.Dispose();
            Assert.That(copy.Pointer == null, Is.True);
            copy.Dispose();
        }

        [Test]
        public void TestDefault()
        {
            var copy = default(TemporaryUtf8);
            Assert.That(copy.Pointer == null, Is.True);
            copy.Dispose();
        }
    }
}
