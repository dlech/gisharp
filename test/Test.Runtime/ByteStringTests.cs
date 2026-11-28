// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.Runtime
{
    public class ByteStringTests
    {
        [Test]
        public void TestEqualStringsHaveEqualHashCodes()
        {
            using var a = new Filename("test");
            using var b = new Filename("test");
            Assert.That(a.UnsafeHandle, Is.Not.EqualTo(b.UnsafeHandle));
            Assert.That(a, Is.EqualTo(b));
            Assert.That(a.GetHashCode(), Is.EqualTo(b.GetHashCode()));
            Assert.That(new HashSet<ByteString> { a }, Does.Contain(b));
        }

        [Test]
        public void TestDisposedStringCanBeRemovedFromHashSet()
        {
            var a = new Filename("test");
            var set = new HashSet<ByteString> { a };
            a.Dispose();
            Assert.That(set.Remove(a), Is.True);
        }

        [Test]
        public void TestUtf8AndFilenameWithSameContents()
        {
            using var a = new Utf8("test");
            using var b = new Filename("test");
            Assert.That(a.Equals((object)b), Is.True);
            Assert.That(b.Equals((object)a), Is.True);
            Assert.That(a.GetHashCode(), Is.EqualTo(b.GetHashCode()));
        }

        [Test]
        public void TestDisposedUtf8CanBeRemovedFromHashSet()
        {
            var a = new Utf8("test");
            var set = new HashSet<Utf8> { a };
            a.Dispose();
            Assert.That(set.Remove(a), Is.True);
        }

        [Test]
        public void TestDisposedStringsAreOnlyEqualToThemselves()
        {
            var a = new Filename("a");
            var b = new Filename("b");
            a.Dispose();
            b.Dispose();
            Assert.That(a, Is.EqualTo(a));
            Assert.That(a, Is.Not.EqualTo(b));
        }
    }
}
