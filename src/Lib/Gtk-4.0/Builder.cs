// SPDX-License-Identifier: MIT
// Copyright (c) 2026 David Lechner <david@lechnology.com>

using System;
using GISharp.Lib.GObject;
using GISharp.Runtime;

namespace GISharp.Lib.Gtk
{
    partial class Builder
    {
        /// <summary>
        /// Converts a string (as in a UI definition) to a value of the type of
        /// <paramref name="pspec"/>, converted to a managed value (see
        /// <see cref="Value.Get()"/>).
        /// </summary>
        /// <exception cref="GLib.Error.Exception">
        /// The string can't be converted.
        /// </exception>
        public object? ValueFromString(ParamSpec pspec, string @string)
        {
            ValueFromString(pspec, @string, out var value);
            try
            {
                return value.Get();
            }
            finally
            {
                value.Unset();
            }
        }

        /// <summary>
        /// Converts a string (as in a UI definition) to a value of type
        /// <paramref name="type"/>, converted to a managed value (see
        /// <see cref="Value.Get()"/>).
        /// </summary>
        /// <exception cref="GLib.Error.Exception">
        /// The string can't be converted.
        /// </exception>
        public object? ValueFromStringType(GType type, string @string)
        {
            ValueFromStringType(type, @string, out var value);
            try
            {
                return value.Get();
            }
            finally
            {
                value.Unset();
            }
        }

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
