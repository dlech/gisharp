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

        // (PropertyChanged: by the name of the managed property, of the
        // generated code's table, not by reflection)
        [GType]
        sealed partial class Named : Object
        {
            [GProperty("lvl")]
            public partial int Level { get; set; }
        }

        [Test]
        public void TestPropertyChangedName()
        {
            using var obj = new Named();
            var names = new System.Collections.Generic.List<string?>();
            ((System.ComponentModel.INotifyPropertyChanged)obj).PropertyChanged += (_, e) =>
                names.Add(e.PropertyName);
            obj.Level = 1;
            obj.SetProperty("lvl", 2);
            Assert.That(names, Is.EqualTo(new[] { "Level", "Level" }));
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

        // (of a class whose own TrySetGProperty() doesn't set it: an error
        // that says so, not a set by reflection)
        [GType]
        sealed partial class OwnDispatch : Object
        {
            [GProperty("v")]
            public partial int V { get; set; }

            protected override bool TrySetGProperty(string name, ref Value value) => false;
        }

        [Test]
        public void TestNotSetByGeneratedCode()
        {
            using var obj = new OwnDispatch();
            // (GLib's set_property's exception, which SetProperty() raises)
            var ex = Assert.Throws<UnhandledException>(() => obj.SetProperty("v", 1));
            Assert.That(ex!.InnerException, Is.TypeOf<System.InvalidOperationException>());
            Assert.That(
                ex.InnerException!.Message,
                Does.Contain(
                    "GLib can't set the property 'v' of 'GISharp.Test.GObject.PropertyAccessTests+OwnDispatch'"
                )
            );
            Assert.That(obj.V, Is.Zero);
        }

        // (of an override of the getter only: the parent's accessor, by an
        // UnsafeAccessor of the parent's type, which has it)
        [GType]
        partial class InitParent : Object
        {
            [GProperty("x", Construct = GPropertyConstruct.Only)]
            public virtual int X { get; init; }

            [GProperty("o")]
            [System.Obsolete("no", true)]
            public virtual partial int O { get; set; }
        }

        [GType]
        sealed partial class InitChild : InitParent
        {
            public override int X
            {
                get => base.X + 100;
            }

            [System.Obsolete("no", true)]
            public override int O
            {
                get => base.O + 100;
            }
        }

        [Test]
        public void TestInheritedAccessor()
        {
            using var obj = new InitChild(new InitChild.ConstructProperties { X = 3 });
            Assert.That(obj.GetProperty("x"), Is.EqualTo(103));
            obj.SetProperty("o", 4);
            Assert.That(obj.GetProperty("o"), Is.EqualTo(104));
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
