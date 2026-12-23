// SPDX-License-Identifier: MIT

using GISharp.Lib.Gtk;
using GISharp.Runtime;
using NUnit.Framework;
using Object = GISharp.Lib.GObject.Object;

namespace GISharp.Test.Gtk
{
    public partial class PropertyAccessTests
    {
        [GType]
        sealed partial class ExplicitOrientable : Object, IOrientableImplementation
        {
            Orientation IOrientable.Orientation
            {
                get => field;
                set
                {
                    field = value;
                    ((Object)this).Notify("orientation");
                }
            }
        }

        [Test]
        public void TestExplicitImplementation()
        {
            using var obj = new ExplicitOrientable();
            obj.SetProperty("orientation", Orientation.Vertical);
            Assert.That(((IOrientable)obj).Orientation, Is.EqualTo(Orientation.Vertical));
            Assert.That(obj.GetProperty("orientation"), Is.EqualTo(Orientation.Vertical));
        }
    }
}
