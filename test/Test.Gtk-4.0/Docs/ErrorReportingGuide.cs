// SPDX-License-Identifier: MIT

// the example of doc/articles/application.md about exceptions, as it is there
// (but in a namespace); ApplicationGuideTests runs it

using System;
using GISharp.Lib.GLib;

namespace GISharp.Test.Gtk.Docs.ApplicationGuide;

public static class ErrorReporting
{
    // call it once, before Run()
    public static void Start() => MainLoop.UnhandledException += OnUnhandledException;

    public static void OnUnhandledException(object? sender, MainLoopUnhandledExceptionEventArgs e)
    {
        Console.Error.WriteLine(e.Exception);
        // go on after errors that the application can live with
        e.Handled = e.Exception is System.IO.IOException;
    }
}
