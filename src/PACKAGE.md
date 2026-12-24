# GISharp

.NET bindings of GLib, GObject, Gio and GTK 4, with a source generator and
analyzer for defining GObject classes in C#. This is a preview: the API may
still change.

For a GTK 4 application, reference `GISharp.Lib.Gtk.4.0` only: the bindings of
GDK, GdkPixbuf, Gio, GObject and GLib, the source generator and the analyzer
come with it.

The bindings cover a part of GTK and Gio, which grows. The article "What is
bound" (`doc/articles/bound-types.md` in the source) lists the types.
`API.txt` in each package lists its public API as C# signatures, e.g.
`~/.nuget/packages/gisharp.lib.gtk.4.0/<version>/API.txt`.

| Package | Library |
|---|---|
| `GISharp.Lib.Gtk.4.0` | GTK 4 |
| `GISharp.Lib.Adw.1` | libadwaita: only a few widgets, an experiment |
| `GISharp.Lib.Gdk.4.0` | GDK 4 |
| `GISharp.Lib.GdkPixbuf.2.0` | GdkPixbuf |
| `GISharp.Lib.Pango.1.0` | Pango: only descriptions of fonts |
| `GISharp.Lib.Cairo.1.0` | cairo: only the context, for drawing |
| `GISharp.Lib.Gio.2.0` | Gio |
| `GISharp.Lib.GObject.2.0` | GObject, with the source generator and analyzer |
| `GISharp.Lib.GLib.2.0` | GLib |
| `GISharp.Lib.GLibUnix.2.0` | GLib's Unix-only functions |
| `GISharp.Lib.GModule.2.0` | GModule |
| `GISharp.Lib.GIRepository.2.0` | GIRepository |
| `GISharp.Runtime` | what the bindings have in common |

They need .NET 11.

## The native libraries

The packages don't contain GTK or GLib themselves. Install them from your
Linux distribution, on every machine that runs the program:

| Distribution | Command |
|---|---|
| Debian, Ubuntu | `sudo apt install libgtk-4-1` |
| Fedora | `sudo dnf install gtk4` |
| Arch Linux | `sudo pacman -S gtk4` |
| openSUSE | `sudo zypper install libgtk-4-1` |
| Alpine | `sudo apk add gtk4.0` |

`GISharp.Lib.GIRepository.2.0` needs `libgirepository-1.0.so.1` as well
(`libgirepository-1.0-1` on Debian and Ubuntu), and `GISharp.Lib.Adw.1` needs
`libadwaita-1.so.0`, of libadwaita 1.9 (`libadwaita-1-0` there).

The bindings are generated from GTK 4.22 and GLib 2.88, and tested on Linux
with those. With an older version, a member that it doesn't have fails when it
is called. Windows and macOS are untested.

`PublishAot` is supported: the program then needs no .NET runtime, but still
the native libraries, and ICU (`libicu`) as any .NET program does, unless it
sets `InvariantGlobalization`.

## Source, documentation and license

<https://github.com/dlech/gisharp>. The code of the bindings is under the MIT
license (`LICENSE.txt`). The documentation, and the messages of deprecated
members, have text of the documentation of GLib, GTK and the other bound
libraries, which is under the LGPL, version 2.1 or later; `NOTICE.md` says where
it is (the package of cairo's bindings has none).
