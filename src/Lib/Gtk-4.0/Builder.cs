// SPDX-License-Identifier: MIT
// Copyright (c) 2026 David Lechner <david@lechnology.com>

using System;
using GISharp.Lib.GObject;
using GISharp.Runtime;

namespace GISharp.Lib.Gtk
{
    partial class Builder
    {
#pragma warning disable CA1822 // the generated declaration is an instance method
        partial void CheckExtendWithTemplateArgs(
            GISharp.Lib.GObject.Object @object,
            GType templateType,
            ReadOnlySpan<byte> buffer
        )
        {
            // (GTK returns FALSE without an error for an empty one, which is
            // one whose first byte is NUL, too)
            if (buffer.IsEmpty || buffer[0] == 0)
            {
                throw new ArgumentException(
                    "The template must not be empty (or start with a NUL byte).",
                    nameof(buffer)
                );
            }
        }
#pragma warning restore CA1822
    }
}
