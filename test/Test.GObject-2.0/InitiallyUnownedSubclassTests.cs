// SPDX-License-Identifier: MIT

using System;
using System.Runtime.InteropServices;
using GISharp.Lib.GObject;
using GISharp.Runtime;
using NUnit.Framework;
using static System.Reflection.BindingFlags;
using Object = GISharp.Lib.GObject.Object;

namespace GISharp.Test.GObject
{
    // a GInitiallyUnowned of a class defined in C#: floating, as GObject
    // specifies, for C (g_object_new()); not for C#, which keeps it
    public unsafe partial class InitiallyUnownedSubclassTests
    {
        [GType]
        sealed partial class Unowned : InitiallyUnowned { }

        // (whose setter GLib calls in the parent's constructor, with the
        // default value, which attaches its C# object before the class
        // constructor does)
        [GType]
        sealed partial class UnownedWithConstruct : InitiallyUnowned
        {
            [GProperty(Construct = GPropertyConstruct.Yes)]
            public partial int Number { get; set; }
        }

        [DllImport("gobject-2.0")]
        static extern IntPtr g_object_new(GType type, IntPtr nul);

        [DllImport("gobject-2.0")]
        static extern bool g_object_is_floating(IntPtr obj);

        [DllImport("gobject-2.0")]
        static extern IntPtr g_object_ref_sink(IntPtr obj);

        [DllImport("gobject-2.0")]
        static extern void g_object_unref(IntPtr obj);

        static uint RefCount(Object obj) =>
            (uint)typeof(Object).GetProperty("RefCount", Instance | NonPublic)!.GetValue(obj)!;

        [Test]
        public void TestNewFromC()
        {
            var handle = g_object_new(typeof(Unowned).ToGType(), IntPtr.Zero);
            try
            {
                Assert.That(g_object_is_floating(handle), Is.True);
                var obj = Object.GetInstance<Unowned>(handle, Transfer.None)!;
                // (the floating reference, and the toggle reference of its
                // C# object, which keeps the C# object while C has one)
                Assert.That(RefCount(obj), Is.EqualTo(2));
                Assert.That(g_object_is_floating(handle), Is.True);
                // (as a container takes it)
                g_object_ref_sink(handle);
                Assert.That(g_object_is_floating(handle), Is.False);
                Assert.That(RefCount(obj), Is.EqualTo(2));
            }
            finally
            {
                g_object_unref(handle);
            }
        }

        [Test]
        public void TestNewFromCWithConstructProperty()
        {
            var handle = g_object_new(typeof(UnownedWithConstruct).ToGType(), IntPtr.Zero);
            try
            {
                Assert.That(g_object_is_floating(handle), Is.True);
                var obj = Object.GetInstance<UnownedWithConstruct>(handle, Transfer.None)!;
                Assert.That(RefCount(obj), Is.EqualTo(2));
            }
            finally
            {
                g_object_ref_sink(handle);
                g_object_unref(handle);
            }
        }

        [Test]
        public void TestNewWithConstructProperty()
        {
            using var obj = new UnownedWithConstruct();
            Assert.That(obj.IsFloating, Is.False);
            Assert.That(RefCount(obj), Is.EqualTo(1));
        }

        [Test]
        public void TestNewFromCReleased()
        {
            // (C sinks and releases it: the C# object keeps only its toggle
            // reference, which its Dispose releases)
            var handle = g_object_new(typeof(Unowned).ToGType(), IntPtr.Zero);
            var obj = Object.GetInstance<Unowned>(handle, Transfer.None)!;
            g_object_ref_sink(handle);
            g_object_unref(handle);
            Assert.That(RefCount(obj), Is.EqualTo(1));
            Assert.That(g_object_is_floating(handle), Is.False);
            obj.Dispose();
        }

        [Test]
        public void TestNew()
        {
            using var obj = new Unowned();
            Assert.That(obj.IsFloating, Is.False);
            Assert.That(RefCount(obj), Is.EqualTo(1));
        }

        [Test]
        public void TestCreateInstance()
        {
            using var obj = Object.CreateInstance<Unowned>();
            Assert.That(obj.IsFloating, Is.False);
            Assert.That(RefCount(obj), Is.EqualTo(1));
        }
    }
}
