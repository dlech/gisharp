// SPDX-License-Identifier: MIT

using System;
using System.Linq;
using System.Text;
using GISharp.Lib.GLib;
using NUnit.Framework;
using DateTime = GISharp.Lib.GLib.DateTime;

namespace GISharp.Test.GLib
{
    // GetHashCode() of a GLib hash function, whose guint is any 32 bits: about
    // half of the values have a hash code that is negative as an int
    public class HashCodeTests
    {
        static void AssertHashCodes(Func<int, object> create)
        {
            var hashCodes = Enumerable.Range(0, 64).Select(i => create(i).GetHashCode()).ToArray();
            // (of equal ones, the same)
            Assert.That(
                Enumerable.Range(0, 64).Select(i => create(i).GetHashCode()),
                Is.EqualTo(hashCodes)
            );
            Assert.That(hashCodes, Has.Some.Negative);
            Assert.That(hashCodes, Has.Some.Positive);
        }

        [Test]
        public void TestBytes() =>
            AssertHashCodes(i => new Bytes(Encoding.UTF8.GetBytes($"some value {i * 7919}")));

        [Test]
        public void TestVariant() => AssertHashCodes(i => new Variant($"some value {i * 7919}"));

        [Test]
        public void TestVariantType() =>
            AssertHashCodes(i => new VariantType($"({new string('s', i + 1)})"));

        [Test]
        public void TestDateTime() => AssertHashCodes(i => DateTime.FromUnixUtc(i * 86399L)!);
    }
}
