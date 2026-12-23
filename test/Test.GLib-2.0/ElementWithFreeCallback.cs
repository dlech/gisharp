// SPDX-License-Identifier: MIT

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using GISharp.Runtime;

namespace GISharp.Test.GLib
{
    // An element of a container that runs managed code when it is freed.
    sealed unsafe class ElementWithFreeCallback : Opaque
    {
        public static Action? OnFree { get; set; }

        static ElementWithFreeCallback() =>
            GMarshal.AddElementFunctions(typeof(ElementWithFreeCallback), &Copy, &Free);

        // (never dereferenced)
        public ElementWithFreeCallback()
            : base((IntPtr)0x10) { }

        static IntPtr Copy(IntPtr element) => element;

        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        static void Free(IntPtr element)
        {
            try
            {
                OnFree?.Invoke();
            }
            catch (Exception ex)
            {
                GMarshal.PushUnhandledException(ex);
            }
        }
    }
}
