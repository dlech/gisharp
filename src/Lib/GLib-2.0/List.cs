// SPDX-License-Identifier: MIT
// Copyright (c) 2015-2021 David Lechner <david@lechnology.com>

using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using GISharp.Runtime;

namespace GISharp.Lib.GLib
{
    unsafe partial class List
    {
        /// <inheritdoc/>
        public override IntPtr UnsafeHandle => handle; // null handle is OK here

        // The handle changes when the list changes (and is null when it is
        // empty), so lists are only equal to themselves.

        /// <inheritdoc/>
        public override bool Equals(object? obj) => ReferenceEquals(this, obj);

        /// <inheritdoc/>
        public override int GetHashCode() => RuntimeHelpers.GetHashCode(this);

        // (the handle doesn't tell: it is also null for an empty list, and
        // after Take(), when the nodes still exist; set before the nodes are
        // freed, which can run callbacks)
        internal bool IsDisposed { get; private protected set; }

        // Counts the changes that an enumerator can't go on after: a node was
        // removed (its pointers to nodes can be of a freed one), or the nodes
        // were reordered. Adding nodes is none: it frees nothing, and
        // InsertBefore() takes an enumerator.
        internal int Version { get; private set; }

        // the removed node, if this was the last change
        IntPtr removedNode;

        // whether the only change since the version is that the node was removed
        internal bool IsOnlyRemoved(int version, IntPtr node) =>
            Version == version + 1 && node != IntPtr.Zero && node == removedNode;

        void SetChanged(IntPtr removedNode = default)
        {
            Version++;
            this.removedNode = removedNode;
        }

        /// <summary>
        /// Takes the nodes of this list, and the items that they own.
        /// </summary>
        /// <remarks>
        /// The list is empty after this, and can still be used. Going on with
        /// a loop over it throws an <see cref="InvalidOperationException"/>.
        /// </remarks>
        /// <returns>
        /// the first node, or <see cref="IntPtr.Zero"/> if the list was empty
        /// </returns>
        public override IntPtr Take()
        {
            // (the new owner frees the nodes)
            SetChanged();
            return base.Take();
        }

        static UnmanagedStruct* FindNode(UnmanagedStruct* node, IntPtr data)
        {
            while (node is not null && node->Data != data)
            {
                node = node->Next;
            }
            return node;
        }

        private protected List(IntPtr handle, Transfer ownership)
            : base(handle, ownership)
        {
            if (ownership == Transfer.None)
            {
                GC.SuppressFinalize(this);
                throw new ArgumentException("requires owned List", nameof(ownership));
            }
        }

        /// <summary>
        /// Adds the second <see cref="List"/> onto the end of the first <see cref="List"/>.
        /// Note that the elements of the second <see cref="List"/> are not copied.
        /// They are used directly.
        /// </summary>
        /// <param name="list2">
        /// the <see cref="List"/> to add to the end of the first <see cref="List"/>,
        ///     this must point  to the top of the list
        /// </param>
        private protected void Concat(List list2)
        {
            var list1_ = (UnmanagedStruct*)handle;
            var list2_ = (UnmanagedStruct*)list2.handle;
            handle = (IntPtr)g_list_concat(list1_, list2_);
            list2.handle = IntPtr.Zero;
            // (this list frees its nodes now)
            list2.SetChanged();
            GMarshal.PopUnhandledException();
        }

        /// <summary>
        /// Adds a new element on to the end of the list.
        /// </summary>
        /// <remarks>
        /// Note that the return value is the new start of the list,
        /// if @list was empty; make sure you store the new value.
        ///
        /// <see cref="Append"/> has to traverse the entire list to find the end,
        /// which is inefficient when adding multiple elements. A common idiom
        /// to avoid the inefficiency is to use <see cref="Prepend"/> and reverse
        /// the list with <see cref="Reverse"/> when all elements have been added.
        /// </remarks>
        /// <param name="data">
        /// the data for the new element
        /// </param>
        private protected void Append(IntPtr data)
        {
            var list_ = (UnmanagedStruct*)handle;
            handle = (IntPtr)g_list_append(list_, data);
            GMarshal.PopUnhandledException();
        }

        /// <summary>
        /// Copies a <see cref="List{T}"/>.
        /// </summary>
        /// <remarks>
        /// Note that this is a "shallow" copy. If the list elements
        /// consist of pointers to data, the pointers are copied but
        /// the actual data is not. See <c>g_list_copy_deep()</c> if you need
        /// to copy the data as well.
        /// </remarks>
        /// <returns>
        /// the start of the new list that holds the same data as @list
        /// </returns>
        private protected WeakList<T> Copy<T>()
            where T : Opaque?
        {
            var list_ = (UnmanagedStruct*)handle;
            var ret_ = g_list_copy(list_);
            GMarshal.PopUnhandledException();
            var ret = new WeakList<T>((IntPtr)ret_, Transfer.Container);
            GC.KeepAlive(this);
            return ret;
        }

        /// <summary>
        /// Calls a function for each element of a <see cref="List"/>.
        /// </summary>
        /// <param name="func">
        /// the function to call with each element's data
        /// </param>
        private protected void Foreach<T>(Func<T> func)
            where T : Opaque?
        {
            var list_ = (UnmanagedStruct*)UnsafeHandle;
            var func_ = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void>)&FuncMarshal.Callback;

            var marshalFunc = new Func(
                (IntPtr data_) =>
                {
                    var data = GetInstance<T>(data_, Transfer.None);
                    func(data);
                }
            );

            var userDataHandle = GCHandle.Alloc((marshalFunc, CallbackScope.Call));
            var userData_ = (IntPtr)userDataHandle;
            g_list_foreach(list_, func_, userData_);
            GMarshal.PopUnhandledException();
            userDataHandle.Free();
            GC.KeepAlive(this);
        }

        private protected void Free()
        {
            g_list_free((UnmanagedStruct*)handle);
            GC.KeepAlive(this);
        }

        private protected void FreeFull(delegate* unmanaged[Cdecl]<IntPtr, void> freeFunc)
        {
            g_list_free_full((UnmanagedStruct*)handle, freeFunc);
            GC.KeepAlive(this);
        }

        /// <summary>
        /// Gets the position of the element containing
        /// the given data (starting from 0).
        /// </summary>
        /// <param name="data">
        /// the data to find
        /// </param>
        /// <returns>
        /// the index of the element containing the data,
        ///     or -1 if the data is not found
        /// </returns>
        private protected int IndexOf(IntPtr data)
        {
            var list_ = (UnmanagedStruct*)handle;
            var ret = g_list_index(list_, data);
            GMarshal.PopUnhandledException();
            GC.KeepAlive(this);
            return ret;
        }

        /// <summary>
        /// Inserts a new element into the list at the given position.
        /// </summary>
        /// <param name="data">
        /// the data for the new element
        /// </param>
        /// <param name="position">
        /// the position to insert the element. If this is
        /// negative, or is larger than the number of elements in the
        /// list, the new element is added on to the end of the list.
        /// </param>
        private protected void Insert(IntPtr data, int position)
        {
            var list_ = (UnmanagedStruct*)handle;
            handle = (IntPtr)g_list_insert(list_, data, position);
            GMarshal.PopUnhandledException();
        }

        /// <summary>
        /// Inserts a new element into the list before the given position.
        /// </summary>
        /// <param name="sibling">
        /// the list element before which the new element
        /// is inserted or <c>null</c> to insert at the end of the list
        /// </param>
        /// <param name="data">
        /// the data for the new element
        /// </param>
        private protected void InsertBefore(IntPtr sibling, IntPtr data)
        {
            var list_ = (UnmanagedStruct*)handle;
            var sibling_ = (UnmanagedStruct*)sibling;
            handle = (IntPtr)g_list_insert_before(list_, sibling_, data);
            GMarshal.PopUnhandledException();
        }

        /// <summary>
        /// Inserts a new element into the list, using the given comparison
        /// function to determine its position.
        /// </summary>
        /// <remarks>
        /// If you are adding many new elements to a list, and the number of
        /// new elements is much larger than the length of the list, use
        /// g_list_prepend() to add the new items and sort the list afterwards
        /// with g_list_sort().
        /// </remarks>
        /// <param name="data">
        /// the data for the new element
        /// </param>
        /// <param name="func">
        /// the function to compare elements in the list. It should
        /// return a number &gt; 0 if the first parameter comes after the
        /// second parameter in the sort order.
        /// </param>
        private protected void InsertSorted(IntPtr data, UnmanagedCompareFunc func)
        {
            var list_ = (UnmanagedStruct*)handle;
            var func_ = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, int>)
                Marshal.GetFunctionPointerForDelegate(func);
            handle = (IntPtr)g_list_insert_sorted(list_, data, func_);
            GMarshal.PopUnhandledException();
            GC.KeepAlive(func);
        }

        /// <summary>
        /// Gets the number of elements in a <see cref="List"/>.
        /// </summary>
        /// <remarks>
        /// This iterates over the whole list to count its elements.
        /// Use a <c>GQueue</c> instead of a List if you
        /// regularly need the number of items.
        /// </remarks>
        /// <returns>
        /// the number of elements in the <see cref="List"/>
        /// </returns>
        public int Length
        {
            get
            {
                var list_ = (UnmanagedStruct*)handle;
                var ret = g_list_length(list_);
                GMarshal.PopUnhandledException();
                GC.KeepAlive(this);
                return (int)ret;
            }
        }

        /// <summary>
        /// Gets the data of the element at the given position.
        /// </summary>
        /// <param name="n">
        /// the position of the element
        /// </param>
        /// <returns>
        /// the element's data, or <c>null</c> if the position
        ///     is off the end of the <see cref="List{T}"/>
        /// </returns>
        private protected IntPtr NthData(int n)
        {
            var list_ = (UnmanagedStruct*)handle;
            var ret = g_list_nth_data(list_, (uint)n);
            GMarshal.PopUnhandledException();
            return ret;
        }

        /// <summary>
        /// Prepends a new element on to the start of the list.
        /// </summary>
        /// <remarks>
        /// Do not use this function to prepend a new element to a different
        /// element than the start of the list. Use <see cref="InsertBefore"/> instead.
        /// </remarks>
        /// <param name="data">
        /// the data for the new element
        /// </param>
        private protected void Prepend(IntPtr data)
        {
            var list_ = (UnmanagedStruct*)handle;
            handle = (IntPtr)g_list_prepend(list_, data);
            GMarshal.PopUnhandledException();
        }

        /// <summary>
        /// Removes an element from a <see cref="List{T}"/>.
        /// If two elements contain the same data, only the first is removed.
        /// If none of the elements contain the data, the <see cref="List{T}"/> is unchanged.
        /// </summary>
        /// <param name="data">
        /// the data of the element to remove
        /// </param>
        private protected void Remove(IntPtr data)
        {
            var list_ = (UnmanagedStruct*)handle;
            var node = FindNode(list_, data);
            if (node is null)
            {
                return;
            }
            handle = (IntPtr)g_list_delete_link(list_, node);
            SetChanged((IntPtr)node);
            GMarshal.PopUnhandledException();
        }

        /// <summary>
        /// Removes all list nodes with data equal to <paramref name="data"/>.
        /// Returns the new head of the list. Contrast with
        /// <see cref="Remove"/> which removes only the first node
        /// matching the given data.
        /// </summary>
        /// <param name="data">
        /// data to remove
        /// </param>
        private protected void RemoveAll(IntPtr data)
        {
            var list_ = (UnmanagedStruct*)handle;
            var node = FindNode(list_, data);
            if (node is null)
            {
                return;
            }
            var isOnly = FindNode(node->Next, data) is null;
            handle = (IntPtr)g_list_remove_all(list_, data);
            SetChanged(isOnly ? (IntPtr)node : default);
            GMarshal.PopUnhandledException();
        }

        /// <summary>
        /// Reverses a <see cref="List{T}"/>.
        /// It simply switches the next and prev pointers of each element.
        /// </summary>
        public void Reverse()
        {
            var list_ = (UnmanagedStruct*)handle;
            handle = (IntPtr)g_list_reverse(list_);
            SetChanged();
            GMarshal.PopUnhandledException();
        }

        /// <summary>
        /// Sorts a <see cref="List{T}"/> using the given comparison function. The algorithm
        /// used is a stable sort.
        /// </summary>
        /// <param name="compareFunc">
        /// the comparison function used to sort the <see cref="List{T}"/>.
        /// This function is passed the data from 2 elements of the <see cref="List{T}"/>
        /// and should return 0 if they are equal, a negative value if the
        /// first element comes before the second, or a positive value if
        /// the first element comes after the second.
        /// </param>
        private protected void Sort(UnmanagedCompareFunc compareFunc)
        {
            var list_ = (UnmanagedStruct*)handle;
            var compareFunc_ = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, int>)
                Marshal.GetFunctionPointerForDelegate(compareFunc);
            handle = (IntPtr)g_list_sort(list_, compareFunc_);
            SetChanged();
            GMarshal.PopUnhandledException();
            GC.KeepAlive(compareFunc);
        }
    }

    /// <summary>
    /// Enumerates a <see cref="List{T}"/>.
    /// </summary>
    /// <remarks>
    /// During a loop, items can be added to the list, and the current item can
    /// be removed (<c>Remove()</c> removes the first equal item, which can be
    /// another one). Then, <see cref="Current"/> can't be used until the next
    /// <see cref="MoveNext"/>. After any other change, going on with the loop
    /// throws an <see cref="InvalidOperationException"/>.
    /// </remarks>
    public sealed unsafe class ListEnumerator<T> : Opaque, IEnumerator<T>
        where T : IOpaque?
    {
        // the handle moves with MoveNext(), so only equal to itself

        /// <inheritdoc/>
        public override bool Equals(object? obj) => ReferenceEquals(this, obj);

        /// <inheritdoc/>
        public override int GetHashCode() => RuntimeHelpers.GetHashCode(this);

        // (kept alive with the enumerator, e.g. a temporary one; null for a
        // list that has no object)
        readonly List? list;
        readonly IntPtr start;
        IntPtr next;
        int version;

        internal ListEnumerator(List list)
            : base(IntPtr.Zero)
        {
            this.list = list;
            Reset();
        }

        internal ListEnumerator(IntPtr start)
            : base(IntPtr.Zero)
        {
            this.start = start;
            Reset();
        }

        // (its nodes are freed then)
        void ThrowIfDisposed()
        {
            if (list is not null)
            {
                ObjectDisposedException.ThrowIf(list.IsDisposed, list);
            }
        }

        // (the current or the next node can be a freed one then)
        void ThrowIfChanged()
        {
            if (list is not null && list.Version != version)
            {
                var isCurrentRemoved = list.IsOnlyRemoved(version, handle);
                GC.KeepAlive(this);
                throw new InvalidOperationException(
                    isCurrentRemoved
                        ? "The current item was removed from the list"
                        : "The list was changed during the loop, other than by adding items or by removing only the current one"
                );
            }
        }

        // the current node, for InsertBefore()
        internal IntPtr GetNode(List list, string paramName)
        {
            if (this.list is not null && this.list != list)
            {
                throw new ArgumentException("It is an enumerator of another list", paramName);
            }
            ThrowIfDisposed();
            ThrowIfChanged();
            return UnsafeHandle;
        }

        /// <inheritdoc/>
        public void Reset()
        {
            handle = IntPtr.Zero;
            if (list is null)
            {
                next = start;
                return;
            }
            next = list.UnsafeHandle;
            version = list.Version;
            GC.KeepAlive(list);
        }

        /// <inheritdoc/>
        public T Current
        {
            get
            {
                ThrowIfDisposed();
                ThrowIfChanged();
                var ret = GetInstance<T>(
                    ((List.UnmanagedStruct*)UnsafeHandle)->Data,
                    Transfer.None
                );
                GC.KeepAlive(this);
                return ret;
            }
        }

        object? IEnumerator.Current => Current;

        /// <inheritdoc/>
        public bool MoveNext()
        {
            ThrowIfDisposed();
            if (list is not null && list.IsOnlyRemoved(version, handle))
            {
                // (the next node is still valid)
                version = list.Version;
                handle = IntPtr.Zero;
            }
            ThrowIfChanged();
            if (next == IntPtr.Zero)
            {
                return false;
            }
            handle = next;
            next = (IntPtr)((List.UnmanagedStruct*)UnsafeHandle)->Next;
            GC.KeepAlive(this);
            return true;
        }
    }

    /// <summary>
    /// A doubly linked list. The list does not own the data, so caution must
    /// be used since the data or the list itself could be freed at any time.
    /// </summary>
    public sealed unsafe class UnownedList<T> : IEnumerable<T>
        where T : IOpaque?
    {
        private readonly List.UnmanagedStruct* handle;

        /// <summary>
        /// For internal runtime use only.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public UnownedList(List.UnmanagedStruct* handle)
        {
            this.handle = handle;
        }

        IEnumerator IEnumerable.GetEnumerator() => new ListEnumerator<T>((IntPtr)handle);

        IEnumerator<T> IEnumerable<T>.GetEnumerator() => new ListEnumerator<T>((IntPtr)handle);
    }

    /// <summary>
    /// A doubly linked list. The list does not own the data, so caution must
    /// be used since the data could be freed at any time.
    /// </summary>
    public sealed unsafe class WeakList<T> : List, IEnumerable<T>
        where T : Opaque?
    {
        /// <summary>
        /// Creates a new empty list.
        /// </summary>
        public WeakList()
            : this(IntPtr.Zero, Transfer.Container) { }

        private static Transfer AssertWeak(Transfer ownership)
        {
            if (ownership != Transfer.Container)
            {
                throw new ArgumentException("requires Transfer.Container", nameof(ownership));
            }
            return ownership;
        }

        /// <summary>
        /// For internal runtime use only.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public WeakList(IntPtr handle, Transfer ownership)
            : base(handle, AssertWeak(ownership)) { }

        /// <inheritdoc/>
        protected override void Dispose(bool disposing)
        {
            IsDisposed = true;
            Free();
            // zero the handle first so that it is not freed again (by the
            // finalizer) if this throws
            base.Dispose(disposing);
            GMarshal.PopUnhandledException(disposing);
        }

        /// <summary>
        /// Adds the second <see cref="WeakList{T}"/> onto the end of the first <see cref="WeakList{T}"/>.
        /// Note that the elements of the second <see cref="WeakList{T}"/> are not copied.
        /// They are used directly.
        /// </summary>
        /// <param name="list2">
        /// the <see cref="WeakList{T}"/> to add to the end of the first <see cref="WeakList{T}"/>,
        /// this must point to the top of the list
        /// </param>
        public void Concat(WeakList<T> list2) => base.Concat(list2);

        /// <summary>
        /// Adds a new element on to the end of the list.
        /// </summary>
        /// <remarks>
        /// <see cref="Append"/> has to traverse the entire list to find the end,
        /// which is inefficient when adding multiple elements. A common idiom
        /// to avoid the inefficiency is to use <see cref="Prepend"/> and reverse
        /// the list with <see cref="List.Reverse"/> when all elements have been added.
        /// </remarks>
        /// <param name="data">
        /// the data for the new element
        /// </param>
        public void Append(T data)
        {
            Append(data?.UnsafeHandle ?? IntPtr.Zero);
            GC.KeepAlive(data);
        }

        /// <summary>
        /// Copies a <see cref="WeakList{T}" />.
        /// </summary>
        /// <remarks>
        /// Note that this is a "shallow" copy. If the list elements
        /// consist of pointers to data, the pointers are copied but
        /// the actual data is not. See <c>g_list_copy_deep()</c> if you need
        /// to copy the data as well.
        /// </remarks>
        /// <returns>
        /// the start of the new list that holds the same data as
        /// this list
        /// </returns>
        public WeakList<T> Copy() => Copy<T>();

        /// <summary>
        /// Calls a function for each element of a <see cref="List"/>.
        /// </summary>
        /// <remarks>
        /// Not recommended for use in managed code. Use built-in foreach statement instead.
        /// </remarks>
        /// <param name="func">
        /// the function to call with each element's data
        /// </param>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public void Foreach(Func<T> func) => Foreach<T>(func);

        /// <summary>
        /// Gets the position of the element containing
        /// the given data (starting from 0).
        /// </summary>
        /// <param name="data">
        /// the data to find
        /// </param>
        /// <returns>
        /// the index of the element containing the data,
        ///     or -1 if the data is not found
        /// </returns>
        public int IndexOf(T data)
        {
            var ret = IndexOf(data?.UnsafeHandle ?? IntPtr.Zero);
            GC.KeepAlive(data);
            return ret;
        }

        /// <summary>
        /// Inserts a new element into the list at the given position.
        /// </summary>
        /// <param name="data">
        /// the data for the new element
        /// </param>
        /// <param name="position">
        /// the position to insert the element. If this is
        /// negative, or is larger than the number of elements in the
        /// list, the new element is added on to the end of the list.
        /// </param>
        public void Insert(T data, int position)
        {
            Insert(data?.UnsafeHandle ?? IntPtr.Zero, position);
            GC.KeepAlive(data);
        }

        /// <summary>
        /// Inserts a new element into the list before the given position.
        /// </summary>
        /// <param name="sibling">
        /// the list element before which the new element
        /// is inserted or <c>null</c> to insert at the end of the list
        /// </param>
        /// <param name="data">
        /// the data for the new element
        /// </param>
        public void InsertBefore(ListEnumerator<T>? sibling, T data)
        {
            InsertBefore(
                sibling?.GetNode(this, nameof(sibling)) ?? IntPtr.Zero,
                data?.UnsafeHandle ?? IntPtr.Zero
            );
            GC.KeepAlive(sibling);
            GC.KeepAlive(data);
        }

        /// <summary>
        /// Inserts a new element into the list, using the given comparison
        /// function to determine its position.
        /// </summary>
        /// <remarks>
        /// If you are adding many new elements to a list, and the number of
        /// new elements is much larger than the length of the list, use
        /// <see cref="Prepend" /> to add the new items and sort the list
        /// afterwards with <see cref="Sort" />.
        /// </remarks>
        /// <param name="data">
        /// the data for the new element
        /// </param>
        /// <param name="func">
        /// the function to compare elements in the list. It should
        /// return a number &gt; 0 if the first parameter comes after the
        /// second parameter in the sort order.
        /// </param>
        public void InsertSorted(T data, Comparison<T> func)
        {
            int func_(IntPtr a_, IntPtr b_)
            {
                var pending = GMarshal.BeginCallback();
                try
                {
                    var a = GetInstance<T>(a_, Transfer.None);
                    var b = GetInstance<T>(b_, Transfer.None);
                    var ret = func(a, b);
                    return ret;
                }
                catch (Exception ex)
                {
                    GMarshal.PushUnhandledException(ex);
                    return default;
                }
                finally
                {
                    GMarshal.EndCallback(pending);
                }
            }
            InsertSorted(data?.UnsafeHandle ?? IntPtr.Zero, func_);
            GC.KeepAlive(data);
        }

        /// <summary>
        /// Gets the data of the element at the given position.
        /// </summary>
        /// <param name="n">
        /// the position of the element
        /// </param>
        /// <returns>
        /// the element's data, or <c>null</c> if the position
        /// is off the end of the <see cref="WeakList{T}"/>
        /// </returns>
        public T this[int n]
        {
            get
            {
                if (n < 0 || n >= Length)
                {
                    throw new ArgumentOutOfRangeException(nameof(n));
                }
                var ret_ = NthData(n);
                var ret = GetInstance<T>(ret_, Transfer.None);
                GC.KeepAlive(this);
                return ret;
            }
        }

        /// <summary>
        /// Prepends a new element on to the start of the list.
        /// </summary>
        /// <param name="data">
        /// the data for the new element
        /// </param>
        public void Prepend(T data)
        {
            Prepend(data?.UnsafeHandle ?? IntPtr.Zero);
            GC.KeepAlive(data);
        }

        /// <summary>
        /// Removes an element from a <see cref="WeakList{T}"/>.
        /// If two elements contain the same data, only the first is removed.
        /// If none of the elements contain the data, the <see cref="WeakList{T}"/> is unchanged.
        /// </summary>
        /// <param name="data">
        /// the data of the element to remove
        /// </param>
        public void Remove(T data)
        {
            Remove(data?.UnsafeHandle ?? IntPtr.Zero);
            GC.KeepAlive(data);
        }

        /// <summary>
        /// Removes all list nodes with data equal to <paramref name="data"/>.
        /// Returns the new head of the list. Contrast with
        /// <see cref="Remove"/> which removes only the first node
        /// matching the given data.
        /// </summary>
        /// <param name="data">
        /// data to remove
        /// </param>
        public void RemoveAll(T data)
        {
            RemoveAll(data?.UnsafeHandle ?? IntPtr.Zero);
            GC.KeepAlive(data);
        }

        /// <summary>
        /// Sorts a <see cref="WeakList{T}"/> using the given comparison function. The algorithm
        /// used is a stable sort.
        /// </summary>
        /// <param name="compareFunc">
        /// the comparison function used to sort the <see cref="WeakList{T}"/>.
        /// This function is passed the data from 2 elements of the <see cref="WeakList{T}"/>
        /// and should return 0 if they are equal, a negative value if the
        /// first element comes before the second, or a positive value if
        /// the first element comes after the second.
        /// </param>
        public void Sort(Comparison<T> compareFunc)
        {
            int compareFunc_(IntPtr a_, IntPtr b_)
            {
                var pending = GMarshal.BeginCallback();
                try
                {
                    var a = GetInstance<T>(a_, Transfer.None);
                    var b = GetInstance<T>(b_, Transfer.None);
                    var ret = compareFunc.Invoke(a, b);
                    return ret;
                }
                catch (Exception ex)
                {
                    GMarshal.PushUnhandledException(ex);
                    return default;
                }
                finally
                {
                    GMarshal.EndCallback(pending);
                }
            }
            Sort(compareFunc_);
        }

        IEnumerator IEnumerable.GetEnumerator() => new ListEnumerator<T>(this);

        IEnumerator<T> IEnumerable<T>.GetEnumerator() => new ListEnumerator<T>(this);
    }

    /// <summary>
    /// A doubly linked list.
    /// </summary>
    public sealed unsafe class List<T> : List, IEnumerable<T>
        where T : Opaque?
    {
        // (managed: the copy functions are managed methods or P/Invokes)
        private static readonly delegate* <IntPtr, IntPtr> copyFunc;
        private static readonly delegate* unmanaged[Cdecl]<IntPtr, void> freeFunc;

        static List()
        {
            // (copy: optional, only needed for adding elements)
            if (
                !GMarshal.TryGetElementFunctions(typeof(T), out copyFunc, out freeFunc)
                || freeFunc is null
            )
            {
                throw new NotSupportedException(
                    $"{typeof(T)} has no registered element functions (GMarshal.AddElementFunctions()) of free"
                );
            }
        }

        /// <summary>
        /// Creates a new empty list.
        /// </summary>
        public List()
            : this(IntPtr.Zero, Transfer.Full) { }

        private static Transfer AssertStrong(Transfer ownership)
        {
            if (ownership != Transfer.Full)
            {
                throw new ArgumentException("requires Transfer.Full", nameof(ownership));
            }
            return ownership;
        }

        /// <summary>
        /// For internal runtime use only.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public List(IntPtr handle, Transfer ownership)
            : base(handle, AssertStrong(ownership)) { }

        /// <inheritdoc/>
        protected override void Dispose(bool disposing)
        {
            IsDisposed = true;
            FreeFull(freeFunc);
            // zero the handle first so that it is not freed again (by the
            // finalizer) if this throws
            base.Dispose(disposing);
            GMarshal.PopUnhandledException(disposing);
        }

        /// <summary>
        /// Gets a new reference to (or copy of) <paramref name="data"/> to be
        /// owned by the list, since the list frees its elements.
        /// </summary>
        private static IntPtr CopyData(T data)
        {
            if (data is null)
            {
                return IntPtr.Zero;
            }
            if (copyFunc is null)
            {
                throw new NotSupportedException(
                    $"Can't add elements of type {typeof(T)} to List<T> (no copy function)"
                );
            }
            var ret = copyFunc(data.UnsafeHandle);
            GC.KeepAlive(data);
            return ret;
        }

        private static void FreeData(IntPtr data_)
        {
            if (data_ != IntPtr.Zero)
            {
                freeFunc(data_);
            }
        }

        /// <summary>
        /// Adds the second <see cref="List{T}"/> onto the end of the first <see cref="List{T}"/>.
        /// Note that the elements of the second <see cref="List{T}"/> are not copied.
        /// They are used directly.
        /// </summary>
        /// <param name="list2">
        /// the <see cref="List{T}"/> to add to the end of the first <see cref="List{T}"/>,
        /// this must point to the top of the list
        /// </param>
        public void Concat(List<T> list2) => base.Concat(list2);

        /// <summary>
        /// Adds a new element on to the end of the list.
        /// </summary>
        /// <remarks>
        /// <see cref="Append"/> has to traverse the entire list to find the end,
        /// which is inefficient when adding multiple elements. A common idiom
        /// to avoid the inefficiency is to use <see cref="Prepend"/> and reverse
        /// the list with <see cref="List.Reverse"/> when all elements have been added.
        /// </remarks>
        /// <param name="data">
        /// the data for the new element
        /// </param>
        public void Append(T data) => Append(CopyData(data));

        /// <summary>
        /// Copies a <see cref="List{T}" />.
        /// </summary>
        /// <remarks>
        /// Note that this is a "shallow" copy. If the list elements
        /// consist of pointers to data, the pointers are copied but
        /// the actual data is not. See <c>g_list_copy_deep()</c> if you need
        /// to copy the data as well.
        /// </remarks>
        /// <returns>
        /// the start of the new list that holds the same data as
        /// this list
        /// </returns>
        public WeakList<T> Copy() => Copy<T>();

        /// <summary>
        /// Calls a function for each element of a <see cref="List"/>.
        /// </summary>
        /// <remarks>
        /// Not recommended for use in managed code. Use built-in foreach statement instead.
        /// </remarks>
        /// <param name="func">
        /// the function to call with each element's data
        /// </param>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public void Foreach(Func<T> func) => Foreach<T>(func);

        /// <summary>
        /// Gets the position of the element containing
        /// the given data (starting from 0).
        /// </summary>
        /// <param name="data">
        /// the data to find
        /// </param>
        /// <returns>
        /// the index of the element containing the data,
        ///     or -1 if the data is not found
        /// </returns>
        public int IndexOf(T data)
        {
            var ret = IndexOf(data?.UnsafeHandle ?? IntPtr.Zero);
            GC.KeepAlive(data);
            return ret;
        }

        /// <summary>
        /// Inserts a new element into the list at the given position.
        /// </summary>
        /// <param name="data">
        /// the data for the new element
        /// </param>
        /// <param name="position">
        /// the position to insert the element. If this is
        /// negative, or is larger than the number of elements in the
        /// list, the new element is added on to the end of the list.
        /// </param>
        public void Insert(T data, int position) => Insert(CopyData(data), position);

        /// <summary>
        /// Inserts a new element into the list before the given position.
        /// </summary>
        /// <param name="sibling">
        /// the list element before which the new element
        /// is inserted or <c>null</c> to insert at the end of the list
        /// </param>
        /// <param name="data">
        /// the data for the new element
        /// </param>
        public void InsertBefore(ListEnumerator<T>? sibling, T data)
        {
            InsertBefore(sibling?.GetNode(this, nameof(sibling)) ?? IntPtr.Zero, CopyData(data));
            GC.KeepAlive(sibling);
        }

        /// <summary>
        /// Inserts a new element into the list, using the given comparison
        /// function to determine its position.
        /// </summary>
        /// <remarks>
        /// If you are adding many new elements to a list, and the number of
        /// new elements is much larger than the length of the list, use
        /// <see cref="Prepend" /> to add the new items and sort the list
        /// afterwards with <see cref="Sort" />.
        /// </remarks>
        /// <param name="data">
        /// the data for the new element
        /// </param>
        /// <param name="func">
        /// the function to compare elements in the list. It should
        /// return a number &gt; 0 if the first parameter comes after the
        /// second parameter in the sort order.
        /// </param>
        public void InsertSorted(T data, Comparison<T> func)
        {
            int func_(IntPtr a_, IntPtr b_)
            {
                var pending = GMarshal.BeginCallback();
                try
                {
                    var a = GetInstance<T>(a_, Transfer.None);
                    var b = GetInstance<T>(b_, Transfer.None);
                    var ret = func(a, b);
                    return ret;
                }
                catch (Exception ex)
                {
                    GMarshal.PushUnhandledException(ex);
                    return default;
                }
                finally
                {
                    GMarshal.EndCallback(pending);
                }
            }
            InsertSorted(CopyData(data), func_);
        }

        /// <summary>
        /// Gets the data of the element at the given position.
        /// </summary>
        /// <param name="n">
        /// the position of the element
        /// </param>
        /// <returns>
        /// the element's data, or <c>null</c> if the position
        /// is off the end of the <see cref="List{T}"/>
        /// </returns>
        public T this[int n]
        {
            get
            {
                if (n < 0 || n >= Length)
                {
                    throw new ArgumentOutOfRangeException(nameof(n));
                }
                var ret_ = NthData(n);
                var ret = GetInstance<T>(ret_, Transfer.None);
                GC.KeepAlive(this);
                return ret;
            }
        }

        /// <summary>
        /// Prepends a new element on to the start of the list.
        /// </summary>
        /// <remarks>
        /// Do not use this function to prepend a new element to a different
        /// element than the start of the list. Use <see cref="InsertBefore"/> instead.
        /// </remarks>
        /// <param name="data">
        /// the data for the new element
        /// </param>
        public void Prepend(T data)
        {
            Prepend(CopyData(data));
        }

        /// <summary>
        /// Removes an element from a <see cref="List{T}"/>.
        /// If two elements contain the same data, only the first is removed.
        /// If none of the elements contain the data, the <see cref="List{T}"/> is unchanged.
        /// </summary>
        /// <param name="data">
        /// the data of the element to remove
        /// </param>
        /// <remarks>
        /// Elements are matched by pointer. The list owns its own references
        /// to (or copies of) the elements, so for types that are copied rather
        /// than reference counted (e.g. <see cref="Utf8"/>), the element can't
        /// be matched by passing the original or an element read from the list.
        /// </remarks>
        public void Remove(T data)
        {
            var data_ = data?.UnsafeHandle ?? IntPtr.Zero;
            if (IndexOf(data_) >= 0)
            {
                Remove(data_);
                // the list owned a reference to (or copy of) the data
                FreeData(data_);
            }
            GC.KeepAlive(data);
        }

        /// <summary>
        /// Removes all list nodes with data equal to <paramref name="data"/>.
        /// Returns the new head of the list. Contrast with
        /// <see cref="Remove"/> which removes only the first node
        /// matching the given data.
        /// </summary>
        /// <param name="data">
        /// data to remove
        /// </param>
        /// <remarks>
        /// Elements are matched by pointer. The list owns its own references
        /// to (or copies of) the elements, so for types that are copied rather
        /// than reference counted (e.g. <see cref="Utf8"/>), the element can't
        /// be matched by passing the original or an element read from the list.
        /// </remarks>
        public void RemoveAll(T data)
        {
            var data_ = data?.UnsafeHandle ?? IntPtr.Zero;
            // each element owns a reference, so free one per removed element
            while (IndexOf(data_) >= 0)
            {
                Remove(data_);
                FreeData(data_);
            }
            GC.KeepAlive(data);
        }

        /// <summary>
        /// Sorts a <see cref="List{T}"/> using the given comparison function. The algorithm
        /// used is a stable sort.
        /// </summary>
        /// <param name="compareFunc">
        /// the comparison function used to sort the <see cref="List{T}"/>.
        /// This function is passed the data from 2 elements of the <see cref="List{T}"/>
        /// and should return 0 if they are equal, a negative value if the
        /// first element comes before the second, or a positive value if
        /// the first element comes after the second.
        /// </param>
        public void Sort(Comparison<T> compareFunc)
        {
            int compareFunc_(IntPtr a_, IntPtr b_)
            {
                var pending = GMarshal.BeginCallback();
                try
                {
                    var a = GetInstance<T>(a_, Transfer.None);
                    var b = GetInstance<T>(b_, Transfer.None);
                    var ret = compareFunc.Invoke(a, b);
                    return ret;
                }
                catch (Exception ex)
                {
                    GMarshal.PushUnhandledException(ex);
                    return default;
                }
                finally
                {
                    GMarshal.EndCallback(pending);
                }
            }
            Sort(compareFunc_);
        }

        IEnumerator IEnumerable.GetEnumerator() => new ListEnumerator<T>(this);

        IEnumerator<T> IEnumerable<T>.GetEnumerator() => new ListEnumerator<T>(this);
    }
}
