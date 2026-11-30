// SPDX-License-Identifier: MIT
// Copyright (c) 2026 David Lechner <david@lechnology.com>

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace GISharp.Runtime
{
    /// <summary>
    /// A temporary null-terminated copy of UTF-8 bytes (which don't have to
    /// be null-terminated), for passing them to unmanaged code that doesn't
    /// keep them.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The copy is null-terminated also for unmanaged code that takes a
    /// length, since it may pass the pointer on to code that reads up to a
    /// null, e.g. the handlers of GtkTextBuffer::insert-text. An empty one
    /// is <c>""</c>, not a <c>NULL</c> pointer.
    /// </para>
    /// <para>
    /// The copy is made in <c>buffer</c> if it fits, otherwise in unmanaged
    /// memory that <see cref="Dispose"/> frees. Don't copy it: only one copy
    /// may be disposed.
    /// </para>
    /// </remarks>
    /// <example>
    /// <code>
    /// using var text_ = new TemporaryUtf8Bytes(text, stackalloc byte[TemporaryUtf8Bytes.BufferSize]);
    /// g_foo(text_.Pointer, text.Length);
    /// </code>
    /// </example>
    public unsafe ref struct TemporaryUtf8Bytes
    {
        /// <summary>
        /// The recommended size of the buffer.
        /// </summary>
        public const int BufferSize = 256;

        byte* pointer;
        bool allocated;

        /// <summary>
        /// Copies UTF-8 bytes.
        /// </summary>
        /// <param name="value">the UTF-8 bytes to copy</param>
        /// <param name="buffer">
        /// a buffer for a small copy (<see cref="BufferSize"/>), which must
        /// not move: on the stack (<c>stackalloc</c>) or otherwise pinned
        /// </param>
        public TemporaryUtf8Bytes(ReadOnlySpan<byte> value, Span<byte> buffer)
        {
            var length = value.Length + 1;
            Span<byte> copy;
            if (length <= buffer.Length)
            {
                copy = buffer[..length];
                pointer = (byte*)Unsafe.AsPointer(ref MemoryMarshal.GetReference(copy));
            }
            else
            {
                pointer = (byte*)NativeMemory.Alloc((nuint)length);
                allocated = true;
                copy = new Span<byte>(pointer, length);
            }
            value.CopyTo(copy);
            copy[^1] = 0;
        }

        /// <summary>
        /// The pointer to the null-terminated copy, valid until
        /// <see cref="Dispose"/> is called (and while the buffer is in scope);
        /// <c>NULL</c> after that.
        /// </summary>
        public readonly byte* Pointer => pointer;

        /// <summary>
        /// Frees the copy if it was not made in the buffer.
        /// </summary>
        public void Dispose()
        {
            if (allocated)
            {
                NativeMemory.Free(pointer);
            }
            pointer = null;
            allocated = false;
        }
    }
}
