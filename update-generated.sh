#!/bin/bash

set -e

# macOS 10.15 hack
export DYLD_LIBRARY_PATH=/System/Library/Frameworks/ImageIO.framework/Versions/A/Resources:/opt/homebrew/lib::/usr/local/lib

export GenerateFullPaths=true

if [ ! -z $DEBUG ]; then
    debug="--debug"
fi

# build once instead of once per project
dotnet build tools/CodeGen/CodeGen.csproj -v quiet -nologo

generate() {
    dotnet run --no-build --project tools/CodeGen/CodeGen.csproj -- $debug generate -p src/Lib/$1
}

if [ $# -gt 0 ]; then
    # the given projects, in the given order
    for p in "$@"; do
        generate $p
    done
    exit 0
fi

# All projects, a level at a time: a project uses the gir.xml of the projects
# it includes, so those are generated first. Projects in the same level are
# independent of each other and are generated in parallel.
levels=(
    "GLib-2.0"
    "GLibUnix-2.0 GModule-2.0 GObject-2.0"
    "Cairo-1.0 GIRepository-2.0 Gio-2.0 Graphene-1.0 HarfBuzz-0.0"
    "GdkPixbuf-2.0 Pango-1.0"
    "Gdk-4.0"
    "Gsk-4.0"
    "Gtk-4.0"
    "Adw-1"
)

for level in "${levels[@]}"; do
    pids=()
    for p in $level; do
        generate $p > >(sed "s/^/[$p] /") 2>&1 &
        pids+=($!)
    done
    # let the whole level finish before failing
    failed=0
    for pid in "${pids[@]}"; do
        wait $pid || failed=1
    done
    # and the output filters
    wait
    if [ $failed -ne 0 ]; then
        exit 1
    fi
done
