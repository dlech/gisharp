// SPDX-License-Identifier: MIT

using System.Reflection;
using GISharp.Lib.Gtk;
using NUnit.Framework;
using Rectangle = GISharp.Lib.Gdk.Rectangle;

namespace GISharp.Test.Gtk
{
#pragma warning disable CS0612, CS0618 // (cells are deprecated)
    public class CellAreaTests
    {
        [SetUp]
        public void SetUp() => GtkDisplay.InitOrIgnore();

        [Test]
        public void TestGetCellAtPosition()
        {
            var area = (CellArea)new TreeViewColumn().GetProperty("cell-area")!;
            var context = area.CreateContext();
            var rectangle = new Rectangle { Width = 100, Height = 20 };
            CellRenderer? cell = area.GetCellAtPosition(
                context,
                new Label("a"),
                rectangle,
                5,
                5,
                out _
            );
            Assert.That(cell, Is.Null);
            // (and is declared so)
            var method = typeof(CellArea).GetMethod(nameof(CellArea.GetCellAtPosition))!;
            Assert.That(
                new NullabilityInfoContext().Create(method.ReturnParameter).ReadState,
                Is.EqualTo(NullabilityState.Nullable)
            );
        }
    }
#pragma warning restore CS0612, CS0618
}
