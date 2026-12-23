// SPDX-License-Identifier: MIT

// the examples of doc/articles/registration.md, as they are there (but in a
// namespace); RegistrationGuideTests runs them

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using GISharp.Lib.GLib;
using GISharp.Lib.GObject;
using GISharp.Runtime;
using Object = GISharp.Lib.GObject.Object; // (not System.Object)

namespace GISharp.Test.Gtk.Docs.RegistrationGuide;

// GTK's GtkScrollInfo, which the bindings don't have
[GType("GtkScrollInfo", IsProxyForUnmanagedType = true)]
public sealed unsafe class ScrollInfo : Boxed
{
    [DllImport("gtk-4")]
    static extern GType gtk_scroll_info_get_type();

    [DllImport("gtk-4")]
    static extern IntPtr gtk_scroll_info_new();

    [DllImport("gtk-4")]
    static extern IntPtr gtk_scroll_info_ref(IntPtr self);

    [DllImport("gtk-4")]
    static extern void gtk_scroll_info_unref(IntPtr self);

    [DllImport("gtk-4")]
    static extern void gtk_scroll_info_set_enable_horizontal(IntPtr self, int horizontal);

    [DllImport("gtk-4")]
    static extern int gtk_scroll_info_get_enable_horizontal(IntPtr self);

    public ScrollInfo(IntPtr handle, Transfer ownership)
        : base(ownership == Transfer.None ? gtk_scroll_info_ref(handle) : handle) { }

    public ScrollInfo()
        : this(gtk_scroll_info_new(), Transfer.Full) { }

    public bool EnableHorizontal
    {
        get => gtk_scroll_info_get_enable_horizontal(UnsafeHandle) != 0;
        set => gtk_scroll_info_set_enable_horizontal(UnsafeHandle, value ? 1 : 0);
    }

    protected override void Dispose(bool disposing)
    {
        if (handle != IntPtr.Zero)
        {
            gtk_scroll_info_unref(handle);
        }
        base.Dispose(disposing);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static void FreeElement(IntPtr self) => gtk_scroll_info_unref(self);

    // once, before it is used
    public static void Register()
    {
        GTypeRegistry.Register(
            "GtkScrollInfo",
            typeof(ScrollInfo),
            static () => gtk_scroll_info_get_type(),
            static (handle, ownership) => new ScrollInfo(handle, ownership)
        );
        // (to be an element of PtrArray<ScrollInfo>, List<ScrollInfo> …)
        GMarshal.AddElementFunctions(typeof(ScrollInfo), &gtk_scroll_info_ref, &FreeElement);
    }
}

// a signal handler delegate type of your own, for Signal.Connect<T>()
public delegate void NotifyHandler(Object sender, ParamSpec pspec);

public static unsafe class NotifyHandlerCallback
{
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static void ManagedNotifyHandler(IntPtr sender_, IntPtr pspec_, IntPtr userData_)
    {
        try
        {
            var sender = Opaque.GetInstance<Object>(sender_, Transfer.None);
            var pspec = Opaque.GetInstance<ParamSpec>(pspec_, Transfer.None);
            var data = (CClosureData)GCHandle.FromIntPtr(userData_).Target!;
            ((NotifyHandler)data.Callback)(sender, pspec);
        }
        catch (Exception ex)
        {
            GMarshal.PushUnhandledException(ex);
        }
    }

    // once, before it is used
    public static void Register() =>
        GMarshal.AddSignalCallback(
            typeof(NotifyHandler),
            (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, void>)&ManagedNotifyHandler
        );
}

public static class Containers
{
    // a closed generic container that no binding names
    public static void Register() =>
        Opaque.AddFactory(typeof(PtrArray<ScrollInfo>), static (handle, ownership) =>
            new PtrArray<ScrollInfo>(handle, ownership)
        );
}
