// SPDX-License-Identifier: MIT
// Copyright (c) 2016-2020 David Lechner <david@lechnology.com>

using System;
using System.ComponentModel;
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
        public void TestProperty()
        {
            using var obj = TestNetworkMonitor.New();
            var value = obj.GetProperty("connectivity");
            Assert.That(value, Is.EqualTo(NetworkConnectivity.Local));
        }

        [Test]
        public void TestPropertyImplementingPlainAndGInterface()
        {
            // Connectivity implements properties of both: the GObject one
            // is the one that GLib requires an implementation of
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
    sealed class TestPlainAndGInterface : Object, ITestConnectivity, INetworkMonitor
    {
        public event Action<bool>? NetworkChanged;

        bool INetworkMonitor.DoCanReach(IntPtr connectable, IntPtr cancellable) => false;

        Task<bool> INetworkMonitor.DoCanReachAsync(IntPtr connectable, IntPtr cancellable) =>
            Task.FromResult(true);

        void INetworkMonitor.DoNetworkChanged(bool available) => NetworkChanged?.Invoke(available);

        [DefaultValue(NetworkConnectivity.Portal)]
        public NetworkConnectivity Connectivity => NetworkConnectivity.Portal;

        public bool NetworkAvailable => throw new InvalidOperationException();

        public bool NetworkMetered => throw new InvalidOperationException();

        void IInitable.DoInit(IntPtr cancellable) => throw new InvalidOperationException();

        public static TestPlainAndGInterface New() => CreateInstance<TestPlainAndGInterface>();

        public TestPlainAndGInterface(IntPtr handle, Transfer ownership)
            : base(handle, ownership) { }
    }

    interface ITestValue
    {
        int Value { get; }
    }

    [GType]
    sealed class TestGPropertyOfPlainInterface : Object, ITestValue
    {
        [GProperty("value")]
        public int Value => 5;

        public static TestGPropertyOfPlainInterface New() =>
            CreateInstance<TestGPropertyOfPlainInterface>();

        public TestGPropertyOfPlainInterface(IntPtr handle, Transfer ownership)
            : base(handle, ownership) { }
    }

    [GType]
    sealed class TestNetworkMonitor2 : Object, INetworkMonitor
    {
        public event Action<bool>? NetworkChanged;

        bool INetworkMonitor.DoCanReach(IntPtr connectable, IntPtr cancellable) => false;

        Task<bool> INetworkMonitor.DoCanReachAsync(IntPtr connectable, IntPtr cancellable) =>
            Task.FromResult(true);

        void INetworkMonitor.DoNetworkChanged(bool available) => NetworkChanged?.Invoke(available);

        [DefaultValue(NetworkConnectivity.Full)]
        public NetworkConnectivity Connectivity => NetworkConnectivity.Full;

        public bool NetworkAvailable => throw new InvalidOperationException();

        public bool NetworkMetered => throw new InvalidOperationException();

        void IInitable.DoInit(IntPtr cancellable) => throw new InvalidOperationException();

        public static TestNetworkMonitor2 New() => CreateInstance<TestNetworkMonitor2>();

        public TestNetworkMonitor2(IntPtr handle, Transfer ownership)
            : base(handle, ownership) { }
    }

    [GType]
    sealed class TestNetworkMonitor : Object, INetworkMonitor
    {
        public int CanReachCallCount { get; private set; }

        #region INetworkMonitor implementation

        public event Action<bool>? NetworkChanged;

        bool INetworkMonitor.DoCanReach(IntPtr connectable, IntPtr cancellable)
        {
            CanReachCallCount++;

            return false;
        }

        Task<bool> INetworkMonitor.DoCanReachAsync(IntPtr connectable, IntPtr cancellable)
        {
            return Task.FromResult(true);
        }

        void INetworkMonitor.DoNetworkChanged(bool available)
        {
            NetworkChanged?.Invoke(available);
        }

        [DefaultValue(NetworkConnectivity.Local)]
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

        [EditorBrowsable(EditorBrowsableState.Never)]
        public TestNetworkMonitor(IntPtr handle, Transfer ownership)
            : base(handle, ownership) { }
    }
}
