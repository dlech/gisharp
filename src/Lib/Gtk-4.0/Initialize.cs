// SPDX-License-Identifier: MIT

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using GISharp.Runtime;

namespace GISharp.Lib.Gtk
{
    unsafe partial class Initialize
    {
        // 1 while TryInit() initializes GTK
        static int tryInitInProgress;

        // 1 after TryInit() failed to open a display, until one is opened
        // (gtk_is_initialized() is true then: GTK sets it before it tries to
        // open a display)
        static int tryInitFailed;

        // 1 once OnDefaultDisplayChanged() is connected
        static int isDefaultDisplayChangedConnected;

        /// <include file="Initialize.xmldoc" path="declaration/member[@name='Initialize.TryInit()']/*" />
        public static bool TryInit()
        {
            if (gtk_is_initialized().IsTrue())
            {
                // (nothing to keep track of)
                return TryInitCore();
            }

            // full fences: see IsInitializedForFinalizers()
            Interlocked.Exchange(ref tryInitInProgress, 1);
            var ret = false;
            try
            {
                ret = TryInitCore();
                return ret;
            }
            finally
            {
                // (also when it threw, e.g. for an exception from a log handler
                // of a warning of the failure; on this thread, so calling GDK
                // is fine; not if GTK refused to initialize at all)
                if (
                    !ret
                    && gtk_is_initialized().IsTrue()
                    && gdk_display_get_default() == IntPtr.Zero
                )
                {
                    Interlocked.Exchange(ref tryInitFailed, 1);
                    // GTK can still be used, once a display is opened (then
                    // e.g. TryInit(), Init() and GtkApplication just use it)
                    if (Interlocked.Exchange(ref isDefaultDisplayChangedConnected, 1) == 0)
                    {
                        // (UTF-8 literals are null-terminated)
                        fixed (byte* signal = "notify::default-display"u8)
                        {
                            g_signal_connect_data(
                                gdk_display_manager_get(),
                                signal,
                                &OnDefaultDisplayChanged,
                                IntPtr.Zero,
                                null,
                                0
                            );
                        }
                    }
                }
                Interlocked.Exchange(ref tryInitInProgress, 0);
            }
        }

        // Once GTK is initialized, wrappers are finalized on the default main
        // context, not the .NET finalizer thread (GTK is not thread-safe).
        // gtk_is_initialized() covers every way GTK can be initialized:
        // Init(), TryInit(), GtkApplication's startup and native code (once
        // this assembly is first used). Init() and GtkApplication end the
        // program if there is no display (unless TryInit() failed before),
        // but after TryInit() failed, a program may fall back to a text
        // interface and never run a main loop, so finalizers keep running on
        // the finalizer thread until a display is opened (not after a failed
        // gtk_init_check() from native code, which this can't see).
        [ModuleInitializer]
        internal static void RegisterMainContextFinalizer()
        {
            MainContextFinalizer.SetRequiredCheck(&IsInitializedForFinalizers);
        }

        // (what to do of GtkBuilder's "Invalid object type")
        [ModuleInitializer]
        internal static void AddBuilderErrorHint()
        {
            GISharp.Lib.GLib.Error.AddMessageHint(Builder.InvalidObjectTypeHint);
        }

        // Called by finalizers on any thread, so it only reads flags (e.g.
        // nothing from GDK, which creates its display manager lazily, not
        // thread-safe).
        static bool IsInitializedForFinalizers()
        {
            // Read first: TryInit() sets tryInitInProgress before GTK sets
            // its flag, and clears it only after setting tryInitFailed.
            if (!gtk_is_initialized().IsTrue())
            {
                return false;
            }
            Interlocked.MemoryBarrier();
            return Volatile.Read(ref tryInitInProgress) == 0
                && Volatile.Read(ref tryInitFailed) == 0;
        }

        // (on the thread that opened or set the display)
        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        static void OnDefaultDisplayChanged(IntPtr manager, IntPtr pspec, IntPtr userData)
        {
            if (gdk_display_get_default() != IntPtr.Zero)
            {
                Interlocked.Exchange(ref tryInitFailed, 0);
            }
        }

        [DllImport("gtk-4")]
        static extern IntPtr gdk_display_get_default();

        [DllImport("gtk-4")]
        static extern IntPtr gdk_display_manager_get();

        [DllImport("gobject-2.0")]
        static extern nuint g_signal_connect_data(
            IntPtr instance,
            byte* detailedSignal,
            delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, void> handler,
            IntPtr data,
            delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void> destroyData,
            int connectFlags
        );
    }
}
