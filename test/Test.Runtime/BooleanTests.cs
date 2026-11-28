// SPDX-License-Identifier: MIT
// Copyright (c) 2020 David Lechner <david@lechnology.com>

using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.Runtime
{
    public class BooleanTests
    {
        [Test]
        public void TestSizeOf()
        {
            Assert.That(sizeof(Boolean), Is.EqualTo(sizeof(int)));
        }
    }
}
