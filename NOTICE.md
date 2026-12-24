# Licenses

The code of GISharp is under the MIT license ([LICENSE.txt](LICENSE.txt)),
except for `samples/WidgetFactory`. The documentation that comes from the
libraries it binds is under their license.

## Documentation of the bound libraries

GISharp contains text of the documentation of these libraries. That text is
under the GNU Lesser General Public License, version 2.1 or any later version
([LGPL-2.1.txt](LGPL-2.1.txt)):

| Library | Copyright | Source |
|---|---|---|
| GLib, GObject, GIO, GModule | the GLib authors | <https://gitlab.gnome.org/GNOME/glib> |
| GIRepository | the GObject Introspection authors | <https://gitlab.gnome.org/GNOME/gobject-introspection> |
| GDK, GTK | the GTK authors | <https://gitlab.gnome.org/GNOME/gtk> |
| GdkPixbuf | the GdkPixbuf authors | <https://gitlab.gnome.org/GNOME/gdk-pixbuf> |
| Pango | the Pango authors | <https://gitlab.gnome.org/GNOME/pango> |
| libadwaita | the libadwaita authors | <https://gitlab.gnome.org/GNOME/libadwaita> |

(Parts of them are under version 2 or any later version, which allows 2.1.)

It was changed: names, links and examples are converted to those of C#, and
some text is left out, added or rewritten. It is in:

- the documentation in the repository: the `.xmldoc` and `gir.xml` files, some
  of the fixups (`gir-fixup`), and documentation comments;
- the `.xml` file next to each assembly in the packages, which `dotnet build`
  and `dotnet publish` don't copy to the output of a program unless told to;
- the messages of the `Obsolete` attributes of deprecated members, which are
  in the assemblies, and so in the programs that use them.

The package of cairo's bindings has no such text, and is under the MIT license
only.

The libraries themselves aren't part of the repository or the packages.

## samples/WidgetFactory

This sample is a port of a demo of GTK, with files of it, and is under the GNU
Library General Public License, version 2 or any later version (its
`COPYING`). It isn't part of a package.
