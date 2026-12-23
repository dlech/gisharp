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
