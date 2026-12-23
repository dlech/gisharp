# Writing a custom widget

A custom widget is a GObject class (see [Defining a GObject class in
C#](define-a-class.md)) whose parent is a GTK widget. This one is a
vertical box with two labels, which show its own properties `Caption` and
`Temperature`, and a read-only property `Freezing` that follows
`Temperature`.

## The class

```csharp
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using GISharp.Lib.GObject;
using GISharp.Lib.Gtk;
using GISharp.Runtime;
using Object = GISharp.Lib.GObject.Object; // (not System.Object)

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
```

- The child widgets are created in member initializers and added in
  `DoConstructed()`, which runs for every object of the class, also one
  that GtkBuilder creates. (A widget template, a UI definition of the
  children that the class sets in its class init, isn't possible: a class
  defined in C# has no class init of its own.)
- The class's `ConstructProperties` has the parent's properties too, so
  `new TemperatureDisplay(new() { Caption = "Outside", Spacing = 6 })` sets
  `Box.Spacing` as well:

```csharp
using var display = new TemperatureDisplay(new() { Caption = "Outside", Spacing = 6 });
```

## Interface properties: Orientation

`Orientation` is a property of the interface `IOrientable`. A bound class
that implements an interface has the interface's properties as its own, so
`Orientation` is a property of `Box` too, and of a subclass:
`Orientation = Orientation.Vertical` above, `box.Orientation` from outside,
or in an object initializer.

This holds for the classes of the libraries. In a class of your own that
implements an interface itself, such as `IOrientableImplementation`, you
declare the property.

A property of your class that has the name of an inherited one hides it, and
C# warns with CS0108. Mostly another name is better: GTK and GtkBuilder go by
the [GObject name](define-a-class.md#gobject-names), and would use your
`orientation` in place of `Box`'s. If your `[GProperty]` gets the inherited
one's GObject name from its C# name, that is an error, GI1205.

## Using it in a UI definition

GtkBuilder creates it by its GType name and sets its properties by their
GObject names, here `caption` and `temperature` (see [GObject
names](define-a-class.md#gobject-names)), and the parent's:

```xml
<?xml version="1.0" encoding="UTF-8"?>
<interface>
  <object class="GtkWindow" id="window">
    <property name="child">
      <object class="MyAppTemperatureDisplay" id="display">
        <property name="caption">Living room</property>
        <property name="temperature">21.5</property>
        <property name="spacing">6</property>
      </object>
    </property>
  </object>
</interface>
```

## Reacting to its own property changes

There are two ways, and the class above uses both:

- **`BindProperty()`** makes another object's property follow one of this
  object's, with a transform where the types differ (a
  `BindingTransformFunc` that fills `to` and returns `true`) where the
  value is to be converted in a way of your own (as a number formatted),
  or without one where GLib's conversion does (as a string to a string).
  `BindingFlags.SyncCreate` sets the target at once, not only at the first
  change. GLib removes the binding when either object is finalized.
- **`DoNotify()`**, the class handler of the `notify` signal, runs code for
  any change of any of its properties (by the C# property, by
  `SetProperty()`, or from C or GtkBuilder); `pspec.Name` is the GObject
  name of the property. It runs for the values that the object is created
  with too, but only for those that differ from the default value: the
  generated set accessor notifies only of a change (GLib doesn't notify
  for a property of a class defined in C# by itself), so
  `DoConstructed()` computes `Freezing` of the default temperature.

Use `BindProperty()` where another property only follows this one: GLib
does the work, and there is no code to get wrong. Use `DoNotify()` for
anything else, rather than a handler of the object's own `NotifySignal`,
which would keep the object alive (see below).

## Handler lifetime

A signal handler keeps its delegate alive, and so the delegate's target
and whatever it references, until it is removed. For an object with a
property:

```csharp
[GType("MyAppReading")]
public sealed partial class Reading : Object
{
    [GProperty]
    public partial double Value { get; set; }
}
```

and a class that watches it:

```csharp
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
```

While it is connected, neither the watcher nor the `Reading` (which the
watcher references) is collected, even with no other references to them.
After `Stop()`, both can be. Remove a handler (`-=`) when it is no longer
needed; a handler that a widget connects to its own signal keeps the
widget alive the same way.

### Windows and rows

So does a handler of a **child** that is a method of the widget (or a lambda
that uses the widget), which is how most windows are written. The window is
then never collected, with all that it references, after it is destroyed: GTK
releases a window's children only when the window itself is freed. Remove
the handlers when the window is destroyed:

```csharp
[GType("MyAppCounterWindow")]
public sealed partial class CounterWindow : Window
{
    readonly Button button = new();

    public int Clicks { get; private set; }

    protected override void DoConstructed()
    {
        base.DoConstructed();
        Child = button;
    }

    void OnClicked(Button sender) => Clicks++;

    // (when the window is shown for the first time)
    protected override void DoRealize()
    {
        base.DoRealize();
        button.ClickedSignal += OnClicked;
    }

    // (when it is destroyed)
    protected override void DoUnrealize()
    {
        button.ClickedSignal -= OnClicked;
        base.DoUnrealize();
    }
}
```

GTK realizes a window before it shows it, and unrealizes it when it destroys
it, by `Destroy()` as well as by the window's close button. (For the close
button GTK doesn't call the `Destroy()` of C#, and for `Destroy()` it doesn't
call `DoCloseRequest()`, so neither is the place for it.)

Connect the handler in `DoRealize()`, not in `DoConstructed()`: GTK can realize
a window again after it unrealized it, and never unrealizes one that was
destroyed without being shown. Removing a handler that isn't connected throws.

A `ListBoxRow`, or any other widget that you remove from its parent, leaks the
same way if a handler of its child is its method. Remove the handler when
you remove the row, for example in a method of the row that you call then.

A handler of a signal that doesn't use the widget, as a static method, keeps
nothing alive.

## DoMeasure() of a ListBoxRow

GTK measures a widget by its layout manager if it has one, and calls the
widget's `measure` virtual method (`DoMeasure()`) only if it has none.
`ListBoxRow` has a layout manager, so
an override of `DoMeasure()` in a subclass of it is never called. To
measure the row yourself, remove its layout manager:

```csharp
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
```
