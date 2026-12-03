// SPDX-License-Identifier: MIT
// Copyright (c) 2026 David Lechner <david@lechnology.com>

using System;
using System.Runtime.InteropServices;

namespace GISharp.Lib.GLib
{
    /// <remarks>
    /// <para>
    /// GLib declares the file descriptor as a <c>gint64</c> on 64-bit Windows
    /// and as a <c>gint</c> everywhere else, so the C struct is 16 bytes on
    /// 64-bit Windows and 8 bytes elsewhere. This struct is always 16 bytes,
    /// in the layout of 64-bit Windows there; elsewhere, C uses its first 8
    /// bytes. So a pointer to one works on every platform, but an array of
    /// them is copied to one of the C layout (as by
    /// <see cref="MainContext.Poll(Span{PollFD}, int)"/>).
    /// </para>
    /// </remarks>
    [StructLayout(LayoutKind.Explicit, Size = 16)]
    public partial struct PollFD
    {
        // 64-bit Windows
        [FieldOffset(0)]
        long win64Fd;

        [FieldOffset(8)]
        ushort win64Events;

        [FieldOffset(10)]
        ushort win64Revents;

        // everywhere else (32-bit Windows too, where the fd is a gint)
        [FieldOffset(0)]
        int fd;

        [FieldOffset(4)]
        ushort events;

        [FieldOffset(6)]
        ushort revents;

        /// <summary>
        /// Whether C uses the layout of 64-bit Windows, where the struct is 16
        /// bytes instead of 8 (a constant to the JIT)
        /// </summary>
        internal static bool IsWin64Layout => OperatingSystem.IsWindows() && IntPtr.Size == 8;

        /// <summary>
        /// Creates a new <see cref="PollFD"/>.
        /// </summary>
        /// <param name="fd">
        /// the file descriptor to poll (or a <c>HANDLE</c> on Windows)
        /// </param>
        /// <param name="events">
        /// the events to poll for
        /// </param>
        /// <exception cref="OverflowException">
        /// <paramref name="fd"/> doesn't fit in a <c>gint</c>, outside 64-bit
        /// Windows
        /// </exception>
        public PollFD(long fd, IOCondition events)
            : this()
        {
            Fd = fd;
            Events = events;
        }

        /// <summary>
        /// The file descriptor to poll (or a <c>HANDLE</c> on Windows).
        /// </summary>
        /// <exception cref="OverflowException">
        /// Set to a value that doesn't fit in a <c>gint</c>, outside 64-bit
        /// Windows
        /// </exception>
        public long Fd
        {
            readonly get => IsWin64Layout ? win64Fd : fd;
            set
            {
                if (IsWin64Layout)
                {
                    win64Fd = value;
                }
                else
                {
                    fd = checked((int)value);
                }
            }
        }

        /// <summary>
        /// The events to poll for, typically <see cref="IOCondition.In"/> |
        /// <see cref="IOCondition.Hup"/> | <see cref="IOCondition.Err"/> for
        /// reading, or <see cref="IOCondition.Out"/> |
        /// <see cref="IOCondition.Err"/> for writing.
        /// </summary>
        public IOCondition Events
        {
            readonly get => (IOCondition)(IsWin64Layout ? win64Events : events);
            set
            {
                if (IsWin64Layout)
                {
                    win64Events = checked((ushort)value);
                }
                else
                {
                    events = checked((ushort)value);
                }
            }
        }

        /// <summary>
        /// The events that occurred, set by polling.
        /// </summary>
        public IOCondition Revents
        {
            readonly get => (IOCondition)(IsWin64Layout ? win64Revents : revents);
            set
            {
                if (IsWin64Layout)
                {
                    win64Revents = checked((ushort)value);
                }
                else
                {
                    revents = checked((ushort)value);
                }
            }
        }

        // Copies fds to a buffer of the C layout (a no-op on 64-bit Windows,
        // where the layouts are the same). Outside 64-bit Windows, an element
        // in C is the first 8 bytes of one here.
        internal static unsafe void ToNative(ReadOnlySpan<PollFD> fds, Span<long> native)
        {
            fixed (PollFD* p = fds)
            {
                for (var i = 0; i < fds.Length; i++)
                {
                    native[i] = *(long*)&p[i];
                }
            }
        }

        // Copies a buffer of the C layout back to fds (see ToNative()).
        internal static unsafe void FromNative(ReadOnlySpan<long> native, Span<PollFD> fds)
        {
            fixed (PollFD* p = fds)
            {
                for (var i = 0; i < fds.Length; i++)
                {
                    *(long*)&p[i] = native[i];
                }
            }
        }
    }
}
