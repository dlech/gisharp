// SPDX-License-Identifier: MIT

using System;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using GISharp.Lib.Gdk;
using GISharp.Lib.GLib;
using GISharp.Lib.GObject;
using GISharp.Lib.Gtk;
using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.Gtk
{
    // Once GTK is initialized, finalized wrappers must release their data on
    // the thread that runs the default main context, never the .NET finalizer
    // thread (GTK is not thread-safe), even when no thread owns the context
    // (as here: no main loop is running).
    public unsafe class FinalizerTests
    {
        [SetUp]
        public void SetUp()
        {
            GtkDisplay.InitOrIgnore();
            Assume.That(Initialize.IsInitialized, Is.True);
            // nothing queued by earlier tests
            RunDefaultMainContext();
        }

        static void RunDefaultMainContext()
        {
            while (MainContext.Default.Iteration(false)) { }
        }

        static void CollectAndWaitForFinalizers()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static (IntPtr, WeakReference) CreateUnrootedLabel()
        {
            var label = new Label("x");
            return (label.UnsafeHandle, new WeakReference(label));
        }

        [Test]
        public void TestObjectIsReleasedByMainContext()
        {
            var location = (IntPtr*)NativeMemory.Alloc((nuint)sizeof(IntPtr));
            try
            {
                var (handle, proxy) = CreateUnrootedLabel();
                *location = handle;
                g_object_add_weak_pointer(handle, location);

                CollectAndWaitForFinalizers();
                Assert.That(proxy.IsAlive, Is.False);
                // the finalizer thread didn't release it...
                Assert.That(*location, Is.EqualTo(handle));

                // ...this thread does, when it runs the default main context
                RunDefaultMainContext();
                Assert.That(*location, Is.EqualTo(IntPtr.Zero));
            }
            finally
            {
                RunDefaultMainContext();
                if (*location != IntPtr.Zero)
                {
                    g_object_remove_weak_pointer(*location, location);
                }
                NativeMemory.Free(location);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference CreateUnrootedContentFormats(IntPtr handle)
        {
            // (owns a reference)
            return new WeakReference(new ContentFormats(handle, Transfer.None));
        }

        [Test]
        public void TestBoxedIsReleasedByMainContext()
        {
            // not thread-safe (its reference count isn't atomic), and GTK
            // shares them (e.g. the formats of a clipboard)
            var handle = gdk_content_formats_new(null, 0);
            try
            {
                var proxy = CreateUnrootedContentFormats(handle);
                Assume.That(*(uint*)handle, Is.EqualTo(2)); // (ref_count)

                CollectAndWaitForFinalizers();
                Assert.That(proxy.IsAlive, Is.False);
                Assert.That(*(uint*)handle, Is.EqualTo(2));

                RunDefaultMainContext();
                Assert.That(*(uint*)handle, Is.EqualTo(1));
            }
            finally
            {
                RunDefaultMainContext();
                gdk_content_formats_unref(handle);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static (IntPtr, WeakReference) CreateUnrootedOwnedValueOfLabel()
        {
            var label = new Label("x");
            var value = new Value(label.GetGType(), label);
            try
            {
                var owned = new OwnedValue(value);
                return (label.UnsafeHandle, new WeakReference(owned));
            }
            finally
            {
                value.Unset();
                label.Dispose();
            }
        }

        [Test]
        public void TestOwnedValueIsReleasedByMainContext()
        {
            var location = (IntPtr*)NativeMemory.Alloc((nuint)sizeof(IntPtr));
            try
            {
                // the owned value holds the last reference
                var (handle, owned) = CreateUnrootedOwnedValueOfLabel();
                *location = handle;
                g_object_add_weak_pointer(handle, location);

                CollectAndWaitForFinalizers();
                Assert.That(owned.IsAlive, Is.False);
                Assert.That(*location, Is.EqualTo(handle));

                RunDefaultMainContext();
                Assert.That(*location, Is.EqualTo(IntPtr.Zero));
            }
            finally
            {
                RunDefaultMainContext();
                if (*location != IntPtr.Zero)
                {
                    g_object_remove_weak_pointer(*location, location);
                }
                NativeMemory.Free(location);
            }
        }

        [Test]
        public void TestFinalizerDoesNotHideExceptionsOfOtherCallbacks()
        {
            // No other finalizer may attach the idle source before this one:
            // no garbage collection (which finds objects to finalize) until
            // it is attached, and none waiting to be finalized.
            Assume.That(GC.TryStartNoGCRegion(16_000_000), Is.True);
            try
            {
                GC.WaitForPendingFinalizers();
                RunDefaultMainContext();

                // dispatched by the same iteration (same priority), before
                // the finalizer
                Idle.Add(
                    () => throw new InvalidOperationException("test"),
                    GISharp.Lib.GLib.Priority.DefaultIdle
                );
            }
            finally
            {
                if (GCSettings.LatencyMode == GCLatencyMode.NoGCRegion)
                {
                    GC.EndNoGCRegion();
                }
                else
                {
                    Assert.Inconclusive("a garbage collection happened");
                }
            }
            var (_, proxy) = CreateUnrootedLabel();
            CollectAndWaitForFinalizers();
            Assume.That(proxy.IsAlive, Is.False);

            try
            {
                // (GTK's own sources may come first)
                Assert.That(
                    RunDefaultMainContext,
                    Throws
                        .TypeOf<UnhandledException>()
                        .With.InnerException.TypeOf<InvalidOperationException>()
                );
            }
            finally
            {
                RunDefaultMainContext();
            }
        }

        sealed class ThrowingOpaque : Opaque
        {
            public ThrowingOpaque()
                : base((IntPtr)1) { }

            protected override void Dispose(bool disposing)
            {
                base.Dispose(disposing);
                throw new InvalidOperationException("finalizer");
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference CreateUnrootedThrowingOpaque()
        {
            return new WeakReference(new ThrowingOpaque());
        }

        [Test]
        public void TestFinalizerExceptionIsReported()
        {
            // (other finalizers may report exceptions too)
            var reported = new System.Collections.Generic.List<Exception>();
            Action<Exception> handler = reported.Add;
            GMarshal.UnhandledFinalizerException += handler;
            var location = (IntPtr*)NativeMemory.Alloc((nuint)sizeof(IntPtr));
            try
            {
                var proxy = CreateUnrootedThrowingOpaque();
                CollectAndWaitForFinalizers();
                Assume.That(proxy.IsAlive, Is.False);

                // queued after it
                var (handle, label) = CreateUnrootedLabel();
                *location = handle;
                g_object_add_weak_pointer(handle, location);
                CollectAndWaitForFinalizers();
                Assume.That(label.IsAlive, Is.False);

                // (doesn't end the process or throw here)
                RunDefaultMainContext();
                Assert.That(
                    reported,
                    Has.Some.TypeOf<InvalidOperationException>().With.Message.EqualTo("finalizer")
                );
                // the rest of the queue was still released
                Assert.That(*location, Is.EqualTo(IntPtr.Zero));
            }
            finally
            {
                GMarshal.UnhandledFinalizerException -= handler;
                RunDefaultMainContext();
                if (*location != IntPtr.Zero)
                {
                    g_object_remove_weak_pointer(*location, location);
                }
                NativeMemory.Free(location);
            }
        }

        [DllImport("gobject-2.0")]
        static extern void g_object_add_weak_pointer(IntPtr @object, IntPtr* weakPointerLocation);

        [DllImport("gobject-2.0")]
        static extern void g_object_remove_weak_pointer(
            IntPtr @object,
            IntPtr* weakPointerLocation
        );

        [DllImport("gtk-4")]
        static extern IntPtr gdk_content_formats_new(IntPtr* mimeTypes, uint nMimeTypes);

        [DllImport("gtk-4")]
        static extern void gdk_content_formats_unref(IntPtr formats);
    }
}
