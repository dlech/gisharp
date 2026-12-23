// SPDX-License-Identifier: MIT
// Copyright (c) 2021 David Lechner <david@lechnology.com>

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using GISharp.Lib.GObject;
using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.GObject
{
    public unsafe class CClosureTests
    {
        [Test]
        public void TestNew()
        {
            // (a delegate type of its own: its callback, registered)
            GMarshal.AddSignalCallback(
                typeof(TestHandler),
                (IntPtr)(delegate* unmanaged[Cdecl]<int, IntPtr, int>)&ManagedTestHandler
            );
            using var closure = new CClosure(new TestHandler((i) => i + 1));
            Assert.That(closure.Invoke<int>(1), Is.EqualTo(2));
        }

        // (not registered: not found by its name, by reflection)
        [Test]
        public void TestNotRegistered()
        {
            Assert.That(
                () => new CClosure(new NotRegisteredHandler((i) => i)),
                Throws.ArgumentException.With.Message.Contains("has no registered callback")
            );
        }

        private delegate int TestHandler(int i);

        private delegate int NotRegisteredHandler(int i);

        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        private static int ManagedNotRegisteredHandler(int i, IntPtr userData_) => i;

        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        private static int ManagedTestHandler(int i, IntPtr userData_)
        {
            try
            {
                var userData = (CClosureData)GCHandle.FromIntPtr(userData_).Target!;
                var ret = ((TestHandler)userData.Callback).Invoke(i);
                return ret;
            }
            catch (Exception ex)
            {
                GMarshal.PushUnhandledException(ex);
                return default;
            }
        }
    }
}
