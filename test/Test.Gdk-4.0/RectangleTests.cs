// SPDX-License-Identifier: MIT

using GISharp.Lib.Gdk;
using NUnit.Framework;

namespace GISharp.Test.Gdk
{
    public class RectangleTests
    {
        [Test]
        public void TestMembers()
        {
            var a = new Rectangle(1, 2, 30, 40);
            Assert.That((a.X, a.Y, a.Width, a.Height), Is.EqualTo((1, 2, 30, 40)));
            var b = a;
            Assert.That(a == b, Is.True);
            Assert.That(b.GetHashCode(), Is.EqualTo(a.GetHashCode()));
            b.X = 20;
            Assert.That(a, Is.Not.EqualTo(b));
            Assert.That(a.ContainsPoint(5, 5), Is.True);
            Assert.That(a.TryIntersect(b, out var both), Is.True);
            Assert.That(both, Is.EqualTo(new Rectangle(20, 2, 11, 40)));
            Assert.That(a.TryIntersect(new Rectangle(100, 100, 1, 1), out _), Is.False);
        }
    }
}
