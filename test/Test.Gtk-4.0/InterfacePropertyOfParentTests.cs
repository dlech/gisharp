// SPDX-License-Identifier: MIT

using GISharp.Lib.Gtk;
using GISharp.Runtime;
using NUnit.Framework;
using Object = GISharp.Lib.GObject.Object;

namespace GISharp.Test.Gtk
{
    // a parent's property of the name of a GType interface's property that
    // a class implements, which GLib takes for the interface's: one that
    // fits it (of its type, writable, not construct-only) works, so GI1219
    // doesn't report it
    public partial class InterfacePropertyOfParentTests
    {
        [GType]
        partial class FittingParent : Object
        {
            [GProperty("orientation")]
            public virtual partial Orientation Orientation { get; set; }
        }

        [GType]
        sealed partial class FittingChild : FittingParent, IOrientableImplementation
        {
            public int Set;

            public override Orientation Orientation
            {
                get => field;
                set
                {
                    field = value;
                    Set++;
                }
            }
        }

        [Test]
        public void TestFittingParentProperty()
        {
            using var obj = new FittingChild();
            obj.SetProperty("orientation", Orientation.Vertical);
            Assert.That(obj.Set, Is.EqualTo(1));
            Assert.That(obj.Orientation, Is.EqualTo(Orientation.Vertical));
            Assert.That(((IOrientable)obj).Orientation, Is.EqualTo(Orientation.Vertical));
            ((IOrientable)obj).Orientation = Orientation.Horizontal;
            Assert.That(obj.Set, Is.EqualTo(2));
        }
    }
}
