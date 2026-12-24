// SPDX-License-Identifier: MIT

using GISharp.Lib.Gtk;
using NUnit.Framework;

namespace GISharp.Test.Gtk
{
    public class FlowBoxTests
    {
        [SetUp]
        public void SetUp()
        {
            GtkDisplay.InitOrIgnore();
        }

        [Test]
        public void TestChildActivatedSignal()
        {
            var box = new FlowBox();
            var label = new Label("a");
            box.Append(label);
            var child = box.GetChildAtIndex(0)!;
            Assert.That(child.Child, Is.SameAs(label));
            FlowBoxChild? activated = null;
            box.ChildActivatedSignal += (_, c) => activated = c;
            child.Activate();
            Assert.That(activated, Is.SameAs(child));
        }

        [Test]
        public void TestSortAndFilter()
        {
            var box = new FlowBox();
            foreach (var text in new[] { "b", "c", "a" })
            {
                box.Append(new Label(text));
            }
            static string Text(FlowBoxChild child) => ((Label)child.Child!).Text;
            box.SetSortFunc((x, y) => string.CompareOrdinal(Text(x), Text(y)));
            Assert.That(Text(box.GetChildAtIndex(0)!), Is.EqualTo("a"));
            box.SetFilterFunc(x => Text(x) != "a");
            Assert.That(box.GetChildAtIndex(0)!.ChildVisible, Is.False);
            Assert.That(box.GetChildAtIndex(1)!.ChildVisible, Is.True);
            box.SetFilterFunc(null);
            Assert.That(box.GetChildAtIndex(0)!.ChildVisible, Is.True);
        }

        [Test]
        public void TestNoSelectedChildren()
        {
            // (NULL in C)
            using var children = new FlowBox().SelectedChildren;
            Assert.That(children, Is.Not.Null);
            Assert.That(children, Is.Empty);
        }

        [Test]
        public void TestSelectedChildren()
        {
            var box = new FlowBox { SelectionMode = SelectionMode.Multiple };
            box.Append(new Label("a"));
            box.Append(new Label("b"));
            var child = box.GetChildAtIndex(1)!;
            box.SelectChild(child);
            Assert.That(child.IsSelected, Is.True);
            Assert.That(box.SelectedChildren, Is.EqualTo(new[] { child }));
        }
    }
}
