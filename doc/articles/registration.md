# Registering types with the runtime

The runtime doesn't look types up by reflection: the generated code of
the bindings and of the classes defined in C# with `[GType]` registers,
at startup, how to wrap each type's handles, its GType, and the
callbacks of its delegates. (This is what lets a program be compiled ahead of time, with
`PublishAot`, without trimming warnings.) Code that you write by hand,
outside of a `[GType]` class, registers itself, once, before it is used
(e.g. at the start of `Main()`). Each registration below says what fails
without it; the error message says which call to add.

## A hand-written proxy

A class for a C type that the bindings don't have, here GSK's `GskStroke`,
registers its GType name, its GType and its factory with
`GTypeRegistry.Register()`:

```csharp
// GSK's GskStroke, which the bindings don't have
[GType("GskStroke", IsProxyForUnmanagedType = true)]
public sealed unsafe class Stroke : Boxed
{
    [DllImport("gtk-4")]
    static extern GType gsk_stroke_get_type();

    [DllImport("gtk-4")]
    static extern IntPtr gsk_stroke_new(float lineWidth);

    [DllImport("gtk-4")]
    static extern IntPtr gsk_stroke_copy(IntPtr self);

    [DllImport("gtk-4")]
    static extern void gsk_stroke_free(IntPtr self);

    [DllImport("gtk-4")]
    static extern void gsk_stroke_set_line_width(IntPtr self, float lineWidth);

    [DllImport("gtk-4")]
    static extern float gsk_stroke_get_line_width(IntPtr self);

    public Stroke(IntPtr handle, Transfer ownership)
        : base(ownership == Transfer.None ? gsk_stroke_copy(handle) : handle) { }

    public Stroke(float lineWidth)
        : this(gsk_stroke_new(lineWidth), Transfer.Full) { }

    public float LineWidth
    {
        get => gsk_stroke_get_line_width(UnsafeHandle);
        set => gsk_stroke_set_line_width(UnsafeHandle, value);
    }

    protected override void Dispose(bool disposing)
    {
        if (handle != IntPtr.Zero)
        {
            gsk_stroke_free(handle);
        }
        base.Dispose(disposing);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static void FreeElement(IntPtr self) => gsk_stroke_free(self);

    // once, before it is used
    public static void Register()
    {
        GTypeRegistry.Register(
            "GskStroke",
            typeof(Stroke),
            static () => gsk_stroke_get_type(),
            static (handle, ownership) => new Stroke(handle, ownership)
        );
        // (to be an element of PtrArray<Stroke>, List<Stroke> …)
        GMarshal.AddElementFunctions(typeof(Stroke), &gsk_stroke_copy, &FreeElement);
    }
}
```

- `GTypeRegistry.Register(gtypeName, type, getGType, factory)` is the exact
  call: the GType name (as `[GType]` gives it), the class, a function that
  returns the GType (the C type's `_get_type()` function), and the factory
  that wraps a handle. Without it, `typeof(Stroke).ToGType()`, a `Value`
  of it or a property of its type fails with an error that names the class
  and this call.
- A proxy of an interface also passes the class that wraps the objects of
  the interface's private classes, as the last argument, if it has one.
- The analyzer reports `new Stroke(handle, ownership)` as GI1301 (use
  `GetInstance()` for a handle from C), except in a factory registered with
  the runtime, as here, whose job is to create the proxy.

## Element functions

A type that is an element of a `PtrArray<T>`, `List<T>`, `SList<T>` or
`CPtrArray<T>` needs functions to copy (or ref) and free an element,
`GMarshal.AddElementFunctions(type, copy, free)`, as in `Register()`
above (a subclass uses its parent's; all but `PtrArray<T>` need only the
free function). The bindings' are registered already. Without them, the
first use of a `PtrArray<T>`, `List<T>` or `SList<T>` of the type throws
a `TypeInitializationException` (of the container's type, whose inner
exception names this call), and creating a `CPtrArray<T>` of it throws a
`NotSupportedException`. Each of them looks the functions up once, so it
stays unusable for the rest of the process: register them before.

## Factories of your own types and of containers

`Opaque.AddFactory(type, factory)` registers how to wrap a handle in a
type: a proxy of your own that isn't a GType (for one that is,
`GTypeRegistry.Register()` registers the factory), or a closed
generic container that no binding names, nor a property or signal of a
`[GType]` class, as `PtrArray<Stroke>`:

```csharp
public static class Containers
{
    // a closed generic container that no binding names
    public static void Register() =>
        Opaque.AddFactory(typeof(PtrArray<Stroke>), static (handle, ownership) =>
            new PtrArray<Stroke>(handle, ownership)
        );
}
```

Without it, getting a `PtrArray<Stroke>` from a handle (e.g.
`value.Get<PtrArray<Stroke>>()`) fails with an error that gives the call.

## Signal callbacks of your own delegate types

A `[GSignal]` event of a class defined in C# can have a delegate type of
your own: its callback is generated. To connect a delegate type of your own
to a signal by name, with `Signal.Connect<T>()`, register its callback,
an `[UnmanagedCallersOnly]` method that GLib calls with the instance, the
signal's parameters and the user data, which holds the delegate:

```csharp
// a signal handler delegate type of your own, for Signal.Connect<T>()
public delegate void NotifyHandler(Object sender, ParamSpec pspec);

public static unsafe class NotifyHandlerCallback
{
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    static void ManagedNotifyHandler(IntPtr sender_, IntPtr pspec_, IntPtr userData_)
    {
        var pending = GMarshal.BeginCallback();
        try
        {
            var sender = Opaque.GetInstance<Object>(sender_, Transfer.None);
            var pspec = Opaque.GetInstance<ParamSpec>(pspec_, Transfer.None);
            var data = (CClosureData)GCHandle.FromIntPtr(userData_).Target!;
            ((NotifyHandler)data.Callback)(sender, pspec);
        }
        catch (Exception ex)
        {
            GMarshal.PushUnhandledException(ex);
        }
        finally
        {
            GMarshal.EndCallback(pending);
        }
    }

    // once, before it is used
    public static void Register() =>
        GMarshal.AddSignalCallback(
            typeof(NotifyHandler),
            (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, void>)&ManagedNotifyHandler
        );
}
```

```csharp
Signal.Connect<NotifyHandler>(label, "notify::label", (sender, pspec) =>
    changed = pspec.Name
);
```

The callback catches every exception and passes it on with
`GMarshal.PushUnhandledException()` (see [Exceptions in overrides and
signal handlers](application.md#exceptions-in-overrides-and-signal-handlers)).
`BeginCallback()` and `EndCallback()` keep an exception that an earlier
callback left from being thrown by a member that this one uses.
Without the registration, `Signal.Connect<T>()` fails with an error that
gives the call.
