// SPDX-License-Identifier: MIT

using System;
using GISharp.Lib.GObject;

namespace GISharp.Lib.Gtk
{
    partial class TreeModel
    {
        /// <summary>
        /// Gets the value of a cell of a row, converted to a managed value
        /// (see <see cref="Value.Get()"/>), e.g. a <see cref="uint"/> for a
        /// column of type guint.
        /// </summary>
        /// <param name="treeModel">the tree model</param>
        /// <param name="iter">the row</param>
        /// <param name="column">the column</param>
        [Obsolete("Use list models")]
        public static object? GetValue(this ITreeModel treeModel, in TreeIter iter, int column)
        {
            treeModel.GetValue(iter, column, out var value);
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
        /// Gets the value of a cell of a row, converted to
        /// <typeparamref name="T"/> (see <see cref="Value.Get{T}()"/>), e.g.
        /// <c>GetValue&lt;int&gt;(iter, 0)</c> of a column of type guint.
        /// </summary>
        /// <param name="treeModel">the tree model</param>
        /// <param name="iter">the row</param>
        /// <param name="column">the column</param>
        /// <exception cref="InvalidCastException">
        /// The value can't be converted to <typeparamref name="T"/>.
        /// </exception>
        [Obsolete("Use list models")]
        public static T GetValue<T>(this ITreeModel treeModel, in TreeIter iter, int column)
        {
            treeModel.GetValue(iter, column, out var value);
            try
            {
                return value.Get<T>();
            }
            finally
            {
                value.Unset();
            }
        }
    }
}
