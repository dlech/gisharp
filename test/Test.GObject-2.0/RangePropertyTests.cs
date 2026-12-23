// SPDX-License-Identifier: MIT

using System.ComponentModel;
using GISharp.Lib.GObject;
using GISharp.Runtime;
using NUnit.Framework;
using DataRange = System.ComponentModel.DataAnnotations.RangeAttribute;
using Object = GISharp.Lib.GObject.Object;

namespace GISharp.Test.GObject
{
    // [Range] of a [GProperty] property: its ParamSpec's minimum and
    // maximum, with LaxValidation, so GLib clamps a value that it sets; a
    // generated partial property clamps one that C# sets
    public partial class RangePropertyTests
    {
        [GType]
        sealed partial class Ranged : Object
        {
            [GProperty, DefaultValue(20.0), DataRange(0.0, 40.0)]
            public partial double Temp { get; set; }

            [GProperty, DefaultValue(1), DataRange(1, 10)]
            public partial int Level { get; set; }
        }

        [Test]
        public void TestParamSpec()
        {
            using var objClass = (ObjectClass)TypeClass.Get(typeof(Ranged).ToGType());
            using var temp = (ParamSpecDouble)objClass.FindProperty("Temp")!;
            Assert.That(temp.Minimum, Is.EqualTo(0.0));
            Assert.That(temp.Maximum, Is.EqualTo(40.0));
            Assert.That(temp.Flags.HasFlag(ParamFlags.LaxValidation));
            using var level = (ParamSpecInt)objClass.FindProperty("Level")!;
            Assert.That(level.Minimum, Is.EqualTo(1));
            Assert.That(level.Maximum, Is.EqualTo(10));
            Assert.That(level.Flags.HasFlag(ParamFlags.LaxValidation));
        }

        [Test]
        public void TestClamp()
        {
            using var obj = new Ranged();
            Assert.That(obj.Temp, Is.EqualTo(20.0));
            Assert.That(obj.Level, Is.EqualTo(1));
            obj.Temp = 50.0;
            Assert.That(obj.Temp, Is.EqualTo(40.0));
            obj.Level = 0;
            Assert.That(obj.Level, Is.EqualTo(1));
            obj.SetProperty("Temp", -5.0);
            Assert.That(obj.Temp, Is.EqualTo(0.0));
            obj.SetProperty("Level", 99);
            Assert.That(obj.Level, Is.EqualTo(10));
            Assert.That(obj.GetProperty("Level"), Is.EqualTo(10));
        }

        // (on purpose: the runtime's exception of a default value outside
        // the range, which GLib doesn't take, not GLib's critical)
#pragma warning disable GI1224
        [GType]
        sealed partial class OutOfRange : Object
        {
            [GProperty, DataRange(1, 10)]
            public partial int Level { get; set; }
        }
#pragma warning restore GI1224

        [Test]
        public void TestDefaultOutsideRange()
        {
            var e = Assert.Catch(() => typeof(OutOfRange).ToGType());
            var messages = "";
            for (var x = e; x is not null; x = x.InnerException)
            {
                messages += x.Message + "\n";
            }
            Assert.That(
                messages,
                Does.Contain(
                    "The default value of the property GISharp.Test.GObject.RangePropertyTests+OutOfRange.Level, 0, is outside its [Range]: GLib makes no property of it"
                )
            );
        }
    }
}
