// SPDX-License-Identifier: MIT
// Copyright (c) 2026 David Lechner <david@lechnology.com>

using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.Runtime
{
    public class ReflectionExtensionsTests
    {
        interface ISetOnly
        {
            [GProperty("set-only")]
            int P { set; }
        }

        sealed class SetOnly : ISetOnly
        {
            public int P { get; set; }
        }

        interface IGetOnly
        {
            [GProperty("get-only")]
            int P { get; }
        }

        sealed class GetOnly : IGetOnly
        {
            public int P { get; set; }
        }

        [Test]
        public void TestInterfacePropertyWithSetterOnly()
        {
            // (by its setter: the class's getter implements nothing)
            var info = typeof(SetOnly).GetProperty(nameof(SetOnly.P))!;
            Assert.That(
                info.TryGetMatchingInterfacePropertyInfo(),
                Is.EqualTo(typeof(ISetOnly).GetProperty(nameof(ISetOnly.P)))
            );
            Assert.That(info.TryGetGPropertyName(), Is.EqualTo("set-only"));
        }

        [Test]
        public void TestInterfacePropertyWithGetterOnly()
        {
            var info = typeof(GetOnly).GetProperty(nameof(GetOnly.P))!;
            Assert.That(
                info.TryGetMatchingInterfacePropertyInfo(),
                Is.EqualTo(typeof(IGetOnly).GetProperty(nameof(IGetOnly.P)))
            );
            Assert.That(info.TryGetGPropertyName(), Is.EqualTo("get-only"));
        }
    }
}
