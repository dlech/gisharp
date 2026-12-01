// SPDX-License-Identifier: LGPL-2.0-or-later
//
// The window of widget-factory.c: the widgets of the UI definition that the
// actions use, the page that is shown, and the dialogs.
// Copyright (C) 2011 Canonical Ltd (the original C program)

using GISharp.Lib.Gio;
using GISharp.Lib.GLib;
using GISharp.Lib.GObject;
using GISharp.Lib.Gtk;

namespace GISharp.Samples.WidgetFactory
{
    static partial class Program
    {
        // (the C program keeps these as data of the window, but there is
        // only ever one window)
        static Stack? pageStack;
        static int currentPage;
        static SearchBar? searchBar;
        static InfoBar? infoBar;
        static Dialog? selectionDialog;
        static MenuButton? openMenuButton;
        static Button? recordButton;
        static Button? lockButton;

        static T Get<T>(Builder builder, string name)
            where T : Object => (T)builder.GetObject(name)!;

        // TODO: the rest of activate() of the C program: the pulses of the
        // progress bars and entries (adjustment1, adjustment3,
        // extra_info_entry), the reset and dismiss buttons of page 2, the
        // list box (row-activated, the selection mode switch, the image and
        // dialogs of its rows, listboxrow5button), the tree model of
        // charletree, the colors of the color chooser, the page combo and its
        // range spin buttons, the tool buttons of tooltextview, the OSD frame,
        // the icon view and its buttons, the format of the scales, the
        // context popover, the video, the textures of the notebooks, the open
        // popover and the context menu of textview1
        static void SetUpWindow(Builder builder, ApplicationWindow window)
        {
            var statusbar = Get<Statusbar>(builder, "statusbar");
            statusbar.Push(0, "All systems are operating normally.");
            window.AddAction(new PropertyAction("statusbar", statusbar, "visible"));
            window.AddAction(
                new PropertyAction("toolbar", Get<Widget>(builder, "toolbar"), "visible")
            );

            searchBar = Get<SearchBar>(builder, "searchbar");

            infoBar = Get<InfoBar>(builder, "infobar");
            infoBar.ResponseSignal += (bar, responseId) =>
            {
                if (responseId == (int)ResponseType.Close)
                {
                    bar.Visible = false;
                }
            };

            foreach (var (dialogName, buttonName) in Dialogs)
            {
                var dialog = Get<Dialog>(builder, dialogName);
                dialog.ResponseSignal += (d, _) => d.Visible = false;
                Get<Button>(builder, buttonName).ClickedSignal += _ => dialog.Visible = true;
            }
            var preferenceDialog = Get<Dialog>(builder, "preference_dialog");
            Get<Button>(builder, "circular_button").ClickedSignal += _ =>
                preferenceDialog.Visible = true;

            var stack = Get<Stack>(builder, "toplevel_stack");
            Get<Button>(builder, "act_action_dialog").ClickedSignal += _ => Timeout.Add(1000, () =>
                {
                    SetNeedsAttention(stack.GetChildByName("page3")!, true);
                    return false;
                });
            stack.NotifySignal += (_, pspec) =>
            {
                if (pspec.Name == "visible-child-name")
                {
                    PageChanged(stack);
                }
            };
            PageChanged(stack);
            pageStack = stack;

            selectionDialog = Get<Dialog>(builder, "selection_dialog");
            // TODO: setting the background (of text3) to the selected image,
            // and populating the flow box
            selectionDialog.ResponseSignal += (dialog, _) => dialog.Visible = false;
            Get<Button>(builder, "selection_dialog_button").ClickedSignal += _ =>
                selectionDialog.Visible = true;

            openMenuButton = Get<MenuButton>(builder, "open_menubutton");
            recordButton = Get<Button>(builder, "record_button");
            // (locking disables the lock box, and the open and record
            // actions of the window)
            var permission = TestPermission.New();
            permission.BindProperty(
                "allowed",
                Get<Widget>(builder, "lockbox"),
                "sensitive",
                BindingFlags.SyncCreate
            );
            foreach (var name in new[] { "open", "record" })
            {
                permission.BindProperty(
                    "allowed",
                    (Object)window.LookupAction(name)!,
                    "enabled",
                    BindingFlags.SyncCreate
                );
            }
            var lockButtonWidget = Get<LockButton>(builder, "lockbutton");
            lockButtonWidget.Permission = permission;
            lockButton = lockButtonWidget;
        }

        // the dialogs that a button shows, and that hide on any response
        static readonly (string Dialog, string Button)[] Dialogs =
        [
            ("info_dialog", "info_dialog_button"),
            ("action_dialog", "action_dialog_button"),
            ("preference_dialog", "preference_dialog_button"),
        ];

        static void SetNeedsAttention(Widget page, bool needsAttention)
        {
            var stack = (Stack)page.Parent!;
            stack.GetPage(page).NeedsAttention = needsAttention;
        }

        static void PageChanged(Stack stack)
        {
            if (stack.InDestruction())
            {
                return;
            }

            // TODO: the view of the help overlay (a GtkShortcutsWindow, which
            // is not bound yet) is the page

            switch (stack.VisibleChildName)
            {
                case "page1":
                    currentPage = 1;
                    break;
                case "page2":
                    currentPage = 2;
                    break;
                case "page3":
                    currentPage = 3;
                    SetNeedsAttention(stack.VisibleChild!, false);
                    break;
            }
        }
    }
}
