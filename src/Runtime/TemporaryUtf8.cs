// SPDX-License-Identifier: MIT
// Copyright (c) 2026 David Lechner <david@lechnology.com>

using System;
using System.Runtime.InteropServices.Marshalling;

namespace GISharp.Runtime
{
    /// <summary>
    /// A temporary null-terminated UTF-8 copy of a managed string, for passing
    /// it to unmanaged code that doesn't keep it.
    /// </summary>
    /// <remarks>
    /// The copy is made in <paramref name="buffer"/> if it fits, otherwise in
    /// unmanaged memory that <see cref="Dispose"/> frees. A <c>null</c> string
    /// is a <c>NULL</c> pointer. Don't copy it: only one copy may be disposed.
    /// </remarks>
    /// <example>
    /// <code>
    /// using var name_ = new TemporaryUtf8(name, stackalloc byte[TemporaryUtf8.BufferSize]);
    /// g_foo(name_.Pointer);
    /// </code>
    /// </example>
    /// <param name="value">the string to copy</param>
    /// <param name="buffer">
    /// a buffer for small strings (<see cref="BufferSize"/>), which must not
    /// move: on the stack (<c>stackalloc</c>) or otherwise pinned
    /// </param>
    public unsafe ref struct TemporaryUtf8(string? value, Span<byte> buffer)
    {
        /// <summary>
        /// The recommended size of the buffer.
        /// </summary>
        public const int BufferSize = 256;

        Utf8StringMarshaller.ManagedToUnmanagedIn marshaller = Create(value, buffer);

        static Utf8StringMarshaller.ManagedToUnmanagedIn Create(string? value, Span<byte> buffer)
        {
            var marshaller = new Utf8StringMarshaller.ManagedToUnmanagedIn();
            marshaller.FromManaged(value, buffer);
            return marshaller;
        }

        /// <summary>
        /// The pointer to the null-terminated UTF-8 string, valid until
        /// <see cref="Dispose"/> is called (and while the buffer is in scope);
        /// <c>NULL</c> after that.
        /// </summary>
        public byte* Pointer => marshaller.ToUnmanaged();

        /// <summary>
        /// Frees the copy if it was not made in the buffer.
        /// </summary>
        public void Dispose()
        {
            marshaller.Free();
            // Free() leaves the pointer (and that it was allocated) as is
            marshaller = default;
        }
    }
}
