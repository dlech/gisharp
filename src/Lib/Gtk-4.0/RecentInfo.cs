// SPDX-License-Identifier: MIT

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using GISharp.Runtime;

namespace GISharp.Lib.Gtk
{
    unsafe partial class RecentInfo
    {
        static IntPtr CopyElement(IntPtr info) =>
            (IntPtr)gtk_recent_info_ref((UnmanagedStruct*)info);

        // called by GLib (e.g. g_list_free_full()) to free container elements
        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        static void FreeElement(IntPtr info) => gtk_recent_info_unref((UnmanagedStruct*)info);

        // (the functions of an element of a container)
#pragma warning disable CA2255 // before a container of the type is used
        [ModuleInitializer]
#pragma warning restore CA2255
        internal static void RegisterRecentInfoElementFunctions() =>
            GMarshal.AddElementFunctions(typeof(RecentInfo), &CopyElement, &FreeElement);
    }
}
