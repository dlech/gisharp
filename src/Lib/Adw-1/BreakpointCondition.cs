// SPDX-License-Identifier: MIT

using System;
using GISharp.Runtime;

namespace GISharp.Lib.Adw
{
    unsafe partial class BreakpointCondition
    {
        /// <summary>
        /// Creates a condition that is met when both conditions are;
        /// they can't be used on their own any more.
        /// </summary>
        /// <param name="condition1">the first condition</param>
        /// <param name="condition2">the second condition</param>
        [Since("1.4")]
        public static BreakpointCondition And(
            BreakpointCondition condition1,
            BreakpointCondition condition2
        ) => new((IntPtr)NewAnd(condition1, condition2), Transfer.Full);

        /// <summary>
        /// Creates a condition that is met when one of the conditions is, or
        /// both; they can't be used on their own any more.
        /// </summary>
        /// <param name="condition1">the first condition</param>
        /// <param name="condition2">the second condition</param>
        [Since("1.4")]
        public static BreakpointCondition Or(
            BreakpointCondition condition1,
            BreakpointCondition condition2
        ) => new((IntPtr)NewOr(condition1, condition2), Transfer.Full);
    }
}
