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

        // (PropertyChanged of an explicit implementation: by the name of the
        // interface property)
        [Test]
        public void TestExplicitImplementationPropertyChanged()
        {
            using var obj = new ExplicitOrientable();
            var names = new System.Collections.Generic.List<string?>();
            ((System.ComponentModel.INotifyPropertyChanged)obj).PropertyChanged += (_, e) =>
                names.Add(e.PropertyName);
            ((IOrientable)obj).Orientation = Orientation.Vertical;
            Assert.That(names, Is.EqualTo(new[] { "Orientation" }));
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
