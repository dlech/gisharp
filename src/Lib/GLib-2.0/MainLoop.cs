// SPDX-License-Identifier: MIT
// Copyright (c) 2016-2021 David Lechner <david@lechnology.com>

using System;
using System.Threading;
using GISharp.Runtime;

namespace GISharp.Lib.GLib
{
    unsafe partial class MainLoop
    {
        /// <summary>
        /// Runs a main loop until <see cref="Quit"/> is called on the loop.
        /// If this is called for the thread of the loop's <see cref="MainContext"/>
        /// it will process events from the loop, otherwise it will simply wait.
        /// </summary>
        /// <remarks>
        /// This also has the effect of setting the <see cref="SynchronizationContext"/>
        /// so that .NET async works transparently with the <see cref="MainLoop"/>.
        /// </remarks>
        /// <exception cref="Runtime.UnhandledException">
        /// A callback that the loop called threw an exception (the
        /// <see cref="Exception.InnerException"/>), which nothing handled, see
        /// <see cref="UnhandledException"/>.
        /// </exception>
        public void Run()
        {
            var loop_ = (UnmanagedStruct*)UnsafeHandle;
            var oldSyncContext = SynchronizationContext.Current;
            var context = Context;
            // (not Quit(), which throws if a callback disposed this; the loop that
            // runs keeps itself alive)
            using var runningLoop = new RunningLoop(context, () => g_main_loop_quit(loop_));
            try
            {
                SynchronizationContext.SetSynchronizationContext(context.SynchronizationContext);
                g_main_loop_run(loop_);
                runningLoop.ThrowUnhandled();
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(oldSyncContext);
            }
            GC.KeepAlive(this);
        }

        /// <summary>
        /// Raised when a callback (a signal handler, an override, code after an
        /// <c>await</c>, etc.) that a running loop called throws an exception
        /// that nothing catches. Set
        /// <see cref="MainLoopUnhandledExceptionEventArgs.Handled"/> to go on.
        /// </summary>
        /// <remarks>
        /// <para>
        /// If it isn't set, the loop stops, and its <see cref="Run"/>, or that
        /// of the <c>Application</c>, throws an
        /// <see cref="Runtime.UnhandledException"/> with the exception as its
        /// <see cref="Exception.InnerException"/>. If nothing catches that
        /// either, the process ends and prints both.
        /// </para>
        /// <para>
        /// It is raised on the thread that runs the loop, before the loop
        /// iterates again, if one of these methods runs the loop. An exception
        /// of a callback that a call of a managed method caused, e.g. of a
        /// signal handler called by <c>Emit()</c>, is thrown by that method
        /// instead. In nested loops, it is raised once, for the innermost one.
        /// </para>
        /// <para>
        /// If a handler throws, the loop stops too, and <c>Run()</c> throws
        /// both exceptions, in an <see cref="AggregateException"/>. The sender
        /// is <c>null</c>.
        /// </para>
        /// <para>
        /// If more than 100 callbacks throw in one iteration, only the first
        /// 100 exceptions are kept; the others go to
        /// <see cref="System.Diagnostics.Trace"/>.
        /// </para>
        /// </remarks>
        public static event EventHandler<MainLoopUnhandledExceptionEventArgs>? UnhandledException;

        // whether a handler handled it
        internal static bool OnUnhandledException(Exception exception)
        {
            if (UnhandledException is not { } handlers)
            {
                return false;
            }
            // (without what the calls in between that didn't catch it added)
            while (exception is Runtime.UnhandledException { InnerException: { } inner })
            {
                exception = inner;
            }
            var args = new MainLoopUnhandledExceptionEventArgs(exception);
            handlers(null, args);
            return args.Handled;
        }
    }
}
