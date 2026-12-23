// SPDX-License-Identifier: MIT

using GISharp.Lib.GObject;
using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.GObject.DefineAClassGuide
{
    partial class Counter
    {
        // (for the test)
        internal void InvokeOverflowed() => Overflowed?.Invoke();
    }

    public class DefineAClassGuideTests
    {
        [Test]
        public void TestExample()
        {
            Assert.That(typeof(Counter).ToGType().Name, Is.EqualTo("MyAppCounter"));
            using var counter = new Counter(2);
            Assert.That(counter.Step, Is.EqualTo(2));
            using var five = new Counter(new() { Step = 5 });
            Assert.That(five.Step, Is.EqualTo(5));

            // (clamped to its [Range], by C# and by GLib)
            counter.Step = 500;
            Assert.That(counter.Step, Is.EqualTo(100));
            counter.SetProperty("Step", 0);
            Assert.That(counter.Step, Is.EqualTo(1));

            // (notify of a change)
            var notified = 0;
            counter.NotifySignal += (_, _) => notified++;
            counter.Step = 7;
            Assert.That(notified, Is.EqualTo(1));

            // (Emit() runs the handlers connected from C too; invoking the
            // event's delegate, only those of C#)
            var csharp = 0;
            var c = 0;
            counter.Overflowed += () => csharp++;
            Signal.Connect(counter, "overflowed", new Closure(_ => c++));
            counter.InvokeOverflowed();
            Assert.That((csharp, c), Is.EqualTo((1, 0)));
            for (var i = 0; i < 200; i++)
            {
                counter.Increment();
            }
            Assert.That((csharp, c), Is.EqualTo((2, 1)));
        }
    }
}
