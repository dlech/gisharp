// SPDX-License-Identifier: MIT
// Copyright (c) 2016-2021 David Lechner <david@lechnology.com>

using System;
using GISharp.Lib.GObject;
using NUnit.Framework;

namespace GISharp.Test.GObject
{
    public class ClosureTests
    {
        [Test]
        public void TestNullCallback()
        {
            Assert.That(
                () => new Closure((Func<object?[], object?>)null!),
                Throws.ArgumentNullException
            );
        }

        [Test]
        public void TestInvoke()
        {
            var callbackInvoked = false;

            object? callback(object?[] arg)
            {
                Assert.That(arg.Length, Is.EqualTo(2));
                Assert.That(arg[0], Is.EqualTo(1));
                Assert.That(arg[1], Is.EqualTo("string"));
                callbackInvoked = true;

                return true;
            }

            using var closure = new Closure(callback);
            var ret = closure.Invoke<bool>(1, "string");

            Assert.That(callbackInvoked, Is.True);
            Assert.That(ret, Is.True);
        }

        [Test]
        public void TestFloating()
        {
            // a new closure is floating, as one of g_cclosure_new()
            using var closure = new Closure(_ => null);
            var handle = closure.UnsafeHandle;
            Assert.That(IsFloating(handle), Is.True);
            Assert.That(RefCount(handle), Is.EqualTo(2));
            // its first Take() is the floating reference, which the owner
            // (e.g. the caller of a virtual method that returns it) sinks
            var first = closure.Take();
            Assert.That(first, Is.EqualTo(handle));
            g_closure_ref(first);
            g_closure_sink(first);
            Assert.That(IsFloating(handle), Is.False);
            Assert.That(RefCount(handle), Is.EqualTo(2));
            // others are references of their own
            var second = closure.Take();
            Assert.That(RefCount(handle), Is.EqualTo(3));
            g_closure_unref(second);
            g_closure_unref(first);
            Assert.That(RefCount(handle), Is.EqualTo(1));
        }

        [Test]
        public void TestTakeAfterSink()
        {
            // (sunk by unmanaged code, e.g. g_signal_connect_closure(), before
            // the first Take(), which is then a reference of its own)
            using var closure = new Closure(_ => null);
            var handle = closure.UnsafeHandle;
            g_closure_ref(handle);
            g_closure_sink(handle);
            Assert.That(RefCount(handle), Is.EqualTo(2));
            var taken = closure.Take();
            Assert.That(RefCount(handle), Is.EqualTo(3));
            g_closure_unref(taken);
            g_closure_unref(handle);
            Assert.That(RefCount(handle), Is.EqualTo(1));
        }

        [Test]
        public void TestDisposeFloating()
        {
            // (the floating reference, which nothing took, is dropped, so the
            // closure and its callback are freed)
            var weak = NewAndDispose();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            Assert.That(weak.IsAlive, Is.False);
        }

        [System.Runtime.CompilerServices.MethodImpl(
            System.Runtime.CompilerServices.MethodImplOptions.NoInlining
        )]
        static WeakReference NewAndDispose()
        {
            var target = new object();
            var closure = new Closure(_ => target);
            closure.Dispose();
            return new WeakReference(target);
        }

        // ref_count:15 ... floating:1 (the first bits of a GClosure)
        static int RefCount(IntPtr handle) =>
            System.Runtime.InteropServices.Marshal.ReadInt32(handle) & 0x7FFF;

        static bool IsFloating(IntPtr handle) =>
            ((System.Runtime.InteropServices.Marshal.ReadInt32(handle) >> 28) & 1) != 0;

        [System.Runtime.InteropServices.DllImport("gobject-2.0")]
        static extern IntPtr g_closure_ref(IntPtr closure);

        [System.Runtime.InteropServices.DllImport("gobject-2.0")]
        static extern void g_closure_sink(IntPtr closure);

        [System.Runtime.InteropServices.DllImport("gobject-2.0")]
        static extern void g_closure_unref(IntPtr closure);

        [Test]
        public void TestInvokeThatThrows()
        {
            // (the exception of the callback is rethrown, as of a callback)
            using var closure = new Closure(_ => throw new InvalidOperationException("test"));
            Assert.That(
                () => closure.Invoke<bool>(),
                Throws.Exception.With.InnerException.TypeOf<InvalidOperationException>()
            );
        }

        [Test]
        public void TestInvokeWithNull()
        {
            // (the GType of null is not known)
            using var closure = new Closure(_ => true);
            Assert.That(() => closure.Invoke<bool>(1, null), Throws.ArgumentException);
        }

        [Test]
        public void TestInvokeReturningUtf8()
        {
            // the return value is converted to the requested string type
            using var closure = new Closure(_ => new GISharp.Runtime.Utf8("ret"));
            using var ret = closure.Invoke<GISharp.Runtime.Utf8>();
            Assert.That(ret.ToString(), Is.EqualTo("ret"));
            Assert.That(closure.Invoke<string>(), Is.EqualTo("ret"));
        }
    }
}
