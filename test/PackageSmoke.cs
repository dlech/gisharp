// SPDX-License-Identifier: MIT

// test/package-smoke.sh adds this file to the program of
// doc/articles/getting-started.md: it clicks the button and checks the label

using System.Runtime.CompilerServices;
using GISharp.Lib.GLib;
using GISharp.Lib.GObject;
using GISharp.Lib.Gtk;

static class PackageSmoke
{
    [ModuleInitializer]
    internal static void Start() => Idle.Add(Check, GISharp.Lib.GLib.Priority.Low);

    // (runs in the main loop, after the application was activated)
    static bool Check()
    {
        var app = (Application)GISharp.Lib.Gio.Application.Default!;
        var button = (Button)app.ActiveWindow!.Child!;
        var before = button.Label;
        button.Emit(Signal.Lookup<Button>("clicked"));
        Console.WriteLine(
            (before, button.Label) == ("0", "1") ? "PASSED" : $"{before}, {button.Label}"
        );
        app.Quit();
        return false;
    }
}
