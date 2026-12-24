// SPDX-License-Identifier: MIT

// the examples of doc/articles/custom-widget.md, as they are there (but in
// a namespace); WidgetGuideTests runs them

using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using GISharp.Lib.GObject;
using GISharp.Lib.Gtk;
using GISharp.Runtime;
using Object = GISharp.Lib.GObject.Object; // (not System.Object)

namespace GISharp.Test.Gtk.Docs.WidgetGuide;

[GType("MyAppTemperatureDisplay")]
public sealed partial class TemperatureDisplay : Box
{
    readonly Label captionLabel = new("");
    readonly Label valueLabel = new("");

    [GProperty]
    [DefaultValue("")]
    public partial string Caption { get; set; }

    [GProperty]
    [Range(-50, 50)]
    public partial double Temperature { get; set; }

    [GProperty]
    public partial bool Freezing { get; private set; }

    protected override void DoConstructed()
    {
        base.DoConstructed();
        Orientation = Orientation.Vertical;
        Append(captionLabel);
        Append(valueLabel);
        // (of the default value, of which there is no notify)
        Freezing = Temperature <= 0;
        // (a string property to a string property: no transform)
        BindProperty("caption", captionLabel, "label", BindingFlags.SyncCreate);
        // (a double to a string, formatted: a transform)
        BindProperty(
            "temperature",
            valueLabel,
            "label",
            BindingFlags.SyncCreate,
            static (Binding binding, in Value from, ref Value to) =>
            {
                var temperature = (double)from.Get()!;
                to.Set(temperature.ToString("0.0", CultureInfo.InvariantCulture) + " °C");
                return true;
            },
            null
        );
    }

    protected override void DoNotify(ParamSpec pspec)
    {
        base.DoNotify(pspec);
        if (pspec.Name == "temperature")
        {
            Freezing = Temperature <= 0;
        }
    }
}

[GType("MyAppReading")]
public sealed partial class Reading : Object
{
    [GProperty]
    public partial double Value { get; set; }
}

public sealed class ReadingWatcher
{
    readonly Reading reading;

    public int Changes { get; private set; }

    public ReadingWatcher(Reading reading)
    {
        this.reading = reading;
        reading.NotifySignal += OnNotify;
    }

    void OnNotify(Object sender, ParamSpec pspec) => Changes++;

    // (when it is no longer needed)
    public void Stop() => reading.NotifySignal -= OnNotify;
}

[GType("MyAppCounterWindow")]
public sealed partial class CounterWindow : Window
{
    readonly Button button = new();

    public int Clicks { get; private set; }

    protected override void DoConstructed()
    {
        base.DoConstructed();
        Child = button;
        button.ClickedSignal += OnClicked;
    }

    void OnClicked(Button sender) => Clicks++;
}

[GType("MyAppListWindow")]
public sealed partial class ListWindow : Window
{
    Box? box = new(Orientation.Vertical, 6);

    public int Clicks { get; private set; }

    protected override void DoConstructed()
    {
        base.DoConstructed();
        Child = box;
        DestroySignal += _ => box = null;
    }

    public void AddButton(string label)
    {
        var button = new Button(label);
        button.ClickedSignal += _ => Clicks++;
        box?.Append(button);
    }
}

[GType("MyAppCounterRow")]
public sealed partial class CounterRow : ListBoxRow
{
    readonly Button button = new("Count");

    public int Clicks { get; private set; }

    protected override void DoConstructed()
    {
        base.DoConstructed();
        Child = button;
    }

    protected override void DoRoot()
    {
        base.DoRoot();
        button.ClickedSignal += OnClicked;
    }

    protected override void DoUnroot()
    {
        button.ClickedSignal -= OnClicked;
        base.DoUnroot();
    }

    void OnClicked(Button sender) => Clicks++;
}

[GType("MyAppMeasuredRow")]
public sealed partial class MeasuredRow : ListBoxRow
{
    protected override void DoConstructed()
    {
        base.DoConstructed();
        // (without it, GTK measures the row by its layout manager, not by
        // DoMeasure())
        SetProperty("layout-manager", null);
    }

    protected override void DoMeasure(
        Orientation orientation,
        int forSize,
        out int minimum,
        out int natural,
        out int minimumBaseline,
        out int naturalBaseline
    )
    {
        minimum = natural = 48;
        minimumBaseline = naturalBaseline = -1;
    }
}
