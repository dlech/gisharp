// SPDX-License-Identifier: MIT

using GISharp.Lib.GObject;
using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.GObject
{
    // GLib's set and get of a property that C# code can't set or get (an
    // init accessor, an obsolete as an error or experimental property): by
    // the generated code's UnsafeAccessor of the accessor, not by reflection
    // (which NativeAOT can break)
    public partial class PropertyAccessTests
    {
        [GType]
        sealed partial class InitOnly : Object
        {
            [GProperty("x", Construct = GPropertyConstruct.Only)]
            public partial int X { get; init; }
        }

        [Test]
        public void TestInitOnly()
        {
            using var obj = new InitOnly(new InitOnly.ConstructProperties { X = 3 });
            Assert.That(obj.X, Is.EqualTo(3));
            Assert.That(obj.GetProperty("x"), Is.EqualTo(3));
        }

        // (one that hides its parent's: its own)
        [GType]
        partial class HiddenParent : Object
        {
            [GProperty("count")]
            public partial int Count { get; set; }
        }

        [GType]
        sealed partial class HidingInitOnly : HiddenParent
        {
            [GProperty("count", Construct = GPropertyConstruct.Only)]
            public new int Count { get; init; }
        }

        [Test]
        public void TestHidingInitOnly()
        {
            using var obj = new HidingInitOnly(
                new HidingInitOnly.ConstructProperties { Count = 3 }
            );
            Assert.That(obj.Count, Is.EqualTo(3));
            Assert.That(((HiddenParent)obj).Count, Is.Zero);
            Assert.That(obj.GetProperty("count"), Is.EqualTo(3));
        }

#pragma warning disable GISHARPTEST001
        [GType]
        sealed partial class ExperimentalProperty : Object
        {
            [GProperty("e")]
            [System.Diagnostics.CodeAnalysis.Experimental("GISHARPTEST001")]
            public partial int E { get; set; }
        }

        [Test]
        public void TestExperimental()
        {
            using var obj = new ExperimentalProperty();
            obj.SetProperty("e", 4);
            Assert.That(obj.E, Is.EqualTo(4));
            Assert.That(obj.GetProperty("e"), Is.EqualTo(4));
        }
#pragma warning restore GISHARPTEST001
    }
}
