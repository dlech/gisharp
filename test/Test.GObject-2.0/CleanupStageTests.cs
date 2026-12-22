// SPDX-License-Identifier: MIT

using System;
using GISharp.Lib.GObject;
using GISharp.Runtime;
using NUnit.Framework;
using Object = GISharp.Lib.GObject.Object;

namespace GISharp.Test.GObject
{
    // the value that the handlers of the event of a signal return, which its
    // class closure returns, by its emission stage (When): GLib discards it
    // in the cleanup stage (GI1217), though not that of a handler connected
    // by GLib
    public partial class CleanupStageTests
    {
        [GType]
        sealed partial class Staged : Object
        {
#pragma warning disable CS0067 // (emitted by GLib only)
            [GSignal("first")]
            public event Func<bool>? First;

            [GSignal("last", When = EmissionStage.Last)]
            public event Func<bool>? Last;

#pragma warning disable GI1217 // (what it reports)
            [GSignal("cleanup", When = EmissionStage.Cleanup)]
            public event Func<bool>? Cleanup;
#pragma warning restore GI1217
#pragma warning restore CS0067
        }

        [Test]
        public void TestReturnByStage()
        {
            using var obj = new Staged();
            var ran = 0;
            obj.First += () => ++ran > 0;
            obj.Last += () => ++ran > 0;
            obj.Cleanup += () => ++ran > 0;
            Assert.That(obj.Emit<bool>(Signal.Lookup<Staged>("first")), Is.True);
            Assert.That(obj.Emit<bool>(Signal.Lookup<Staged>("last")), Is.True);
            Assert.That(obj.Emit<bool>(Signal.Lookup<Staged>("cleanup")), Is.False);
            Assert.That(ran, Is.EqualTo(3));
        }

        // (but not the value of a handler connected by GLib, which runs in
        // the handler stage)
        [Test]
        public void TestReturnOfConnectedHandler()
        {
            using var obj = new Staged();
            obj.Cleanup += () => false;
            using var closure = new Closure(_ => true);
            Signal.Connect(obj, "cleanup", closure);
            Assert.That(obj.Emit<bool>(Signal.Lookup<Staged>("cleanup")), Is.True);
        }
    }
}
