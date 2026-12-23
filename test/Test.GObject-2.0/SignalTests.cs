// SPDX-License-Identifier: MIT
// Copyright (c) 2018-2021 David Lechner <david@lechnology.com>

using System;
using GISharp.Lib.GLib;
using GISharp.Lib.GObject;
using GISharp.Runtime;
using NUnit.Framework;
using Object = GISharp.Lib.GObject.Object;

namespace GISharp.Test.GObject
{
    public class SignalTests
    {
        [Test]
        public void TestValidateName()
        {
            Assert.That(
                () => Signal.ValidateName("4"),
                Throws.ArgumentException,
                "Name must start with a letter"
            );
            Assert.That(
                () => Signal.ValidateName("s$"),
                Throws.ArgumentException,
                "$ is not allowed"
            );
            Assert.That(
                () => Signal.ValidateName("s-s_s"),
                Throws.ArgumentException,
                "can't have both - and _"
            );

            Assert.That(() => Signal.ValidateName("s"), Throws.Nothing);
            Assert.That(() => Signal.ValidateName("S"), Throws.Nothing);
            Assert.That(() => Signal.ValidateName("s1"), Throws.Nothing);
            Assert.That(() => Signal.ValidateName("s-s"), Throws.Nothing);
            Assert.That(() => Signal.ValidateName("s_s"), Throws.Nothing);
        }

        [Test]
        public void TestGetInvocationHint()
        {
            using var obj = new Object();
            // (false outside of an emission, NULL)
            Assert.That(Signal.TryGetInvocationHint(obj, out _), Is.False);
        }

        [Test]
        public void TestParseName()
        {
            var id = Signal.Lookup("notify", GType.Object);
            Assume.That(id, Is.Not.Zero);

            // try a real signal name
            if (Signal.TryParseName("notify", GType.Object, out uint signalId, out Quark detail))
            {
                Assert.That(signalId, Is.EqualTo(id));
                Assert.That(detail, Is.EqualTo(Quark.Zero));
            }
            else
            {
                Assert.Fail("Should have returned true");
            }

            // again with the exception throwing version
            (signalId, detail) = Signal.ParseName("notify", GType.Object);
            Assert.That(signalId, Is.EqualTo(id));
            Assert.That(detail, Is.EqualTo(Quark.Zero));

            // A bad signal name returns false
            if (Signal.TryParseName("does-not-exist", GType.Object, out signalId, out detail))
            {
                Assert.Fail("Should have returned false");
            }

            // again with the exception throwing version
            Assert.That(
                () => Signal.ParseName("does-not-exist", GType.Object),
                Throws.ArgumentException
            );
        }

        [Test]
        public void TestStopEmission()
        {
            bool stopEmission = false;
            int handler1Count = 0;
            int handler2Count = 0;

            using var pspec = new ParamSpecBoolean(
                "test-param",
                "test-param",
                "test-param",
                false,
                ParamFlags.Readwrite
            );
            using var obj = new Object();
            var id = Signal.Lookup("notify", GType.Object);
            Assume.That(id, Is.Not.EqualTo(0));

            void handler1(Object o, ParamSpec p)
            {
                handler1Count++;
                if (stopEmission)
                {
                    Signal.StopEmission(obj, id);
                }
            }

            void handler2(Object o, ParamSpec p) => handler2Count++;

            obj.NotifySignal += handler1;
            obj.NotifySignal += handler2;

            // make sure our callbacks are working
            obj.Emit(id, Quark.Zero, pspec);
            Assume.That(handler1Count, Is.EqualTo(1));
            Assume.That(handler2Count, Is.EqualTo(1));

            // now try to stop the emission
            stopEmission = true;
            obj.Emit(id, Quark.Zero, pspec);

            Assert.That(handler1Count, Is.EqualTo(2));
            Assert.That(handler2Count, Is.EqualTo(1));
        }

        [Test]
        public void TestStopEmissionByName()
        {
            bool stopEmission = false;
            int handler1Count = 0;
            int handler2Count = 0;

            using var pspec = new ParamSpecBoolean(
                "test-param",
                "test-param",
                "test-param",
                false,
                ParamFlags.Readwrite
            );
            using var obj = new Object();

            void handler1(Object o, ParamSpec p)
            {
                handler1Count++;
                if (stopEmission)
                {
                    Signal.StopEmission(obj, "notify::test-param");
                }
            }

            void handler2(Object o, ParamSpec p) => handler2Count++;

            obj.NotifySignal += handler1;
            obj.NotifySignal += handler2;

            // make sure our callbacks are working
            obj.Notify(pspec);
            Assume.That(handler1Count, Is.EqualTo(1));
            Assume.That(handler2Count, Is.EqualTo(1));

            // now try to stop the emission
            stopEmission = true;
            obj.Notify(pspec);

            Assert.That(handler1Count, Is.EqualTo(2));
            Assert.That(handler2Count, Is.EqualTo(1));
        }

        // (GLib would connect it, and never call it)
        [TestCase("IntValue", "\"IntValue\": the GObject name of the property is \"int-value\"")]
        [TestCase("int_value", "\"int_value\": the GObject name of the property is \"int-value\"")]
        [TestCase("nope", "\"nope\" (")]
        [TestCase("", "\"\" (")]
        public void TestConnectOfNoSuchProperty(string detail, string expected)
        {
            using var obj = TestObject.New();
            using var closure = new Closure((Func<object?[], object?>)(_ => null));
            foreach (
                var connect in new Action[]
                {
                    () =>
                        obj.Connect<Object.NotifySignalHandler>($"notify::{detail}", (_, _) => { }),
                    () => Signal.Connect(obj, $"notify::{detail}", closure),
                    () =>
                        obj.AddEventSignalHandler(
                            $"notify::{detail}",
                            (Object.NotifySignalHandler)((_, _) => { })
                        ),
                }
            )
            {
                var ex = Assert.Throws<ArgumentException>(() => connect());
                Assert.That(ex!.ParamName, Is.EqualTo("detailedSignal"));
                Assert.That(ex.Message, Does.StartWith($"No such property {expected}"));
            }
        }

        // (the overload with the id of the signal and a quark)
        [Test]
        public void TestConnectOfQuarkOfNoSuchProperty()
        {
            using var obj = TestObject.New();
            using var closure = new Closure((Func<object?[], object?>)(_ => null));
            var notify = Signal.Lookup("notify", GType.Object);
            var ex = Assert.Throws<ArgumentException>(() =>
                Signal.Connect(obj, notify, Quark.FromString("IntValue"), closure)
            );
            Assert.That(ex!.ParamName, Is.EqualTo("detail"));
            Assert.That(ex.Message, Does.StartWith("No such property \"IntValue\""));
            Assert.That(
                Signal.Connect(obj, notify, Quark.FromString("int-value"), closure).Value,
                Is.Not.Zero
            );
            Assert.That(Signal.Connect(obj, notify, default, closure).Value, Is.Not.Zero);
        }

        [Test]
        public void TestConnectOfNotifyDetail()
        {
            using var obj = TestObject.New();
            var calls = 0;
            using var closure = new Closure((Func<object?[], object?>)(_ => ++calls));
            obj.Connect<Object.NotifySignalHandler>("notify::int-value", (_, _) => calls++);
            Signal.Connect(obj, "notify::int-value", closure);
            obj.IntValue = 5;
            Assert.That(calls, Is.EqualTo(2));
        }

        [Test]
        public void TestEmissionHook()
        {
            var signalId = Signal.Lookup<TestNetworkMonitor>("network-changed");
            Assume.That(signalId, Is.Not.Zero);
            var callbackCount = 0;
            var hookId = Signal.AddEmissionHook(
                signalId,
                (ref SignalInvocationHint ihint, ReadOnlySpan<Value> paramValues) =>
                {
                    Assert.That(ihint.SignalId, Is.EqualTo(signalId));
                    Assert.That(
                        paramValues[0].ValueGType,
                        Is.EqualTo(typeof(TestNetworkMonitor).ToGType())
                    );
                    Assert.That((bool)paramValues[1], Is.True);
                    callbackCount++;
                    return true;
                }
            );

            using var monitor = TestNetworkMonitor.New();
            monitor.Emit(signalId, Quark.Zero, true);
            Assert.That(callbackCount, Is.EqualTo(1));
            monitor.Emit(signalId, Quark.Zero, true);
            Assert.That(callbackCount, Is.EqualTo(2));

            Signal.RemoveEmissionHook(signalId, hookId);
            monitor.Emit(signalId, Quark.Zero, true);
            Assert.That(callbackCount, Is.EqualTo(2));
        }
    }
}
