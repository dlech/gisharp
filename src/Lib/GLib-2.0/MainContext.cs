using System;
using System.Runtime.ExceptionServices;
using System.Threading;
using GISharp.Runtime;

namespace GISharp.Lib.GLib
{
    partial class MainContext
    {
        /// <summary>
        /// .NET synchronization context for a GLib <see cref="MainContext"/>
        /// </summary>
        sealed class GSynchronizationContext : SynchronizationContext
        {
            readonly MainContext context;

            public GSynchronizationContext(MainContext context)
            {
                this.context = context;
            }

            /// <inheritdoc/>
            public override SynchronizationContext CreateCopy()
            {
                return new GSynchronizationContext(context);
            }

            /// <inheritdoc/>
            public override void Post(SendOrPostCallback d, object? state)
            {
                // (.NET posts the exception of an async void method like this)
                var exception =
                    state is ExceptionDispatchInfo ? new PostedException(context, d, state) : null;
                if (exception is not null)
                {
                    lock (postedExceptions)
                    {
                        postedExceptions.Add(exception);
                    }
                }
                using var source = IdleSource.New();
                source.SetCallback(() =>
                {
                    if (exception is null || Take(exception))
                    {
                        d.Invoke(state);
                    }
                    return Source.Remove;
                });
                source.Attach(context);
            }

            static bool Take(PostedException exception)
            {
                lock (postedExceptions)
                {
                    return postedExceptions.Remove(exception);
                }
            }

            public override void Send(SendOrPostCallback d, object? state)
            {
                context.Invoke(() =>
                {
                    d.Invoke(state);
                    return Source.Remove;
                });
            }
        }

        // the exceptions of async void methods that no iteration has thrown yet
        static readonly System.Collections.Generic.List<PostedException> postedExceptions = [];

        sealed class PostedException(MainContext context, SendOrPostCallback d, object? state)
        {
            // (of its own, with a reference: another one can be disposed, and
            // then the handle must not be that of a new context)
            public MainContext Context { get; } =
                GetInstance<MainContext>(context.UnsafeHandle, Transfer.None)!;

            public void Throw() => d.Invoke(state);
        }

        /// <summary>
        /// Leaves the exceptions of <c>async void</c> methods that wait for an
        /// iteration of the context, as those of callbacks: for a loop that has
        /// ended, e.g. because the same method quit it.
        /// </summary>
        internal static void PushPostedExceptions(MainContext context)
        {
            PostedException[] posted;
            lock (postedExceptions)
            {
                if (postedExceptions.Count == 0)
                {
                    return;
                }
                var handle = context.UnsafeHandle;
                posted = [.. postedExceptions.FindAll(x => x.Context.UnsafeHandle == handle)];
                foreach (var exception in posted)
                {
                    postedExceptions.Remove(exception);
                }
            }
            foreach (var exception in posted)
            {
                try
                {
                    exception.Throw();
                }
                catch (Exception ex)
                {
                    GMarshal.PushUnhandledException(ex);
                }
            }
        }

        /// <summary>
        /// Gets the .NET synchronization context for this context.
        /// </summary>
        /// <value>The synchronization context.</value>
        /// <remarks>
        /// This is used to integrate with .NET async.
        ///
        /// SynchronizationContext.SetSynchronizationContext (MainContext.Default.SynchronizationContext);
        ///
        /// ...should be called once at the begining of a program so that async
        /// function callbacks will run in the default GLib main context.
        /// </remarks>
        public SynchronizationContext SynchronizationContext
        {
            get
            {
                if (_SynchronizationContext is null)
                {
                    _SynchronizationContext = new(this);
                }
                return _SynchronizationContext;
            }
        }
        GSynchronizationContext? _SynchronizationContext;

        // (stackalloc up to this many elements of the C layout)
        const int MaxStackPollFDs = 64;

        /// <summary>
        /// Polls <paramref name="fds"/>, as with the poll() system call, but
        /// portably, to block until a file descriptor is ready without running
        /// the full main loop.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Each element of <paramref name="fds"/> is a file descriptor and the
        /// events to poll for; on return, its <see cref="PollFD.Revents"/> is
        /// set to the events that occurred.
        /// </para>
        /// <para>
        /// On Windows, the file descriptors are <c>HANDLE</c>s, and polling
        /// them is more complicated than on POSIX systems; making all of them
        /// with g_io_channel_win32_make_pollfd() is the easiest way.
        /// </para>
        /// </remarks>
        /// <param name="fds">
        /// the file descriptors to poll
        /// </param>
        /// <param name="timeout">
        /// how long to wait, in milliseconds, or -1 to wait forever
        /// </param>
        /// <returns>
        /// the number of elements of <paramref name="fds"/> whose
        /// <see cref="PollFD.Revents"/> was set, 0 on timeout, or -1 on error
        /// or if the call was interrupted
        /// </returns>
        [Since("2.20")]
        public static unsafe int Poll(Span<PollFD> fds, int timeout = -1)
        {
            int ret;
            if (PollFD.IsWin64Layout)
            {
                fixed (PollFD* fds_ = fds)
                {
                    ret = g_poll(fds_, (uint)fds.Length, timeout);
                }
                GMarshal.PopUnhandledException();
                return ret;
            }
            var native =
                fds.Length <= MaxStackPollFDs ? stackalloc long[fds.Length] : new long[fds.Length];
            PollFD.ToNative(fds, native);
            fixed (long* native_ = native)
            {
                ret = g_poll((PollFD*)native_, (uint)fds.Length, timeout);
            }
            GMarshal.PopUnhandledException();
            PollFD.FromNative(native, fds);
            return ret;
        }

        /// <summary>
        /// Passes the results of polling back to the main loop.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <paramref name="fds"/> must be the elements that the last
        /// <see cref="Query(int, out int, Span{PollFD})"/> filled, as they
        /// were then (except for <see cref="PollFD.Revents"/>), since this
        /// relies on how they were filled.
        /// </para>
        /// <para>
        /// The context must have been acquired with <see cref="Acquire()"/>.
        /// </para>
        /// </remarks>
        /// <param name="maxPriority">
        /// the maximum numerical priority of sources to check
        /// </param>
        /// <param name="fds">
        /// the file descriptors from the last
        /// <see cref="Query(int, out int, Span{PollFD})"/>, after polling
        /// </param>
        /// <returns>
        /// true if some sources are ready to be dispatched
        /// </returns>
        public unsafe bool Check(int maxPriority, ReadOnlySpan<PollFD> fds)
        {
            var context_ = (UnmanagedStruct*)UnsafeHandle;
            Runtime.Boolean ret;
            if (PollFD.IsWin64Layout)
            {
                fixed (PollFD* fds_ = fds)
                {
                    ret = g_main_context_check(context_, maxPriority, fds_, fds.Length);
                }
            }
            else
            {
                var native =
                    fds.Length <= MaxStackPollFDs
                        ? stackalloc long[fds.Length]
                        : new long[fds.Length];
                PollFD.ToNative(fds, native);
                fixed (long* native_ = native)
                {
                    ret = g_main_context_check(context_, maxPriority, (PollFD*)native_, fds.Length);
                }
            }
            GMarshal.PopUnhandledException();
            GC.KeepAlive(this);
            return ret.IsTrue();
        }

        /// <summary>
        /// Determines what is needed to poll this main loop.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Pass the elements of <paramref name="fds"/> that this fills to
        /// <see cref="Check(int, ReadOnlySpan{PollFD})"/> as they are, since
        /// it relies on how they were filled.
        /// </para>
        /// <para>
        /// The context must have been acquired with <see cref="Acquire()"/>.
        /// </para>
        /// </remarks>
        /// <param name="maxPriority">
        /// the maximum priority of sources to check
        /// </param>
        /// <param name="timeout">
        /// the timeout to use in polling
        /// </param>
        /// <param name="fds">
        /// set to the file descriptors that need to be polled
        /// </param>
        /// <returns>
        /// the number of elements of <paramref name="fds"/> set, or, if more
        /// than its length are needed, the number needed
        /// </returns>
        public unsafe int Query(int maxPriority, out int timeout, Span<PollFD> fds)
        {
            var context_ = (UnmanagedStruct*)UnsafeHandle;
            int ret;
            int timeout_;
            if (PollFD.IsWin64Layout)
            {
                fixed (PollFD* fds_ = fds)
                {
                    ret = g_main_context_query(context_, maxPriority, &timeout_, fds_, fds.Length);
                }
                GMarshal.PopUnhandledException();
            }
            else
            {
                var native =
                    fds.Length <= MaxStackPollFDs
                        ? stackalloc long[fds.Length]
                        : new long[fds.Length];
                // (copied in too: elements that GLib doesn't fill stay as they were)
                PollFD.ToNative(fds, native);
                fixed (long* native_ = native)
                {
                    ret = g_main_context_query(
                        context_,
                        maxPriority,
                        &timeout_,
                        (PollFD*)native_,
                        fds.Length
                    );
                }
                GMarshal.PopUnhandledException();
                PollFD.FromNative(native, fds);
            }
            timeout = timeout_;
            GC.KeepAlive(this);
            return ret;
        }
    }
}
