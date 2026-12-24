// SPDX-License-Identifier: MIT

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using GISharp.Lib.Gio;
using GISharp.Runtime;
using Object = GISharp.Lib.GObject.Object;

namespace GISharp.Lib.Gtk
{
    // A destroyed window releases its contents. GTK does this only when the
    // window is finalized, which its C# object prevents. If a handler of a child
    // references the window (e.g. a click handler that is its method), the child,
    // which the window references by unmanaged code, keeps this C# object alive,
    // so neither would ever be freed.
    //
    // What is further down has the same problem if a field has a container (e.g. a
    // box with such a button). That isn't released, as a program can still use
    // it, e.g. put the box in another window.
    //
    // GTK also destroys windows itself (e.g. for the close button), without a
    // signal of the window for it. But every way takes it from the list of
    // toplevels, and only that.
    unsafe partial class Window
    {
        // (the windows of the list, by position: it doesn't tell which one was
        // removed)
        static readonly System.Collections.Generic.List<IntPtr> toplevels = [];

        // (keeps its handler)
        static readonly IListModel toplevelsModel = ObserveToplevels();

        // (runs the initializers before the first window is created or found)
        static Window() { }

        static IListModel ObserveToplevels()
        {
            var model = GetToplevels();
            OnToplevelsChanged(model, 0, 0, model.NItems);
            model.ItemsChangedSignal += OnToplevelsChanged;
            return model;
        }

        static void OnToplevelsChanged(IListModel model, uint position, uint removed, uint added)
        {
            var index = (int)position;
            for (var i = 0; i < (int)removed; i++)
            {
                var window_ = toplevels[index + i];
                // (gtk_window_destroy() has a reference. Without a C# object, it
                // finalizes the window, unless other unmanaged code uses it.)
                if (GetExistingInstance(window_) is not null)
                {
                    // (later: gtk_window_destroy() goes on with the window, and
                    // so may who called it)
                    _ = g_idle_add_full(
                        GLib.Priority.DefaultIdle,
                        &ReleaseContents,
                        (void*)g_object_ref((void*)window_),
                        &g_object_unref_
                    );
                }
            }
            toplevels.RemoveRange(index, (int)removed);
            var model_ = (void*)model.UnsafeHandle;
            for (var i = 0; i < (int)added; i++)
            {
                var window_ = g_list_model_get_item(model_, position + (uint)i);
                toplevels.Insert(index + i, (IntPtr)window_);
                g_object_unref(window_);
            }
            GC.KeepAlive(model);
        }

        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        static Runtime.Boolean ReleaseContents(void* window_)
        {
            var pending = GMarshal.BeginCallback();
            try
            {
                // GTK leaves a popover to who gave it its parent (first, as a
                // PopoverMenu still uses the window)
                void* next_;
                for (
                    var child_ = gtk_widget_get_first_child(window_);
                    child_ is not null;
                    child_ = next_
                )
                {
                    next_ = gtk_widget_get_next_sibling(child_);
                    if (GetExistingInstance((IntPtr)child_) is Popover)
                    {
                        gtk_widget_unparent(child_);
                    }
                }
                // it doesn't get any more events (GTK removes them only when it
                // finalizes the window)
                foreach (var controller in GetControllers(window_))
                {
                    gtk_widget_remove_controller(window_, (void*)controller.UnsafeHandle);
                    GC.KeepAlive(controller);
                }

                // (gtk_window_dispose() unparents the child and the title bar)
                if (!DisposeApplicationWindow(window_))
                {
                    g_object_run_dispose(window_);
                }
            }
            catch (Exception ex)
            {
                GMarshal.PushUnhandledException(ex);
            }
            finally
            {
                GMarshal.EndCallback(pending);
            }
            return Runtime.Boolean.False; // G_SOURCE_REMOVE
        }

        // Disposes an ApplicationWindow without gtk_application_window_dispose(): its
        // functions don't expect to be called afterwards (e.g. the setter of
        // ShowMenubar would crash), but C# code can still do that. (Not if a class
        // overrides dispose, as that has to be called.)
        static bool DisposeApplicationWindow(void* window_)
        {
            if (GetExistingInstance((IntPtr)window_) is not ApplicationWindow)
            {
                return false;
            }
            var class_ = *(GObject.ObjectClass.UnmanagedStruct**)window_;
            var applicationWindowClass_ = (GObject.ObjectClass.UnmanagedStruct*)g_type_class_peek(
                gtk_application_window_get_type()
            );
            if ((IntPtr)class_->Dispose != (IntPtr)applicationWindowClass_->Dispose)
            {
                return false;
            }
            // what it does, too: without the menu bar and the help overlay (no handler
            // or binding is notified: they are gone when notifications go on)
            g_object_freeze_notify(window_);
            gtk_application_window_set_show_menubar(window_, Runtime.Boolean.False);
            gtk_application_window_set_help_overlay(window_, null);
            var windowClass_ = (GObject.ObjectClass.UnmanagedStruct*)g_type_class_peek(
                gtk_window_get_type()
            );
            windowClass_->Dispose((Object.UnmanagedStruct*)window_);
            g_object_thaw_notify(window_);
            ReplaceActions(window_);
            return true;
        }

        // Actions have handlers that use the window. C# code can still look one up
        // (e.g. to enable it after an await), so it gets one without handlers.
        static void ReplaceActions(void* window_)
        {
            var names_ = g_action_group_list_actions(window_);
            for (var name_ = names_; *name_ is not null; name_++)
            {
                var action_ = g_action_map_lookup_action(window_, *name_);
                if (GetExistingInstance((IntPtr)action_) is null)
                {
                    continue;
                }
                var type_ = g_action_get_parameter_type(action_);
                var state_ = g_action_get_state(action_);
                var copy_ = state_ is null
                    ? g_simple_action_new(*name_, type_)
                    : g_simple_action_new_stateful(*name_, type_, state_);
                if (state_ is not null)
                {
                    g_variant_unref(state_);
                }
                g_simple_action_set_enabled(copy_, g_action_get_enabled(action_));
                g_action_map_add_action(window_, copy_);
                g_object_unref(copy_);
            }
            g_strfreev(names_);
        }

        // the C# objects of the event controllers of a widget, if they have one
        static System.Collections.Generic.List<Object> GetControllers(void* widget_)
        {
            var controllers = new System.Collections.Generic.List<Object>();
            var list_ = gtk_widget_observe_controllers(widget_);
            for (uint i = 0; g_list_model_get_item(list_, i) is var item_ && item_ is not null; i++)
            {
                if (GetExistingInstance((IntPtr)item_) is { } controller)
                {
                    controllers.Add(controller);
                }
                g_object_unref(item_);
            }
            g_object_unref(list_);
            return controllers;
        }

        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        static void g_object_unref_(void* object_) => g_object_unref(object_);

        [DllImport("glib-2.0")]
        static extern uint g_idle_add_full(
            int priority,
            delegate* unmanaged[Cdecl]<void*, Runtime.Boolean> function,
            void* data,
            delegate* unmanaged[Cdecl]<void*, void> notify
        );

        [DllImport("gio-2.0")]
        static extern void* g_list_model_get_item(void* list, uint position);

        [DllImport("glib-2.0")]
        static extern void g_strfreev(byte** strings);

        [DllImport("glib-2.0")]
        static extern void g_variant_unref(void* variant);

        [DllImport("gio-2.0")]
        static extern byte** g_action_group_list_actions(void* group);

        [DllImport("gio-2.0")]
        static extern void* g_action_map_lookup_action(void* map, byte* name);

        [DllImport("gio-2.0")]
        static extern void g_action_map_add_action(void* map, void* action);

        [DllImport("gio-2.0")]
        static extern void* g_action_get_parameter_type(void* action);

        [DllImport("gio-2.0")]
        static extern void* g_action_get_state(void* action);

        [DllImport("gio-2.0")]
        static extern Runtime.Boolean g_action_get_enabled(void* action);

        [DllImport("gio-2.0")]
        static extern void* g_simple_action_new(byte* name, void* parameterType);

        [DllImport("gio-2.0")]
        static extern void* g_simple_action_new_stateful(
            byte* name,
            void* parameterType,
            void* state
        );

        [DllImport("gio-2.0")]
        static extern void g_simple_action_set_enabled(void* action, Runtime.Boolean enabled);

        [DllImport("gobject-2.0")]
        static extern void* g_type_class_peek(GType type);

        [DllImport("gobject-2.0")]
        static extern void g_object_freeze_notify(void* object_);

        [DllImport("gobject-2.0")]
        static extern void g_object_thaw_notify(void* object_);

        [DllImport("gtk-4")]
        static extern GType gtk_application_window_get_type();

        [DllImport("gtk-4")]
        static extern void gtk_application_window_set_show_menubar(
            void* window,
            Runtime.Boolean showMenubar
        );

        [DllImport("gtk-4")]
        static extern void gtk_application_window_set_help_overlay(void* window, void* helpOverlay);

        [DllImport("gtk-4")]
        static extern void* gtk_widget_observe_controllers(void* widget);

        [DllImport("gtk-4")]
        static extern void gtk_widget_remove_controller(void* widget, void* controller);

        [DllImport("gtk-4")]
        static extern void* gtk_widget_get_first_child(void* widget);

        [DllImport("gtk-4")]
        static extern void* gtk_widget_get_next_sibling(void* widget);

        [DllImport("gtk-4")]
        static extern void gtk_widget_unparent(void* widget);

        [DllImport("gobject-2.0")]
        static extern void* g_object_ref(void* object_);

        [DllImport("gobject-2.0")]
        static extern void g_object_unref(void* object_);

        [DllImport("gobject-2.0")]
        static extern void g_object_run_dispose(void* object_);
    }
}
