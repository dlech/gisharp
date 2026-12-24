// SPDX-License-Identifier: MIT

using System;
using System.Runtime.InteropServices;
using GISharp.Runtime;

namespace GISharp.Lib.GLib
{
    unsafe partial class Timeout
    {
        /// <include file="Timeout.xmldoc" path="declaration/member[@name='Timeout.Add(uint,GISharp.Lib.GLib.SourceFunc,int)']/*" />
        public static uint Add(uint interval, SourceFunc function, int priority = Priority.Default)
        {
            ArgumentNullException.ThrowIfNull(function);
            var functionHandle = GCHandle.Alloc(
                (GoOnAfterException(function), CallbackScope.Notified)
            );
            var ret = g_timeout_add_full(
                priority,
                interval,
                &SourceFuncMarshal.Callback,
                (IntPtr)functionHandle,
                &GMarshal.DestroyGCHandle
            );
            GMarshal.PopUnhandledException();
            return ret;
        }

        /// <include file="Timeout.xmldoc" path="declaration/member[@name='Timeout.AddSeconds(uint,GISharp.Lib.GLib.SourceFunc,int)']/*" />
        [Since("2.14")]
        public static uint AddSeconds(
            uint interval,
            SourceFunc function,
            int priority = Priority.Default
        )
        {
            ArgumentNullException.ThrowIfNull(function);
            var functionHandle = GCHandle.Alloc(
                (GoOnAfterException(function), CallbackScope.Notified)
            );
            var ret = g_timeout_add_seconds_full(
                priority,
                interval,
                &SourceFuncMarshal.Callback,
                (IntPtr)functionHandle,
                &GMarshal.DestroyGCHandle
            );
            GMarshal.PopUnhandledException();
            return ret;
        }

        // the function of a timeout that throws is called again after the next
        // interval, as that of any .NET timer (that of another source counts as
        // returning false: an idle function would be called again at once)
        internal static SourceFunc GoOnAfterException(SourceFunc function) =>
            () =>
            {
                try
                {
                    return function();
                }
                catch (Exception ex)
                {
                    GMarshal.PushUnhandledException(ex);
                    return true;
                }
            };
    }
}
