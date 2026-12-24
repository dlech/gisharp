# Defining a GObject class in C#

A class defined in C# can be a GObject class: GLib (and C code, as GTK) can create
its objects, set and read its properties, connect to its signals and call its
virtual methods. The GISharp source generator writes the registration code, and its
analyzer reports, as an error or warning with the fix, anything that GLib wouldn't
take.

## The class

```csharp
using System;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using GISharp.Lib.GObject;
using GISharp.Runtime;
using Object = GISharp.Lib.GObject.Object; // (not System.Object)

[GType("MyAppCounter")]
public sealed partial class Counter : Object
{
    [GProperty]
    [DefaultValue(1)]
    [Range(1, 100)]
    public partial int Step { get; set; }

    [GProperty]
    public partial int Count { get; private set; }

    [GSignal("overflowed")]
    public event Action? Overflowed;

    public Counter(int step)
        : this(new ConstructProperties { Step = step }) { }

    public void Increment()
    {
        Count += Step;
        if (Count > 1000)
        {
            Count = 0;
            this.Emit(Signal.Lookup<Counter>("overflowed"));
        }
    }

    protected override void DoConstructed()
    {
        base.DoConstructed();
        // (the construct properties are set here)
    }
}
```

- `[GType]` makes it a GObject class. The class (and any class that it is nested in)
  is `partial`, for the generated code. Its GType name is the name given to
  `[GType]`, or else its full name with `.` as `-` (as `MyApp-Counter`).
- Its parent is `Object` or another GObject class: a binding (as
  `GISharp.Lib.Gtk.Widget`) or a class defined in C#.
- GLib knows the class once C# uses it (`typeof(Counter).ToGType()`, or creating an
  object). A `GtkBuilder` called from C# registers every class of the assemblies
  in use first, so a UI definition can name a class that C# hasn't used yet. (A
  class can't have a UI definition as its template: see [Writing a custom
  widget](custom-widget.md).) C code that looks a class up by name
  before that (`g_type_from_name()`) needs `ObjectClass.RegisterManagedClasses()`
  called first.

## Constructors

The generator writes the constructors: one without parameters, one with the
class's `ConstructProperties` (a struct of its writable properties, to set at
creation, as `new Counter(new() { Step = 5 })`, which has the writable
properties of its parents too), and the ones that the runtime uses. A constructor of your own chains to one of them, with `: this()` or
`: this(new ConstructProperties { … })`: GLib creates the object there, and calls
back into it to set its construct properties and `DoConstructed()`, before your
constructor body runs. Field initializers run first.

## Properties

- `[GProperty]` on a property installs a GObject property, named after the C#
  property (`water-level` of `WaterLevel`), or by the name given to it.
- Declare it `partial` (C# 13 or later): the generator implements it, and its set
  accessor emits `notify` when the value changes. A hand-written set accessor calls
  `Notify("water-level")` itself, with the GObject name; GLib doesn't emit `notify` for a property of a C# class
  on its own.
- `[DefaultValue]` gives its default value, which GLib uses for a reset and
  introspection, and sets a construct property to when it creates an object
  without a value of it; a partial property starts as it.
- The GObject property is writable if the C# property has a set accessor, of any
  accessibility: C code and GtkBuilder can set `Count`, whose set accessor is
  private.
- `[Range(min, max)]` (of `System.ComponentModel.DataAnnotations`) gives a number
  property's minimum and maximum. GLib and a partial property's set accessor clamp
  a value outside them; a hand-written set accessor has to clamp it itself.
- `Construct = GPropertyConstruct.Yes` (or `Only`) makes it a construct property,
  which GLib sets while it creates the object, to the given value or its default.

## GObject names

C code, GtkBuilder and `SetProperty()` know a property by its GObject name:
the name given to `[GProperty]`, or else one made from the C# name, in lower
case with `-` between the words, as GTK names properties:

| C# name | GObject name |
| --- | --- |
| `WaterLevel` | `water-level` |
| `URL`, `Url` | `url` |
| `HTMLTitle` | `html-title` |
| `Html5Title` | `html5-title` |
| `Level2` | `level2` |
| `Is3D` | `is3-d` |

Use the GObject name wherever a property is named by a string: `Notify()`,
`BindProperty()`, `SetProperty()`, the `notify::water-level` signal,
`pspec.Name` and UI definitions. `nameof(WaterLevel)` is the C# name, so it
isn't that (see [Names of properties](names.md#names-of-properties)). If the name made
isn't the one that you want, as `is3-d`, or a parent has it already, give
one: `[GProperty("is-3d")]`. (`PropertyChanged` of .NET gives the C# name.)

An enum with `[GType]` is a GObject enum, whose
values have the C# names as their names and nicks, or the ones given to
`[GEnumMember]`:

```csharp
[GType("MyAppLevel")]
public enum Level
{
    Low,
    Normal,

    [GEnumMember("MY_APP_LEVEL_VERY_HIGH", "very-high")]
    VeryHigh,
}

[GType("MyAppTank")]
public sealed partial class Tank : Object
{
    // (GObject name "water-level": from the C# name)
    [GProperty]
    public partial Level WaterLevel { get; set; }

    // (GObject name "capacity": the name given)
    [GProperty("capacity")]
    public partial int MaxVolume { get; set; }
}
```

A UI definition uses those names, and an enum value's name or nick:

```xml
<?xml version="1.0" encoding="UTF-8"?>
<interface>
  <object class="MyAppTank" id="tank">
    <property name="water-level">very-high</property>
    <property name="capacity">500</property>
  </object>
  <object class="MyAppTank" id="other">
    <property name="water-level">Normal</property>
  </object>
  <object class="MyAppTank" id="by-name">
    <property name="water-level">MY_APP_LEVEL_VERY_HIGH</property>
  </object>
</interface>
```

## Signals

`[GSignal]` on an event installs a GObject signal, whose parameters and return
value are those of the event's delegate. Handlers added to the event run when the
signal is emitted, also from C. Emit it with
`this.Emit(Signal.Lookup<Counter>("overflowed"))`: invoking the event's delegate
from C# runs only the C# handlers. The arguments of a signal that has parameters
come after the detail, which is `default` for none:
`this.Emit(Signal.Lookup<Counter>("changed"), default, oldCount, newCount)`, or
`this.Emit<bool>(…)` for one that returns a value. `When` gives the stage that the C# class
handler runs at.

## Virtual methods

Override a virtual method of a parent (`DoConstructed()`, `DoDispose()`, a GTK
widget's `DoMeasure()` …) as in C#; GLib calls the override. Where the C
documentation says that an implementation must chain up, call the base method
(GI1107 reports one that doesn't).

GLib calls `DoDispose()` when the last reference is dropped, usually after the C#
object was collected. It is then called for a new C# object, whose fields don't
have the values of the old one. It can be called more than once: for a window,
also when it was destroyed. To release what is in C# fields, override
`Dispose(bool)`.

## Diagnostics

The analyzer's diagnostics (GI1xxx) say what is wrong and how to fix it. An error
means that GLib would reject the class or member, or that it wouldn't work as
written; fix those before running the program.
