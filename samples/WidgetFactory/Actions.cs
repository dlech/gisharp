// SPDX-License-Identifier: LGPL-2.0-or-later
//
// The actions of widget-factory.c: those of the application (main()) and
// of the window (activate()), and their accelerators.
// Copyright (C) 2011 Canonical Ltd (the original C program)

using System;
using System.Linq;
using GISharp.Lib.Gdk;
using GISharp.Lib.Gio;
using GISharp.Lib.GLib;
using GISharp.Lib.GObject;
using GISharp.Lib.Gtk;
using GISharp.Runtime;
using Application = GISharp.Lib.Gtk.Application;
using Window = GISharp.Lib.Gtk.Window;

namespace GISharp.Samples.WidgetFactory
{
    static partial class Program
    {
        /// <summary>
        /// An action of an action map, as a GActionEntry: its name, its
        /// activate handler, the type of its parameter, its state (in the
        /// GVariant text format) and its change-state handler.
        /// </summary>
        sealed record ActionEntry(
            string Name,
            Action<SimpleAction, Variant?>? Activate = null,
            string? ParameterType = null,
            string? State = null,
            Action<SimpleAction, Variant?>? ChangeState = null
        );

        // as g_action_map_add_action_entries()
        static void AddActionEntries(IActionMap map, params ActionEntry[] entries)
        {
            foreach (var entry in entries)
            {
                using var parameterType = entry.ParameterType is null
                    ? null
                    : new VariantType(entry.ParameterType);
                var action = entry.State is null
                    ? new SimpleAction(entry.Name, parameterType)
                    : new SimpleAction(entry.Name, parameterType, Variant.Parse(null, entry.State));
                if (entry.Activate is { } activate)
                {
                    action.ActivateSignal += (a, p) => activate(a, p);
                }
                if (entry.ChangeState is { } changeState)
                {
                    action.ChangeStateSignal += (a, v) => changeState(a, v);
                }
                map.AddAction(action);
            }
        }

        static void AddApplicationActions(Application app)
        {
            AddActionEntries(
                app,
                new("about", (_, _) => ActivateAbout(app)),
                new("shortcuts", (_, _) => ActivateShortcutsWindow(app)),
                new("quit", (_, _) => ActivateQuit(app)),
                new("inspector", (_, _) => Window.SetInteractiveDebugging(true)),
                new("main", ParameterType: "s", State: "'steak'"),
                new("wine", State: "false"),
                new("beer", State: "false"),
                new("water", State: "true"),
                new("dessert", ParameterType: "s", State: "'bars'"),
                new("pay", ParameterType: "s"),
                new("share", ActivateAction),
                new("labels", ActivateAction),
                new("new", ActivateAction),
                new("open", (_, _) => ActivateOpenFile()),
                new("open-in", ActivateAction),
                new("open-tab", ActivateAction),
                new("open-window", ActivateAction),
                new("save", ActivateAction),
                new("save-as", ActivateAction),
                new("cut", ActivateAction),
                new("copy", ActivateAction),
                new("paste", ActivateAction),
                new("pin", ToggleAction, State: "true"),
                new("size", SelectAction, "s", "'medium'"),
                new("berk", ToggleAction, State: "true"),
                new("broni", ToggleAction, State: "true"),
                new("drutt", ToggleAction, State: "true"),
                new("upstairs", ToggleAction, State: "true"),
                new("option-a", ActivateAction),
                new("option-b", ActivateAction),
                new("option-c", ActivateAction),
                new("option-d", ActivateAction),
                new("check-on", State: "true"),
                new("check-off", State: "false"),
                new("radio-x", ParameterType: "s", State: "'x'"),
                new("check-on-disabled", State: "true"),
                new("check-off-disabled", State: "false"),
                new("radio-x-disabled", ParameterType: "s", State: "'x'")
            );
            foreach (
                var name in new[]
                {
                    "wine",
                    "check-on-disabled",
                    "check-off-disabled",
                    "radio-x-disabled",
                }
            )
            {
                ((SimpleAction)app.LookupAction(name)!).SetEnabled(false);
            }
        }

        static void ActivateAction(SimpleAction action, Variant? parameter) =>
            Console.WriteLine($"Activate action {action.Name}");

        static void SelectAction(SimpleAction action, Variant? parameter)
        {
            Console.WriteLine($"Select action {action.Name} value {(string)parameter!}");
            action.SetState(parameter!);
        }

        static void ToggleAction(SimpleAction action, Variant? parameter)
        {
            var state = (bool)action.State!;
            Console.WriteLine($"Toggle action {action.Name} to {(state ? "false" : "true")}");
            action.SetState(new Variant(!state));
        }

        // the window's actions, and the accelerators of the application's
        // and the window's actions
        static void AddWindowActions(Application app, ApplicationWindow window)
        {
            AddActionEntries(
                window,
                new("dark", State: "false", ChangeState: ChangeDarkState),
                new("theme", ParameterType: "s", State: "'current'", ChangeState: ChangeThemeState),
                new("transition", State: "true", ChangeState: ChangeTransitionState),
                new("search", (_, _) => ActivateSearch()),
                new("delete", (_, _) => ActivateDelete()),
                new("busy", (_, _) => GetBusy(window)),
                new("fullscreen", State: "false", ChangeState: (a, s) =>
                    ChangeFullscreen(a, s, window)
                ),
                new("background", (_, _) => ActivateBackground()),
                new("open", (_, _) => ActivateOpen()),
                new("record", (_, _) => ActivateRecord()),
                new("lock", (_, _) => ActivateLock()),
                new("print", (_, _) => ActivatePrint(window))
            );

            // (the accelerators of these are only in the window, after
            // those of its widgets, e.g. Delete of the text views)
            var controller = new ShortcutController { PropagationPhase = PropagationPhase.Bubble };
            controller.SetStaticName("widget-factory-late-accels");
            foreach (var (action, accel) in LateAccels)
            {
                if (!Accelerator.TryParse(accel, out var key, out var mods))
                {
                    throw new ArgumentException($"bad accelerator {accel}");
                }
                controller.AddShortcut(
                    new Shortcut(new KeyvalTrigger(key, mods), new NamedAction(action))
                );
            }
            window.AddController(controller);

            foreach (var (action, accel) in Accels)
            {
                using var accels = new Strv<Utf8>(accel);
                app.SetAccelsForAction(action, accels);
            }
        }

        static readonly (string Action, string Accel)[] Accels =
        [
            ("app.about", "F1"),
            ("app.shortcuts", "<Control>question"),
            ("app.quit", "<Control>q"),
            ("app.open-in", "<Control>n"),
            ("win.dark", "<Control>d"),
            ("win.search", "<Control>s"),
            ("win.background", "<Control>b"),
            ("win.open", "<Control>o"),
            ("win.record", "<Control>r"),
            ("win.lock", "<Control>l"),
            ("win.fullscreen", "F11"),
        ];

        static readonly (string Action, string Accel)[] LateAccels =
        [
            ("app.cut", "<Control>x"),
            ("app.copy", "<Control>c"),
            ("app.paste", "<Control>v"),
            ("win.delete", "Delete"),
        ];

        static void ChangeDarkState(SimpleAction action, Variant? state)
        {
            Settings.Default!.SetProperty(
                "gtk-interface-color-scheme",
                (bool)state! ? InterfaceColorScheme.Dark : InterfaceColorScheme.Light
            );
            action.SetState(state!);
        }

        static void ChangeThemeState(SimpleAction action, Variant? state)
        {
            action.SetState(state!);
            (InterfaceColorScheme, InterfaceContrast)? theme = (string)state! switch
            {
                "default" => (InterfaceColorScheme.Light, InterfaceContrast.NoPreference),
                "dark" => (InterfaceColorScheme.Dark, InterfaceContrast.NoPreference),
                "hc" => (InterfaceColorScheme.Light, InterfaceContrast.More),
                "hc-dark" => (InterfaceColorScheme.Dark, InterfaceContrast.More),
                _ => null,
            };
            if (theme is var (colorScheme, contrast))
            {
                var settings = Settings.Default!;
                settings.SetProperty("gtk-interface-color-scheme", colorScheme);
                settings.SetProperty("gtk-interface-contrast", contrast);
            }
        }

        static void ChangeFullscreen(SimpleAction action, Variant? state, Window window)
        {
            if ((bool)state!)
            {
                window.Fullscreen();
            }
            else
            {
                window.Unfullscreen();
            }
            action.SetState(state!);
        }

        static void ChangeTransitionState(SimpleAction action, Variant? state)
        {
            pageStack!.TransitionType = (bool)state!
                ? StackTransitionType.Crossfade
                : StackTransitionType.None;
            action.SetState(state!);
        }

        static void GetBusy(ApplicationWindow window)
        {
            var app = window.Application!;
            app.MarkBusy();
            using var cursor = new Cursor("wait", null);
            window.Surface!.Cursor = cursor;
            // (the window may be gone by then)
            Timeout.Add(5000, () =>
            {
                window.Sensitive = true;
                if (window.Surface is { } surface)
                {
                    surface.Cursor = null;
                }
                app.UnmarkBusy();
                return false;
            });
            window.Sensitive = false;
        }

        static void ActivateSearch()
        {
            if (currentPage == 2)
            {
                searchBar!.SearchMode = true;
            }
        }

        static void ActivateDelete()
        {
            Console.WriteLine("Activate action delete");
            if (currentPage == 2)
            {
                infoBar!.Visible = true;
            }
        }

        static void ActivateBackground()
        {
            if (currentPage == 2)
            {
                // TODO: populating the flow box
                selectionDialog!.Visible = true;
            }
        }

        static async void ActivateOpenFile()
        {
            try
            {
                using var dialog = new FileDialog();
                using var file = await dialog.OpenAsync(null, null);
                Console.Write($"File selected: {file.Path}");
            }
            catch (GISharp.Lib.GLib.Error.Exception)
            {
                // (dismissed)
            }
            catch (Exception ex)
            {
                // (async void: not to crash the program)
                Console.Error.WriteLine(ex);
            }
        }

        static void ActivateOpen()
        {
            if (currentPage == 3)
            {
                // (the C program emits "clicked", which a GtkMenuButton
                // does not have)
                openMenuButton!.Popup();
            }
        }

        static void ActivateRecord()
        {
            if (currentPage == 3)
            {
                recordButton!.Emit(Signal.Lookup<Button>("clicked"));
            }
        }

        static void ActivateLock()
        {
            if (currentPage == 3)
            {
                lockButton!.Emit(Signal.Lookup<Button>("clicked"));
            }
        }

        static void ActivateShortcutsWindow(Application app)
        {
            var window = app.ActiveWindow!;
            openMenuButton!.Popdown();
            window.ActivateAction("win.show-help-overlay", null);
        }

        static void ActivateQuit(Application app)
        {
            foreach (var window in app.Windows.ToArray())
            {
                window.Destroy();
            }
        }

        // TODO: the system information of the about dialog (the versions of
        // the libraries, the display and the renderer)
        static void ActivateAbout(Application app)
        {
            openMenuButton!.Popdown();
            using var logoFile = IFile.NewForUri(
                $"resource://{ResourcePrefix}/icons/scalable/apps/org.gtk.WidgetFactory4.svg"
            );
            var dialog = new AboutDialog
            {
                TransientFor = app.ActiveWindow,
                Modal = true,
                ProgramName = "GTK Widget Factory",
                Version =
                    $"{AppVersion}\nRunning against GTK {GISharp.Lib.Gtk.Version.RunTimeVersion}",
                Copyright = "© 1997—2024 The GTK Team",
                LicenseType = License.Lgpl21,
                Website = "http://www.gtk.org",
                Comments = "Program to demonstrate GTK themes and widgets",
                Logo = new IconPaintable(logoFile, 64, 1),
                Title = "About GTK Widget Factory",
            };
            using var authors = new Strv<Utf8>("Andrea Cimitan", "Cosimo Cecchi");
            dialog.Authors = authors;
            using var maintainers = new Strv<Utf8>("The GTK Team");
            dialog.AddCreditSection("Maintained by", maintainers);
            dialog.Present();
        }

        // TODO: printing, which needs Gsk and cairo, which are not bound yet
        static void ActivatePrint(Window window) =>
            Console.WriteLine("Printing is not ported yet (it needs Gsk and cairo).");
    }
}
