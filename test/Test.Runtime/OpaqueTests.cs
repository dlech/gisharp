// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.Runtime
{
    public class OpaqueTests
    {
        // doesn't own anything, so it can wrap any pointer
        sealed class TestOpaque : Opaque
        {
            public TestOpaque(IntPtr handle)
                : base(handle) { }
        }

        [Test]
        public void TestEqualsAndHashCode()
        {
            var a = new TestOpaque(0x10);
            var b = new TestOpaque(0x10);
            Assert.That(a, Is.EqualTo(b));
            Assert.That(a.GetHashCode(), Is.EqualTo(b.GetHashCode()));
            Assert.That(a, Is.Not.EqualTo(new TestOpaque(0x20)));
        }

        [Test]
        public void TestHashCodeDoesNotChangeOnDispose()
        {
            var a = new TestOpaque(0x10);
            var set = new HashSet<Opaque> { a };
            var hashCode = a.GetHashCode();

            a.Dispose();
            Assert.That(a.GetHashCode(), Is.EqualTo(hashCode));
            Assert.That(set.Remove(a), Is.True);
        }

        [Test]
        public void TestHashCodeDoesNotChangeOnTake()
        {
            var a = new TestOpaque(0x10);
            var hashCode = a.GetHashCode();
            Assert.That(a.Take(), Is.EqualTo((IntPtr)0x10));
            Assert.That(a.GetHashCode(), Is.EqualTo(hashCode));
        }

        [Test]
        public void TestDisposedObjectsAreOnlyEqualToThemselves()
        {
            var a = new TestOpaque(0x10);
            var b = new TestOpaque(0x20);
            a.Dispose();
            b.Dispose();
            Assert.That(a, Is.EqualTo(a));
            Assert.That(a, Is.Not.EqualTo(b));
        }
    }
}
