# Introduction

GISharp is a set of .NET bindings of GLib, GObject, Gio and GTK 4, generated
from GObject introspection data, with a source generator and analyzer for
defining GObject classes in C#. A program that uses it can be published
ahead of time (`PublishAot`).

The bindings cover a part of GTK and Gio: [What is bound](bound-types.md) lists
the types. The signatures of the public members are in plain text files, one
of each library, to search in: `doc/api/*.txt` in the source, and `API.txt` in
each NuGet package
(`~/.nuget/packages/gisharp.lib.gtk.4.0/<version>/API.txt`).

Start here:

- [Getting started](getting-started.md): installing GTK, the NuGet packages,
  and a first program.
- [Writing an application](application.md): a subclass of
  `Gtk.Application`, its startup and activation, awaiting on the main
  thread, and what happens to exceptions in overrides and signal handlers.
- [Defining a GObject class in C#](define-a-class.md): properties, signals,
  virtual methods, enums, and the GObject names that C code and UI
  definitions use.
- [Writing a custom widget](custom-widget.md): child widgets, binding and
  reacting to properties, interface properties such as `Orientation`,
  handler lifetime, and measuring.
- [Showing a list of objects](list-view.md): a `ListStore` of your own
  objects, and a `ListView` with a selection and a factory for its rows.
- [Actions, menus and shortcuts](actions.md): actions of a window and of the
  application, a menu button, and keys of a widget.
- [Dialogs and files](dialogs.md): choosing, reading and writing a file,
  asking a question, and a dialog that the user cancels.
- [Styling with CSS](styling.md): a style sheet of your own.
- [Matching errors of GLib](errors.md): which error it is.
- [GValues in GISharp](gvalue.md): the managed values that the API takes
  and returns where GLib is dynamically typed.
- [Registering types with the runtime](registration.md): what code written
  by hand (proxies, containers, delegate types) registers itself.
- [Names that clash with .NET](names.md): the CS0104 ambiguities and their
  `using` aliases.

Every example in these articles is copied from the source files of the
tests (`test/Test.Gtk-4.0/Docs`, and `DefineAClassGuide.cs` of
`test/Test.GObject-2.0`), where the tests compile it and run or load it
(`test/package-smoke.sh` does, for those of Getting started),
and a test checks that each C# and XML code block is in one of those
files (not that a test runs it).
