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

// GTK's GtkBitset, which the bindings don't have
[GType("GtkBitset", IsProxyForUnmanagedType = true)]
public sealed unsafe class Bitset : Boxed
{
    [DllImport("gtk-4")]
    static extern GType gtk_bitset_get_type();

    [DllImport("gtk-4")]
    static extern IntPtr gtk_bitset_new_empty();

    [DllImport("gtk-4")]
    static extern IntPtr gtk_bitset_ref(IntPtr self);

    [DllImport("gtk-4")]
    static extern void gtk_bitset_unref(IntPtr self);

    [DllImport("gtk-4")]
    static extern void gtk_bitset_add(IntPtr self, uint value);

    [DllImport("gtk-4")]
    static extern ulong gtk_bitset_get_size(IntPtr self);

    public Bitset(IntPtr handle, Transfer ownership)
        : base(ownership == Transfer.None ? gtk_bitset_ref(handle) : handle) { }

    public Bitset()
        : this(gtk_bitset_new_empty(), Transfer.Full) { }

    public void Add(uint value) => gtk_bitset_add(UnsafeHandle, value);

    public ulong Size => gtk_bitset_get_size(UnsafeHandle);

    protected override void Dispose(bool disposing)
    {
        if (handle != IntPtr.Zero)
        {
            gtk_bitset_unref(handle);
        }
        base.Dispose(disposing);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static void FreeElement(IntPtr self) => gtk_bitset_unref(self);

    // once, before it is used
    public static void Register()
    {
        GTypeRegistry.Register(
            "GtkBitset",
            typeof(Bitset),
            static () => gtk_bitset_get_type(),
            static (handle, ownership) => new Bitset(handle, ownership)
        );
        // (to be an element of PtrArray<Bitset>, List<Bitset> …)
        GMarshal.AddElementFunctions(typeof(Bitset), &gtk_bitset_ref, &FreeElement);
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
        Opaque.AddFactory(typeof(PtrArray<Bitset>), static (handle, ownership) =>
            new PtrArray<Bitset>(handle, ownership)
        );
}
