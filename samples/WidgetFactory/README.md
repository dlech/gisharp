# Widget Factory

A C# port of GTK's widget-factory demo (`demos/widget-factory` of GTK 4.22.4),
a collection of widgets for easy theme testing, which exercises most of the
GTK API that GISharp binds.

    dotnet run --project samples/WidgetFactory

Building it needs `glib-compile-resources` (in `libglib2.0-dev-bin` on
Debian/Ubuntu), which compiles `data/` into a GResource.

`GTK_DEBUG_AUTO_QUIT=1` quits after half a second, for automated runs.

## License

This sample is under the GNU Lesser General Public License, version 2 or
(at your option) any later version (see `COPYING`), as the GTK demo it is
ported from, unlike the rest of the code (MIT). Its C# code is a port of
`widget-factory.c` (Copyright (C) 2011 Canonical Ltd), and everything under
`data/` (the UI definition, CSS, icons, images and video) is copied from GTK
unchanged, except that `widget-factory.gresource.xml` drops the
`xml-stripblanks` preprocessing, which needs `xmllint` (and is wrapped
differently).

## Status

The window, its actions and accelerators (except printing, and the images
of the background dialog), the dialogs and the lock button work. Most signal
handlers of the UI definition are stubs, and parts of the pages are not
ported yet; see the `TODO` comments.
