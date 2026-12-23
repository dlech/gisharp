// SPDX-License-Identifier: MIT

using System;
using GISharp.Lib.GLib;
using GISharp.Lib.GObject;
using GISharp.Runtime;
using NUnit.Framework;
using Object = GISharp.Lib.GObject.Object;

namespace GISharp.Test.GObject
{
    // NULL of a boxed GValue of a proxy struct (g_object_set() with NULL, a
    // boxed ParamSpec's default, a signal emitted from C with NULL, the
    // return of a signal with no handler) is default(T), which a struct can
    // hold, rather than an exception
    public partial class NullBoxedStructTests
    {
        [GType]
        sealed partial class FdHolder : Object
        {
            [GProperty]
            public partial PollFD Fd { get; set; }

            [GSignal]
            public event Action<PollFD>? Got;

            [GSignal]
            public event System.Func<PollFD>? Ask;

            public void Raise()
            {
                Got?.Invoke(default);
                Ask?.Invoke();
            }
        }

        [Test]
        public void TestConvertTo()
        {
            Assert.That(Value.ConvertTo<PollFD>(null), Is.EqualTo(default(PollFD)));
            // (not of another struct)
            Assert.That(() => Value.ConvertTo<int>(null), Throws.TypeOf<InvalidCastException>());
        }

        [Test]
        public void TestPropertyOfNull()
        {
            using var obj = new FdHolder();
            obj.SetProperty("fd", null);
            Assert.That(obj.Fd, Is.EqualTo(default(PollFD)));
        }

        [Test]
        public void TestSignalOfNull()
        {
            using var obj = new FdHolder();
            var got = 0;
            obj.Got += x =>
            {
                Assert.That(x, Is.EqualTo(default(PollFD)));
                got++;
            };
            obj.Emit(Signal.Lookup<FdHolder>("Got"), default, (object)null!);
            Assert.That(got, Is.EqualTo(1));
        }

        [Test]
        public void TestReturnWithNoHandler()
        {
            using var obj = new FdHolder();
            Assert.That(
                obj.Emit<PollFD>(Signal.Lookup<FdHolder>("Ask")),
                Is.EqualTo(default(PollFD))
            );
        }
    }
}
