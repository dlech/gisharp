#!/bin/bash
# SPDX-License-Identifier: MIT
#
# Packs the libraries and uses the packages as a new project does, from a
# local folder: nothing is published anywhere.
#
#   test/package-smoke.sh [--cc gcc|clang] [--worktree] [--keep]
#
# 1. packs a clean clone of the last commit, without a warning
# 2. builds and runs the program of doc/articles/getting-started.md, whose only
#    reference is the Gtk package, outside of the repository and with an empty
#    global packages folder; and breaks a rule of the analyzer
# 3. publishes it with NativeAOT, without a warning, and runs that
#
# It needs a display, and downloads .NET's own packages from nuget.org.
#
# --cc       the native compiler and linker (else .NET chooses)
# --worktree pack the working tree, as it is, instead of a clone
# --keep     don't delete the folder with the packages and the project
set -euo pipefail
cd "$(dirname "$0")/.."
repo=$PWD
cc=""
worktree=0
keep=0
while [ $# -gt 0 ]; do
    case "$1" in
        --cc) cc="${2:?--cc needs a compiler}"; shift 2 ;;
        --worktree) worktree=1; shift ;;
        --keep) keep=1; shift ;;
        *) echo "unknown option: $1" >&2; exit 2 ;;
    esac
done
dotnet=${DOTNET:-dotnet}
command -v "$dotnet" > /dev/null || dotnet=~/.dotnet/dotnet
# (GTK's other renderers log warnings where there is no GPU)
export GSK_RENDERER=${GSK_RENDERER:-cairo}
# (the program that isn't native looks for .NET there)
export DOTNET_ROOT=${DOTNET_ROOT:-$(dirname "$(readlink -f "$(command -v "$dotnet")")")}
export DOTNET_NOLOGO=1 DOTNET_CLI_TELEMETRY_OPTOUT=1

out=$(mktemp -d)
if [ "$keep" = 1 ]; then
    trap 'echo "kept: $out"' EXIT
else
    trap 'rm -rf "$out"' EXIT
fi
fail() {
    echo "FAILED: $1"
    exit 1
}
# runs a command, whose output has to have no warning
quiet() {
    local log=$1
    shift
    "$@" > "$log" 2>&1 || { tail -40 "$log"; fail "$*"; }
    if grep -E "[Ww]arning( [A-Z]+[0-9]+)? ?:" "$log" > "$log.warnings"; then
        sort -u "$log.warnings" | awk 'NR <= 40'
        fail "warnings of: $*"
    fi
}

echo "== pack"
source=$repo
if [ "$worktree" = 0 ]; then
    [ -z "$(git status --porcelain)" ] || echo "(without the uncommitted changes)"
    source=$out/clone
    git clone -q "$repo" "$source"
fi
quiet "$out/pack.log" "$dotnet" pack "$source/GISharp.slnx" -c Release -o "$out/feed" -m:4
(cd "$out/feed" && stat -c '%s %n' -- *.nupkg)

echo "== build and run"
docs=$source/test/Test.Gtk-4.0/Docs
app=$out/Hello
mkdir "$app"
cp "$docs/GettingStarted.csproj" "$app/Hello.csproj"
cp "$docs/GettingStarted.cs" "$app/Program.cs"
sed "s|/path/to/gisharp/packages|$out/feed|" "$docs/GettingStarted.nuget.config" > "$app/nuget.config"
grep -q "\"$out/feed\"" "$app/nuget.config" || fail "no feed in nuget.config"
cp "$source/test/PackageSmoke.cs" "$app/"
version=$(sed -n 's/.*Include="GISharp[^"]*" Version="\([^"]*\)".*/\1/p' "$app/Hello.csproj")
[ -f "$out/feed/GISharp.Lib.Gtk.4.0.$version.nupkg" ] \
    || fail "doc/articles/getting-started.md names version '$version', which isn't the packed one"

export NUGET_PACKAGES=$out/global-packages
cd "$app"
quiet "$out/build.log" "$dotnet" build -c Release -p:EmitCompilerGeneratedFiles=true
echo "restored:"
(cd "$NUGET_PACKAGES" && ls -d gisharp.*/*)
for name in Runtime Lib.{GLib,GObject,Gio,GdkPixbuf}.2.0 Lib.{Gdk,Gtk}.4.0; do
    lib=$NUGET_PACKAGES/gisharp.${name,,}/$version/lib/net11.0/GISharp.$name
    [ -s "$lib.dll" ] && grep -q "<member name=" "$lib.xml" || fail "no GISharp.$name with documentation"
done
find obj -path "*GISharp.Analyzers*" -name "*.cs" | grep . || fail "the source generator generated nothing"

run() {
    timeout 60 "$1" > "$out/run.log" 2>&1 || { cat "$out/run.log"; fail "$1"; }
    cat "$out/run.log"
    [ "$(cat "$out/run.log")" = PASSED ] || fail "the output of $1"
}
run bin/Release/net11.0/Hello

echo "== an analyzer error"
cat > Broken.cs <<'EOF'
[GISharp.Runtime.GType("HelloBroken")]
public sealed class Broken : GISharp.Lib.GObject.Object { }
EOF
! "$dotnet" build -c Release > "$out/broken.log" 2>&1 || fail "a [GType] class that isn't partial builds"
grep -oE "Broken\.cs.*error GI1001: .*" "$out/broken.log" | sort -u | grep . \
    || { tail "$out/broken.log"; fail "no error GI1001"; }
rm Broken.cs

echo "== publish with NativeAOT"
properties="<PublishAot>true</PublishAot>"
[ -n "$cc" ] && properties+="<CppCompilerAndLinker>$cc</CppCompilerAndLinker>"
sed -i "s|<OutputType>Exe</OutputType>|&$properties|" Hello.csproj
rm -rf bin obj
quiet "$out/publish.log" "$dotnet" publish -c Release -o "$out/native"
[ ! -e "$out/native/Hello.dll" ] || fail "not published as a native program"
run "$out/native/Hello"
echo "native size: $(stat -c %s "$out/native/Hello") bytes"
echo "PASSED"
