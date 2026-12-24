# Writing an application

A GTK program is usually a subclass of `GISharp.Lib.Gtk.Application`: GTK
calls its virtual methods when the program starts and when it is
activated, and `Run()` runs the main loop until the last window closes.

## The application class

```csharp
using System;
using GISharp.Lib.Gio;
using GISharp.Lib.GObject;
using GISharp.Lib.Gtk;
using GISharp.Runtime;
using Application = GISharp.Lib.Gtk.Application; // (not GISharp.Lib.Gio.Application)
using Task = System.Threading.Tasks.Task; // (not GISharp.Lib.Gio.Task)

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
```

- The class is a GObject class (see [Defining a GObject class in
  C#](define-a-class.md)): `[GType]`, `partial`, and no constructor of its
  own. The generator writes the constructor without parameters; set the
  application ID and flags in `DoConstructed()`, as here (or by its
  `ConstructProperties`, which has the parent's properties too, when
  creating it).
- `DoStartup()` runs once, in the first instance of the program, and
  `DoActivate()` each time that it is activated (launched, or launched
  again while it runs, which activates the first instance unless the flags
  say `NonUnique`). Both overrides call the base method first:
  `GtkApplication`'s startup initializes GTK, and GLib reports a missing
  chain-up of `startup` as a critical (the analyzer reports it too,
  GI1107).
- `Run(args)` returns the exit status for `Main()`.

## Awaiting under Run()

`Run(args)` (and `Run()` without arguments) makes the default main
context the `SynchronizationContext` of its thread while it runs. So an
`await` in code that the main loop runs (an override, a signal handler, or
an async method started from them) resumes on the main thread, where GTK
can be used, as in `LoadAsync()` above. `Run()` restores the previous
`SynchronizationContext` when it returns.

An async method that returns a `Task` that nothing awaits (`_ =
LoadAsync()`) keeps its exception in that task, where nobody sees it:
catch it in the method, as above.

## When Run() ends

`Run()` ends when the last window of the application is closed, also while a
method still awaits something: the code after that `await` then never runs, so a
file that is being saved may not be. `Hold()` keeps the application running
until `Release()`:

```csharp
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
```

The same goes for an application that has no window yet: without a window or
`Hold()` at the end of `DoActivate()`, `Run()` ends at once. `Quit()` ends it
in any case.

## Exceptions in overrides and signal handlers

GLib calls an override or a signal handler from C, which an exception
can't unwind. GISharp catches it there and passes it on to the managed code
that is waiting:

- If the callback was called because of a call of yours, that call throws
  it: for example `Emit()`, or a method that runs a filter function.
- Otherwise the main loop called it, for example for a click, a timeout, or
  the code after an `await` in an `async void` handler. The application
  stops, and `Run()` throws it at once.

Either throws a `GISharp.Runtime.UnhandledException` whose `InnerException`
is the exception, with its stack trace. If several callbacks of the call
threw, it is an `AggregateException`. Since an exception that leaves
`Main()` ends the process, an exception that nothing catches in a handler
ends an application with a full report, as in any other .NET program.

To log such exceptions, or to go on after some of them, handle
`MainLoop.UnhandledException`. It is raised before the loop stops, and the
application goes on if a handler sets `Handled`:

```csharp
using System;
using GISharp.Lib.GLib;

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
```

- After `Handled`, the handler that threw isn't resumed: what it hadn't done
  yet isn't done. A timeout is called again after its next interval; an idle
  function, or that of another source, counts as having returned `false`.
- An exception that the handler of the event throws stops the application
  too; `Run()` then throws both.
- After `Run()` threw, the application can't be run again (a `MainLoop` can).
- The event isn't raised for an exception that a call of yours throws, nor
  for a `Task` that nobody awaits (that is
  `TaskScheduler.UnobservedTaskException`, as anywhere in .NET).
