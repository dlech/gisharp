// SPDX-License-Identifier: MIT

using System;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;

namespace GISharp.Runtime
{
    /// <summary>
    /// Runs finalizers on the default main context instead of the .NET
    /// finalizer thread, once a library that is not thread-safe (GTK) says
    /// it must be.
    /// </summary>
    /// <remarks>
    /// GTK objects (and GDK/GSK state they share) must only be released on
    /// the thread that runs the main loop. Releasing them on the finalizer
    /// thread while that thread uses GTK corrupts memory.
    /// </remarks>
    internal static unsafe class MainContextFinalizer
    {
        // G_PRIORITY_DEFAULT_IDLE: after input, redraw and resize, so that
        // finalizing doesn't delay them; it only waits while the loop is
        // busy with those (or other higher priority sources).
        const int priorityDefaultIdle = 200;

        // delegate*<bool> that says whether finalizers must be deferred (set
        // once by the library that needs it)
        static IntPtr isRequiredCheck;

        // true once isRequiredCheck returned true (it can't become false)
        static volatile bool isRequired;

        static readonly ConcurrentQueue<Action> queue = new();

        // 1 while an idle source is attached that will drain the queue
        static int isScheduled;

        /// <summary>
        /// Sets the function that says whether finalizers must run on the
        /// default main context from now on. Once it returns <c>true</c>,
        /// they always do.
        /// </summary>
        internal static void SetRequiredCheck(delegate* <bool> check)
        {
            Volatile.Write(ref isRequiredCheck, (IntPtr)check);
        }

        static bool IsRequired
        {
            get
            {
                if (isRequired)
                {
                    return true;
                }
                var check = (delegate* <bool>)Volatile.Read(ref isRequiredCheck);
                if (check is null)
                {
                    return false;
                }
                try
                {
                    if (check())
                    {
                        isRequired = true;
                        return true;
                    }
                }
                catch (Exception ex)
                    when (ex is DllNotFoundException or EntryPointNotFoundException)
                {
                    // (on the finalizer thread, where throwing would end the
                    // process) the library isn't there, so it can't be in use
                    Volatile.Write(ref isRequiredCheck, IntPtr.Zero);
                }
                return false;
            }
        }

        /// <summary>
        /// Called by a finalizer: queues <paramref name="finalize"/> to run on
        /// the default main context, if required.
        /// </summary>
        /// <returns>
        /// <c>true</c> if it was queued (the caller must not release anything
        /// now), otherwise <c>false</c> (the caller releases now, as usual).
        /// </returns>
        /// <remarks>
        /// The queue keeps the finalized object alive until it runs, which is
        /// the next time a thread iterates the default main context (a
        /// program that never iterates it keeps those objects alive).
        /// </remarks>
        internal static bool TryDefer(Action finalize)
        {
            if (!IsRequired)
            {
                return false;
            }
            queue.Enqueue(finalize);
            // (after the enqueue, see Dispatch())
            if (Interlocked.Exchange(ref isScheduled, 1) == 0)
            {
                // Always queued, even when no thread owns the context (unlike
                // g_main_context_invoke(), which would run it here).
                _ = g_idle_add_full(priorityDefaultIdle, &Dispatch, IntPtr.Zero, null);
            }
            return true;
        }

        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        static Boolean Dispatch(IntPtr data)
        {
            // Before draining, so that anything queued from now on either is
            // drained below or attaches a new source. (A full fence: a plain
            // write could become visible after the reads of the queue below.)
            Interlocked.Exchange(ref isScheduled, 0);

            // Exceptions of other callbacks run by this iteration are left for
            // whoever runs the context; each finalizer reports only its own
            // (like on the finalizer thread).
            var pending = GMarshal.SwapUnhandledExceptions(null);
            try
            {
                while (queue.TryDequeue(out var finalize))
                {
                    try
                    {
                        finalize();
                    }
                    catch (Exception ex)
                    {
                        // (it can't escape an unmanaged callback, and the rest
                        // of the queue must still be released)
                        GMarshal.PushUnhandledException(ex);
                    }
                    GMarshal.PopUnhandledException(disposing: false);
                }
            }
            finally
            {
                GMarshal.SwapUnhandledExceptions(pending);
            }
            return Boolean.False; // G_SOURCE_REMOVE
        }

        [DllImport("glib-2.0")]
        static extern uint g_idle_add_full(
            int priority,
            delegate* unmanaged[Cdecl]<IntPtr, Boolean> function,
            IntPtr data,
            delegate* unmanaged[Cdecl]<IntPtr, void> notify
        );
    }
}
