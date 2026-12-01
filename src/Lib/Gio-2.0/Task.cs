// SPDX-License-Identifier: MIT

using System;
using GISharp.Lib.GObject;
using GISharp.Runtime;

namespace GISharp.Lib.Gio
{
    partial class Task
    {
        /// <summary>
        /// Sets the result of the task to <paramref name="result"/> as type
        /// <paramref name="type"/> (see <see cref="Value.Set(object?)"/>),
        /// and completes the task.
        /// </summary>
        /// <exception cref="ArgumentException">
        /// The value can't be converted to <paramref name="type"/>.
        /// </exception>
        public void ReturnValue(GType type, object? result)
        {
            var value = new Value(type);
            try
            {
                value.Set(result);
                ReturnValue(in value);
            }
            finally
            {
                value.Unset();
            }
        }

        /// <summary>
        /// Gets the result of the task (that <see cref="ReturnValue(GType, object?)"/>
        /// set), converted to a managed value (see <see cref="Value.Get()"/>).
        /// </summary>
        /// <exception cref="GLib.Error.Exception">
        /// The task returned an error.
        /// </exception>
        public object? PropagateValue()
        {
            PropagateValue(out var value);
            try
            {
                return value.Get();
            }
            finally
            {
                value.Unset();
            }
        }
    }
}
