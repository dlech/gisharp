# Names that clash with .NET

The bindings keep the names of the C libraries, so some of them are also
names of .NET or of another binding. With `using` directives for both
namespaces, C# reports CS0104 ("an ambiguous reference") for such a name.
These are the ones that come up most:

| Name | Namespaces |
|---|---|
| `Action` | `GISharp.Lib.Gio`, `System` |
| `Application` | `GISharp.Lib.Gio`, `GISharp.Lib.Gtk` |
| `Array` | `GISharp.Lib.GLib`, `System` |
| `Enum` | `GISharp.Lib.GObject`, `System` |
| `File` | `GISharp.Lib.Gio`, `System.IO` |
| `IAsyncResult` | `GISharp.Lib.Gio`, `System` |
| `List<T>` | `GISharp.Lib.GLib`, `System.Collections.Generic` |
| `ListStore` | `GISharp.Lib.Gio`, `GISharp.Lib.Gtk` (deprecated) |
| `Object` | `GISharp.Lib.GObject`, `System` |
| `Range` | `GISharp.Lib.Gtk`, `System` |
| `Task` | `GISharp.Lib.Gio`, `System.Threading.Tasks` |
| `Timeout` | `GISharp.Lib.GLib`, `System.Threading` |
| `Version` | `GISharp.Lib.GLib`, `GISharp.Lib.Gtk`, `System` |

Choose one with a `using` alias, and write the other one in full where you
need it:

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
