// SPDX-License-Identifier: MIT

using System;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using GISharp.Runtime;

namespace GISharp.Lib.GLib
{
    /// <summary>
    /// A loop that a managed <c>Run()</c> method runs on this thread. An
    /// exception that a callback leaves for it, which no managed call in
    /// between takes, is given to <see cref="MainLoop.UnhandledException"/>
    /// and, unless handled, stops the loop, and <c>Run()</c> throws it.
    /// </summary>
    /// <remarks>
    /// When a callback leaves an exception, it isn't known yet whether a
    /// managed call will take it (e.g. <c>Emit()</c>, which called it). So this
    /// attaches a source that is dispatched before any other, but only by the
    /// iteration of this loop itself: then only unmanaged code was in between.
    /// It costs nothing unless a callback throws.
    /// <para>
    /// An iteration that something in a callback of the loop runs is not one of
    /// the loop itself. g_main_depth() tells it for a callback that a source of
    /// the loop calls. But <c>g_application_run()</c> also calls callbacks
    /// before the loop (startup, activate, etc.), so callbacks are counted until
    /// its first iteration. (Not after the loop, in shutdown: an exception of a
    /// call there that iterates the context by itself can come here.)
    /// </para>
    /// </remarks>
    internal sealed unsafe class RunningLoop : IDisposable
    {
        readonly MainContext context;
        readonly System.Action stop;
        readonly System.Action? outerExceptionPushed;

        // the number of sources being dispatched on this thread, outside of
        // the callbacks of this loop
        readonly int depth;

        // (those that MainLoop.UnhandledException didn't handle)
        readonly System.Collections.Generic.List<Exception> unhandled = [];

        // the number of (counted) callbacks running on this thread, outside of
        // this loop
        readonly int callbackDepth;

        // whether it can still call callbacks before its first iteration, and
        // the callbacks are counted
        bool isStarting;

        // the attached source, if any
        LoopSource* source;

        /// <summary>
        /// Call this right before the unmanaged function that runs the loop,
        /// <see cref="ThrowUnhandled"/> after it, instead of
        /// <see cref="GMarshal.PopUnhandledException()"/>, and
        /// <see cref="Dispose"/> in any case.
        /// </summary>
        /// <param name="context">the context that the loop iterates</param>
        /// <param name="stop">stops the loop</param>
        /// <param name="isApplication">
        /// whether it is that of <c>g_application_run()</c>
        /// </param>
        internal RunningLoop(MainContext context, System.Action stop, bool isApplication = false)
        {
            this.context = context;
            this.stop = stop;
            depth = g_main_depth();
            outerExceptionPushed = GMarshal.ExceptionPushed;
            callbackDepth = GMarshal.CallbackDepth;
            GMarshal.ExceptionPushed = Attach;
            if (isApplication)
            {
                isStarting = true;
                GMarshal.CountCallbacks(true);
                // (whose first dispatch tells that the loop runs)
                Attach();
            }
        }

        public void Dispose()
        {
            End();
        }

        // (the unmanaged loop has ended: it may be freed, so that stop() can't
        // be called any more)
        void End()
        {
            GMarshal.ExceptionPushed = outerExceptionPushed;
            EndStarting();
            if (source != null)
            {
                g_source_destroy((Source.UnmanagedStruct*)source);
                Detach();
            }
        }

        void EndStarting()
        {
            if (isStarting)
            {
                isStarting = false;
                GMarshal.CountCallbacks(false);
            }
        }

        /// <summary>
        /// Throws the exceptions that weren't handled, if any.
        /// </summary>
        internal void ThrowUnhandled()
        {
            // (of async void methods, for which no iteration came any more)
            MainContext.PushPostedExceptions(context);
            // (before the event, whose handlers can run a nested loop)
            End();
            // (of callbacks after the last iteration, or in it after quitting)
            Handle();
            if (unhandled.Count == 0)
            {
                return;
            }
            var ex = UnhandledException.Combine(unhandled);
            var ret = ex as UnhandledException ?? new UnhandledException(ex);
            // (a loop that this one is nested in doesn't ask again)
            ret.WasReported = true;
            ExceptionDispatchInfo.Throw(ret);
        }

        // gives the exceptions that callbacks left to the event
        void Handle()
        {
            foreach (var ex in GMarshal.SwapUnhandledExceptions(null) ?? [])
            {
                if (ex is UnhandledException { WasReported: true })
                {
                    unhandled.Add(ex);
                    continue;
                }
                try
                {
                    if (!MainLoop.OnUnhandledException(ex))
                    {
                        unhandled.Add(ex);
                    }
                }
                catch (Exception handlerException)
                {
                    // (both: that of the handler must not hide the first)
                    unhandled.Add(ex);
                    unhandled.Add(handlerException);
                }
            }
        }

        // a callback left an exception on this thread
        void Attach()
        {
            if (source != null)
            {
                return;
            }
            source = (LoopSource*)g_source_new(sourceFuncs, (uint)sizeof(LoopSource));
            source->Depth = depth;
            source->CallbackDepth = callbackDepth;
            source->Loop = GCHandle.ToIntPtr(GCHandle.Alloc(this));
            g_source_set_priority((Source.UnmanagedStruct*)source, int.MinValue);
            _ = g_source_attach(
                (Source.UnmanagedStruct*)source,
                (MainContext.UnmanagedStruct*)context.UnsafeHandle
            );
            GC.KeepAlive(context);
        }

        void Detach()
        {
            var source_ = (Source.UnmanagedStruct*)source;
            source = null;
            g_source_unref(source_);
        }

        struct LoopSource
        {
#pragma warning disable CS0649 // (GLib sets it)
            public Source.UnmanagedStruct Source;
#pragma warning restore CS0649
            public IntPtr Loop;
            public int Depth;
            public int CallbackDepth;
        }

        // (GSourceFuncs, which GLib keeps a pointer to)
        static readonly IntPtr* sourceFuncs = NewSourceFuncs();

        static IntPtr* NewSourceFuncs()
        {
            // (prepare, check, dispatch, finalize and two private ones)
            var ret = (IntPtr*)NativeMemory.AllocZeroed(6, (nuint)sizeof(IntPtr));
            ret[0] = (IntPtr)
                (delegate* unmanaged[Cdecl]<LoopSource*, int*, Runtime.Boolean>)&Prepare;
            ret[2] = (IntPtr)
                (delegate* unmanaged[Cdecl]<LoopSource*, IntPtr, IntPtr, Runtime.Boolean>)&Dispatch;
            ret[3] = (IntPtr)(delegate* unmanaged[Cdecl]<LoopSource*, void>)&Finalize;
            return ret;
        }

        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        static Runtime.Boolean Prepare(LoopSource* source, int* timeout)
        {
            // (not in an iteration that a callback of the loop runs: an
            // exception can be of a call that this callback makes)
            *timeout = -1;
            return (
                g_main_depth() == source->Depth && GMarshal.CallbackDepth == source->CallbackDepth
            ).ToBoolean();
        }

        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        static Runtime.Boolean Dispatch(LoopSource* source, IntPtr callback, IntPtr userData)
        {
            if (g_main_depth() != source->Depth + 1)
            {
                // (prepared by the loop, but another source of the same
                // priority came first and runs an iteration)
                return true.ToBoolean();
            }
            var loop = (RunningLoop)GCHandle.FromIntPtr(source->Loop).Target!;
            try
            {
                // (before the event, whose handlers can run a nested loop: a
                // new exception needs a new source, since this one isn't
                // dispatched again before it returns)
                loop.Detach();
                loop.EndStarting();
                loop.Handle();
                if (loop.unhandled.Count > 0)
                {
                    loop.stop();
                }
            }
            catch (Exception ex)
            {
                // (not left as that of a callback, which would come here again)
                loop.unhandled.Add(ex);
            }
            return false.ToBoolean();
        }

        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        static void Finalize(LoopSource* source)
        {
            GCHandle.FromIntPtr(source->Loop).Free();
        }

        [DllImport("glib-2.0")]
        static extern int g_main_depth();

        [DllImport("glib-2.0")]
        static extern Source.UnmanagedStruct* g_source_new(IntPtr* sourceFuncs, uint structSize);

        [DllImport("glib-2.0")]
        static extern void g_source_set_priority(Source.UnmanagedStruct* source, int priority);

        [DllImport("glib-2.0")]
        static extern uint g_source_attach(
            Source.UnmanagedStruct* source,
            MainContext.UnmanagedStruct* context
        );

        [DllImport("glib-2.0")]
        static extern void g_source_destroy(Source.UnmanagedStruct* source);

        [DllImport("glib-2.0")]
        static extern void g_source_unref(Source.UnmanagedStruct* source);
    }
}
