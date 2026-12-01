// SPDX-License-Identifier: MIT

using System;
using GISharp.Lib.GObject;

namespace GISharp.Lib.Gtk
{
    partial class ListStore
    {
        /// <summary>
        /// Sets the value of a cell of a row, converted to the type of the
        /// column (see <see cref="TreeModel.GetColumnType"/> and
        /// <see cref="Value.Set(object?)"/>), e.g. an <see cref="int"/> for a
        /// column of type guint.
        /// </summary>
        /// <param name="iter">the row</param>
        /// <param name="column">the column</param>
        /// <param name="value">the value</param>
        /// <exception cref="ArgumentException">
        /// The value can't be converted to the type of the column.
        /// </exception>
        [Obsolete("Use list models")]
        public void SetValue(in TreeIter iter, int column, object? value)
        {
            var value_ = new Value(this.GetColumnType(column));
            try
            {
                value_.Set(value);
                SetValue(iter, column, in value_);
            }
            finally
            {
                value_.Unset();
            }
        }
    }
}
