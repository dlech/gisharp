// SPDX-License-Identifier: MIT

#pragma warning disable CS0612, CS0618 // GtkFontButton, GtkColorButton

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using GISharp.Lib.GObject;
using GISharp.Lib.Gtk;
using GISharp.Runtime;
using NUnit.Framework;
using Object = GISharp.Lib.GObject.Object;

namespace GISharp.Test.Gtk
{
    // the properties of the interfaces of a bound class are public properties
    // of the class
    public partial class InterfacePropertiesTests
    {
        [SetUp]
        public void SetUp() => GtkDisplay.InitOrIgnore();

        // (as custom-widget.md has it: Orientation names the property and
        // the enum)
        [GType]
        sealed partial class Column : Box
        {
            protected override void DoConstructed()
            {
                base.DoConstructed();
                Orientation = Orientation.Vertical;
            }
        }

        // (as names.md has it: Editable names the property, not the static
        // class of the extension methods)
        [GType]
        sealed partial class ShortEntry : Entry
        {
            public void DeleteFirst()
            {
                Editable = true;
                this.DeleteText(0, 1);
                GISharp.Lib.Gtk.Editable.DeleteText(this, 0, 1);
            }
        }

        [Test]
        public void TestOrientable()
        {
            using var box = new Box(Orientation.Horizontal, 0);
            box.Orientation = Orientation.Vertical;
            Assert.That(((IOrientable)box).Orientation, Is.EqualTo(Orientation.Vertical));
            Assert.That(box.GetOrientation(), Is.EqualTo(Orientation.Vertical));
            ((IOrientable)box).Orientation = Orientation.Horizontal;
            Assert.That(box.Orientation, Is.EqualTo(Orientation.Horizontal));
        }

        [Test]
        public void TestEditable()
        {
            using var entry = new Entry();
            entry.Text = "abc";
            entry.WidthChars = 7;
            Assert.That(entry.GetText(), Is.EqualTo("abc"));
            Assert.That(entry.GetWidthChars(), Is.EqualTo(7));
            entry.SelectRegion(1, 3);
            Assert.That(entry.SelectionBound, Is.EqualTo(((IEditable)entry).SelectionBound));
        }

        [Test]
        public void TestScrollable()
        {
            using var adjustment = new Adjustment(1, 0, 10, 1, 2, 3);
            using var view = new TextView();
            view.Vadjustment = adjustment;
            view.VscrollPolicy = ScrollablePolicy.Natural;
            Assert.That(((IScrollable)view).Vadjustment, Is.SameAs(adjustment));
            Assert.That(view.GetVscrollPolicy(), Is.EqualTo(ScrollablePolicy.Natural));
        }

        [Test]
        public void TestActionable()
        {
            using var button = new Button();
            button.ActionName = "app.quit";
            Assert.That(button.GetActionName(), Is.EqualTo("app.quit"));
        }

        [Test]
        public void TestChoosers()
        {
            using var font = new FontButton();
            font.PreviewText = "preview";
            Assert.That(font.GetPreviewText(), Is.EqualTo("preview"));
            using var color = new ColorButton();
            color.UseAlpha = true;
            Assert.That(color.GetUseAlpha(), Is.True);
        }

        [Test]
        public void TestCellEditable()
        {
            using var entry = new Entry();
            Assert.That(entry.EditingCanceled, Is.False);
            entry.EditingCanceled = true;
            Assert.That(((ICellEditable)entry).EditingCanceled, Is.True);
        }

        [Test]
        public void TestAccessible()
        {
            // (of Widget, which implements it)
            using var button = new Button();
            Assert.That(button.AccessibleRole, Is.EqualTo(AccessibleRole.Button));
        }

        [Test]
        public void TestObjectInitializer()
        {
            using var box = new Box(Orientation.Horizontal, 0)
            {
                Orientation = Orientation.Vertical,
                Spacing = 6,
            };
            Assert.That(box.GetOrientation(), Is.EqualTo(Orientation.Vertical));
        }

        [Test]
        public void TestSubclass()
        {
            using var column = new Column();
            Assert.That(column.Orientation, Is.EqualTo(Orientation.Vertical));
            Assert.That(column.GetProperty("orientation"), Is.EqualTo(Orientation.Vertical));
        }

        [Test]
        public void TestSubclassOfEntry()
        {
            using var entry = new ShortEntry { Text = "abc" };
            entry.DeleteFirst();
            Assert.That(entry.Text, Is.EqualTo("c"));
        }

        [Test]
        public void TestPropertyChanged()
        {
            using var box = new Box(Orientation.Horizontal, 0);
            var names = new List<string?>();
            ((INotifyPropertyChanged)box).PropertyChanged += (_, e) => names.Add(e.PropertyName);
            box.Orientation = Orientation.Vertical;
            Assert.That(names, Does.Contain("Orientation"));
        }

        // (each GObject property of each interface of each bound class: a
        // public property of the class or a parent is the implementation of
        // the interface's, not the default one of the interface, also where
        // the class declared it before, as GSimpleAction. One that clashes is
        // to be listed here, see InterfacePropertyExtensions in CodeGen.)
        [TestCase(typeof(GISharp.Lib.Gio.SimpleAction), 5)]
        [TestCase(typeof(Box), 70)]
        public void TestAllBoundClasses(System.Type ofAssembly, int atLeast)
        {
            var count = 0;
            var missing = new List<string>();
            var classes = ofAssembly
                .Assembly.GetExportedTypes()
                .Where(x => x.IsClass && !x.IsNested && x.IsSubclassOf(typeof(Object)));
            foreach (var @class in classes)
            {
                foreach (var @interface in @class.GetInterfaces())
                {
                    var map = @class.GetInterfaceMap(@interface);
                    foreach (var property in @interface.GetProperties())
                    {
                        if (property.GetCustomAttribute<GPropertyAttribute>() is null)
                        {
                            continue;
                        }
                        count++;
                        foreach (var accessor in property.GetAccessors())
                        {
                            var target = map.TargetMethods[
                                Array.IndexOf(map.InterfaceMethods, accessor)
                            ];
                            if (target is not { IsPublic: true, DeclaringType.IsClass: true })
                            {
                                missing.Add($"{@class.Name}: {@interface.Name}.{accessor.Name}");
                            }
                        }
                    }
                }
            }
            // (a class can't have a member of its own name)
            string[] clashes =
                ofAssembly == typeof(Box)
                    ? ["Text: IEditable.get_Text", "Text: IEditable.set_Text"]
                    : [];
            Assert.That(missing, Is.EquivalentTo(clashes));
            Assert.That(count, Is.AtLeast(atLeast));
        }
    }
}
