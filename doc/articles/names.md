# Names that clash with .NET

The bindings keep the names of the C libraries, so some of them are also
names of .NET or of another binding. With `using` directives for both
namespaces, C# reports CS0104 ("an ambiguous reference") for such a name.
These are all of them, for the namespaces that a new project imports by itself
(`ImplicitUsings`) and those of GTK and the libraries below it. (The class
structs, e.g. `ApplicationClass`, which few programs use, clash like their
classes. `GISharp.Lib.GIRepository`, `GISharp.Lib.GdkPixbuf` and
`GISharp.Lib.GModule` aren't in the table.)

| Name | Namespaces |
|---|---|
| `Action` | `GISharp.Lib.Gio`, `System` |
| `Application` | `GISharp.Lib.Gio`, `GISharp.Lib.Gtk` |
| `Array` | `GISharp.Lib.GLib`, `System` |
| `Boolean` | `GISharp.Runtime`, `System` |
| `DateTime` | `GISharp.Lib.GLib`, `System` |
| `Enum` | `GISharp.Lib.GObject`, `System` |
| `File` | `GISharp.Lib.Gio`, `System.IO` |
| `FileInfo` | `GISharp.Lib.Gio`, `System.IO` |
| `Func<T>` | `GISharp.Lib.GLib`, `System` |
| `Gravity` | `GISharp.Lib.Gdk`, `GISharp.Lib.Pango` |
| `GravityExtensions` | `GISharp.Lib.Gdk`, `GISharp.Lib.Pango` |
| `IAsyncResult` | `GISharp.Lib.Gio`, `System` |
| `List<T>` | `GISharp.Lib.GLib`, `System.Collections.Generic` |
| `ListStore` | `GISharp.Lib.Gio`, `GISharp.Lib.Gtk` |
| `Object` | `GISharp.Lib.GObject`, `System` |
| `Priority` | `GISharp.Lib.GLib`, `GISharp.Lib.Gtk` |
| `Range` | `GISharp.Lib.Gtk`, `System` |
| `Snapshot` | `GISharp.Lib.Gdk`, `GISharp.Lib.Gtk` |
| `Task` | `GISharp.Lib.Gio`, `System.Threading.Tasks` |
| `Timeout` | `GISharp.Lib.GLib`, `System.Threading` |
| `TimeSpan` | `GISharp.Lib.GLib`, `System` |
| `TimeZone` | `GISharp.Lib.GLib`, `System` |
| `Utf8Extensions` | `GISharp.Lib.GLib`, `GISharp.Runtime` |
| `Variant` | `GISharp.Lib.GLib`, `GISharp.Lib.Pango` |
| `Version` | `GISharp.Lib.GLib`, `GISharp.Lib.Gtk`, `System` |
| `WrapMode` | `GISharp.Lib.Gtk`, `GISharp.Lib.Pango` |
| `WrapModeExtensions` | `GISharp.Lib.Gtk`, `GISharp.Lib.Pango` |

A program that uses `GISharp.Lib.Adw` (libadwaita) too gets these names twice:
`AlertDialog`, `Application`, `ApplicationWindow`, `Dialog`, `HeaderBar`,
`Initialize`, `Spinner`, `Window`.
Give the one of libadwaita the alias, e.g.
`using HeaderBar = GISharp.Lib.Adw.HeaderBar;`.

Many of them are in `GISharp.Lib.GLib`, which a program needs few types of. So
in practice, leave out `using GISharp.Lib.GLib;`, and give each type of it that
you use an alias:

```csharp
using Error = GISharp.Lib.GLib.Error;
using Variant = GISharp.Lib.GLib.Variant;
```

For the others, choose one with an alias, and write the other one in full where
you need it:

```csharp
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using GISharp.Lib.Gio;
using GISharp.Lib.GLib;
using GISharp.Lib.GObject;
using GISharp.Lib.Gtk;
using Application = GISharp.Lib.Gtk.Application;
using List = System.Collections.Generic.List<string>;
using Object = GISharp.Lib.GObject.Object;
using Task = System.Threading.Tasks.Task;
using Timeout = GISharp.Lib.GLib.Timeout;

public static class Example
{
    public static async Task<List> WaitAndNameAsync(Application app)
    {
        var done = new TaskCompletionSource();
        Timeout.Add(10, () =>
        {
            done.SetResult();
            return false;
        });
        await done.Task;
        Object obj = app;
        return [obj.GetType().Name, typeof(GISharp.Lib.Gio.File).Name];
    }
}
```

An alias can't be generic, so a generic type like `List<T>` gets an alias
of each closed type that you use (`List` for `List<string>` here), or its
full name.

`Task<T>` isn't ambiguous: only `System.Threading.Tasks` has a generic
`Task`.

## Names of properties

A property has two names: the one in C#, `WaterLevel`, and its [GObject
name](define-a-class.md#gobject-names), `water-level`. `GetProperty()`,
`SetProperty()`, `Notify()`, `BindProperty()` and `Signal.Connect()` (of
`notify::water-level`) throw an `ArgumentException` for the C# name, which
`nameof()` gives. A comparison can't:

- `pspec.Name == nameof(WaterLevel)`, in `DoNotify()` or a handler of
  `NotifySignal`, is never true. Write `pspec.Name == "water-level"`.
- `PropertyChanged` of .NET is the other way round: its
  `e.PropertyName` is the C# name, so compare that with
  `nameof(WaterLevel)`.

In a subclass, the name of an inherited property comes before that of a
type. If C# can't tell from the context which one you mean, it takes the
property:

- `Editable`, in a subclass of `Entry` or `PasswordEntry`, is the `bool`
  property, not the static class `Editable`.
  Call the methods of that class as extension methods,
  `this.DeleteText(0, 1)`, or write its full name,
  `GISharp.Lib.Gtk.Editable.DeleteText(this, 0, 1)`.
- `Orientation = Orientation.Vertical` is fine: C# takes the first for the
  property and the second for the enum.
