// SPDX-License-Identifier: MIT
// Copyright (c) 2026 David Lechner <david@lechnology.com>

using System;
using System.Linq;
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

        interface IBar
        {
            [GProperty("bar_q")]
            int Q { get; set; }
        }

        sealed class ImplementsWithName : IBar
        {
            [GProperty("x")]
            public int Q { get; set; }
        }

        sealed class ImplementsBare : IBar
        {
            [GProperty]
            public int Q { get; set; }
        }

        sealed class ImplementsExplicitlyBare : IBar
        {
            [GProperty]
            int IBar.Q { get; set; }
        }

        class A
        {
            [GProperty("p")]
            public virtual int P { get; set; }

            [GProperty("q")]
            public virtual int Q => 0;

            [GProperty("own")]
            public virtual int Own { get; set; }
        }

        class B : A
        {
            [GProperty("x")]
            public override int P { get; set; }

            [GProperty]
            public override int Q => 1;
        }

        sealed class C : B
        {
            // (only the getter: of the root's property, by it)
            public override int P => 2;
        }

        class Plain
        {
            public virtual int R { get; set; }
        }

        sealed class OverridesPlain : Plain
        {
            [GProperty("r")]
            public override int R { get; set; }
        }

        // the GObject name of a property that overrides or implements a
        // GObject property is that one's, which GLib overrides by it (not of
        // its own [GProperty]); of another, of its own [GProperty]
        //
        // | property                                       | name  |
        // |------------------------------------------------|-------|
        // | implements IBar.Q ("bar_q"), own "x"           | bar-q |
        // | implements IBar.Q, own bare [GProperty]        | bar-q |
        // | explicit IBar.Q, own bare [GProperty]          | bar-q |
        // | overrides A.P ("p"), own "x"                   | p     |
        // | overrides A.Q ("q"), own bare [GProperty]      | q     |
        // | overrides B.P, which overrides A.P             | p     |
        // | A.Own ("own"), overrides nothing                | own   |
        // | overrides Plain.R (no [GProperty]), own "r"    | r     |
        static readonly object[][] nameCases =
        [
            [typeof(ImplementsWithName), "Q", "bar-q"],
            [typeof(ImplementsBare), "Q", "bar-q"],
            [typeof(ImplementsExplicitlyBare), "", "bar-q"],
            [typeof(B), "P", "p"],
            [typeof(B), "Q", "q"],
            [typeof(C), "P", "p"],
            [typeof(A), "Own", "own"],
            [typeof(OverridesPlain), "R", "r"],
        ];

        [TestCaseSource(nameof(nameCases))]
        public void TestNameOfOverrideOrImplementation(Type type, string name, string expected)
        {
            // ("" for the explicit implementation, which is not public)
            var info =
                name == ""
                    ? type.GetProperties(
                            System.Reflection.BindingFlags.NonPublic
                                | System.Reflection.BindingFlags.Instance
                        )
                        .Single()
                    : type.GetProperty(name)!;
            Assert.That(info.TryGetGPropertyName(), Is.EqualTo(expected));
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
