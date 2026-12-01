// SPDX-License-Identifier: MIT

using System;
using GISharp.Lib.Gio;
using GISharp.Lib.GObject;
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
        public void TestPropertyOfAbstractType()
        {
            // (the type of GtkLabel:mnemonic-widget is GtkWidget, which is
            // abstract)
            var label = new Label("_x");
            Assert.That(label.GetProperty("mnemonic-widget"), Is.Null);
            var button = new Button();
            label.SetProperty("mnemonic-widget", button);
            Assert.That(label.GetProperty("mnemonic-widget"), Is.SameAs(button));
        }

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
            // UTF-8 bytes, a slice (the position is in characters)
            entry.InsertText("éY"u8[..2], ref position);
            Assert.That(position, Is.EqualTo(3));
            Assert.That(entry.GetText(), Is.EqualTo("aXéb"));
            // (empty, which is "", not NULL)
            entry.InsertText(""u8, ref position);
            Assert.That(position, Is.EqualTo(3));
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
            // (UTF-8 bytes, a slice, the rest of which would not parse)
            var bytes = System.Text.Encoding.UTF8.GetBytes(ui + "<garbage");
            var builder2 = Builder.NewFromString(bytes.AsSpan(0, bytes.Length - 8));
            Assert.That(builder2.GetObject("label"), Is.TypeOf<Label>());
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
        public void TestBuilderAddFromString()
        {
            const string ui = "<interface><object class=\"GtkLabel\" id=\"label\"/></interface>";
            var builder = new Builder();
            // UTF-8 bytes, a slice (the rest would not parse)
            var bytes = System.Text.Encoding.UTF8.GetBytes(ui + "<garbage");
            builder.AddFromString(bytes.AsSpan(0, ui.Length));
            Assert.That(builder.GetObject("label"), Is.TypeOf<Label>());
        }

        [Test]
        public void TestBuilderExtendWithTemplateEmpty()
        {
            var builder = new Builder();
            var label = new Label(null);
            // (an exception, not a critical and false without an error)
            Assert.That(
                () => builder.ExtendWithTemplate(label, typeof(Label).ToGType(), ""u8),
                Throws.ArgumentException
            );
            Assert.That(
                () => builder.ExtendWithTemplate(label, typeof(Label).ToGType(), ""),
                Throws.ArgumentException
            );
            // (which GTK takes for empty, too)
            Assert.That(
                () =>
                    builder.ExtendWithTemplate(label, typeof(Label).ToGType(), "\0<interface/>"u8),
                Throws.ArgumentException
            );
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
        public void TestTextBufferUtf8()
        {
            var buffer = new TextBuffer(null);
            // a string, whose length in bytes is not its Length
            buffer.SetText("héllo");
            Assert.That(buffer.CharCount, Is.EqualTo(5));
            buffer.GetEndIter(out var end);
            // UTF-8 bytes, which don't have to be NUL-terminated
            buffer.Insert(ref end, " wörld!"u8[..7]);
            // an empty one is "", not NULL
            buffer.InsertAtCursor(""u8);
            buffer.InsertAtCursor(default(System.ReadOnlySpan<byte>));
            buffer.GetBounds(out var start, out end);
            Assert.That(buffer.GetText(start, end, false), Is.EqualTo("héllo wörld"));
            Assert.That(() => buffer.SetText((string)null!), Throws.ArgumentNullException);
            // markup
            buffer.SetText("");
            buffer.GetStartIter(out start);
            buffer.InsertMarkup(ref start, "<b>bold</b>XX"u8[..11]);
            buffer.GetBounds(out start, out end);
            Assert.That(buffer.GetText(start, end, false), Is.EqualTo("bold"));
        }

        [Test]
        public void TestTextBufferInsertTextSignal()
        {
            var buffer = new TextBuffer(null);
            var texts = new System.Collections.Generic.List<string>();
            buffer.InsertTextSignal += (_, ref _, text) => texts.Add(text);
            buffer.GetEndIter(out var end);
            // (the handler gets the text without the length, also of a slice,
            // which is NUL-terminated when managed code inserts it)
            buffer.Insert(ref end, "abcXYZ"u8[..3]);
            var bytes = System.Text.Encoding.UTF8.GetBytes("défTAIL");
            buffer.InsertAtCursor(bytes.AsSpan(0, 4));
            // (a long one, which is not copied on the stack)
            var longText = new string('x', 1000);
            buffer.InsertAtCursor(
                System.Text.Encoding.UTF8.GetBytes(longText + "TAIL").AsSpan(0, 1000)
            );
            // (of markup, GTK inserts each run, which is not NUL-terminated,
            // with its length, which the handler gets the text with)
            buffer.GetEndIter(out end);
            buffer.InsertMarkup(ref end, "<b>a</b>bc"u8);
            Assert.That(texts, Is.EqualTo(new[] { "abc", "déf", longText, "a", "bc" }));
        }

        [Test]
        public void TestEditableInsertTextSignal()
        {
            var entry = new Entry();
            var texts = new System.Collections.Generic.List<string>();
            // (the handler gets the text without the length)
            ((IEditable)entry).InsertTextSignal += (_, text, ref position) => texts.Add(text);
            var position = 0;
            entry.InsertText("héXYZ"u8[..3], ref position);
            Assert.That(texts, Is.EqualTo(new[] { "hé" }));
            Assert.That(entry.GetText(), Is.EqualTo("hé"));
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
