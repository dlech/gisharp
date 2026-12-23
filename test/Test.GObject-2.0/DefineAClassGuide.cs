// SPDX-License-Identifier: MIT

using System;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using GISharp.Lib.GObject;
using GISharp.Runtime;
using Object = GISharp.Lib.GObject.Object;

namespace GISharp.Test.GObject.DefineAClassGuide
{
    // the example of doc/articles/define-a-class.md, as it is there (but in
    // a namespace; DefineAClassGuideTests tests what the guide says that it
    // does)
    [GType("MyAppCounter")]
    public sealed partial class Counter : Object
    {
        [GProperty]
        [DefaultValue(1)]
        [Range(1, 100)]
        public partial int Step { get; set; }

        [GProperty]
        public partial int Count { get; private set; }

        [GSignal("overflowed")]
        public event Action? Overflowed;

        public Counter(int step)
            : this(new ConstructProperties { Step = step }) { }

        public void Increment()
        {
            Count += Step;
            if (Count > 1000)
            {
                Count = 0;
                this.Emit(Signal.Lookup<Counter>("overflowed"));
            }
        }

        protected override void DoConstructed()
        {
            base.DoConstructed();
            // (the construct properties are set here)
        }

        // (for the test)
        internal void InvokeOverflowed() => Overflowed?.Invoke();
    }
}
