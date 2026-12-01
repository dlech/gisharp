// SPDX-License-Identifier: LGPL-2.0-or-later
//
// MyTextView of widget-factory.c: a text view with a background image.
// Copyright (C) 2011 Canonical Ltd (the original C program)

using System;
using System.ComponentModel;
using GISharp.Lib.Gtk;
using GISharp.Runtime;

namespace GISharp.Samples.WidgetFactory
{
    // TODO: the background image (snapshot_layer), not ported yet
    [GType("MyTextView")]
    sealed class MyTextView : TextView
    {
        [EditorBrowsable(EditorBrowsableState.Never)]
        public MyTextView(IntPtr handle, Transfer ownership)
            : base(handle, ownership) { }
    }
}
