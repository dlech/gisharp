// SPDX-License-Identifier: MIT
// Copyright (c) 2021 David Lechner <david@lechnology.com>

using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.Runtime
{
    public unsafe class GMarshalTests
    {
        [DllImport("glib-2.0", CallingConvention = CallingConvention.Cdecl)]
        private static extern void g_main_context_invoke(
            void* context,
            delegate* unmanaged[Cdecl]<void*, GISharp.Runtime.Boolean> function,
            void* data
        );

        [TestCase(null)]
        [TestCase("")]
        [TestCase("ascii")]
        [TestCase("\u00e9\u4e2d\U0001F600")]
        public void TestStringToUtf8PtrRoundTrip(string? str)
        {
            var ptr = GMarshal.StringToUtf8Ptr(str);
            Assert.That(ptr == IntPtr.Zero, Is.EqualTo(str is null));
            if (str is not null)
            {
                // null-terminated UTF-8
                var bytes = System.Text.Encoding.UTF8.GetBytes(str);
                var native = new ReadOnlySpan<byte>((void*)ptr, bytes.Length + 1);
                Assert.That(native[..^1].SequenceEqual(bytes), Is.True);
                Assert.That(native[^1], Is.Zero);
            }
            // frees ptr
            Assert.That(GMarshal.PtrToStringUTF8AndFree(ptr), Is.EqualTo(str));
        }

        [Test]
        public void TestUnhandledException()
        {
            g_main_context_invoke(null, &Callback, null);

            Assert.That(
                () => GMarshal.PopUnhandledException(),
                Throws.TypeOf<UnhandledException>(),
                "should raise exception from unmanaged callback"
            );

            // should have cleared exception
            GMarshal.PopUnhandledException();
        }

        [SetUp]
        public void ClearUnhandledExceptions()
        {
            // don't see exceptions left over from other tests on this thread
            try
            {
                GMarshal.PopUnhandledException();
            }
            catch (UnhandledException) { }
        }

        [Test]
        public void TestMultipleUnhandledExceptions()
        {
            var first = new InvalidOperationException("first");
            var second = new InvalidOperationException("second");
            GMarshal.PushUnhandledException(first);
            GMarshal.PushUnhandledException(second);

            var ex = Assert.Throws<UnhandledException>(() => GMarshal.PopUnhandledException())!;
            Assert.That(ex.InnerException, Is.TypeOf<AggregateException>());
            Assert.That(
                ((AggregateException)ex.InnerException!).InnerExceptions,
                Is.EqualTo(new[] { first, second })
            );
        }

        // what a callback leaves that doesn't catch the exception of a call
        static UnhandledException NewNested(Exception ex)
        {
            GMarshal.PushUnhandledException(ex);
            return Assert.Throws<UnhandledException>(ThrowNested)!;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void ThrowNested() => GMarshal.PopUnhandledException();

        [Test]
        public void TestExceptionOfNestedCall()
        {
            // not wrapped again, with the stack trace of the nested call
            var original = new InvalidOperationException("test");
            var nested = NewNested(original);
            GMarshal.PushUnhandledException(nested);
            var ex = Assert.Throws<UnhandledException>(() => GMarshal.PopUnhandledException())!;
            Assert.That(ex.InnerException, Is.SameAs(original));
            Assert.That(ex.StackTrace, Does.Contain(nameof(ThrowNested)));
        }

        [Test]
        public void TestMultipleExceptionsOfNestedCalls()
        {
            // the original ones, whether a callback or a call in it threw
            var first = new InvalidOperationException("first");
            var second = new InvalidOperationException("second");
            var nested = NewNested(first);
            GMarshal.PushUnhandledException(nested);
            GMarshal.PushUnhandledException(second);
            var ex = Assert.Throws<UnhandledException>(() => GMarshal.PopUnhandledException())!;
            Assert.That(
                ((AggregateException)ex.InnerException!).InnerExceptions,
                Is.EqualTo(new[] { first, second })
            );
        }

        [Test]
        public void TestUnhandledExceptionInFinalizer()
        {
            var thrown = new InvalidOperationException("test");
            Exception? reported = null;
            // real finalizers could report other exceptions at the same time
            void handler(Exception ex)
            {
                if (ReferenceEquals(ex, thrown))
                {
                    reported = ex;
                }
            }

            GMarshal.UnhandledFinalizerException += handler;
            try
            {
                GMarshal.PushUnhandledException(thrown);
                // disposing == false (finalizer): reported instead of thrown
                Assert.That(() => GMarshal.PopUnhandledException(false), Throws.Nothing);
                Assert.That(reported, Is.SameAs(thrown));
                // and cleared
                Assert.That(() => GMarshal.PopUnhandledException(), Throws.Nothing);

                // disposing == true: thrown as usual
                GMarshal.PushUnhandledException(thrown);
                Assert.That(
                    () => GMarshal.PopUnhandledException(true),
                    Throws.TypeOf<UnhandledException>()
                );
            }
            finally
            {
                GMarshal.UnhandledFinalizerException -= handler;
            }
        }

        [DllImport("glib-2.0", CallingConvention = CallingConvention.Cdecl)]
        private static extern void g_free(IntPtr mem);

        private static void NotUnmanagedCallable(IntPtr data) { }

        [Test]
        public void TestGetUnmanagedFunctionPointer()
        {
            var flags = BindingFlags.Static | BindingFlags.NonPublic;

            // a P/Invoke's function pointer is a managed entry point
            var gFree = typeof(GMarshalTests).GetMethod(nameof(g_free), flags)!;
            Assert.That(
                () => GMarshal.GetUnmanagedFunctionPointer(gFree),
                Throws.ArgumentException
            );

            // [UnmanagedCallersOnly]: the method itself
            var callback = typeof(GMarshalTests).GetMethod(nameof(Callback), flags)!;
            Assert.That(
                GMarshal.GetUnmanagedFunctionPointer(callback),
                Is.EqualTo(callback.MethodHandle.GetFunctionPointer())
            );

            // anything else can't be called from unmanaged code
            var other = typeof(GMarshalTests).GetMethod(nameof(NotUnmanagedCallable), flags)!;
            Assert.That(
                () => GMarshal.GetUnmanagedFunctionPointer(other),
                Throws.ArgumentException
            );
        }

        // (of a delegate type without a Managed{X} method in a type that it
        // is nested in, so only by its registration)
        public delegate void RegisteredSignalHandler();

        [Test]
        public void TestSignalCallback()
        {
            RegisteredSignalHandler handler = () => { };
            Assert.That(
                () => handler.GetCClosureUnmanagedFunctionPointer(),
                Throws.ArgumentException.With.Message.Contains(
                    "The signal handler delegate type 'GISharp.Test.Runtime.GMarshalTests+RegisteredSignalHandler' has no registered callback: call GMarshal.AddSignalCallback(typeof(RegisteredSignalHandler), (System.IntPtr)(delegate* unmanaged[Cdecl]<...>)&ManagedRegisteredSignalHandler)"
                )
            );
            var callback = (IntPtr)
                (delegate* unmanaged[Cdecl]<void*, GISharp.Runtime.Boolean>)&Callback;
            GMarshal.AddSignalCallback(typeof(RegisteredSignalHandler), callback);
            Assert.That(handler.GetCClosureUnmanagedFunctionPointer(), Is.EqualTo(callback));
            // (again, of the same callback; not of another)
            GMarshal.AddSignalCallback(typeof(RegisteredSignalHandler), callback);
            Assert.That(
                () => GMarshal.AddSignalCallback(typeof(RegisteredSignalHandler), callback + 1),
                Throws.ArgumentException.With.Message.Contains(
                    "already has another registered callback"
                )
            );
            Assert.That(handler.GetCClosureUnmanagedFunctionPointer(), Is.EqualTo(callback));

            Assert.That(
                () => GMarshal.AddSignalCallback(typeof(string), callback),
                Throws.ArgumentException
            );
            Assert.That(
                () => GMarshal.AddSignalCallback(typeof(RegisteredSignalHandler), IntPtr.Zero),
                Throws.ArgumentNullException
            );
        }

        [Test]
        public void TestElementFunctions()
        {
            // (registered by the type, Filename's by its parent, ByteString)
            Assert.That(
                GMarshal.TryGetElementFunctions(typeof(Filename), out var copy, out var free),
                Is.True
            );
            Assert.That(
                GMarshal.TryGetElementFunctions(typeof(ByteString), out var copy2, out var free2)
            );
            Assert.That((IntPtr)copy, Is.EqualTo((IntPtr)copy2).And.Not.EqualTo(IntPtr.Zero));
            Assert.That((IntPtr)free, Is.EqualTo((IntPtr)free2).And.Not.EqualTo(IntPtr.Zero));
            Assert.That(GMarshal.TryGetElementFunctions(typeof(Utf8), out _, out _), Is.True);
            Assert.That(GMarshal.TryGetElementFunctions(typeof(OpaqueInt), out _, out _), Is.True);

            Assert.That(
                GMarshal.TryGetElementFunctions(typeof(GMarshalTests), out copy, out free),
                Is.False
            );
            Assert.That((IntPtr)copy, Is.EqualTo(IntPtr.Zero));
            Assert.That((IntPtr)free, Is.EqualTo(IntPtr.Zero));
        }

        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        private static GISharp.Runtime.Boolean Callback(void* data)
        {
            try
            {
                throw new InvalidOperationException("test");
            }
            catch (Exception ex)
            {
                GMarshal.PushUnhandledException(ex);
                return GISharp.Runtime.Boolean.False;
            }
        }

        [Test]
        public void TestNewStringsDoNotPopUnhandledException()
        {
            // e.g. a callback that returns a new string after an exception
            // that is to be thrown when the unmanaged call returns
            var ex = new InvalidOperationException("pending");
            GMarshal.PushUnhandledException(ex);
            using var utf8 = new Utf8("utf8");
            using var filename = new Filename("filename");
            Assert.That(
                () => GMarshal.PopUnhandledException(),
                Throws.TypeOf<UnhandledException>().With.InnerException.SameAs(ex)
            );
        }

        [Test]
        public void TestNewUtf8NotUtf16()
        {
            // (not a disposed Utf8)
            Assert.That(() => new Utf8("bad\uD800"), Throws.ArgumentException);
        }

        [Test]
        public void TestNewStringsNull()
        {
            Assert.That(() => new Utf8((string)null!), Throws.ArgumentNullException);
            // (not a crash)
            Assert.That(() => new Filename((string)null!), Throws.ArgumentNullException);
            // the conversions too
            Assert.That(
                () => ((string)null!).ToUtf8(),
                Throws.ArgumentNullException.With.Property("ParamName").EqualTo("str")
            );
            Assert.That(
                () => (Utf8)(string)null!,
                Throws.ArgumentNullException.With.Property("ParamName").EqualTo("str")
            );
            Assert.That(
                () =>
                {
                    Filename f = (string)null!;
                },
                Throws.ArgumentNullException.With.Property("ParamName").EqualTo("str")
            );
        }
    }
}
