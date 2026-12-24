// SPDX-License-Identifier: MIT

using System;
using System.IO;
using System.Runtime.CompilerServices;
using GISharp.Lib.GLib;
using GISharp.Lib.GObject;
using GISharp.Lib.Gtk;
using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.Gtk.Docs.WidgetGuide;

partial class TemperatureDisplay
{
    // (for the test: the texts on screen)
    internal string ShownCaption => captionLabel.Text;
    internal string ShownTemperature => valueLabel.Text;
}

// (a row that keeps its layout manager)
[GType("MyAppCountingRow")]
sealed partial class CountingRow : ListBoxRow
{
    public int Calls;

    protected override void DoMeasure(
        Orientation orientation,
        int forSize,
        out int minimum,
        out int natural,
        out int minimumBaseline,
        out int naturalBaseline
    )
    {
        Calls++;
        minimum = natural = 48;
        minimumBaseline = naturalBaseline = -1;
    }
}

public class WidgetGuideTests
{
    [SetUp]
    public void SetUp() => GtkDisplay.InitOrIgnore();

    static string ReadUi()
    {
        using var stream = typeof(WidgetGuideTests).Assembly.GetManifestResourceStream(
            "WidgetGuide.ui"
        )!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    [Test]
    public void TestFromUiFile()
    {
        using var builder = new Builder();
        builder.AddFromString(ReadUi());
        using var window = (Window)builder.GetObject("window")!;
        var display = (TemperatureDisplay)builder.GetObject("display")!;
        // (the properties that the XML names "caption" and "temperature",
        // of the C# names, and a parent's)
        Assert.That(display.Caption, Is.EqualTo("Living room"));
        Assert.That(display.Temperature, Is.EqualTo(21.5));
        Assert.That(display.Spacing, Is.EqualTo(6));
        Assert.That(display.ShownCaption, Is.EqualTo("Living room"));
        Assert.That(display.ShownTemperature, Is.EqualTo("21.5 °C"));
        Assert.That(display.Orientation, Is.EqualTo(Orientation.Vertical));
        window.Destroy();
    }

    [Test]
    public void TestOwnPropertyChanges()
    {
        // (ConstructProperties has the parent's properties too)
        using var display = new TemperatureDisplay(new() { Caption = "Outside", Spacing = 6 });
        Assert.That(display.ShownCaption, Is.EqualTo("Outside"));
        Assert.That(display.Spacing, Is.EqualTo(6));
        Assert.That(display.ShownTemperature, Is.EqualTo("0.0 °C"));
        // (of the default temperature, by DoConstructed())
        Assert.That(display.Freezing, Is.True);
        // (of a temperature that it is created with, by DoNotify(), after
        // DoConstructed() made it true)
        using var warm = new TemperatureDisplay(new() { Temperature = 20 });
        Assert.That(warm.Freezing, Is.False);
        // (BindProperty: the child's property follows; DoNotify: the code
        // runs, also of a change from C or by name)
        display.Temperature = -3;
        Assert.That(display.ShownTemperature, Is.EqualTo("-3.0 °C"));
        Assert.That(display.Freezing, Is.True);
        display.SetProperty("temperature", 4.0);
        Assert.That(display.ShownTemperature, Is.EqualTo("4.0 °C"));
        Assert.That(display.Freezing, Is.False);
        display.Caption = "Garden";
        Assert.That(display.ShownCaption, Is.EqualTo("Garden"));
        // (the name, also of a property of the class's ConstructProperties)
        Assert.That(
            ((ObjectClass)TypeClass.Get(typeof(TemperatureDisplay).ToGType())).FindProperty(
                "caption"
            ),
            Is.Not.Null
        );
    }

    static void Collect()
    {
        for (var i = 0; i < 3; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            while (MainContext.Default.Iteration(false)) { }
        }
    }

    static (WeakReference reading, WeakReference watcher) Watch(bool stop)
    {
        var reading = new Reading();
        var watcher = new ReadingWatcher(reading);
        reading.Value = 1;
        Assert.That(watcher.Changes, Is.EqualTo(1));
        if (stop)
        {
            watcher.Stop();
            reading.Value = 2;
            Assert.That(watcher.Changes, Is.EqualTo(1));
        }
        return (new(reading), new(watcher));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static WeakReference WatchOnly(Reading reading) => new(new ReadingWatcher(reading));

    [Test]
    public void TestHandlerLifetime()
    {
        // (both are collected, connected or not)
        foreach (var stop in new[] { false, true })
        {
            var (reading, watcher) = Watch(stop);
            Collect();
            Assert.That((reading.IsAlive, watcher.IsAlive), Is.EqualTo((false, false)));
        }
        // (the reading keeps the watcher)
        var kept = new Reading();
        var other = WatchOnly(kept);
        Collect();
        Assert.That(other.IsAlive, Is.True);
        kept.Value = 1;
        Assert.That(((ReadingWatcher)other.Target!).Changes, Is.EqualTo(1));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static WeakReference ShowAndClose(bool closeButton)
    {
        var window = new CounterWindow();
        window.Present();
        Signal.Emit(window.Child!, Signal.Lookup<Button>("clicked"));
        Assert.That(window.Clicks, Is.EqualTo(1));
        if (closeButton)
        {
            // (what the button does)
            Assert.That(window.ActivateAction("window.close", null), Is.True);
        }
        else
        {
            window.Destroy();
        }
        Assert.That(window.Visible, Is.False);
        return new(window);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static (WeakReference, WeakReference) ShowRow(bool remove, bool show)
    {
        var window = new ListWindow();
        window.AddButton("a");
        var row = new CounterRow();
        var list = new ListBox();
        ((Box)window.Child!).Append(list);
        // (more than once)
        list.Append(row);
        list.Remove(row);
        list.Append(row);
        if (show)
        {
            window.Present();
        }
        Signal.Emit(row.Child!, Signal.Lookup<Button>("clicked"));
        Assert.That(row.Clicks, Is.EqualTo(1));
        if (remove)
        {
            list.Remove(row);
        }
        window.Destroy();
        return (new(window), new(row));
    }

    [Test]
    public void TestWidgetsWithChildren([Values] bool remove, [Values] bool show)
    {
        var (window, row) = ShowRow(remove, show);
        for (var i = 0; i < 10 && (window.IsAlive || row.IsAlive); i++)
        {
            Collect();
        }
        Assert.That((window.IsAlive, row.IsAlive), Is.EqualTo((false, false)));
    }

    [Test]
    public void TestDestroyedWindow([Values] bool closeButton)
    {
        var window = ShowAndClose(closeButton);
        for (var i = 0; i < 10 && window.IsAlive; i++)
        {
            Collect();
        }
        Assert.That(window.IsAlive, Is.False);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static WeakReference DestroyUnshown()
    {
        var window = new CounterWindow();
        window.Destroy();
        return new(window);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static WeakReference ShowTwice()
    {
        var window = new CounterWindow();
        window.Present();
        window.Visible = false;
        window.Unrealize();
        window.Present();
        Signal.Emit(window.Child!, Signal.Lookup<Button>("clicked"));
        Assert.That(window.Clicks, Is.EqualTo(1));
        window.Destroy();
        return new(window);
    }

    [Test]
    public void TestDestroyedWindowRealizedNeverOrTwice([Values] bool twice)
    {
        var window = twice ? ShowTwice() : DestroyUnshown();
        for (var i = 0; i < 10 && window.IsAlive; i++)
        {
            Collect();
        }
        Assert.That(window.IsAlive, Is.False);
    }

    [Test]
    public void TestMeasure()
    {
        // (DoMeasure() of a ListBoxRow without its layout manager)
        using var row = new MeasuredRow();
        row.Measure(Orientation.Vertical, -1, out var minimum, out var natural, out _, out _);
        Assert.That((minimum, natural), Is.EqualTo((48, 48)));
        // (with it, GTK doesn't call DoMeasure())
        using var counting = new CountingRow();
        Assert.That(counting.GetProperty("layout-manager"), Is.Not.Null);
        counting.Measure(Orientation.Vertical, -1, out _, out _, out _, out _);
        Assert.That(counting.Calls, Is.Zero);
    }
}
