// SPDX-License-Identifier: MIT

using System.ComponentModel;
using System.Runtime.InteropServices;
using GISharp.Lib.GLib;
using GISharp.Lib.GObject;
using GISharp.Runtime;
using NUnit.Framework;
using Object = GISharp.Lib.GObject.Object;

namespace GISharp.Test.GObject
{
    // a [DefaultValue] of a CLong, CULong or Variant property, of which C#
    // has no constant, has no effect (GI1215, a warning): the class
    // registers, with the default value 0 or null
    public partial class DefaultValueOfNoConstantTests
    {
#pragma warning disable GI1215
        [GType]
        sealed partial class NoConstants : Object
        {
            [GProperty, DefaultValue(1)]
            public partial CLong L { get; set; }

            [GProperty(Construct = GPropertyConstruct.Yes), DefaultValue(1u)]
            public partial CULong U { get; set; }

            [GProperty, DefaultValue("x")]
            public partial Variant? V { get; set; }

            [GProperty, DefaultValue(typeof(CLong), "1")]
            public partial CLong M { get; set; }
        }
#pragma warning restore GI1215

        [Test]
        public void TestRegisters()
        {
            using var obj = new NoConstants();
            Assert.That(obj.L, Is.EqualTo(new CLong(0)));
            Assert.That(obj.U, Is.EqualTo(new CULong(0)));
            Assert.That(obj.V, Is.Null);
            Assert.That(obj.M, Is.EqualTo(new CLong(0)));
            Assert.That(obj.GetProperty("l"), Is.EqualTo(new CLong(0)));
            Assert.That(obj.GetProperty("u"), Is.EqualTo(new CULong(0)));
            Assert.That(obj.GetProperty("v"), Is.Null);
            var spec = (ParamSpecLong)
                ((ObjectClass)TypeClass.Get(obj.GetGType())).FindProperty("l")!;
            Assert.That(spec.DefaultValue, Is.EqualTo(new CLong(0)));
        }
    }
}
