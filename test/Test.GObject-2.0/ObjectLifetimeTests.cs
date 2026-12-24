// SPDX-License-Identifier: MIT

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using GISharp.Lib.GObject;
using GISharp.Runtime;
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
    public unsafe partial class ObjectLifetimeTests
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

        // (each has an own way to reference the object from its handler)
        public enum HandlerKind
        {
            None,
            Unrelated,
            UsesObject,
            Watcher,
            Connect,
            PropertyChanged,
        }

        sealed class Watcher
        {
            readonly Object source;
            public int Count;

            public Watcher(Object source)
            {
                this.source = source;
                source.NotifySignal += OnNotify;
            }

            void OnNotify(Object sender, ParamSpec pspec) =>
                Count += ReferenceEquals(sender, source) ? 1 : 0;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference CreateWithHandler(HandlerKind kind, int[] count)
        {
            var obj = new Object();
            void OnNotify(Object sender, ParamSpec pspec) =>
                count[0] += ReferenceEquals(sender, obj) ? 1 : 0;
            switch (kind)
            {
                case HandlerKind.Unrelated:
                    obj.NotifySignal += (_, _) => count[0]++;
                    break;
                case HandlerKind.UsesObject:
                    obj.NotifySignal += OnNotify;
                    break;
                case HandlerKind.Watcher:
                    _ = new Watcher(obj);
                    break;
                case HandlerKind.Connect:
                    obj.Connect<Object.NotifySignalHandler>("notify", OnNotify);
                    break;
                case HandlerKind.PropertyChanged:
                    ((System.ComponentModel.INotifyPropertyChanged)obj).PropertyChanged += (_, _) =>
                        count[0] += obj.UnsafeHandle != IntPtr.Zero ? 1 : 0;
                    break;
            }
            return new(obj);
        }

        static void Collect()
        {
            for (var i = 0; i < 3; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
        }

        [Test]
        public void TestObjectWithHandlerIsCollected([Values] HandlerKind kind)
        {
            var obj = CreateWithHandler(kind, [0]);
            Collect();
            Assert.That(obj.IsAlive, Is.False);
        }

        // (GObject emits "notify" only for a property)
        static void EmitNotify(IntPtr handle)
        {
            var name = Marshal.StringToCoTaskMemUTF8("test-lifetime");
            var pspec = g_param_spec_int(name, IntPtr.Zero, IntPtr.Zero, 0, 1, 0, 1);
            g_param_spec_ref_sink(pspec);
            var signal = Marshal.StringToCoTaskMemUTF8("notify");
            g_signal_emit_by_name(handle, signal, pspec);
            g_param_spec_unref(pspec);
            Marshal.FreeCoTaskMem(signal);
            Marshal.FreeCoTaskMem(name);
        }

        [DllImport("gobject-2.0")]
        static extern IntPtr g_param_spec_int(
            IntPtr name,
            IntPtr nick,
            IntPtr blurb,
            int minimum,
            int maximum,
            int defaultValue,
            uint flags
        );

        [DllImport("gobject-2.0")]
        static extern IntPtr g_param_spec_ref_sink(IntPtr pspec);

        [DllImport("gobject-2.0")]
        static extern void g_param_spec_unref(IntPtr pspec);

        [DllImport("gobject-2.0")]
        static extern void g_signal_emit_by_name(IntPtr instance, IntPtr signal, IntPtr argument);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static (IntPtr, WeakReference) CreateReferenced(int[] count, bool dispose)
        {
            // (unmanaged code has a reference)
            var obj = new Object();
            // (a delegate with a target that only the handler references)
            var target = new object();
            obj.NotifySignal += (_, _) => count[0] += target is null ? 0 : 1;
            var handle = obj.UnsafeHandle;
            g_object_ref(handle);
            if (dispose)
            {
                obj.Dispose();
            }
            return (handle, new(target));
        }

        [Test]
        public void TestHandlerStaysWhileReferenced([Values] bool dispose)
        {
            // (also after Dispose(), e.g. `using var button = ...`)
            var count = new int[1];
            var (handle, target) = CreateReferenced(count, dispose);
            Collect();
            EmitNotify(handle);
            Assert.That(count[0], Is.EqualTo(1));
            // (and is released with the object)
            g_object_unref(handle);
            Collect();
            Assert.That(target.IsAlive, Is.False);
        }

        [Test]
        public void TestHandlerOfReplacedProxy()
        {
            var count = new int[1];
            IntPtr handle;
            Object obj;
            using (FinalizerBlocker.Block())
            {
                var proxy = CreateWithHandler(HandlerKind.Unrelated, count);
                handle = GetHandle(proxy);
                GC.Collect();
                Assert.That(proxy.IsAlive, Is.False);
                // (collected, but not finalized: the handler works)
                EmitNotify(handle);
                Assert.That(count[0], Is.EqualTo(1));
                obj = Object.GetInstance(handle, Transfer.None)!;
            }
            // (finalized: also, as the object is in use)
            Collect();
            EmitNotify(handle);
            Assert.That(count[0], Is.EqualTo(2));
            obj.Dispose();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static IntPtr GetHandle(WeakReference proxy) => ((Object)proxy.Target!).UnsafeHandle;

        [Test]
        public void TestDisposeInHandler()
        {
            var obj = new Object();
            var handle = obj.UnsafeHandle;
            g_object_ref(handle);
            var calls = "";
            obj.NotifySignal += (_, _) =>
            {
                calls += "a";
                obj.Dispose();
                Collect();
            };
            obj.NotifySignal += (_, _) => calls += "b";
            EmitNotify(handle);
            Assert.That(calls, Is.EqualTo("ab"));
            g_object_unref(handle);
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

        [GType]
        partial class DisposeOverride : Object
        {
            public static int Disposed;
            public static int DisposedWithoutField;

            object? field;

            public void SetField() => field = new();

            protected override void DoDispose()
            {
                Disposed++;
                base.DoDispose();
            }

            protected override void Dispose(bool disposing)
            {
                if (field is null)
                {
                    DisposedWithoutField++;
                }
                base.Dispose(disposing);
            }
        }

        [GType]
        sealed partial class DisposeOverrideOfParent : DisposeOverride { }

        [DllImport("gobject-2.0")]
        static extern void g_object_weak_ref(
            IntPtr obj,
            delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void> notify,
            IntPtr data
        );

        static int freed;

        // (called after dispose, if that left no other reference)
        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        static void OnFreed(IntPtr data, IntPtr obj) => freed++;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void CreateDisposeOverride(bool ofParent, bool dispose)
        {
            var obj = ofParent ? new DisposeOverrideOfParent() : new DisposeOverride();
            obj.SetField();
            g_object_weak_ref(obj.UnsafeHandle, &OnFreed, IntPtr.Zero);
            if (dispose)
            {
                obj.Dispose();
            }
            GC.KeepAlive(obj);
        }

        [Test]
        public void TestDisposeOverrideIsFreed([Values] bool ofParent, [Values] bool dispose)
        {
            DisposeOverride.Disposed = 0;
            DisposeOverride.DisposedWithoutField = 0;
            freed = 0;
            CreateDisposeOverride(ofParent, dispose);
            for (var i = 0; i < 5; i++)
            {
                Collect();
            }
            Assert.That(DisposeOverride.Disposed, Is.EqualTo(1));
            // (not for the C# object that DoDispose() was called for)
            Assert.That(DisposeOverride.DisposedWithoutField, Is.Zero);
            Assert.That(freed, Is.EqualTo(1));
        }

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
