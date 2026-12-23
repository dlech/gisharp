// SPDX-License-Identifier: MIT

using System;
using System.Runtime.CompilerServices;
using System.Threading;
using GISharp.Runtime;
using NUnit.Framework;
using Object = GISharp.Lib.GObject.Object;

namespace GISharp.Test.GObject
{
    // (the finalizer calls Dispose(false) while the object is still usable,
    // but what it refers to, as the object of its class, may be finalized)
    public partial class FinalizerPropertyTests
    {
        [GType]
        sealed partial class UsesPropertiesInDispose : Object
        {
            public static int Finalized,
                Failed;
            public static Exception? Exception;

            [GProperty]
            public partial int MaxValue { get; set; }

            protected override void Dispose(bool disposing)
            {
                // (a limit, to fail and not to go on for ever, if each makes a
                // new C# object, which is finalized too)
                if (!disposing && Interlocked.Increment(ref Finalized) <= 1000)
                {
                    try
                    {
                        MaxValue++; // (calls Notify())
                        Notify("max-value");
                        // (of this object, not of a new C# object for it,
                        // which would be finalized next)
                        Assert.That(GetProperty("max-value"), Is.EqualTo(8));
                        SetProperty("max-value", 9);
                        Assert.That(MaxValue, Is.EqualTo(9));
                    }
                    catch (Exception ex)
                    {
                        Interlocked.Increment(ref Failed);
                        Exception = ex;
                    }
                }
                base.Dispose(disposing);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void Create()
        {
            for (var i = 0; i < 100; i++)
            {
                _ = new UsesPropertiesInDispose { MaxValue = 7 };
            }
        }

        [Test]
        public void TestPropertiesInFinalizer()
        {
            Create();
            for (var i = 0; i < 10; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
            // (at most: the garbage collector may still have one)
            Assert.That(UsesPropertiesInDispose.Finalized, Is.InRange(50, 100));
            Assert.That(
                UsesPropertiesInDispose.Failed,
                Is.Zero,
                UsesPropertiesInDispose.Exception?.ToString()
            );
        }

        [Test]
        public void TestDisposed()
        {
            var obj = new UsesPropertiesInDispose();
            obj.Dispose();
            Assert.Throws<ObjectDisposedException>(() => obj.Notify("nope"));
            Assert.Throws<ObjectDisposedException>(() => obj.GetProperty("max-value"));
        }
    }
}
