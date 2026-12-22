// SPDX-License-Identifier: MIT

using System;
using GISharp.Lib.GObject;
using GISharp.Runtime;
using NUnit.Framework;
using Object = GISharp.Lib.GObject.Object;

namespace GISharp.Test.GObject
{
    // a signal that GLib refuses to install (g_signal_newv() returns 0, with
    // a critical): the class fails, rather than its event never running.
    // (GI1210 reports one of a parent's event's name; a binding may declare
    // no event of a parent's signal, e.g. GtkTextBuffer's
    // "insert-child-anchor", which GI1210 can't see.)
    public partial class RefusedSignalTests
    {
        [GType]
        sealed partial class Refused : Object
        {
#pragma warning disable CS0067 // (emitted by GLib only)
#pragma warning disable GI1210 // (the case it reports, to reach GLib's refusal)
            [GSignal("notify")]
            public event Action? Again;
#pragma warning restore GI1210
#pragma warning restore CS0067
        }

        [Test]
        public void TestRefusedSignal()
        {
            Exception e = null!;
            Setup.ExpectLog("signal \"notify\" already exists", () =>
                e = Assert.Catch(() => new Refused().Dispose())!
            );
            while (e is not ArgumentException && e.InnerException is not null)
            {
                e = e.InnerException;
            }
            Assert.That(e, Is.TypeOf<ArgumentException>());
            Assert.That(e.Message, Does.StartWith("GLib didn't install the signal 'notify'"));
        }
    }
}
