// SPDX-License-Identifier: MIT

using System;
using GISharp.Lib.GObject;
using GISharp.Runtime;

namespace GISharp.Lib.Gdk
{
    partial class Clipboard
    {
        /// <summary>
        /// Sets the clipboard to <paramref name="value"/> as type
        /// <paramref name="type"/> (see <see cref="Value.Set(object?)"/>),
        /// e.g. <c>Set(GType.String, "text")</c>.
        /// </summary>
        /// <exception cref="ArgumentException">
        /// The value can't be converted to <paramref name="type"/>.
        /// </exception>
        public void Set(GType type, object? value)
        {
            var value_ = new Value(type);
            try
            {
                value_.Set(value);
                Set(in value_);
            }
            finally
            {
                value_.Unset();
            }
        }
    }
}
