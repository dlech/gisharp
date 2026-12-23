// SPDX-License-Identifier: MIT
// Copyright (c) 2016-2020 David Lechner <david@lechnology.com>

using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using GISharp.Lib.GLib;
using GISharp.Lib.GObject;
using GISharp.Runtime;
using NUnit.Framework;
using static GISharp.TestHelpers;
using Object = GISharp.Lib.GObject.Object;
using Transfer = GISharp.Runtime.Transfer;

namespace GISharp.Test.GObject
{
    public class InterfaceTests
    {
        [Test]
        public void TestUnmanagedTypeRegistration()
        {
            Assert.That(() => typeof(INetworkMonitor).ToGType(), Throws.Nothing);
        }

        [Test]
        public void TestVirtualMethod()
        {
            using var obj = TestNetworkMonitor.New();
            Assume.That(obj.CanReachCallCount, Is.EqualTo(0));
            obj.CanReach(IntPtr.Zero);
            Assert.That(obj.CanReachCallCount, Is.EqualTo(1));
        }

        [Test]
        public void TestAsyncVirtualMethod()
        {
            RunAsyncTest(async () =>
            {
                using var obj = TestNetworkMonitor.New();
                var result = await obj.CanReachAsync(IntPtr.Zero);
                Assert.That(result, Is.True);
            });
        }

        [Test]
        public void TestAsyncVirtualMethodReleasesTask()
        {
            // (the GTask of each call, which refs the monitor, is released)
            RunAsyncTest(
                async () =>
                {
                    using var obj = TestNetworkMonitor.New();
                    var before = RefCount(obj);
                    for (var i = 0; i < 3; i++)
                    {
                        await obj.CanReachAsync(IntPtr.Zero);
                    }
                    // (the last one, after its callback has run: the continuation
                    // that returns its result releases it on another thread)
                    for (var i = 0; i < 500 && RefCount(obj) != before; i++)
                    {
                        await Task.Delay(10);
                    }
                    Assert.That(RefCount(obj), Is.EqualTo(before));
                },
                timeout: 10000
            );
        }

        [Test]
        public void TestAsyncVirtualMethodFaulted()
        {
            // (a task that faults, or is cancelled, or a method that throws,
            // completes the call with a GError: a copy of that of an
            // Error.Exception, else G_IO_ERROR_FAILED, or
            // G_IO_ERROR_CANCELLED; and releases the GTask)
            RunAsyncTest(
                async () =>
                {
                    using var obj = TestNetworkMonitor.New();
                    var ioError = Quark.FromString("g-io-error-quark");
                    var before = RefCount(obj);

                    obj.CanReachAsyncResult = Task.FromException<bool>(
                        new InvalidOperationException("no route")
                    );
                    Assert.That(await Error(obj), Is.EqualTo((ioError, 0, "no route")));

                    obj.CanReachAsyncResult = Task.FromCanceled<bool>(
                        new System.Threading.CancellationToken(true)
                    );
                    var (domain, code, _) = await Error(obj);
                    Assert.That((domain, code), Is.EqualTo((ioError, 19)));

                    var probe = Quark.FromString("gisharp-test-probe");
                    obj.CanReachAsyncResult = Task.FromException<bool>(
                        new Error.Exception(new Error(probe, 42, "probe message"))
                    );
                    Assert.That(await Error(obj), Is.EqualTo((probe, 42, "probe message")));

                    obj.CanReachAsyncResult = null;
                    obj.CanReachAsyncThrows = new InvalidOperationException("thrown");
                    Assert.That(await Error(obj), Is.EqualTo((ioError, 0, "thrown")));

                    for (var i = 0; i < 500 && RefCount(obj) != before; i++)
                    {
                        await Task.Delay(10);
                    }
                    Assert.That(RefCount(obj), Is.EqualTo(before));
                },
                timeout: 10000
            );
        }

        // (GObject's ref_count, after its GTypeInstance)
        static int RefCount(Object obj) =>
            System.Runtime.InteropServices.Marshal.ReadInt32(obj.UnsafeHandle, IntPtr.Size);

        // (the GError of the call, which awaits it on the main context, as
        // its callback runs)
        static async Task<(Quark, int, string)> Error(TestNetworkMonitor obj)
        {
            try
            {
                await obj.CanReachAsync(IntPtr.Zero);
            }
            catch (Error.Exception e)
            {
                return (e.Error.Domain, e.Error.Code, e.Error.Message);
            }
            Assert.Fail("no GError");
            return default;
        }

        [DllImport("gio-2.0", CallingConvention = CallingConvention.Cdecl)]
        static extern int g_async_result_is_tagged(IntPtr res, IntPtr sourceTag);

        [Test]
        public void TestIsTaggedReturnsGboolean()
        {
            // (a gboolean, of the whole pointer: true of a tag whose low 32
            // bits are 0)
            using var res = TestAsyncResult.New();
            Assert.That(
                g_async_result_is_tagged(res.UnsafeHandle, TestAsyncResult.Tag),
                Is.Not.Zero
            );
            Assert.That(g_async_result_is_tagged(res.UnsafeHandle, new IntPtr(1)), Is.Zero);
        }

        [Test]
        public void TestProperty()
        {
            using var obj = TestNetworkMonitor.New();
            var value = obj.GetProperty("connectivity");
            Assert.That(value, Is.EqualTo(NetworkConnectivity.Local));
        }

        [Test]
        public void TestPropertyImplementingPlainAndGInterface()
        {
            // Connectivity implements the GObject one, which GLib requires an
            // implementation of, and the plain one's explicit implementation
            // gets it
            using var obj = TestPlainAndGInterface.New();
            Assert.That(obj.GetProperty("connectivity"), Is.EqualTo(NetworkConnectivity.Portal));
        }

        [Test]
        public void TestGPropertyImplementingPlainInterface()
        {
            // a GObject property of the class, not an override
            using var obj = TestGPropertyOfPlainInterface.New();
            Assert.That(obj.GetProperty("value"), Is.EqualTo(5));
        }

        [Test]
        public void TestPropertyOfTwoClasses()
        {
            // both share the GNetworkMonitor property spec
            using var obj = TestNetworkMonitor.New();
            using var obj2 = TestNetworkMonitor2.New();
            Assert.That(obj.GetProperty("connectivity"), Is.EqualTo(NetworkConnectivity.Local));
            Assert.That(obj2.GetProperty("connectivity"), Is.EqualTo(NetworkConnectivity.Full));
        }

        [Test]
        public void TestSignal()
        {
            using var obj = TestNetworkMonitor.New();
            var callbackCount = 0;
            obj.NetworkChanged += available => callbackCount++;

            var id = Signal.Lookup<TestNetworkMonitor>("network-changed");
            Assume.That(id, Is.Not.EqualTo(0));
            obj.Emit(id, Quark.Zero, true);

            Assert.That(callbackCount, Is.EqualTo(1));
        }
    }

    interface ITestConnectivity
    {
        NetworkConnectivity Connectivity { get; }
    }

    // the plain interface first
    [GType]
    sealed partial class TestPlainAndGInterface : Object, ITestConnectivity, INetworkMonitor
    {
        public event Action<bool>? NetworkChanged;

        bool INetworkMonitor.DoCanReach(IntPtr connectable, IntPtr cancellable) => false;

        Task<bool> INetworkMonitor.DoCanReachAsync(IntPtr connectable, IntPtr cancellable) =>
            Task.FromResult(true);

        void INetworkMonitor.DoNetworkChanged(bool available) => NetworkChanged?.Invoke(available);

        public NetworkConnectivity Connectivity => NetworkConnectivity.Portal;

        NetworkConnectivity ITestConnectivity.Connectivity => Connectivity;

        public bool NetworkAvailable => throw new InvalidOperationException();

        public bool NetworkMetered => throw new InvalidOperationException();

        void IInitable.DoInit(IntPtr cancellable) => throw new InvalidOperationException();

        public static TestPlainAndGInterface New() => CreateInstance<TestPlainAndGInterface>();
    }

    interface ITestValue
    {
        int Value { get; }
    }

    [GType]
    sealed partial class TestGPropertyOfPlainInterface : Object, ITestValue
    {
        [GProperty("value"), System.ComponentModel.DefaultValue(5)]
        public int Value { get; } = 5;

        int ITestValue.Value => Value;

        public static TestGPropertyOfPlainInterface New() =>
            CreateInstance<TestGPropertyOfPlainInterface>();
    }

    [GType]
    sealed partial class TestNetworkMonitor2 : Object, INetworkMonitor
    {
        public event Action<bool>? NetworkChanged;

        bool INetworkMonitor.DoCanReach(IntPtr connectable, IntPtr cancellable) => false;

        Task<bool> INetworkMonitor.DoCanReachAsync(IntPtr connectable, IntPtr cancellable) =>
            Task.FromResult(true);

        void INetworkMonitor.DoNetworkChanged(bool available) => NetworkChanged?.Invoke(available);

        public NetworkConnectivity Connectivity => NetworkConnectivity.Full;

        public bool NetworkAvailable => throw new InvalidOperationException();

        public bool NetworkMetered => throw new InvalidOperationException();

        void IInitable.DoInit(IntPtr cancellable) => throw new InvalidOperationException();

        public static TestNetworkMonitor2 New() => CreateInstance<TestNetworkMonitor2>();
    }

    [GType]
    sealed partial class TestNetworkMonitor : Object, INetworkMonitor
    {
        public int CanReachCallCount { get; private set; }

        #region INetworkMonitor implementation

        public event Action<bool>? NetworkChanged;

        bool INetworkMonitor.DoCanReach(IntPtr connectable, IntPtr cancellable)
        {
            CanReachCallCount++;

            return false;
        }

        public Task<bool>? CanReachAsyncResult { get; set; }

        public Exception? CanReachAsyncThrows { get; set; }

        Task<bool> INetworkMonitor.DoCanReachAsync(IntPtr connectable, IntPtr cancellable)
        {
            if (CanReachAsyncThrows is Exception e)
            {
                throw e;
            }
            return CanReachAsyncResult ?? Task.FromResult(true);
        }

        void INetworkMonitor.DoNetworkChanged(bool available)
        {
            NetworkChanged?.Invoke(available);
        }

        public NetworkConnectivity Connectivity => NetworkConnectivity.Local;

        public bool NetworkAvailable => throw new InvalidOperationException();

        public bool NetworkMetered => throw new InvalidOperationException();

        #endregion

        #region IInitable implementation

        void IInitable.DoInit(IntPtr cancellable) => throw new InvalidOperationException();

        #endregion

        public static TestNetworkMonitor New()
        {
            return CreateInstance<TestNetworkMonitor>();
        }
    }

    [GType]
    sealed partial class TestAsyncResult : Object, IAsyncResult
    {
        public static readonly IntPtr Tag = new(0x100000000);

        IntPtr IAsyncResult.GetUserData() => IntPtr.Zero;

        Object IAsyncResult.GetSourceObject() => this;

        bool IAsyncResult.IsTagged(IntPtr sourceTag) => sourceTag == Tag;

        public static TestAsyncResult New() => CreateInstance<TestAsyncResult>();
    }
}
