// SPDX-License-Identifier: MIT

// the program of doc/articles/getting-started.md, as it is there (but in a
// namespace); test/package-smoke.sh builds it with the NuGet packages and
// runs it

using GISharp.Lib.GObject;
using GISharp.Lib.Gtk;
using GISharp.Runtime;
using Application = GISharp.Lib.Gtk.Application; // (not GISharp.Lib.Gio.Application)
using Object = GISharp.Lib.GObject.Object; // (not System.Object)

namespace GISharp.Test.Gtk.Docs.GettingStarted;

[GType("HelloCounter")]
public sealed partial class Counter : Object
{
    [GProperty("count")]
    public partial int Count { get; set; }
}

[GType("HelloApplication")]
public sealed partial class HelloApplication : Application
{
    protected override void DoActivate()
    {
        base.DoActivate();
        var counter = new Counter();
        var button = new Button();
        // (GLib converts the number to a string)
        counter.BindProperty("count", button, "label", BindingFlags.SyncCreate);
        button.ClickedSignal += _ => counter.Count++;
        new ApplicationWindow(this) { Title = "Hello", Child = button }.Present();
    }
}

public static class Program
{
    public static int Main(string[] args)
    {
        using var app = new HelloApplication();
        return app.Run(args);
    }
}
