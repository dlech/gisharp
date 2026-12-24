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
anything else, rather than a handler of the object's own `NotifySignal`:
it is called first, and a subclass can override it.

## Handler lifetime

An object holds its signal handlers, as any .NET object holds those of its
events: a handler, its target and what it references live at least as long as
the object, or until the handler is removed. For an object with a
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

The watcher lives as long as the `Reading`, also if nothing else references it.
Remove the handler (`-=`) if it should end earlier. The other way around, a
handler **doesn't keep the object alive** that it is connected to: when nothing
else references the `Reading`, both are collected, and the handler isn't called
any more (nor is one of a widget's `DestroySignal`; that of a window is, when it
is destroyed). So keep an object that you only watch, e.g. a `FileMonitor`, in a
field.

"Else" includes GTK and other unmanaged code: a widget in a window, a model of a
view or an action of an application stays, with its handlers, without a field.

### Windows

A window needs no code to release its handlers, also those of the widgets in it
that are its own methods, as in most windows:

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
        button.ClickedSignal += OnClicked;
    }

    void OnClicked(Button sender) => Clicks++;
}
```

When a window is destroyed, by `Destroy()`, `Close()` or its close button, it
releases its child, its title bar and its event controllers the next time that
the main loop is idle. After that, `Child` is null, and so is what GTK itself
adds to a window, e.g. the `ContentArea` of a `Dialog`. The handlers of the window
aren't called any more, `LookupAction()` of an `ApplicationWindow` gets actions
without handlers (or null, if its class overrides `DoDispose()`), its `ShowMenubar`
is false, and the properties of a `MessageDialog` or an `AboutDialog` can't be set. A widget that you still reference can be used,
but its `Root` is null: for example, you can read the text of an entry of a closed
dialog. The window is collected when nothing references it any more.

GTK keeps every window until it is destroyed, also one that was never shown.
`Close()` does nothing for such a window: call `Destroy()`.

**Don't keep containers in fields**: a box, a list, a view or another widget
that has other widgets or objects with handlers. GTK keeps what is in a
container, so a window with a box in a field, and in the box a button whose
handler is a method of the window, is never collected. The same is true for a
view with a model or a factory whose handlers use the window, a text view with
such a handler of its buffer, and a widget with an event controller or a
function (`SetDrawFunc()`, `AddTickCallback()`, `SetSortFunc()` …) that uses
the window; and if a handler uses a container that is a local variable.

If you need one in a field, let go of it when the window is destroyed:

```csharp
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
```

### Widgets with children of their own

A widget keeps its children when it is removed from its parent, or when its window
is destroyed, since you could add it again. If a handler of a child is its method
(or a lambda that uses it), this is a cycle through unmanaged code, which the
garbage collector can't see, so neither is ever collected. This is the case for
most rows of a `ListBox` and other widgets that consist of several ones. Connect
such handlers in `DoRoot()`, which GTK calls when the widget gets into a window, and
remove them in `DoUnroot()`, when it is taken out of it or the window is destroyed:

```csharp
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
```

Rows of a `ListView`, `GridView` or `ColumnView` are created once and used again
for other items, so there this matters little.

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
