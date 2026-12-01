// SPDX-License-Identifier: LGPL-2.0-or-later
//
// A C# port of GTK's widget-factory demo (demos/widget-factory/widget-factory.c,
// GTK 4.22.4): a collection of widgets, for easy theme testing.
//
// Copyright (C) 2011 Canonical Ltd (the original C program, by Andrea Cimitan)

using System;
using System.IO;
using System.Reflection;
using GISharp.Lib.Gio;
using GISharp.Lib.GLib;
using GISharp.Lib.GObject;
using GISharp.Lib.Gtk;
using Application = GISharp.Lib.Gtk.Application;
using Object = GISharp.Lib.GObject.Object;

namespace GISharp.Samples.WidgetFactory
{
    static partial class Program
    {
        const string ResourcePrefix = "/org/gtk/WidgetFactory4";

        // (the C program's is GTK's version, PACKAGE_VERSION)
        static readonly string AppVersion = typeof(Program)
            .Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion.Split('+')[0]
            ?? "";

        static int Main(string[] args)
        {
            RegisterResources();

            using var app = new Application("org.gtk.WidgetFactory4", ApplicationFlags.NonUnique);
            app.Version = AppVersion;
            AddApplicationActions(app);
            app.ActivateSignal += _ => Activate(app);

            // (for automated runs, as the C program)
            if (Environment.GetEnvironmentVariable("GTK_DEBUG_AUTO_QUIT") is not null)
            {
                Timeout.Add(500, () =>
                {
                    app.Quit();
                    return false;
                });
            }

            return app.Run(args);
        }

        // the resources of the program (the UI definition, CSS, icons and
        // images), compiled by glib-compile-resources at build time and
        // embedded in the assembly
        static void RegisterResources()
        {
            using var stream = typeof(Program).Assembly.GetManifestResourceStream(
                "widget-factory.gresource"
            )!;
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            using var bytes = new Bytes(memory.ToArray());
            Resources.Register(new Resource(bytes));
        }

        static void Activate(Application app)
        {
            // (MyTextView is a type of the UI definition)
            _ = typeof(MyTextView).ToGType();

            if (app.ActiveWindow is { } activeWindow)
            {
                activeWindow.Present();
                return;
            }

            var provider = new CssProvider();
            provider.LoadFromResource($"{ResourcePrefix}/widget-factory.css");
            StyleContext.AddProviderForDisplay(
                GISharp.Lib.Gdk.Display.Default!,
                provider,
                600 // GTK_STYLE_PROVIDER_PRIORITY_APPLICATION
            );

            using var builder = new Builder();
            builder.Scope = NewScope();

            foreach (var (iconName, resourcePath) in SymbolicIcons)
            {
                AddSymbolic(builder, iconName, resourcePath);
            }

            builder.AddFromResource($"{ResourcePrefix}/widget-factory.ui");

            var window = (ApplicationWindow)builder.GetObject("window")!;
            app.AddWindow(window);
            AddWindowActions(app, window);
            SetUpWindow(builder, window);
            window.Present();
        }

        // the icons that the UI definition refers to by name, from GTK's and
        // the program's resources
        static readonly (string IconName, string ResourcePath)[] SymbolicIcons =
        [
            ("open-menu-symbolic", "/org/gtk/libgtk/icons/open-menu-symbolic.svg"),
            ("view-refresh-symbolic", "/org/gtk/libgtk/icons/view-refresh-symbolic.svg"),
            ("window-close-symbolic", "/org/gtk/libgtk/icons/window-close-symbolic.svg"),
            ("emblem-system-symbolic", "/org/gtk/libgtk/icons/emblem-system-symbolic.svg"),
            ("object-select-symbolic", "/org/gtk/libgtk/icons/object-select-symbolic.svg"),
            (
                "appointment-soon-symbolic",
                $"{ResourcePrefix}/icons/scalable/status/appointment-soon-symbolic.svg"
            ),
            (
                "document-new-symbolic",
                $"{ResourcePrefix}/icons/scalable/actions/document-new-symbolic.svg"
            ),
            ("document-save-symbolic", "/org/gtk/libgtk/icons/document-save-symbolic.svg"),
            ("edit-find-symbolic", "/org/gtk/libgtk/icons/edit-find-symbolic.svg"),
            ("insert-image-symbolic", "/org/gtk/libgtk/icons/insert-image-symbolic.svg"),
            ("zoom-out-symbolic", $"{ResourcePrefix}/icons/scalable/actions/zoom-out-symbolic.svg"),
            ("zoom-in-symbolic", $"{ResourcePrefix}/icons/scalable/actions/zoom-in-symbolic.svg"),
            (
                "zoom-original-symbolic",
                $"{ResourcePrefix}/icons/scalable/actions/zoom-original-symbolic.svg"
            ),
            ("media-record-symbolic", "/org/gtk/libgtk/icons/media-record-symbolic.svg"),
            ("view-grid-symbolic", "/org/gtk/libgtk/icons/view-grid-symbolic.svg"),
            ("view-list-symbolic", "/org/gtk/libgtk/icons/view-list-symbolic.svg"),
            ("view-more-symbolic", "/org/gtk/libgtk/icons/view-more-symbolic.svg"),
            ("document-open-symbolic", "/org/gtk/libgtk/icons/document-open-symbolic.svg"),
            ("send-to-symbolic", $"{ResourcePrefix}/icons/scalable/actions/send-to-symbolic.svg"),
            (
                "view-fullscreen-symbolic",
                $"{ResourcePrefix}/icons/scalable/actions/view-fullscreen-symbolic.svg"
            ),
            (
                "start-new-symbolic",
                $"{ResourcePrefix}/icons/scalable/actions/star-new-symbolic.svg"
            ),
            ("edit-cut-symbolic", "/org/gtk/libgtk/icons/edit-cut-symbolic.svg"),
            ("edit-copy-symbolic", "/org/gtk/libgtk/icons/edit-copy-symbolic.svg"),
            ("edit-paste-symbolic", "/org/gtk/libgtk/icons/edit-paste-symbolic.svg"),
            ("edit-delete-symbolic", "/org/gtk/libgtk/icons/edit-delete-symbolic.svg"),
            ("go-previous-symbolic", "/org/gtk/libgtk/icons/go-previous-symbolic.svg"),
            ("go-next-symbolic", "/org/gtk/libgtk/icons/go-next-symbolic.svg"),
            ("emblem-important-symbolic", "/org/gtk/libgtk/icons/emblem-important-symbolic.svg"),
        ];

        static void AddSymbolic(Builder builder, string iconName, string resourcePath)
        {
            using var file = IFile.NewForUri($"resource://{resourcePath}");
            using var paintable = new IconPaintable(file, 16, 1);
            builder.ExposeObject(iconName, paintable);
        }
    }
}
