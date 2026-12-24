// SPDX-License-Identifier: MIT
// Copyright (c) 2018-2021 David Lechner <david@lechnology.com>

using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace GISharp.Runtime
{
    /// <summary>
    /// Managed wrapper for an unmanaged C array.
    /// </summary>
    public abstract unsafe class CArray : Opaque
    {
        /// <summary>
        /// Gets the number of elements in this array.
        /// </summary>
        protected int Length { get; }

        /// <summary>
        /// For internal runtime use only.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        protected CArray(IntPtr handle, int length, Transfer ownership)
            : base(handle)
        {
            if (ownership == Transfer.None)
            {
                this.handle = IntPtr.Zero;
                throw new NotSupportedException();
            }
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
        /// Takes ownership of the unmanaged C array.
        /// </summary>
        /// <returns>
        /// Pointer to the unmanaged C array and the length of the array.
        /// </returns>
        /// <remarks>
        /// This instance becomes disposed after calling this method.
        /// </remarks>
        public (IntPtr handle, int length) TakeData()
        {
            var ret = (UnsafeHandle, Length);
            handle = IntPtr.Zero;
            GC.SuppressFinalize(this);
            return ret;
        }

        /// <summary>
        /// Creates a new managed wrapper for an unmanaged C array.
        /// </summary>
        public static CArray<T> GetInstance<T>(IntPtr handle, int length, Transfer ownership)
            where T : unmanaged
        {
            return new CArray<T>(handle, length, ownership);
        }
    }

    /// <summary>
    /// Managed wrapper around an unmanged C array.
    /// </summary>
    /// <seealso cref="CPtrArray{T}"/>
    public unsafe class CArray<T> : CArray, IReadOnlyList<T>
        where T : unmanaged
    {
        /// <summary>
        /// For internal runtime use only.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public CArray(IntPtr handle, int length, Transfer ownership)
            : base(handle, length, ownership) { }

        /// <summary>
        /// Gets an element of this array.
        /// </summary>
        /// <param name="index">
        /// The zero-based index of the element in the array.
        /// </param>
        /// <exception cref="ArgumentOutOfRangeException">
        /// The index is outside of the bounds of the array.
        /// </exception>
        public T this[int index]
        {
            get
            {
                var this_ = (T*)UnsafeHandle;
                if (index < 0 || index >= Length)
                {
                    throw new ArgumentOutOfRangeException(nameof(index));
                }
                var ret = this_[index];
                GC.KeepAlive(this);
                return ret;
            }
        }

        /// <summary>
        /// Gets the number of elements in this array.
        /// </summary>
        public int Count => Length;

        IEnumerator<T> GetEnumerator()
        {
            for (int i = 0; i < Length; i++)
            {
                yield return this[i];
            }
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        IEnumerator<T> IEnumerable<T>.GetEnumerator() => GetEnumerator();

        /// <summary>
        /// Converts a <see cref="CArray{T}"/> to a span.
        /// </summary>
        public static implicit operator ReadOnlySpan<T>(CArray<T> array)
        {
            return new ReadOnlySpan<T>((void*)array.UnsafeHandle, array.Length);
        }
    }

    /// <summary>
    /// Managed wrapper for owned, zero-terminated C arrays of values.
    /// </summary>
    /// <remarks>
    /// The memory is freed when the array is disposed or finalized. A pointer
    /// or a reference to an element doesn't keep the array alive, so keep it in
    /// a variable (with <c>using</c>) when using <c>fixed</c> or
    /// <c>foreach (ref ...)</c>.
    /// </remarks>
    public unsafe class ZeroTerminatedCArray<T> : Opaque
        where T : unmanaged
    {
        private readonly int length;

        /// <summary>
        /// Indicates whether the current instance is empty.
        /// </summary>
        public bool IsEmpty
        {
            get
            {
                var ret = EqualityComparer<T>.Default.Equals(((T*)UnsafeHandle)[0], default);
                GC.KeepAlive(this);
                return ret;
            }
        }

        /// <summary>
        /// For internal runtime use only.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public ZeroTerminatedCArray(void* handle)
            : this((IntPtr)handle, -1, Transfer.None) { }

        /// <summary>
        /// For internal runtime use only.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public ZeroTerminatedCArray(void* handle, int length)
            : this((IntPtr)handle, length, Transfer.None) { }

        /// <summary>
        /// For internal runtime use only.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public ZeroTerminatedCArray(IntPtr handle, int length, Transfer ownership)
            : base(handle)
        {
            if (ownership != Transfer.Full)
            {
                GC.SuppressFinalize(this);
                throw new NotSupportedException();
            }
            this.length = length;
        }

        /// <inheritdoc/>
        protected override void Dispose(bool disposing)
        {
            // (the elements are plain values, so own nothing)
            GMarshal.Free(handle);
            base.Dispose(disposing);
        }

        /// <summary>
        /// Gets a pinnable reference for passing to unmanged code.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public ref readonly T GetPinnableReference()
        {
            return ref Unsafe.AsRef<T>((void*)UnsafeHandle);
        }

        /// <summary>
        /// Enumerator for iterating <see cref="ZeroTerminatedCArray{T}"/>.
        /// </summary>
        public ref struct Enumerator
        {
            private readonly ZeroTerminatedCArray<T> array;
            private T* current;

            internal Enumerator(ZeroTerminatedCArray<T> array)
            {
                this.array = array;
                current = null;
            }

            /// <summary>
            /// Implements the <c>Current</c> property for the <c>foreach</c>
            /// enumerator pattern.
            /// </summary>
            public ref T Current
            {
                get
                {
                    // (throws if the array was disposed)
                    _ = array.UnsafeHandle;
                    return ref *current;
                }
            }

            /// <summary>
            /// Implements the <c>MoveNext</c> method for the <c>foreach</c>
            /// enumerator pattern.
            /// </summary>
            public bool MoveNext()
            {
                // (throws if the array was disposed)
                var array_ = (T*)array.UnsafeHandle;
                if (current == null)
                {
                    current = array_;
                }
                else
                {
                    current++;
                }

                var ret = !EqualityComparer<T>.Default.Equals(*current, default);
                GC.KeepAlive(array);
                return ret;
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
    public unsafe ref struct UnownedZeroTerminatedCArray<T>
        where T : unmanaged
    {
        private readonly T* handle;

        /// <summary>
        /// For internal runtime use only.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public UnownedZeroTerminatedCArray(void* handle)
            : this((IntPtr)handle, -1, Transfer.None) { }

        /// <summary>
        /// For internal runtime use only.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public UnownedZeroTerminatedCArray(void* handle, int length)
            : this((IntPtr)handle, length, Transfer.None) { }

        /// <summary>
        /// For internal runtime use only.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public UnownedZeroTerminatedCArray(IntPtr handle, int length, Transfer ownership)
        {
            if (ownership != Transfer.None)
            {
                throw new NotSupportedException();
            }

            this.handle = (T*)handle;
            // TODO: could save length in case it is >= 0 for later conversion
            // to UnownedCPtrArray
        }

        /// <summary>
        /// Gets a pinnable reference for passing to unmanged code.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public ref readonly T GetPinnableReference()
        {
            return ref Unsafe.AsRef<T>(handle);
        }

        /// <summary>
        /// Enumerator for iterating <see cref="UnownedZeroTerminatedCArray{T}"/>.
        /// </summary>
        public ref struct Enumerator
        {
            private readonly UnownedZeroTerminatedCArray<T> array;
            private T* current;

            internal Enumerator(UnownedZeroTerminatedCArray<T> array)
            {
                this.array = array;
                current = null;
            }

            /// <summary>
            /// Implements the <c>Current</c> property for the <c>foreach</c>
            /// enumerator pattern.
            /// </summary>
            public ref T Current => ref *current;

            /// <summary>
            /// Implements the <c>MoveNext</c> method for the <c>foreach</c>
            /// enumerator pattern.
            /// </summary>
            public bool MoveNext()
            {
                if (current == null)
                {
                    current = array.handle;
                }
                else
                {
                    current++;
                }

                return !EqualityComparer<T>.Default.Equals(*current, default);
            }
        }

        /// <summary>
        /// Gets an enumerator for this array.
        /// </summary>
        public Enumerator GetEnumerator() => new(this);
    }
}
