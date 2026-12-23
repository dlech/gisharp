// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using System.ComponentModel;
using GISharp.Lib.GObject;
using GISharp.Runtime;
using NUnit.Framework;
using Object = GISharp.Lib.GObject.Object;

namespace GISharp.Test.GObject
{
    // a partial [GProperty] property, which the generator implements: its
    // initial value is its [DefaultValue], and its set accessor emits
    // notify when the value changes, of a set in C# or by GLib
    public partial class PartialPropertyTests
    {
        [GType]
        sealed partial class Partials : Object
        {
            [GProperty]
            [DefaultValue(21.0)]
            public partial double Number { get; set; }

            [GProperty(Construct = GPropertyConstruct.Yes)]
            [DefaultValue(5)]
            public partial int Count { get; set; }

            [GProperty]
            [DefaultValue("abc")]
            public partial string Label { get; set; }
        }

        // (of Utf8 and Filename, the string of [DefaultValue], converted)
        [GType]
        sealed partial class Strings : Object
        {
            [GProperty]
            [DefaultValue("x")]
            public partial Utf8 U { get; set; }

            [GProperty]
            [DefaultValue("y")]
            public partial Filename F { get; set; }
        }

        [Test]
        public void TestUtf8AndFilename()
        {
            using var obj = new Strings();
            Assert.That((string)obj.U, Is.EqualTo("x"));
            Assert.That(obj.F.ToString(), Is.EqualTo("y"));
            Assert.That(obj.GetProperty("u")?.ToString(), Is.EqualTo("x"));
        }

        [GType]
        partial class PartialParent : Object
        {
            [GProperty]
            [DefaultValue(5)]
            public virtual partial int Num { get; set; }

            [GProperty]
            [DefaultValue("a")]
            public virtual partial string Name { get; set; }
        }

        [GType]
        sealed partial class PartialKid : PartialParent
        {
            public override partial int Num { get; set; }

            public override partial string Name { get; set; }
        }

        [GType]
        sealed partial class PartialText : Object
        {
            [GProperty]
            public partial Utf8? Text { get; set; }

            [GProperty]
            public partial int ReadOnly { get; }
        }

        [Test]
        public void TestDefaultOfOverride()
        {
            // (the parent's [DefaultValue], of the ParamSpec GLib has)
            using var obj = new PartialKid();
            Assert.That(obj.Num, Is.EqualTo(5));
            Assert.That(obj.GetProperty("num"), Is.EqualTo(5));
            Assert.That(obj.Name, Is.EqualTo("a"));
        }

        [Test]
        public void TestEqualInstance()
        {
            // (a new instance of an equal value is stored, without notify)
            using var obj = new PartialText();
            var names = new List<string>();
            obj.NotifySignal += (_, pspec) => names.Add(pspec.Name.ToString());
            using var a = new Utf8("x");
            using var b = new Utf8("x");
            obj.Text = a;
            obj.Text = b;
            Assert.That(obj.Text, Is.SameAs(b));
            Assert.That(names, Is.EqualTo(new[] { "text" }));
            Assert.That(obj.ReadOnly, Is.Zero);
        }

        [Test]
        public void TestDefault()
        {
            using var obj = new Partials();
            Assert.That(obj.Number, Is.EqualTo(21.0));
            Assert.That(obj.Count, Is.EqualTo(5));
            Assert.That(obj.Label, Is.EqualTo("abc"));
            Assert.That(obj.GetProperty("number"), Is.EqualTo(21.0));
        }

        // (GLib would only log a critical, and notify of nothing)
        [Test]
        public void TestNotifyOfNoSuchProperty()
        {
            using var obj = new Partials();
            var ex = Assert.Throws<System.ArgumentException>(() => obj.Notify(nameof(obj.Number)));
            Assert.That(
                ex!.Message,
                Does.StartWith(
                    "No such property \"Number\": the GObject name of the property is \"number\""
                )
            );
        }

        [Test]
        public void TestNotify()
        {
            using var obj = new Partials();
            var names = new List<string>();
            obj.NotifySignal += (_, pspec) => names.Add(pspec.Name.ToString());
            obj.Number = 4.0;
            obj.Number = 4.0;
            Assert.That(names, Is.EqualTo(new[] { "number" }));
            obj.SetProperty("number", 5.0);
            obj.SetProperty("number", 5.0);
            Assert.That(names, Is.EqualTo(new[] { "number", "number" }));
            Assert.That(obj.Number, Is.EqualTo(5.0));
            obj.Label = "x";
            Assert.That(names, Is.EqualTo(new[] { "number", "number", "label" }));
        }

        [Test]
        public void TestConstructProperties()
        {
            using var obj = new Partials(new Partials.ConstructProperties { Count = 9 });
            Assert.That(obj.Count, Is.EqualTo(9));
        }
    }
}
