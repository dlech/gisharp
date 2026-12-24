// SPDX-License-Identifier: MIT
// Copyright (c) 2018-2021 David Lechner <david@lechnology.com>

using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace GISharp.Runtime
{
    /// <summary>
    /// Managed wrapper for unmanaged arrays of pointers.
    /// </summary>
    public abstract unsafe class CPtrArray : Opaque
    {
        /// <summary>
        /// Gets the number of elements in the array.
        /// </summary>
        public int Length { get; }

        private protected CPtrArray(IntPtr handle, int length)
            : base(handle)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(length);
            Length = length;
        }

        /// <inheritdoc/>
        protected override void Dispose(bool disposing)
        {
            GMarshal.Free(handle);
            base.Dispose(disposing);
        }

        /// <summary>
        /// Takes ownership of the unmanaged array.
        /// </summary>
        /// <returns>
        /// Pointer to the array and length of the array.
        /// </returns>
        /// <remarks>
        /// The managed wrapper will become disposed after calling this method.
        /// </remarks>
        public (IntPtr handle, int length) TakeData()
        {
            var ret = (UnsafeHandle, Length);
            handle = IntPtr.Zero;
            GC.SuppressFinalize(this);
            return ret;
        }

        private protected T GetElement<T>(int index)
            where T : IOpaque?
        {
            if (index < 0 || index >= Length)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }
            var element_ = ((IntPtr*)UnsafeHandle)[index];
            var ret = GetInstance<T>(element_, Transfer.None);
            GC.KeepAlive(this);
            return ret;
        }

        private protected ReadOnlySpan<IntPtr> Data => new((void*)UnsafeHandle, Length);

        private protected IEnumerator<T> GetEnumerator<T>()
            where T : IOpaque?
        {
            for (int i = 0; i < Length; i++)
            {
                yield return GetElement<T>(i);
            }
        }
    }

    /// <summary>
    /// Managed wrapper for C array of pointers to opaque data types.
    /// </summary>
    public unsafe class CPtrArray<T> : CPtrArray, IReadOnlyList<T>
        where T : IOpaque?
    {
        // frees the elements, of T or a base class (or none)
        static readonly delegate* unmanaged[Cdecl]<IntPtr, void> elementFreeFunc =
            GetElementFreeFunc();

        static delegate* unmanaged[Cdecl]<IntPtr, void> GetElementFreeFunc()
        {
            GMarshal.TryGetElementFunctions(typeof(T), out _, out var free);
            return free;
        }

        /// <summary>
        /// For internal runtime use only.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public CPtrArray(IntPtr handle, int length, Transfer ownership)
            : base(handle, length)
        {
            if (ownership != Transfer.Full)
            {
                this.handle = IntPtr.Zero;
                GC.SuppressFinalize(this);
                throw new NotSupportedException("owned array must own everything");
            }
            if (elementFreeFunc is null)
            {
                this.handle = IntPtr.Zero;
                GC.SuppressFinalize(this);
                throw new NotSupportedException(
                    $"Can't own elements of type {typeof(T)} (no free function)"
                );
            }
        }

        /// <inheritdoc/>
        protected override void Dispose(bool disposing)
        {
            if (handle != IntPtr.Zero)
            {
                var data = (IntPtr*)handle;
                for (var i = 0; i < Length; i++)
                {
                    if (data[i] != IntPtr.Zero)
                    {
                        elementFreeFunc(data[i]);
                    }
                }
            }
            base.Dispose(disposing);
            // freeing an element (e.g. the last unref) can run callbacks
            GMarshal.PopUnhandledException(disposing);
        }

        /// <summary>
        /// Gets an element of this array.
        /// </summary>
        /// <param name="index">
        /// The zero-based index of the element in the array.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// The index is outside of the bounds of the array.
        /// </exception>
        public T this[int index] => GetElement<T>(index);

        /// <inheritdoc/>
        int IReadOnlyCollection<T>.Count => Length;

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator<T>();

        IEnumerator<T> IEnumerable<T>.GetEnumerator() => GetEnumerator<T>();

        /// <summary>
        /// Casts a <see cref="CPtrArray{T}"/> to an <see cref="UnownedCPtrArray{T}"/>.
        /// </summary>
        public static implicit operator UnownedCPtrArray<T>(CPtrArray<T>? array)
        {
            if (array is null)
            {
                return default;
            }
            return new UnownedCPtrArray<T>(array.Data, array);
        }
    }

    /// <summary>
    /// Managed wrapper for C array of pointers to opaque data types.
    /// </summary>
    public unsafe class WeakCPtrArray<T> : CPtrArray, IReadOnlyList<T>
        where T : IOpaque?
    {
        /// <summary>
        /// For internal runtime use only.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public WeakCPtrArray(IntPtr handle, int length, Transfer ownership)
            : base(handle, length)
        {
            if (ownership != Transfer.Container)
            {
                GC.SuppressFinalize(this);
                throw new NotSupportedException("weak array must only own container");
            }
        }

        /// <summary>
        /// Gets an element of this array.
        /// </summary>
        /// <param name="index">
        /// The zero-based index of the element in the array.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// The index is outside of the bounds of the array.
        /// </exception>
        public T this[int index] => GetElement<T>(index);

        /// <inheritdoc/>
        int IReadOnlyCollection<T>.Count => Length;

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator<T>();

        IEnumerator<T> IEnumerable<T>.GetEnumerator() => GetEnumerator<T>();

        /// <summary>
        /// Casts a <see cref="WeakCPtrArray{T}"/> to an <see cref="UnownedCPtrArray{T}"/>.
        /// </summary>
        public static implicit operator UnownedCPtrArray<T>(WeakCPtrArray<T>? array)
        {
            if (array is null)
            {
                return default;
            }
            return new UnownedCPtrArray<T>(array.Data, array);
        }
    }

    /// <summary>
    /// Managed wrapper for zero-terminated C array of pointers to opaque data types.
    /// </summary>
    public unsafe class WeakZeroTerminatedCPtrArray<T> : Opaque, IEnumerable<T>
        where T : IOpaque
    {
        private int length;

        /// <summary>
        /// Gets the length of the array, not including the zero-termination.
        /// </summary>
        /// <remarks>
        /// If the length is not already known, it will be determined by iterating the array.
        /// </remarks>
        public int Length
        {
            get
            {
                if (length < 0)
                {
                    var array_ = (IntPtr*)UnsafeHandle;
                    for (length = 0; array_[length] != IntPtr.Zero; length++) { }
                }
                GC.KeepAlive(this);
                return length;
            }
        }

        /// <summary>
        /// For internal runtime use only.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public WeakZeroTerminatedCPtrArray(IntPtr handle, Transfer ownership)
            : this(handle, -1, ownership) { }

        /// <summary>
        /// For internal runtime use only.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public WeakZeroTerminatedCPtrArray(IntPtr handle, int length, Transfer ownership)
            : base(handle)
        {
            if (ownership != Transfer.Container)
            {
                this.handle = IntPtr.Zero;
                GC.SuppressFinalize(this);
                throw new NotSupportedException();
            }

            this.length = length;
        }

        /// <inheritdoc />
        protected override void Dispose(bool disposing)
        {
            if (handle != IntPtr.Zero)
            {
                GMarshal.Free(handle);
            }
            // zero the handle first so that it is not freed again (by the
            // finalizer) if this throws
            base.Dispose(disposing);
            GMarshal.PopUnhandledException(disposing);
        }

        /// <summary>
        /// Gets a ref to the unmanaged pointer.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public unsafe ref readonly IntPtr GetPinnableReference()
        {
            return ref Unsafe.AsRef<IntPtr>((void*)UnsafeHandle);
        }

        /// <summary>
        /// Gets an unowned reference to this instance.
        /// </summary>
        public UnownedZeroTerminatedCPtrArray<T> AsUnowned() =>
            new(handle, length, Transfer.None, this);

        /// <inheritdoc/>
        public IEnumerator<T> GetEnumerator()
        {
            for (int i = 0; Marshal.ReadIntPtr(UnsafeHandle, i * IntPtr.Size) != IntPtr.Zero; i++)
            {
                yield return GetInstance<T>(
                    Marshal.ReadIntPtr(UnsafeHandle, i * IntPtr.Size),
                    Transfer.None
                );
            }
            GC.KeepAlive(this);
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        /// <summary>
        /// Coverts <see cref="WeakZeroTerminatedCPtrArray{T}"/> to <see cref="UnownedZeroTerminatedCPtrArray{T}"/>.
        /// </summary>
        public static implicit operator UnownedZeroTerminatedCPtrArray<T>(
            WeakZeroTerminatedCPtrArray<T> value
        ) => value.AsUnowned();
    }

    /// <summary>
    /// Managed wrapper for unowned C arrays of pointers to opaque data types.
    /// </summary>
    public unsafe ref struct UnownedCPtrArray<T>
        where T : IOpaque?
    {
        /// <summary>
        /// Gets an empty array.
        /// </summary>
        public static UnownedCPtrArray<T> Empty => default;

        /// <summary>
        /// The array as a span of pointers.
        /// </summary>
        public ReadOnlySpan<IntPtr> Data { get; }

        /// <summary>
        /// For internal runtime use only.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public UnownedCPtrArray(void* handle, int length)
            : this((IntPtr)handle, length, Transfer.None) { }

        /// <summary>
        /// For internal runtime use only.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public UnownedCPtrArray(IntPtr handle, int length, Transfer ownership)
        {
            if (ownership != Transfer.None)
            {
                throw new NotSupportedException();
            }

            ArgumentOutOfRangeException.ThrowIfNegative(length);

            Data = new((void*)handle, length);
        }

        /// <summary>
        /// Creates a new <see cref="UnownedCPtrArray{T}"/> from a span.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public UnownedCPtrArray(ReadOnlySpan<IntPtr> data)
        {
            Data = data;
        }

        /// <summary>
        /// For internal runtime use only.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public UnownedCPtrArray(ReadOnlySpan<IntPtr> data, object? owner)
        {
            Data = data;
            Owner = owner;
        }

        /// <summary>
        /// Gets the managed object that owns the data, if any, which must be
        /// kept alive as long as the data is used.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public object? Owner { get; }

        /// <summary>
        /// Gets an element of this array.
        /// </summary>
        /// <param name="index">
        /// The zero-based index of the element in the array.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// The index is outside of the bounds of the array.
        /// </exception>
        /// <exception cref="InvalidOperationException">
        /// The array that this is a view of was changed or disposed.
        /// </exception>
        public T this[int index]
        {
            get
            {
                if (index < 0 || index >= Data.Length)
                {
                    throw new ArgumentOutOfRangeException(nameof(index));
                }
                CPtrArrayExtensions.ThrowIfInvalid(Owner, Data);
                var ret = Opaque.GetInstance<T>(Data[index], Transfer.None);
                GC.KeepAlive(Owner);
                return ret;
            }
        }

        /// <summary>
        /// Gets the number of elements in this array.
        /// </summary>
        public int Length => Data.Length;

        /// <summary>
        /// Gets a pinnable reference for passing to unmanged code.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public ref readonly IntPtr GetPinnableReference()
        {
            // (C reads the elements)
            CPtrArrayExtensions.ThrowIfInvalid(Owner, Data);
            return ref Data.GetPinnableReference();
        }

        /// <summary>
        /// Enumerator for iterating <see cref="UnownedCPtrArray{T}"/>.
        /// </summary>
        public ref struct Enumerator
        {
            private readonly UnownedCPtrArray<T> array;
            private int index;

            internal Enumerator(UnownedCPtrArray<T> array)
            {
                this.array = array;
                index = -1;
            }

            /// <summary>
            /// Implements the <c>Current</c> property for the <c>foreach</c>
            /// enumerator pattern.
            /// </summary>
            public T Current => array[index];

            /// <summary>
            /// Implements the <c>MoveNext</c> method for the <c>foreach</c>
            /// enumerator pattern.
            /// </summary>
            public bool MoveNext()
            {
                CPtrArrayExtensions.ThrowIfInvalid(array.Owner, array.Data);
                index++;
                return index < array.Data.Length;
            }
        }

        /// <summary>
        /// Gets an enumerator for this array.
        /// </summary>
        public Enumerator GetEnumerator() => new(this);
    }

    /// <summary>
    /// Managed wrapper for unowned C arrays of pointers to opaque data types.
    /// </summary>
    public unsafe ref struct UnownedZeroTerminatedCPtrArray<T>
        where T : IOpaque
    {
        private readonly IntPtr* handle;
        private int length;

        /// <summary>
        /// Pointer to the unmanged array.
        /// </summary>
        public IntPtr UnsafeHandle => (IntPtr)handle;

        /// <summary>
        /// Gets the length of the array, not including the zero-termination.
        /// </summary>
        /// <remarks>
        /// If the length is not already known, it will be determined by iterating the array.
        /// </remarks>
        public int Length
        {
            get
            {
                if (length < 0)
                {
                    CPtrArrayExtensions.ThrowIfDisposed(Owner);
                    for (length = 0; handle[length] != IntPtr.Zero; length++) { }
                    GC.KeepAlive(Owner);
                }
                return length;
            }
        }

        /// <summary>
        /// For internal runtime use only.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public UnownedZeroTerminatedCPtrArray(void* handle)
            : this((IntPtr)handle, -1, Transfer.None) { }

        /// <summary>
        /// For internal runtime use only.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public UnownedZeroTerminatedCPtrArray(void* handle, int length)
            : this((IntPtr)handle, length, Transfer.None) { }

        /// <summary>
        /// For internal runtime use only.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public UnownedZeroTerminatedCPtrArray(IntPtr handle, int length, Transfer ownership)
            : this(handle, length, ownership, null) { }

        /// <summary>
        /// For internal runtime use only.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public UnownedZeroTerminatedCPtrArray(
            IntPtr handle,
            int length,
            Transfer ownership,
            object? owner
        )
        {
            if (ownership != Transfer.None)
            {
                throw new NotSupportedException();
            }

            this.handle = (IntPtr*)handle;
            this.length = length;
            Owner = owner;
        }

        /// <summary>
        /// Gets the managed object that owns the data, if any, which must be
        /// kept alive as long as the data is used.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public object? Owner { get; }

        /// <summary>
        /// Gets a pinnable reference for passing to unmanged code.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public ref readonly IntPtr GetPinnableReference()
        {
            // (C reads the elements)
            CPtrArrayExtensions.ThrowIfDisposed(Owner);
            return ref Unsafe.AsRef<IntPtr>(handle);
        }

        /// <summary>
        /// Enumerator for iterating <see cref="UnownedZeroTerminatedCPtrArray{T}"/>.
        /// </summary>
        public ref struct Enumerator
        {
            private readonly UnownedZeroTerminatedCPtrArray<T> array;
            private IntPtr* current;

            internal Enumerator(UnownedZeroTerminatedCPtrArray<T> array)
            {
                this.array = array;
                current = null;
            }

            /// <summary>
            /// Implements the <c>Current</c> property for the <c>foreach</c>
            /// enumerator pattern.
            /// </summary>
            public T Current
            {
                get
                {
                    CPtrArrayExtensions.ThrowIfDisposed(array.Owner);
                    var ret = Opaque.GetInstance<T>(*current, Transfer.None);
                    GC.KeepAlive(array.Owner);
                    return ret;
                }
            }

            /// <summary>
            /// Implements the <c>MoveNext</c> method for the <c>foreach</c>
            /// enumerator pattern.
            /// </summary>
            public bool MoveNext()
            {
                CPtrArrayExtensions.ThrowIfDisposed(array.Owner);
                if (current == null)
                {
                    current = array.handle;
                }
                else
                {
                    current++;
                }

                var ret = *current != IntPtr.Zero;
                GC.KeepAlive(array.Owner);
                return ret;
            }
        }

        /// <summary>
        /// Gets an enumerator for this array.
        /// </summary>
        public Enumerator GetEnumerator() => new(this);

        /// <summary>
        /// Finds the length and returns a <see cref="UnownedCPtrArray{T}"/>.
        /// </summary>
        public UnownedCPtrArray<T> ToUnownedCPtrArray()
        {
            return new UnownedCPtrArray<T>(new((void*)handle, Length), Owner);
        }
    }

    // An owner of an unowned array that can get another length or address.
    internal interface IChangeableArray
    {
        // whether it is still at the same address, with the same length
        bool HasData(ReadOnlySpan<IntPtr> data);
    }

    /// <summary>
    /// Extension methods for <see cref="UnownedCPtrArray{T}"/>
    /// </summary>
    public static unsafe class CPtrArrayExtensions
    {
        // The data is freed with the owner of an unowned array.
        internal static void ThrowIfDisposed(object? owner)
        {
            if (owner is IOpaque opaque)
            {
                // (throws ObjectDisposedException)
                _ = opaque.UnsafeHandle;
            }
        }

        // An owner that can change can also free the data, or the elements.
        internal static void ThrowIfInvalid(object? owner, ReadOnlySpan<IntPtr> data)
        {
            ThrowIfDisposed(owner);
            if (owner is IChangeableArray array && !array.HasData(data))
            {
                throw new InvalidOperationException(
                    "Items were added to or removed from the array of this unowned array"
                );
            }
        }

        /// <summary>
        /// Gets a managed copy of an array of strings (empty for
        /// <c>NULL</c>).
        /// </summary>
        public static string[] ToStringArray(this UnownedZeroTerminatedCPtrArray<Utf8> array)
        {
            if (array.UnsafeHandle == IntPtr.Zero)
            {
                return [];
            }
            ThrowIfDisposed(array.Owner);
            var array_ = (IntPtr*)array.UnsafeHandle;
            var strings = new string[array.Length];
            for (var i = 0; i < strings.Length; i++)
            {
                strings[i] = Marshal.PtrToStringUTF8(array_[i])!;
            }
            GC.KeepAlive(array.Owner);
            return strings;
        }

        /// <summary>
        /// Casts a managed array of pointers to an unmanaged C array.
        /// </summary>
        [return: NotNullIfNotNull("array")]
        public static WeakCPtrArray<T>? ToWeakCPtrArray<T>(this T[]? array)
            where T : IOpaque
        {
            if (array is null)
            {
                return null;
            }
            var array_ = (IntPtr*)GMarshal.Alloc(array.Length * IntPtr.Size);
            try
            {
                foreach (var (h, i) in array.Select((x, i) => (x.UnsafeHandle, i)))
                {
                    array_[i] = h;
                }
            }
            catch
            {
                GMarshal.Free((IntPtr)array_);
                throw;
            }
            return new WeakCPtrArray<T>((IntPtr)array_, array.Length, Transfer.Container);
        }
    }
}
