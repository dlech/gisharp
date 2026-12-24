// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using GISharp.Runtime;

namespace GISharp.Lib.GObject
{
    /// <summary>
    /// The signal handlers that C# connected to an object, which its C# object
    /// holds, instead of GLib.
    /// </summary>
    /// <remarks>
    /// So a handler that references the object, directly or not, doesn't keep it
    /// alive: this is a cycle of C# objects only, which the GC collects. While
    /// unmanaged code has a reference to the object, its C# object is rooted
    /// (see Object.UpdateRooting()), and so are the handlers.
    /// <para>
    /// GLib only gets a weak handle of a handler, which finds it until the C#
    /// object is finalized (it tracks resurrection). When the C# object is
    /// finalized or disposed, <see cref="Root"/> hands them over to GLib, for
    /// unmanaged code that goes on using the object.
    /// </para>
    /// </remarks>
    internal sealed unsafe class ConnectedHandlers
    {
        // by the pointer of the weak handle, which GLib gets as the data; Root
        // is allocated once GLib holds them
        readonly Dictionary<IntPtr, (CClosureData Data, GCHandle Root)> handlers = [];
        bool isRooted;

        internal bool IsEmpty
        {
            get
            {
                lock (handlers)
                {
                    return handlers.Count == 0;
                }
            }
        }

        /// <summary>
        /// Adds a handler, and gets the data for GLib, whose destroy notify
        /// calls <see cref="Remove"/>.
        /// </summary>
        internal IntPtr Add(CClosureData data)
        {
            var data_ = (IntPtr)GCHandle.Alloc(data, GCHandleType.WeakTrackResurrection);
            lock (handlers)
            {
                handlers.Add(data_, (data, isRooted ? GCHandle.Alloc(data) : default));
            }
            return data_;
        }

        /// <summary>
        /// Removes a handler, and frees its data.
        /// </summary>
        internal void Remove(IntPtr data_)
        {
            lock (handlers)
            {
                if (handlers.Remove(data_, out var handler) && handler.Root.IsAllocated)
                {
                    handler.Root.Free();
                }
            }
            GCHandle.FromIntPtr(data_).Free();
        }

        /// <summary>
        /// Keeps the handlers, also later ones, until GLib removes them.
        /// </summary>
        internal void Root()
        {
            lock (handlers)
            {
                if (isRooted)
                {
                    return;
                }
                isRooted = true;
                foreach (var (data_, (data, _)) in handlers)
                {
                    // (only sets the value, which doesn't end the enumeration)
                    handlers[data_] = (data, GCHandle.Alloc(data));
                }
            }
        }

        /// <summary>
        /// Disconnects all handlers.
        /// </summary>
        internal void Disconnect(Object.UnmanagedStruct* object_)
        {
            IntPtr[] all;
            lock (handlers)
            {
                all = [.. handlers.Keys];
            }
            foreach (var data_ in all)
            {
                _ = g_signal_handlers_disconnect_matched(
                    object_,
                    SignalMatchType.Data,
                    0,
                    default,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    data_
                );
            }
        }

        [DllImport("gobject-2.0")]
        static extern uint g_signal_handlers_disconnect_matched(
            Object.UnmanagedStruct* instance,
            SignalMatchType mask,
            uint signalId,
            GLib.Quark detail,
            IntPtr closure,
            IntPtr func,
            IntPtr data
        );
    }
}
