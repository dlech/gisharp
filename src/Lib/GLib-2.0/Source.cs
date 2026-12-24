// SPDX-License-Identifier: MIT

using System;
using System.Runtime.InteropServices;
using GISharp.Runtime;

namespace GISharp.Lib.GLib
{
    unsafe partial class Source
    {
        // (GSourceFuncs of g_timeout_source_new() and
        // g_timeout_source_new_seconds())
        static readonly IntPtr timeoutFuncs = GetTimeoutFuncs();

        static IntPtr GetTimeoutFuncs()
        {
            using var source = TimeoutSource.New(0);
            var ret = (IntPtr)((UnmanagedStruct*)source.UnsafeHandle)->SourceFuncs;
            GC.KeepAlive(source);
            return ret;
        }

        /// <include file="Source.xmldoc" path="declaration/member[@name='Source.SetCallback(GISharp.Lib.GLib.SourceFunc)']/*" />
        public void SetCallback(SourceFunc func)
        {
            ArgumentNullException.ThrowIfNull(func);
            var source_ = (UnmanagedStruct*)UnsafeHandle;
            if ((IntPtr)source_->SourceFuncs == timeoutFuncs)
            {
                func = Timeout.GoOnAfterException(func);
            }
            var funcHandle = GCHandle.Alloc((func, CallbackScope.Notified));
            g_source_set_callback(
                source_,
                &SourceFuncMarshal.Callback,
                (IntPtr)funcHandle,
                &GMarshal.DestroyGCHandle
            );
            GMarshal.PopUnhandledException();
            GC.KeepAlive(this);
        }
    }
}
