// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using GISharp.Lib.Gtk;
using GISharp.Runtime;
using NUnit.Framework;
using Object = GISharp.Lib.GObject.Object;

namespace GISharp.Test.Gtk
{
    // GI1219's fixes, followed (TestGTypeRules has the code before them):
    // a class that implements a GType interface's property, whose name a
    // parent's property had, or that a parent implements, works from C# and
    // GLib, with notify of each name
    public partial class InterfacePropertyOfParentTests
    {
        // (GI1219 of [GProperty("orientation")], and of an override of
        // "dir": another name, and new)
        [GType]
        partial class RenamedParent : Object
        {
            [GProperty("dir")]
            public virtual partial Orientation Orientation { get; set; }
        }

        // (one property of each name)
        [GType]
        sealed partial class NewChild : RenamedParent, IOrientableImplementation
        {
            public new partial Orientation Orientation { get; set; }
        }

        // (GI1219 of the inherited Orientation, which isn't virtual)
        [GType]
        partial class PlainParent : Object
        {
            public Orientation Orientation { get; set; }
        }

        [GType]
        sealed partial class PlainChild : PlainParent, IOrientableImplementation
        {
            public new partial Orientation Orientation { get; set; }
        }

        // (the same, of a virtual one without [GProperty])
        [GType]
        partial class VirtualParent : Object
        {
            public virtual Orientation Orientation { get; set; }
        }

        [GType]
        sealed partial class VirtualChild : VirtualParent, IOrientableImplementation
        {
            public override partial Orientation Orientation { get; set; }
        }

        // (GI1219 of new: override, the parent's property being the
        // interface's)
        [GType]
        partial class ImplementingParent : Object, IOrientableImplementation
        {
            public virtual partial Orientation Orientation { get; set; }
        }

        [GType]
        sealed partial class ImplementingChild : ImplementingParent, IOrientableImplementation
        {
            public int Set;

            public override Orientation Orientation
            {
                get => field;
                set
                {
                    if (field != value)
                    {
                        field = value;
                        Set++;
                        ((Object)this).Notify("orientation");
                    }
                }
            }
        }

        // (no GI1219 of an interface with methods only that a bound parent
        // implements: GLib takes the class's)
        [GType("TestInterfacePropertyOfParentBuildableBox")]
        sealed partial class BuildableBox : Box, IBuildableImplementation
        {
            public static int Added;

            void IBuildableImplementation.DoAddChild(Builder builder, Object child, string? type) =>
                Added++;

            void IBuildableImplementation.DoCustomFinished(
                Builder builder,
                Object? child,
                string tagname,
                IntPtr data
            ) { }

            void IBuildableImplementation.DoCustomTagEnd(
                Builder builder,
                Object? child,
                string tagname,
                IntPtr data
            ) { }

            UnownedUtf8 IBuildableImplementation.DoGetId() => default;

            Object? IBuildableImplementation.DoGetInternalChild(
                Builder builder,
                string childname
            ) => null;

            void IBuildableImplementation.DoParserFinished(Builder builder) { }

            void IBuildableImplementation.DoSetBuildableProperty(
                Builder builder,
                string name,
                in GISharp.Lib.GObject.Value value
            ) { }

            void IBuildableImplementation.DoSetId(string id) { }
        }

        [SetUp]
        public void SetUp() => GtkDisplay.InitOrIgnore();

        // (the names of the properties notified)
        static List<string> Notified(Object obj)
        {
            var names = new List<string>();
            obj.NotifySignal += (_, pspec) => names.Add(pspec.Name);
            return names;
        }

        // (no GI1219: C# and GLib take Box's property)
        [GType]
        sealed partial class ListingBox : Box, IOrientableImplementation { }

        [Test]
        public void TestListingBox()
        {
            using var obj = new ListingBox();
            var notified = Notified(obj);
            obj.Orientation = Orientation.Vertical;
            Assert.That(((IOrientable)obj).GetOrientation(), Is.EqualTo(Orientation.Vertical));
            Assert.That(obj.GetProperty("orientation"), Is.EqualTo(Orientation.Vertical));
            ((IOrientable)obj).Orientation = Orientation.Horizontal;
            Assert.That(obj.Orientation, Is.EqualTo(Orientation.Horizontal));
            // (GtkBox sees it: it lays out its children by it)
            obj.Append(new Label("a") { WidthRequest = 50 });
            obj.Append(new Label("b") { WidthRequest = 50 });
            obj.Measure(Orientation.Horizontal, -1, out var wide, out _, out _, out _);
            obj.SetProperty("orientation", Orientation.Vertical);
            obj.Measure(Orientation.Horizontal, -1, out var narrow, out _, out _, out _);
            Assert.That((wide, narrow), Is.EqualTo((100, 50)));
            Assert.That(notified.FindAll(x => x == "orientation"), Has.Count.EqualTo(3));
        }

        [Test]
        public void TestNewChild()
        {
            using var obj = new NewChild();
            var notified = Notified(obj);
            obj.SetProperty("orientation", Orientation.Vertical);
            Assert.That(obj.Orientation, Is.EqualTo(Orientation.Vertical));
            Assert.That(((IOrientable)obj).Orientation, Is.EqualTo(Orientation.Vertical));
            Assert.That(((IOrientable)obj).GetOrientation(), Is.EqualTo(Orientation.Vertical));
            Assert.That(notified, Is.EqualTo(new[] { "orientation" }));
            // (the parent's is another)
            Assert.That(obj.GetProperty("dir"), Is.EqualTo(Orientation.Horizontal));
            Assert.That(((RenamedParent)obj).Orientation, Is.EqualTo(Orientation.Horizontal));
            obj.SetProperty("dir", Orientation.Vertical);
            Assert.That(((RenamedParent)obj).Orientation, Is.EqualTo(Orientation.Vertical));
            Assert.That(notified, Is.EqualTo(new[] { "orientation", "dir" }));
            ((RenamedParent)obj).Orientation = Orientation.Horizontal;
            Assert.That(obj.GetProperty("dir"), Is.EqualTo(Orientation.Horizontal));
            obj.Orientation = Orientation.Horizontal;
            Assert.That(obj.GetProperty("orientation"), Is.EqualTo(Orientation.Horizontal));
            Assert.That(notified, Is.EqualTo(new[] { "orientation", "dir", "dir", "orientation" }));
        }

        [Test]
        public void TestPlainChild()
        {
            using var obj = new PlainChild();
            var notified = Notified(obj);
            obj.SetProperty("orientation", Orientation.Vertical);
            Assert.That(obj.Orientation, Is.EqualTo(Orientation.Vertical));
            Assert.That(((IOrientable)obj).Orientation, Is.EqualTo(Orientation.Vertical));
            ((IOrientable)obj).Orientation = Orientation.Horizontal;
            Assert.That(obj.GetProperty("orientation"), Is.EqualTo(Orientation.Horizontal));
            Assert.That(notified, Is.EqualTo(new[] { "orientation", "orientation" }));
        }

        [Test]
        public void TestVirtualChild()
        {
            using var obj = new VirtualChild();
            var notified = Notified(obj);
            obj.SetProperty("orientation", Orientation.Vertical);
            Assert.That(obj.Orientation, Is.EqualTo(Orientation.Vertical));
            Assert.That(((VirtualParent)obj).Orientation, Is.EqualTo(Orientation.Vertical));
            ((VirtualParent)obj).Orientation = Orientation.Horizontal;
            Assert.That(obj.GetProperty("orientation"), Is.EqualTo(Orientation.Horizontal));
            Assert.That(notified, Is.EqualTo(new[] { "orientation", "orientation" }));
        }

        [Test]
        public void TestImplementingChild()
        {
            using var obj = new ImplementingChild();
            var notified = Notified(obj);
            obj.SetProperty("orientation", Orientation.Vertical);
            Assert.That(obj.Set, Is.EqualTo(1));
            Assert.That(obj.Orientation, Is.EqualTo(Orientation.Vertical));
            Assert.That(((ImplementingParent)obj).Orientation, Is.EqualTo(Orientation.Vertical));
            ((ImplementingParent)obj).Orientation = Orientation.Horizontal;
            Assert.That(obj.GetProperty("orientation"), Is.EqualTo(Orientation.Horizontal));
            Assert.That(((IOrientable)obj).GetOrientation(), Is.EqualTo(Orientation.Horizontal));
            Assert.That(notified, Is.EqualTo(new[] { "orientation", "orientation" }));
        }

        [Test]
        public void TestBuildableBox()
        {
            BuildableBox.Added = 0;
            using var builder = Builder.NewFromString(
                """
                <interface>
                  <object class="TestInterfacePropertyOfParentBuildableBox" id="box">
                    <child><object class="GtkLabel"/></child>
                  </object>
                </interface>
                """
            );
            Assert.That(builder.GetObject("box"), Is.InstanceOf<BuildableBox>());
            Assert.That(BuildableBox.Added, Is.EqualTo(1));
        }
    }
}
