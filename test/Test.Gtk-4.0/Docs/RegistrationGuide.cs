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

// GSK's GskStroke, which the bindings don't have
[GType("GskStroke", IsProxyForUnmanagedType = true)]
public sealed unsafe class Stroke : Boxed
{
    [DllImport("gtk-4")]
    static extern GType gsk_stroke_get_type();

    [DllImport("gtk-4")]
    static extern IntPtr gsk_stroke_new(float lineWidth);

    [DllImport("gtk-4")]
    static extern IntPtr gsk_stroke_copy(IntPtr self);

    [DllImport("gtk-4")]
    static extern void gsk_stroke_free(IntPtr self);

    [DllImport("gtk-4")]
    static extern void gsk_stroke_set_line_width(IntPtr self, float lineWidth);

    [DllImport("gtk-4")]
    static extern float gsk_stroke_get_line_width(IntPtr self);

    public Stroke(IntPtr handle, Transfer ownership)
        : base(ownership == Transfer.None ? gsk_stroke_copy(handle) : handle) { }

    public Stroke(float lineWidth)
        : this(gsk_stroke_new(lineWidth), Transfer.Full) { }

    public float LineWidth
    {
        get => gsk_stroke_get_line_width(UnsafeHandle);
        set => gsk_stroke_set_line_width(UnsafeHandle, value);
    }

    protected override void Dispose(bool disposing)
    {
        if (handle != IntPtr.Zero)
        {
            gsk_stroke_free(handle);
        }
        base.Dispose(disposing);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static void FreeElement(IntPtr self) => gsk_stroke_free(self);

    // once, before it is used
    public static void Register()
    {
        GTypeRegistry.Register(
            "GskStroke",
            typeof(Stroke),
            static () => gsk_stroke_get_type(),
            static (handle, ownership) => new Stroke(handle, ownership)
        );
        // (to be an element of PtrArray<Stroke>, List<Stroke> …)
        GMarshal.AddElementFunctions(typeof(Stroke), &gsk_stroke_copy, &FreeElement);
    }
}

// a signal handler delegate type of your own, for Signal.Connect<T>()
public delegate void NotifyHandler(Object sender, ParamSpec pspec);

public static unsafe class NotifyHandlerCallback
{
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static void ManagedNotifyHandler(IntPtr sender_, IntPtr pspec_, IntPtr userData_)
    {
        var pending = GMarshal.BeginCallback();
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
        finally
        {
            GMarshal.EndCallback(pending);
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
        Opaque.AddFactory(typeof(PtrArray<Stroke>), static (handle, ownership) =>
            new PtrArray<Stroke>(handle, ownership)
        );
}
