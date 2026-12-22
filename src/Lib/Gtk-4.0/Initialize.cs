// SPDX-License-Identifier: MIT

namespace GISharp.Lib.Gtk
{
    partial class Initialize
    {
        /// <include file="Initialize.xmldoc" path="declaration/member[@name='Initialize.TryInit()']/*" />
        public static bool TryInit()
        {
            // (hand-written, so that it can keep track of the result)
            return TryInitCore();
        }
    }
}
