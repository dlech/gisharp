#!/bin/bash

set -e 

# macOS 10.15 hack
export DYLD_LIBRARY_PATH=/System/Library/Frameworks/ImageIO.framework/Versions/A/Resources:/opt/homebrew/lib::/usr/local/lib

export GenerateFullPaths=true

if [ $# -gt 0 ]; then
    projects="$@"
else
    # order matters - dependencies first
    projects="GLib-2.0 GLibUnix-2.0 GObject-2.0 Gio-2.0 GModule-2.0 GIRepository-2.0 GdkPixbuf-2.0 Cairo-1.0 Graphene-1.0 HarfBuzz-0.0 Pango-1.0 Gdk-4.0 Gsk-4.0 Gtk-4.0"
fi

if [ ! -z $DEBUG ]; then
    debug="--debug"
fi

for p in $projects; do
    dotnet run --project tools/CodeGen/CodeGen.csproj -- $debug generate -p src/Lib/$p
done
