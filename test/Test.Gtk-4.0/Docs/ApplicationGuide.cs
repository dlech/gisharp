// SPDX-License-Identifier: MIT

// the examples of doc/articles/application.md, as they are there (but in a
// namespace); ApplicationGuideTests runs them

using System;
using GISharp.Lib.Gio;
using GISharp.Lib.GObject;
using GISharp.Lib.Gtk;
using GISharp.Runtime;
using Application = GISharp.Lib.Gtk.Application; // (not GISharp.Lib.Gio.Application)
using Task = System.Threading.Tasks.Task; // (not GISharp.Lib.Gio.Task)

namespace GISharp.Test.Gtk.Docs.ApplicationGuide;

[GType("MyAppApplication")]
public sealed partial class MyApplication : Application
{
    Label? status;

    protected override void DoConstructed()
    {
        base.DoConstructed();
        ApplicationId = "org.example.MyApp";
        Flags = ApplicationFlags.NonUnique;
    }

    // once, when the application starts
    protected override void DoStartup()
    {
        base.DoStartup();
        // (what doesn't need a window, e.g. actions)
    }

    // each time that it is activated, e.g. launched
    protected override void DoActivate()
    {
        base.DoActivate();
        if (ActiveWindow is { } window)
        {
            window.Present();
            return;
        }
        status = new Label("Loading…");
        var newWindow = new ApplicationWindow(this) { Title = "My app", Child = status };
        newWindow.Present();
        _ = LoadAsync();
    }

    async Task LoadAsync()
    {
        try
        {
            await Task.Delay(100);
            // (on the main thread again, where GTK can be used)
            status!.Text = "Ready";
        }
        catch (Exception ex)
        {
            status!.Text = ex.Message;
        }
    }
}

public static class Program
{
    public static int Main(string[] args)
    {
        using var app = new MyApplication();
        return app.Run(args);
    }
}

public static class ErrorReporting
{
    public static int RunReportingErrors(GISharp.Lib.Gio.Application app, string[] args)
    {
        try
        {
            return app.Run(args);
        }
        catch (UnhandledException ex)
        {
            // (ex.InnerException is the exception of the override or handler)
            Console.Error.WriteLine(ex.InnerException);
            return 1;
        }
    }
}

public static class Background
{
    // the application runs at least until this is done
    public static async Task RunToEndAsync(Application app, System.Func<Task> work)
    {
        app.Hold();
        try
        {
            await work();
        }
        finally
        {
            app.Release();
        }
    }
}
