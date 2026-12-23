// SPDX-License-Identifier: MIT
// Copyright (c) 2019-2021 David Lechner <david@lechnology.com>

using System;
using System.Reflection;
using System.Runtime.InteropServices;
using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.GObject
{
    public class BoxedTests
    {
        [Test]
        public void TestCopyWhileAnExceptionIsPending()
        {
            // (as in a callback, after another callback of the same call threw)
            using var boxed = new Boxed<object>(new object());
            var type = Boxed.GetManagedGType(typeof(Boxed<object>));
            GMarshal.PushUnhandledException(new InvalidOperationException("pending"));
            try
            {
                Assert.That(type.Fundamental, Is.EqualTo(GType.Boxed));
            }
            finally
            {
                Assert.That(
                    () => GMarshal.PopUnhandledException(),
                    Throws.InnerException.TypeOf<InvalidOperationException>()
                );
            }
        }

        [Test]
        public void TestBoxingManagedType()
        {
            var expected = new object();
            using (var b = new Boxed<object>(expected))
            {
                Assert.That(b.Value, Is.EqualTo(expected));
            }
            using (var b = new Boxed<object?>(null))
            {
                Assert.That(b.Value, Is.Null);
            }
        }

        [DllImport("gobject-2.0")]
        static extern GType g_pointer_type_register_static(IntPtr name);

        static IntPtr BoxedCopy(GType type, IntPtr handle) =>
            (IntPtr)
                typeof(Boxed)
                    .GetMethod("BoxedCopy", BindingFlags.NonPublic | BindingFlags.Static)!
                    .Invoke(null, [type, handle])!;

        static void BoxedFree(GType type, IntPtr handle) =>
            typeof(Boxed)
                .GetMethod("BoxedFree", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, [type, handle]);

        [Test]
        public void TestCopyAndFreeOfPointerType()
        {
            // (a pointer type, which some GIRs call an opaque record, e.g.
            // GdkToplevelSize, is not copied nor freed: g_boxed_copy() would
            // fail with a critical and return NULL)
            var type = g_pointer_type_register_static(
                Marshal.StringToCoTaskMemUTF8("GISharpTestPointerType")
            );
            var handle = (IntPtr)0x1234;
            Assert.That(BoxedCopy(type, handle), Is.EqualTo(handle));
            BoxedFree(type, handle);
            // (no critical, of g_boxed_free() of a type that is not boxed)
            Assert.That(() => GMarshal.PopUnhandledException(), Throws.Nothing);
        }

#if false
        [Test]
        public void TestGType()
        {
            var gtype = typeof(Boxed).ToGType();
            Assert.That<string?>(gtype.Name, Is.EqualTo("GBoxed"));

            gtype = typeof(Boxed<object>).ToGType();
            Assert.That<string?>(gtype.Name, Is.EqualTo("GISharp-Lib-GObject-Boxed--of--1System-Object"));
        }
#endif
    }
}
