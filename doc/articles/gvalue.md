# GValues in GISharp

A `GValue` is GLib's container for a value of any type. GISharp exposes it
as the struct `GISharp.Lib.GObject.Value`, but most code never needs it:
the API gives you managed values (`object?`, or a type you ask for)
wherever GLib is dynamically typed.

## What you get is a managed value

Everything that hands a value to your code converts it while it is valid:

| API | Type |
|---|---|
| `Object.GetProperty(name)` | `object?` |
| `Object.GetProperty<T>(name)` | `T` |
| `ITreeModel.GetValue(iter, column)` / `GetValue<T>(...)` | `object?` / `T` |
| `ContentProvider.GetValue(GType)` / `GetValue<T>()` | `object?` / `T` |
| `Clipboard.ReadValueAsync(GType, ...)` | `Task<object?>` |
| `DropTarget.Value`, `ParamSpec.DefaultValue` | `object?` (`null` for none) |
| a signal handler's GValue argument (e.g. `DropTarget::drop`) | `object?` |
| `Builder.ValueFromString(...)`, `Task.PropagateValue()` | `object?` |

The result stays valid after GLib frees its own `GValue` (e.g. after a
drop), and `null` means "no value". Use pattern matching:

```csharp
if (target.Value is IFile file)
{
    Console.WriteLine(file.Uri);
}
```

## What you pass is a managed value too

Where the type is known (a property, a column, a GType you give), you can
pass any managed value that converts to it:

```csharp
obj.SetProperty("inactivity-timeout", 5); // an int for a guint
store.SetValue(iter, 1, 5); // the column's type
var provider = new ContentProvider(GType.String, "text");
clipboard.Set(GType.String, "text");
task.ReturnValue(GType.Int, 5);
```

That includes the argument of a signal whose parameter is itself a GValue
(any type), as the one of `DropTarget::drop`, which gets the GType of the
value's type (pass an `OwnedValue` for a type without one, as `short`):

```csharp
target.Emit<bool>(Signal.Lookup<DropTarget>("drop"), default, file, 10.0, 10.0);
```

## The CLR types of GTypes

`Value.Get()` (and so every `object?` above) returns:

| GType | CLR type |
|---|---|
| `gboolean` | `bool` |
| `gchar`, `guchar` | `sbyte`, `byte` |
| `gint`, `guint` | `int`, `uint` |
| `glong`, `gulong` | `CLong`, `CULong` |
| `gint64`, `guint64` | `long`, `ulong` |
| `gfloat`, `gdouble` | `float`, `double` |
| `gchararray` | `string` |
| `GStrv` | `string[]` |
| an enum or flags | its managed enum (or its `int`/`uint` without one) |
| an object or an interface | the object (e.g. `IFile`) |
| a boxed type | its managed type (a copy) |
| `GType` | `GType` |
| `GVariant` | `Variant` |
| anything else | an `OwnedValue` (see below) |

So a cast must match exactly: `(int)obj.GetProperty("n")` throws for a
`guint` property, which is a `uint`. Use the generic accessors instead,
which convert numbers (checked), enums and flags:

```csharp
int n = obj.GetProperty<int>("n"); // works for a guint
int count = store.GetValue<int>(iter, 1);
```

## OwnedValue

A value that has no other managed representation (e.g. a boxed type without
a managed type) comes back as an `OwnedValue`: a `GValue` that your code
owns. It says its GType (`ToString()` gives e.g. `OwnedValue(PangoAttrList)`),
can be got again (`Get()`), and can be passed back where a value of its type
is expected (`Value.Set(owned)`). Disposing it is optional; the finalizer
frees it.

## The low level: Value

The members that take a `Value` (e.g. `Object.SetProperty(string, in Value)`,
`ITreeModel.GetValue(iter, column, out Value)`) are hidden from
IntelliSense (`EditorBrowsable(Advanced)`): use them only where you need to
avoid the conversion (e.g. in a loop over many rows). The rules:

- A `Value` is only **lent** to you, for the length of a call: as an `in` or
  `ref` parameter, or in a span. The API never returns one, and never
  stores one for you. Don't keep a copy of one that you were lent: copy its
  contents (`Get()`, or `new OwnedValue(in value)`) instead.
- A `Value` that you create (`new Value(GType)`, or one that an `out`
  parameter fills in) is **yours**, and you must `Unset()` it, exactly once,
  and not use a copy of it after that (a copy of a `Value` shares its
  contents).
- A `ref Value` parameter usually wants a value that is already
  initialized to the type that you want (e.g. `new Value(GType.String)` for
  `ContentProvider.GetValue(ref value)`), but a few initialize it themselves
  (e.g. `AccessibleProperty.InitValue(ref value)`) and want one that is not
  (`default`), as their docs say.

Callbacks and virtual methods that you implement (e.g. a
`GBindingTransformFunc`, or `GObjectClass.get_property`) get `in Value` for
input and `ref Value` for output, which you fill with `Set()`.
