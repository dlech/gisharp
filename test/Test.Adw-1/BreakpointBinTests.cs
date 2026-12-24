// SPDX-License-Identifier: MIT

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using GISharp.Lib.Adw;
using GISharp.Lib.Gtk;
using GISharp.Runtime;
using NUnit.Framework;
using Dialog = GISharp.Lib.Adw.Dialog;
using MainContext = GISharp.Lib.GLib.MainContext;
using Window = GISharp.Lib.Adw.Window;

namespace GISharp.Test.Adw;

// AdwBreakpointBin is the internal widget of dialogs and windows that has their
// content (see BreakpointBinLifetime)
public unsafe class BreakpointBinTests
{
    [SetUp]
    public void SetUp()
    {
        AdwDisplay.InitOrIgnore();
        isFinalized = false;
    }

    static void Iterate(int ms)
    {
        var end = Environment.TickCount64 + ms;
        while (Environment.TickCount64 < end)
        {
            MainContext.Default.Iteration(false);
        }
    }

    static void IterateUntil(Func<bool> condition)
    {
        var end = Environment.TickCount64 + 5000;
        while (!condition())
        {
            Assert.That(Environment.TickCount64, Is.LessThan(end), "timeout");
            MainContext.Default.Iteration(false);
        }
    }

    static Window ShowWindow(Widget content)
    {
        var window = new Window
        {
            Content = content,
            DefaultWidth = 900,
            DefaultHeight = 700,
        };
        window.SetSizeRequest(300, 300);
        window.Present();
        IterateUntil(() => window.Width > 500);
        return window;
    }

    static bool isFinalized;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static void OnFinalized(IntPtr data) => isFinalized = true;

    // (unlike a weak reference, which GObject calls when it disposes the object)
    static void ObserveFinalize(IntPtr bin)
    {
        fixed (byte* key = "test"u8)
        {
            g_object_set_data_full(bin, key, 1, &OnFinalized);
        }
    }

    // the bin of the window has another breakpoint while the button has the focus
    static void ChangeBreakpoint(Window window, Button button, IntPtr bin)
    {
        Assert.That(
            g_type_check_instance_is_a(bin, adw_breakpoint_bin_get_type()).IsTrue(),
            "the widget is a bin"
        );
        ObserveFinalize(bin);
        IterateUntil(() => button.GrabFocus() && window.Focus == button);
        window.SetDefaultSize(360, 700);
        IterateUntil(() => adw_breakpoint_bin_get_current_breakpoint(bin) != IntPtr.Zero);
        // (longer than the change takes)
        Iterate(100);
    }

    static void AssertKept()
    {
        Iterate(100);
        Assert.That(isFinalized, Is.False, "the bin has a pointer to the button");
    }

    [Test]
    public void TestDialog()
    {
        using var label = new Label("x");
        using var window = ShowWindow(label);
        using var button = new Button { Label = "x" };
        var dialog = new Dialog
        {
            Child = button,
            ContentWidth = 400,
            ContentHeight = 300,
        };
        dialog.Present(window);
        ChangeBreakpoint(window, button, gtk_widget_get_first_child(dialog.UnsafeHandle));
        dialog.ForceClose();
        // (after the animation)
        IterateUntil(() => gtk_widget_get_parent(dialog.UnsafeHandle) == IntPtr.Zero);
        dialog.Dispose();
        // (not that it is freed after the button: libadwaita 1.9.1 leaks the
        // content of a dialog after such a change)
        AssertKept();
        window.Destroy();
    }

    [Test]
    public void TestWindow()
    {
        var button = new Button { Label = "x" };
        var window = ShowWindow(button);
        window.AddBreakpoint(new Breakpoint(BreakpointCondition.Parse("max-width: 500px")!));
        ChangeBreakpoint(window, button, gtk_widget_get_parent(button.UnsafeHandle));
        window.Destroy();
        window.Dispose();
        AssertKept();
        button.Dispose();
        IterateUntil(() => isFinalized);
    }

    // (nothing keeps it then)
    [Test]
    public void TestWindowWithoutChange()
    {
        using var button = new Button { Label = "x" };
        var window = ShowWindow(button);
        button.GrabFocus();
        ObserveFinalize(gtk_widget_get_parent(button.UnsafeHandle));
        window.Destroy();
        window.Dispose();
        IterateUntil(() => isFinalized);
    }

    [DllImport("adwaita-1")]
    static extern GType adw_breakpoint_bin_get_type();

    [DllImport("adwaita-1")]
    static extern IntPtr adw_breakpoint_bin_get_current_breakpoint(IntPtr self);

    [DllImport("gobject-2.0")]
    static extern Runtime.Boolean g_type_check_instance_is_a(IntPtr instance, GType type);

    [DllImport("gobject-2.0")]
    static extern void g_object_set_data_full(
        IntPtr @object,
        byte* key,
        IntPtr data,
        delegate* unmanaged[Cdecl]<IntPtr, void> destroy
    );

    [DllImport("gtk-4")]
    static extern IntPtr gtk_widget_get_parent(IntPtr widget);

    [DllImport("gtk-4")]
    static extern IntPtr gtk_widget_get_first_child(IntPtr widget);
}
