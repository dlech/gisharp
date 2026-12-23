// SPDX-License-Identifier: MIT

using System;
using System.IO;
using GISharp.Lib.Gio;
using GISharp.Lib.GLib;
using GISharp.Lib.GObject;
using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.Gtk.Docs.ApplicationGuide;

partial class MyApplication
{
    // (for the test)
    internal GISharp.Lib.Gtk.Label? StatusLabel => status;
}

// (an override that throws)
[GType("MyAppFailingApplication")]
sealed partial class FailingApplication : GISharp.Lib.Gio.Application
{
    protected override void DoActivate()
    {
        base.DoActivate();
        throw new InvalidOperationException("from DoActivate");
    }
}

// (without a window)
[GType("MyAppBackgroundApplication")]
sealed partial class BackgroundApplication : GISharp.Lib.Gtk.Application
{
    internal bool isDone;

    protected override void DoConstructed()
    {
        base.DoConstructed();
        Flags = ApplicationFlags.NonUnique;
    }

    protected override void DoActivate()
    {
        base.DoActivate();
        _ = Background.RunToEndAsync(this, async () =>
        {
            await System.Threading.Tasks.Task.Delay(100);
            isDone = true;
        });
    }
}

public class ApplicationGuideTests
{
    [Test]
    public void TestHold()
    {
        using var app = new BackgroundApplication();
        Assert.That(app.Run(), Is.Zero);
        Assert.That(app.isDone, Is.True);
    }

    [SetUp]
    public void SetUp() => GtkDisplay.InitOrIgnore();

    // (the running application, by its window; the first exception that a
    // binding call throws, which another callback left, is recorded)
    static MyApplication? Running(ref Exception? failure)
    {
        GISharp.Lib.GLib.WeakList<GISharp.Lib.Gtk.Widget> windows;
        try
        {
            windows = GISharp.Lib.Gtk.Window.ListToplevels();
        }
        catch (UnhandledException ex)
        {
            failure ??= ex;
            windows = GISharp.Lib.Gtk.Window.ListToplevels();
        }
        using var _ = windows;
        foreach (var window in windows)
        {
            if (window is GISharp.Lib.Gtk.Window { Application: MyApplication app })
            {
                return app;
            }
        }
        return null;
    }

    [Test]
    public void TestApplication()
    {
        // (it shows "Ready" after the await, set on the main thread)
        var mainThread = Environment.CurrentManagedThreadId;
        int? readyThread = null;
        string? title = null;
        Exception? failure = null;
        var finished = false;
        Timeout.AddSeconds(10, () =>
        {
            if (!finished)
            {
                Running(ref failure)?.Quit();
            }
            return false;
        });
        Idle.Add(() =>
        {
            if (finished)
            {
                // (the test ended: not of a later test)
                return false;
            }
            if (Running(ref failure) is not { } app)
            {
                return true;
            }
            if (app.StatusLabel is { } label)
            {
                if (label.Text == "Ready")
                {
                    // (too late to see the thread that set it)
                    failure ??= new InvalidOperationException("ready before the check");
                    app.Quit();
                    return false;
                }
                // (the thread that sets the text)
                label.NotifySignal += (_, pspec) =>
                {
                    if (pspec.Name == "label" && label.Text == "Ready")
                    {
                        readyThread = Environment.CurrentManagedThreadId;
                        title = app.ActiveWindow?.Title;
                        app.Quit();
                    }
                };
                return false;
            }
            return true;
        });
        try
        {
            Assert.That(Program.Main([]), Is.Zero);
        }
        finally
        {
            finished = true;
        }
        Assert.That(failure, Is.Null);
        Assert.That(readyThread, Is.EqualTo(mainThread));
        Assert.That(title, Is.EqualTo("My app"));
    }

    [Test]
    public void TestRunReportingErrors()
    {
        // (the exception of DoActivate() comes out of Run(), as the inner
        // exception)
        using var app = new FailingApplication { Flags = ApplicationFlags.NonUnique };
        var error = Console.Error;
        using var writer = new StringWriter();
        Console.SetError(writer);
        try
        {
            Assert.That(ErrorReporting.RunReportingErrors(app, []), Is.EqualTo(1));
        }
        finally
        {
            Console.SetError(error);
        }
        Assert.That(
            writer.ToString(),
            Does.StartWith("System.InvalidOperationException: from DoActivate")
        );
    }

    [Test]
    public void TestExceptionFromNextCall()
    {
        // (as the guide says: a pending exception comes out of the next
        // GISharp call on the thread that returns from C, here Quit() in an
        // idle callback)
        using var app = new FailingApplication { Flags = ApplicationFlags.NonUnique };
        app.Hold();
        Exception? fromQuit = null;
        Idle.Add(() =>
        {
            try
            {
                app.Quit();
            }
            catch (UnhandledException ex)
            {
                fromQuit = ex.InnerException;
                app.Release();
            }
            return false;
        });
        Assert.That(app.Run(), Is.Zero);
        Assert.That(fromQuit, Has.Message.EqualTo("from DoActivate"));
    }

    [Test]
    public void TestExceptionWrappedAgain()
    {
        // (as the guide says: thrown by a call in a callback, uncaught, it
        // goes on, wrapped in another UnhandledException, here out of Run())
        using var app = new FailingApplication { Flags = ApplicationFlags.NonUnique };
        app.Hold();
        Idle.Add(() =>
        {
            app.Quit();
            return false;
        });
        var ex = Assert.Throws<UnhandledException>(() => app.Run());
        Assert.That(ex!.InnerException, Is.TypeOf<UnhandledException>());
        Assert.That(ex.InnerException!.InnerException, Has.Message.EqualTo("from DoActivate"));
    }
}
