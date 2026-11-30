// SPDX-License-Identifier: MIT
// Copyright (c) 2026 David Lechner <david@lechnology.com>

using System;
using System.Collections.Generic;
using System.ComponentModel;
using GISharp.Lib.Gtk;
using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.Gtk
{
    public class TextBufferTests
    {
        [Test]
        public void TestDoInsertText()
        {
            var buffer = RecordingTextBuffer.New();
            // (the override gets the text, and the base gets the length in
            // bytes of it, which is not the number of chars; not markup, of
            // which the base would revalidate a copy of the iter, not the one
            // of insert_markup(), see TestTextBufferInsertTextSignal)
            buffer.InsertAtCursor("é€");
            buffer.InsertAtCursor("xY"u8[..1]);
            Assert.That(buffer.Texts, Is.EqualTo(new[] { "é€", "x" }));
            buffer.GetBounds(out var start, out var end);
            Assert.That(buffer.GetText(start, end, false), Is.EqualTo("é€x"));
        }
    }

    [GType]
    sealed class RecordingTextBuffer : TextBuffer
    {
        public List<string> Texts { get; } = new();

        public static RecordingTextBuffer New() => CreateInstance<RecordingTextBuffer>();

        [EditorBrowsable(EditorBrowsableState.Never)]
        public RecordingTextBuffer(IntPtr handle, Transfer ownership)
            : base(handle, ownership) { }

        protected override void DoInsertText(TextIter pos, string newText)
        {
            Texts.Add(newText);
            base.DoInsertText(pos, newText);
        }
    }
}
