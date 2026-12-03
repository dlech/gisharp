// SPDX-License-Identifier: MIT

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using GISharp.Lib.GObject;
using NUnit.Framework;
using Closure = GISharp.Lib.GObject.Closure;
using Object = GISharp.Lib.GObject.Object;
using Transfer = GISharp.Runtime.Transfer;

namespace GISharp.Test.GObject
{
    /// <summary>
    /// Regression tests for managed proxy lifetime bugs.
    /// </summary>
    [NonParallelizable]
    public unsafe class ObjectLifetimeTests
    {
        /// <summary>
        /// Blocks the finalizer thread so that objects that have been
        /// collected stay in the "collected but not finalized" state.
        /// </summary>
        sealed class FinalizerBlocker : IDisposable
        {
            static readonly ManualResetEventSlim started = new();
            static readonly ManualResetEventSlim release = new();

            ~FinalizerBlocker()
            {
                started.Set();
                release.Wait();
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            static void Create() => _ = new FinalizerBlocker();

            public static IDisposable Block()
            {
                started.Reset();
                release.Reset();
                Create();
                GC.Collect();
                if (!started.Wait(TimeSpan.FromSeconds(10)))
                {
                    throw new TimeoutException("finalizer thread did not start");
                }
                return new Releaser();
            }

            public void Dispose() { }

            sealed class Releaser : IDisposable
            {
                public void Dispose()
                {
                    release.Set();
                    GC.WaitForPendingFinalizers();
                }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static (IntPtr handle, WeakReference proxy) CreateUnrootedObject()
        {
            // only the toggle reference remains, so the proxy is weakly referenced
            var obj = new Object();
            return (obj.UnsafeHandle, new WeakReference(obj));
        }

        [Test]
        public void TestGetInstanceAfterProxyCollectedButNotFinalized()
        {
            Object obj;
            using (FinalizerBlocker.Block())
            {
                // create the object only after the finalizer thread is blocked
                var (handle, weakProxy) = CreateUnrootedObject();

                // the old proxy is collected, but its finalizer can't run yet
                GC.Collect();
                Assert.That(weakProxy.IsAlive, Is.False);

                // this used to throw NullReferenceException
                obj = Object.GetInstance(handle, Transfer.None)!;
                Assert.That(obj.UnsafeHandle, Is.EqualTo(handle));
            }

            // the old proxy's finalizer must not have torn down the new proxy
            Assert.That(Object.GetInstance(obj.UnsafeHandle, Transfer.None), Is.SameAs(obj));
            obj.Dispose();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static (IntPtr handle, WeakReference proxy) CreateUnrootedObjectWithStaleProxy()
        {
            IntPtr handle;
            WeakReference newProxy;
            using (FinalizerBlocker.Block())
            {
                WeakReference oldProxy;
                (handle, oldProxy) = CreateUnrootedObject();
                GC.Collect();
                Assume.That(oldProxy.IsAlive, Is.False);
                // keeps the object alive while the proxies are replaced
                g_object_ref(handle);
                newProxy = new WeakReference(Object.GetInstance(handle, Transfer.None));
            }
            // old proxy finalized now, which removed its toggle reference
            return (handle, newProxy);
        }

        [Test]
        public void TestNewProxyIsNotLeakedAfterStaleProxyIsFinalized()
        {
            var (handle, newProxy) = CreateUnrootedObjectWithStaleProxy();

            // we still hold a reference, so the new proxy must be rooted...
            GC.Collect();
            GC.WaitForPendingFinalizers();
            Assert.That(newProxy.IsAlive, Is.True);

            // ...and become collectable once we drop it (toggle notifications
            // work again after the stale proxy's toggle reference is gone)
            g_object_unref(handle);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Assert.That(newProxy.IsAlive, Is.False);
        }

        [Test]
        public void TestFinalizerFreesObjectOnMainContextThread()
        {
            // like a running main loop
            var context = GISharp.Lib.GLib.MainContext.Default;
            Assume.That(context.Acquire(), Is.True);
            var location = (IntPtr*)NativeMemory.Alloc((nuint)sizeof(IntPtr));
            try
            {
                var (handle, proxy) = CreateUnrootedObject();
                *location = handle;
                g_object_add_weak_pointer(handle, location);

                GC.Collect();
                GC.WaitForPendingFinalizers();
                Assert.That(proxy.IsAlive, Is.False);
                // the finalizer thread didn't free it...
                Assert.That(*location, Is.EqualTo(handle));

                // ...this thread does, when it runs the main context
                while (context.Iteration(false)) { }
                Assert.That(*location, Is.EqualTo(IntPtr.Zero));
            }
            finally
            {
                // don't leave a queued unref or weak pointer for other tests
                while (context.Iteration(false)) { }
                if (*location != IntPtr.Zero)
                {
                    g_object_remove_weak_pointer(*location, location);
                }
                context.Release();
                NativeMemory.Free(location);
            }
        }

        [Test]
        public void TestFinalizerDoesNotHideExceptionsOfOtherCallbacks()
        {
            var context = GISharp.Lib.GLib.MainContext.Default;
            Assume.That(context.Acquire(), Is.True);
            try
            {
                // dispatched by the same iteration as the deferred unref
                GISharp.Lib.GLib.Idle.Add(
                    () => throw new InvalidOperationException("test"),
                    GISharp.Lib.GLib.Priority.Default
                );
                var (_, proxy) = CreateUnrootedObject();
                GC.Collect();
                GC.WaitForPendingFinalizers();
                Assume.That(proxy.IsAlive, Is.False);

                Assert.That(
                    () => context.Iteration(false),
                    Throws.TypeOf<GISharp.Runtime.UnhandledException>()
                );
            }
            finally
            {
                while (context.Iteration(false)) { }
                context.Release();
            }
        }

        [DllImport("gobject-2.0")]
        static extern void g_object_add_weak_pointer(IntPtr @object, IntPtr* weakPointerLocation);

        [DllImport("gobject-2.0")]
        static extern void g_object_remove_weak_pointer(
            IntPtr @object,
            IntPtr* weakPointerLocation
        );

        [DllImport("gobject-2.0")]
        static extern IntPtr g_object_ref(IntPtr @object);

        [DllImport("gobject-2.0")]
        static extern void g_object_unref(IntPtr @object);

        [DllImport("gobject-2.0")]
        static extern IntPtr g_object_new(
            GISharp.Runtime.GType objectType,
            IntPtr firstPropertyName
        );

        [Test]
        public void TestConcurrentGetInstance()
        {
            const int threads = 4;
            for (var i = 0; i < 200; i++)
            {
                // a new unmanaged object that doesn't have a proxy yet
                var handle = g_object_new(GISharp.Runtime.GType.Object, IntPtr.Zero);
                var results = new Object?[threads];
                var errors = new Exception?[threads];
                using var barrier = new Barrier(threads);
                var workers = new Thread[threads];
                for (var t = 0; t < threads; t++)
                {
                    var index = t;
                    workers[t] = new Thread(() =>
                    {
                        try
                        {
                            barrier.SignalAndWait();
                            results[index] = Object.GetInstance(handle, Transfer.None);
                        }
                        catch (Exception ex)
                        {
                            errors[index] = ex;
                        }
                    });
                    workers[t].Start();
                }
                foreach (var w in workers)
                {
                    w.Join();
                }

                // nobody got an exception and everyone got the same proxy
                Assert.That(errors, Has.All.Null);
                Assert.That(results, Has.All.SameAs(results[0]));
                results[0]!.Dispose();
                g_object_unref(handle);
            }
        }

        [Test]
        public void TestFailedConstructorDoesNotBreakExistingProxy()
        {
            using var obj = new Object();
            var handle = obj.UnsafeHandle;

            Assert.That(
#pragma warning disable GI1301 // (on purpose: the check of the constructor for a handle)
                () => new Object(handle, Transfer.None),
#pragma warning restore GI1301
                Throws.InstanceOf<ArgumentException>()
            );

            // finalizer of the half-constructed object used to free the
            // existing proxy's GC handle and remove a toggle ref it never added
            GC.Collect();
            GC.WaitForPendingFinalizers();

            Assert.That(Object.GetInstance(handle, Transfer.None), Is.SameAs(obj));
            Assert.That(obj.UnsafeHandle, Is.EqualTo(handle));
        }

        [Test]
        public void TestEventSignalHandlerRemoval()
        {
            using var obj = new Object();
            Object.NotifySignalHandler a = (_, _) => { };
            Object.NotifySignalHandler b = (_, _) => { };

            obj.NotifySignal += a;
            obj.NotifySignal += b;

            // removing in this order used to dereference the freed GC handle of b
            obj.NotifySignal -= b;
            obj.NotifySignal -= a;

            Assert.That(() => obj.NotifySignal -= a, Throws.ArgumentException);

            // re-adding after removal works, and stale entries don't pile up
            for (var i = 0; i < 3; i++)
            {
                obj.NotifySignal += a;
                obj.NotifySignal -= a;
            }
            Assert.That(() => obj.NotifySignal -= a, Throws.ArgumentException);
        }

        [DllImport("gobject-2.0")]
        static extern IntPtr g_closure_new_simple(uint sizeofClosure, IntPtr data);

        [DllImport("gobject-2.0")]
        static extern IntPtr g_closure_ref(IntPtr closure);

        [DllImport("gobject-2.0")]
        static extern void g_closure_unref(IntPtr closure);

        static uint ClosureRefCount(IntPtr closure) => (uint)Marshal.ReadInt32(closure) & 0x7FFF;

        static bool ClosureIsFloating(IntPtr closure) =>
            (((uint)Marshal.ReadInt32(closure) >> 28) & 1) != 0;

        [Test]
        public void TestFloatingClosureTransferFull()
        {
            // new closures are floating with a reference count of 1
            var closure_ = g_closure_new_simple(
                (uint)Marshal.SizeOf<Closure.UnmanagedStruct>(),
                IntPtr.Zero
            );
            Assert.That(ClosureIsFloating(closure_), Is.True);

            // extra reference so the closure can be inspected safely
            g_closure_ref(closure_);
            Assert.That(ClosureRefCount(closure_), Is.EqualTo(2));

            using (new Closure(closure_, Transfer.Full))
            {
                // the floating reference was converted to a reference owned by
                // the wrapper (it used to be sunk without a matching ref)
                Assert.That(ClosureRefCount(closure_), Is.EqualTo(2));
                Assert.That(ClosureIsFloating(closure_), Is.False);
            }

            // the wrapper released exactly its own reference
            Assert.That(ClosureRefCount(closure_), Is.EqualTo(1));
            g_closure_unref(closure_);
        }
    }
}
