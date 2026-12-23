// SPDX-License-Identifier: MIT

using System;
using GISharp.Runtime;
using Object = GISharp.Lib.GObject.Object;

namespace GISharp.Lib.Gio
{
    unsafe partial class ListStore
    {
        // (construct-only)
        GType itemType;

        // GLib only logs a critical of a wrong argument, and changes nothing

        static partial void CheckNewArgs(GType itemType)
        {
            if (!itemType.IsA(GType.Object))
            {
                throw new ArgumentException(
                    $"The items of a ListStore are objects: '{itemType.Name}' isn't a GObject type",
                    nameof(itemType)
                );
            }
        }

        partial void CheckAppendArgs(Object item) => CheckItem(item, nameof(item));

        partial void CheckInsertArgs(uint position, Object item)
        {
            ArgumentOutOfRangeException.ThrowIfGreaterThan(position, NItems);
            CheckItem(item, nameof(item));
        }

        partial void CheckRemoveArgs(uint position) =>
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(position, NItems);

#pragma warning disable CA1822 // (the generated declaration isn't static)
        partial void CheckTryFindArgs(Object item) => ArgumentNullException.ThrowIfNull(item);
#pragma warning restore CA1822

        void CheckItem(Object item, string paramName)
        {
            ArgumentNullException.ThrowIfNull(item, paramName);
            if (itemType == default)
            {
                itemType = ItemType;
            }
            var gtype = item.GetGType();
            if (!gtype.IsA(itemType))
            {
                throw new ArgumentException(
                    $"The items of this ListStore are of type '{itemType.Name}', not '{gtype.Name}'",
                    paramName
                );
            }
        }

        // (Sort() and InsertSorted() compare in C#, not by GLib's functions:
        // GLib goes on after an exception of the comparison, and changes the
        // store and tells the view, whose handlers would get the exception)

        /// <summary>
        /// Inserts <paramref name="item"/> at its sorted position, by
        /// <paramref name="comparison"/>, after the items that are equal to
        /// it. The store must be sorted by it already.
        /// </summary>
        /// <remarks>
        /// If the comparison throws an exception, so does this method, and
        /// the store is unchanged.
        /// </remarks>
        /// <typeparam name="T">The type of the items.</typeparam>
        /// <returns>The position of the item.</returns>
        /// <exception cref="ArgumentException">
        /// <paramref name="item"/> isn't of <see cref="ItemType"/>.
        /// </exception>
        [Since("2.44")]
        public uint InsertSorted<T>(T item, Comparison<T> comparison)
            where T : Object
        {
            CheckItem(item, nameof(item));
            ArgumentNullException.ThrowIfNull(comparison);
            var nItems = NItems;
            var (low, high) = (0u, nItems);
            while (low < high)
            {
                var middle = low + (high - low) / 2;
                var result = comparison((T)this.GetItem(middle)!, item);
                CheckUnchanged(nItems);
                if (result <= 0)
                {
                    low = middle + 1;
                }
                else
                {
                    high = middle;
                }
            }
            Insert(low, item);
            return low;
        }

        /// <summary>
        /// Sorts the items by <paramref name="comparison"/>, e.g.
        /// <c>store.Sort&lt;TaskItem&gt;((a, b) =&gt; string.Compare(a.Title, b.Title))</c>.
        /// Items that are equal by it keep their order.
        /// </summary>
        /// <remarks>
        /// If the comparison throws an exception, so does this method, and
        /// the store is unchanged.
        /// </remarks>
        /// <typeparam name="T">The type of the items.</typeparam>
        [Since("2.46")]
        public void Sort<T>(Comparison<T> comparison)
            where T : Object
        {
            ArgumentNullException.ThrowIfNull(comparison);
            var items = new T[NItems];
            for (var i = 0; i < items.Length; i++)
            {
                items[i] = (T)this.GetItem((uint)i)!;
            }
            MergeSort(items, new T[items.Length], comparison);
            CheckUnchanged((uint)items.Length);
            Splice(0, (uint)items.Length, items);
        }

        void CheckUnchanged(uint nItems)
        {
            if (NItems != nItems)
            {
                throw new InvalidOperationException("The comparison changed the store");
            }
        }

        // (stable, as GLib's; .NET's sorts wrap an exception of the
        // comparison, and may throw one if it isn't consistent)
        static void MergeSort<T>(Span<T> items, Span<T> buffer, Comparison<T> comparison)
        {
            if (items.Length < 2)
            {
                return;
            }
            var middle = items.Length / 2;
            MergeSort(items[..middle], buffer[..middle], comparison);
            MergeSort(items[middle..], buffer[middle..], comparison);
            items.CopyTo(buffer);
            var (left, right) = (0, middle);
            for (var i = 0; i < items.Length; i++)
            {
                items[i] =
                    right == items.Length
                    || left < middle && comparison(buffer[left], buffer[right]) <= 0
                        ? buffer[left++]
                        : buffer[right++];
            }
        }

        /// <summary>
        /// Removes <paramref name="nRemovals"/> items at
        /// <paramref name="position"/> and inserts
        /// <paramref name="additions"/> there, with one
        /// <see cref="ItemsChangedSignal"/> of the whole change.
        /// </summary>
        /// <exception cref="ArgumentException">
        /// An item isn't of <see cref="ItemType"/>: the store is unchanged.
        /// </exception>
        /// <exception cref="ArgumentOutOfRangeException">
        /// The store has fewer items.
        /// </exception>
        [Since("2.44")]
        public void Splice(uint position, uint nRemovals, params ReadOnlySpan<Object> additions)
        {
            var nItems = NItems;
            ArgumentOutOfRangeException.ThrowIfGreaterThan(position, nItems);
            ArgumentOutOfRangeException.ThrowIfGreaterThan(nRemovals, nItems - position);
            var items = additions.ToArray();
            var handles = new IntPtr[items.Length];
            for (var i = 0; i < items.Length; i++)
            {
                CheckItem(items[i], nameof(additions));
                handles[i] = items[i].UnsafeHandle;
            }
            // (an array of pointers: the generated type lacks a level)
            fixed (IntPtr* additions_ = handles)
            {
                g_list_store_splice(
                    (UnmanagedStruct*)UnsafeHandle,
                    position,
                    nRemovals,
                    (Object.UnmanagedStruct*)additions_,
                    (uint)handles.Length
                );
            }
            GMarshal.PopUnhandledException();
            GC.KeepAlive(this);
            GC.KeepAlive(items);
        }
    }
}
