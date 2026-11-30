// SPDX-License-Identifier: MIT

using GISharp.Lib.Gio;
using GISharp.Lib.Gtk;
using NUnit.Framework;

namespace GISharp.Test.Gtk
{
    /// <summary>
    /// Tests of the widgets that gtk4-widget-factory uses.
    /// </summary>
    public class WidgetFactoryTests
    {
        [SetUp]
        public void SetUp() => GtkDisplay.InitOrIgnore();

        [Test]
        public void TestAdjustment()
        {
            var adjustment = new Adjustment(5, 0, 10, 1, 2, 0);
            var spinButton = new SpinButton(adjustment, 1, 0);
            Assert.That(spinButton.Value, Is.EqualTo(5));
            spinButton.Spin(SpinType.StepForward, 0);
            Assert.That(adjustment.Value, Is.EqualTo(6));
            spinButton.GetRange(out var min, out var max);
            Assert.That((min, max), Is.EqualTo((0.0, 10.0)));

            var scale = new Scale(Orientation.Horizontal, adjustment);
            Assert.That(scale.Adjustment, Is.SameAs(adjustment));
        }

        [Test]
        public void TestEditable()
        {
            var entry = new Entry();
            entry.SetText("ab");
            // inout
            var position = 1;
            entry.InsertText("X", ref position);
            Assert.That(position, Is.EqualTo(2));
            Assert.That(entry.GetText(), Is.EqualTo("aXb"));
            // an extension property of the interface
            ((IEditable)entry).Position = 3;
            Assert.That(((IEditable)entry).Position, Is.EqualTo(3));
        }

        [Test]
        public void TestGrid()
        {
            var grid = new Grid();
            var label = new Label("text");
            grid.Attach(label, 1, 2, 3, 1);
            Assert.That(grid.GetChildAt(1, 2), Is.SameAs(label));
            grid.QueryChild(label, out var column, out var row, out var width, out var height);
            Assert.That((column, row, width, height), Is.EqualTo((1, 2, 3, 1)));
        }

        [Test]
        public void TestNotebook()
        {
            var notebook = new Notebook();
            notebook.AppendPage(new Label("one"), null);
            notebook.AppendPage(new Label("two"), new Label("tab"));
            Assert.That(notebook.NPages, Is.EqualTo(2));
            // a GListModel
            Assert.That(notebook.Pages.NItems, Is.EqualTo(2));
            Assert.That(notebook.Pages.GetItem(1), Is.TypeOf<NotebookPage>());
        }

        [Test]
        public void TestButtons()
        {
            // (hides Button.NewWithMnemonic())
            var toggleButton = ToggleButton.NewWithMnemonic("_Toggle");
            Assert.That(toggleButton, Is.TypeOf<ToggleButton>());
            ((ToggleButton)toggleButton).Active = true;
            Assert.That(((ToggleButton)toggleButton).Active, Is.True);

            var checkButton = new CheckButton("check");
            Assert.That(checkButton.Label, Is.EqualTo("check"));

            var menuButton = new MenuButton();
            menuButton.ArrowDirection = ArrowType.Up;
            Assert.That(menuButton.ArrowDirection, Is.EqualTo(ArrowType.Up));
        }

        [Test]
        public void TestBuilder()
        {
            const string ui = """
                <interface>
                  <object class="GtkBox" id="box">
                    <child>
                      <object class="GtkLabel" id="label">
                        <property name="label">text</property>
                      </object>
                    </child>
                  </object>
                </interface>
                """;
            var builder = Builder.NewFromString(ui);
            var label = builder.GetObject("label");
            Assert.That(label, Is.TypeOf<Label>());
            Assert.That(((Label)label!).LabelText, Is.EqualTo("text"));
            Assert.That(((Label)label).Parent, Is.SameAs(builder.GetObject("box")));
        }

        [Test]
        public void TestGesture()
        {
            var click = new GestureClick();
            var other = new GestureClick();
            // (not the Group property)
            click.GroupWith(other);
            Assert.That(click.IsGroupedWith(other), Is.True);
            Assert.That(click.Group, Has.Member(other));
            click.Ungroup();
            Assert.That(click.IsGroupedWith(other), Is.False);
        }

        [Test]
        public void TestTextBuffer()
        {
            var buffer = new TextBuffer(null);
            buffer.Text = "one\ntwo";
            Assert.That(buffer.LineCount, Is.EqualTo(2));
            Assert.That(buffer.CharCount, Is.EqualTo(7));
        }

        [Test]
        public void TestTextIter()
        {
            var buffer = new TextBuffer(null);
            buffer.Text = "one\ntwo";
            // the iters are filled in by the callee (caller-allocated)
            buffer.GetBounds(out var start, out var end);
            Assert.That((start.Offset, end.Offset), Is.EqualTo((0, 7)));
            Assert.That(buffer.TryGetIterAtLine(out var line, 1), Is.True);
            Assert.That(buffer.GetText(line, end, false), Is.EqualTo("two"));
            // (copies, so that moving one does not move another)
            buffer.GetStartIter(out var iter);
            buffer.GetStartIter(out var other);
            iter.Offset = 4;
            Assert.That(other.Offset, Is.EqualTo(0));
        }

        [Test]
        public void TestColorChooser()
        {
            IColorChooser chooser = new ColorChooserWidget();
            // the color is filled in by the callee (caller-allocated)
            chooser.GetRgba(out var color);
            Assert.That(color.Equals(chooser.Rgba), Is.True);
            chooser.SetRgba(color);
            Assert.That(chooser.Rgba!.Equals(color), Is.True);
        }
    }
}
