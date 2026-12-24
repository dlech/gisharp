// SPDX-License-Identifier: MIT
// Copyright (c) 2026 David Lechner <david@lechnology.com>

using System;
using System.Collections.Generic;
using System.ComponentModel;
using GISharp.Lib.GObject;
using GISharp.Lib.Gtk;
using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.Gtk
{
    public class TextBufferTests
    {
        [Test]
        public void TestTextIsNeverNull()
        {
            GtkDisplay.InitOrIgnore();
            // (a string, not a string?, also of an empty buffer)
            string text = new TextBuffer(null).Text;
            Assert.That(text, Is.Empty);
            text = new Entry().Text;
            Assert.That(text, Is.Empty);
            IEditable editable = new PasswordEntry();
            text = editable.Text;
            Assert.That(text, Is.Empty);
        }

        [Test]
        public void TestInsertChildAnchorSignal()
        {
            var buffer = new TextBuffer(null) { Text = "ab" };
            TextChildAnchor? inserted = null;
            buffer.InsertChildAnchorSignal += (_, ref location, anchor) =>
            {
                Assert.That(location.Offset, Is.EqualTo(1));
                inserted = anchor;
            };
            buffer.GetIterAtOffset(out var iter, 1);
            var created = buffer.CreateChildAnchor(ref iter);
            Assert.That(inserted, Is.SameAs(created));
        }

        [Test]
        public void TestDoInsertText()
        {
            var buffer = RecordingTextBuffer.New();
            // (the override gets the text, and the base gets the length in
            // bytes of it, which is not the number of chars)
            buffer.InsertAtCursor("é€");
            buffer.InsertAtCursor("xY"u8[..1]);
            // (of markup, GTK inserts each run, which is not NUL-terminated,
            // with its length, which the override gets the text with, and
            // the base revalidates the iter of insert_markup(), which the
            // override gets by reference)
            buffer.GetEndIter(out var end);
            buffer.InsertMarkup(ref end, "<b>a</b>bc"u8);
            Assert.That(buffer.Texts, Is.EqualTo(new[] { "é€", "x", "a", "bc" }));
            buffer.GetBounds(out var start, out end);
            Assert.That(buffer.GetText(start, end, false), Is.EqualTo("é€xabc"));
        }
    }

    public class TextIterStructTests
    {
        [Test]
        public void TestDefault()
        {
            var buffer = new TextBuffer(null);
            // (an exception, not a crash, which GTK would be)
            Assert.That(() => default(TextIter).Offset, Throws.ArgumentException);
            Assert.That(() => buffer.GetText(default, default, false), Throws.ArgumentException);
            Assert.That(default(TextIter), Is.EqualTo(default(TextIter)));
        }

        [Test]
        public void TestEmitInsertText()
        {
            // (the type of the iter of GtkTextBuffer::insert-text has the
            // static scope flag, which the GValue is made without)
            var buffer = new TextBuffer(null);
            buffer.SetText("ac");
            buffer.GetIterAtOffset(out var iter, 1);
            var insertText = Signal.Lookup<TextBuffer>("insert-text");
            buffer.Emit(insertText, default, iter, "b", 1);
            Assert.That(buffer.Text, Is.EqualTo("abc"));
        }

        [Test]
        public void TestMarks()
        {
            var buffer = new TextBuffer(null);
            buffer.SetText("abc");
            // (the insert mark, a property that is not Insert(), a method)
            buffer.GetIterAtMark(out var insert, buffer.InsertMark);
            Assert.That(insert.Offset, Is.EqualTo(3));
            // (GtkTextBuffer::mark-set, which has a GtkTextMark)
            TextMark? setMark = null;
            var setOffset = -1;
            buffer.MarkSetSignal += (_, in location, mark) =>
            {
                setMark = mark;
                setOffset = location.Offset;
            };
            buffer.GetIterAtOffset(out var iter, 1);
            var created = buffer.CreateMark("m", iter, true);
            Assert.That(setMark, Is.EqualTo(created));
            Assert.That(setOffset, Is.EqualTo(1));
            Assert.That(created.Name, Is.EqualTo("m"));
            Assert.That(created.Buffer, Is.EqualTo(buffer));
        }

        [Test]
        public void TestValue()
        {
            var buffer = new TextBuffer(null);
            buffer.SetText("abc");
            buffer.GetIterAtOffset(out var iter, 1);
            // (a copy of the struct, with the copy function of the type)
            var value = new GISharp.Lib.GObject.Value(typeof(TextIter).ToGType());
            value.Set(iter);
            Assert.That(value.Get(), Is.EqualTo(iter));
            value.Unset();
            // (a GValue of a GValue: a copy of its contents, which it owns)
            var inner = new Value(GType.String, "x");
            var outer = new Value(typeof(Value).ToGType());
            outer.Set(inner);
            var a = (Value)outer.Get()!;
            var b = (Value)outer.Get()!;
            outer.Unset();
            inner.Unset();
            Assert.That(a.Get(), Is.EqualTo("x"));
            a.Unset();
            Assert.That(b.Get(), Is.EqualTo("x"));
            b.Unset();
            // (and of an unset one)
            outer = new Value(typeof(Value).ToGType());
            outer.Set(default(Value));
            Assert.That(((Value)outer.Get()!).ValueGType, Is.EqualTo(GType.Invalid));
            outer.Unset();
        }

        [Test]
        public void TestEqualsAndSort()
        {
            var buffer = new TextBuffer(null);
            buffer.SetText("abc\ndef");
            Assert.That(buffer.TryGetIterAtLine(out var line, 1), Is.True);
            buffer.GetIterAtOffset(out var offset, 4);
            // (the same position, not the same bytes)
            Assert.That(line.Equals(offset), Is.True);
            Assert.That(line == offset, Is.True);
            Assert.That(line.GetHashCode(), Is.EqualTo(offset.GetHashCode()));
            buffer.GetStartIter(out var start);
            Assert.That(line == start, Is.False);
            var iters = new System.Collections.Generic.List<TextIter> { line, start };
            iters.Sort();
            Assert.That(iters[0].Offset, Is.Zero);
        }
    }

    public class TreeIterStructTests
    {
        [Test]
        public void TestFields()
        {
            // (for an implementation of a tree model)
            var iter = new TreeIter { Stamp = 1, UserData = 2 };
            Assert.That((iter.Stamp, iter.UserData), Is.EqualTo((1, (System.IntPtr)2)));
        }
    }

    public class TextBufferConstIterTests
    {
        [Test]
        public void TestApplyTagSignal()
        {
            var buffer = new TextBuffer(null);
            buffer.SetText("abc");
            var tag = new TextTag("t");
            buffer.TagTable.Add(tag);
            // (a handler gets the start and end, which are const in C, as in)
            var offsets = (-1, -1);
            buffer.ApplyTagSignal += (_, _, in start, in end) =>
                offsets = (start.Offset, end.Offset);
            buffer.GetBounds(out var start, out var end);
            buffer.ApplyTag(tag, start, end);
            Assert.That(offsets, Is.EqualTo((0, 3)));
            buffer.GetStartIter(out var first);
            Assert.That(first.HasTag(tag), Is.True);
        }

        [Test]
        public void TestSearchIntoTheSameIter()
        {
            var buffer = new TextBuffer(null);
            buffer.SetText("abc");
            buffer.GetStartIter(out var iter);
            // (the match start is the same variable as the iter, as C allows)
            Assert.That(iter.TryForwardSearch("c", 0, out iter, out var end, null), Is.True);
            Assert.That(iter.Offset, Is.EqualTo(2));
            Assert.That(end.Offset, Is.EqualTo(3));
        }
    }

    [GType]
    sealed partial class RecordingTextBuffer : TextBuffer
    {
        public List<string> Texts { get; } = new();

        public static RecordingTextBuffer New() => CreateInstance<RecordingTextBuffer>();

        protected override void DoInsertText(ref TextIter pos, string newText)
        {
            Texts.Add(newText);
            base.DoInsertText(ref pos, newText);
        }
    }
}
