// SPDX-License-Identifier: MIT

using GISharp.Lib.Gdk;
using NUnit.Framework;

namespace GISharp.Test.Gdk
{
    public class KeyTests
    {
        [Test]
        public void TestValues()
        {
            // (names that differ only in their case are different keys)
            uint a = Key.a;
            Assert.That(a, Is.EqualTo('a'));
            Assert.That(Key.A, Is.EqualTo((uint)'A'));
            Assert.That(Key._0, Is.EqualTo((uint)'0'));
            Assert.That(Key.Escape, Is.EqualTo(0xff1b));
            Assert.That(Key.Page_Up, Is.EqualTo(0xff55));
        }
    }
}
