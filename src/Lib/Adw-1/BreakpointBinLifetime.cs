// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using GISharp.Lib.Gtk;
using GISharp.Runtime;
using Boolean = GISharp.Runtime.Boolean;
using Object = GISharp.Lib.GObject.Object;
using ObjectClass = GISharp.Lib.GObject.ObjectClass;

namespace GISharp.Lib.Adw
{
    /// <summary>
    /// Works around a bug of libadwaita (seen in 1.9.1) that corrupts memory.
    /// </summary>
    /// <remarks>
    /// Dialogs and windows have their content in an AdwBreakpointBin. When its
    /// breakpoint changes (that of a dialog does when the window gets narrow),
    /// it adds a weak pointer to the focused widget, but never removes it. If
    /// the widget is finalized after the bin, GObject writes NULL to where the
    /// pointer was, which is other data by then. In C, the widget is usually
    /// finalized first; but C# objects keep widgets until the garbage collector
    /// finds them.
    ///
    /// The address of the pointer is private, so this can't remove it. Instead,
    /// a disposed bin isn't freed until those widgets are finalized.
    /// For a dialog that can be never: libadwaita 1.9.1 leaks its content after
    /// such a change, and then the bin, which is empty, leaks too.
    /// </remarks>
    static unsafe class BreakpointBinLifetime
    {
        sealed class Bin
        {
            // widgets that aren't finalized and that the bin has a weak pointer to
            public readonly HashSet<IntPtr> Focused = [];

            // whether there is a reference until there are no such widgets
            public bool IsKept;
        }

        // (GTK is only used by one thread)
        static readonly Dictionary<IntPtr, Bin> bins = [];

        // the original virtual methods
        static delegate* unmanaged[Cdecl]<Object.UnmanagedStruct*, void> dispose;
        static delegate* unmanaged[Cdecl]<
            Widget.UnmanagedStruct*,
            int,
            int,
            int,
            void> sizeAllocate;

        static readonly bool isInstalled = ReplaceVirtualMethods();

        /// <summary>
        /// Installs the workaround for the process, if it isn't yet. GTK must
        /// be initialized.
        /// </summary>
        /// <returns><c>true</c></returns>
        internal static bool Install() => isInstalled;

        // (libadwaita has no class that inherits from the bin, which would have
        // copies of the pointers)
        static bool ReplaceVirtualMethods()
        {
            // (never released, so the class stays)
            var class_ = (WidgetClass.UnmanagedStruct*)g_type_class_ref(
                adw_breakpoint_bin_get_type()
            );
            var objectClass_ = (ObjectClass.UnmanagedStruct*)class_;
            dispose = objectClass_->Dispose;
            sizeAllocate = class_->SizeAllocate;
            *(delegate* unmanaged[Cdecl]<Object.UnmanagedStruct*, void>*)&objectClass_->Dispose =
                &Dispose;
            *(delegate* unmanaged[Cdecl]<Widget.UnmanagedStruct*, int, int, int, void>*)
                &class_->SizeAllocate = &SizeAllocate;
            return true;
        }

        // the bin changes its breakpoint here
        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        static void SizeAllocate(Widget.UnmanagedStruct* bin_, int width, int height, int baseline)
        {
            var root_ = gtk_widget_get_root(bin_);
            var focus_ = root_ is null ? null : gtk_root_get_focus(root_);
            if (focus_ is null || !gtk_widget_is_ancestor(focus_, bin_).IsTrue())
            {
                sizeAllocate(bin_, width, height, baseline);
                return;
            }

            _ = g_object_ref(focus_);
            var breakpoint_ = adw_breakpoint_bin_get_current_breakpoint(bin_);
            sizeAllocate(bin_, width, height, baseline);
            if (adw_breakpoint_bin_get_current_breakpoint(bin_) != breakpoint_)
            {
                if (!bins.TryGetValue((IntPtr)bin_, out var bin))
                {
                    bins.Add((IntPtr)bin_, bin = new());
                }
                if (bin.Focused.Add((IntPtr)focus_))
                {
                    g_object_weak_ref(focus_, &OnFinalize, bin_);
                }
            }
            g_object_unref(focus_);
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        static void OnFinalize(void* bin_, void* focus_)
        {
            var bin = bins[(IntPtr)bin_];
            _ = bin.Focused.Remove((IntPtr)focus_);
            if (bin.Focused.Count > 0)
            {
                return;
            }
            _ = bins.Remove((IntPtr)bin_);
            if (bin.IsKept)
            {
                // (later: GObject may not have written to the weak pointer yet)
                _ = g_idle_add(&Release, bin_);
            }
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        static Boolean Release(void* bin_)
        {
            g_object_unref(bin_);
            return Boolean.False; // G_SOURCE_REMOVE
        }

        // (runs again when a kept bin is released)
        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        static void Dispose(Object.UnmanagedStruct* bin_)
        {
            if (bins.TryGetValue((IntPtr)bin_, out var bin) && !bin.IsKept)
            {
                bin.IsKept = true;
                _ = g_object_ref(bin_);
            }
            // (it usually finalizes the widgets, unless C# has them)
            dispose(bin_);
        }

        [DllImport("adwaita-1")]
        static extern GType adw_breakpoint_bin_get_type();

        [DllImport("adwaita-1")]
        static extern void* adw_breakpoint_bin_get_current_breakpoint(Widget.UnmanagedStruct* self);

        [DllImport("gtk-4")]
        static extern void* gtk_widget_get_root(Widget.UnmanagedStruct* widget);

        [DllImport("gtk-4")]
        static extern Widget.UnmanagedStruct* gtk_root_get_focus(void* self);

        [DllImport("gtk-4")]
        static extern Boolean gtk_widget_is_ancestor(
            Widget.UnmanagedStruct* widget,
            Widget.UnmanagedStruct* ancestor
        );

        [DllImport("gobject-2.0")]
        static extern void* g_type_class_ref(GType type);

        [DllImport("gobject-2.0")]
        static extern void* g_object_ref(void* @object);

        [DllImport("gobject-2.0")]
        static extern void g_object_unref(void* @object);

        [DllImport("gobject-2.0")]
        static extern void g_object_weak_ref(
            void* @object,
            delegate* unmanaged[Cdecl]<void*, void*, void> notify,
            void* data
        );

        [DllImport("glib-2.0")]
        static extern uint g_idle_add(
            delegate* unmanaged[Cdecl]<void*, Boolean> function,
            void* data
        );
    }

    // (An initializer of the instance: one of the class would run when the
    // assembly is loaded, before GTK is initialized.)
#pragma warning disable CS0414, IDE0051, IDE0052, CA1823 // (only for its initializer)
    partial class Dialog
    {
        readonly bool isBreakpointBinSafe = BreakpointBinLifetime.Install();
    }

    partial class Window
    {
        readonly bool isBreakpointBinSafe = BreakpointBinLifetime.Install();
    }

    partial class ApplicationWindow
    {
        readonly bool isBreakpointBinSafe = BreakpointBinLifetime.Install();
    }
#pragma warning restore CS0414, IDE0051, IDE0052, CA1823
}
