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

        [Test]
        public void TestDefault()
        {
            using var obj = new Partials();
            Assert.That(obj.Number, Is.EqualTo(21.0));
            Assert.That(obj.Count, Is.EqualTo(5));
            Assert.That(obj.Label, Is.EqualTo("abc"));
            Assert.That(obj.GetProperty("Number"), Is.EqualTo(21.0));
        }

        [Test]
        public void TestNotify()
        {
            using var obj = new Partials();
            var names = new List<string>();
            obj.NotifySignal += (_, pspec) => names.Add(pspec.Name.ToString());
            obj.Number = 4.0;
            obj.Number = 4.0;
            Assert.That(names, Is.EqualTo(new[] { "Number" }));
            obj.SetProperty("Number", 5.0);
            obj.SetProperty("Number", 5.0);
            Assert.That(names, Is.EqualTo(new[] { "Number", "Number" }));
            Assert.That(obj.Number, Is.EqualTo(5.0));
            obj.Label = "x";
            Assert.That(names, Is.EqualTo(new[] { "Number", "Number", "Label" }));
        }

        [Test]
        public void TestConstructProperties()
        {
            using var obj = new Partials(new Partials.ConstructProperties { Count = 9 });
            Assert.That(obj.Count, Is.EqualTo(9));
        }
    }
}
