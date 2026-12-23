#!/bin/bash
# SPDX-License-Identifier: MIT
#
# Publishes test/AotSmoke with NativeAOT and runs its self-test.
#
#   test/aot-smoke.sh [--cc gcc|clang] [--allow-warnings] [--time]
#
# --cc      the native compiler and linker (CppCompilerAndLinker; .NET's
#           default is clang)
# --allow-warnings
#           don't fail on IL2xxx/IL3xxx warnings (without it, any fails:
#           the libraries are trim- and AOT-safe), only print them
# --time    also time the start (--startup, median of 5) of the normal build
#           and the native one, and print the native file size
set -euo pipefail
cd "$(dirname "$0")/.."
cc=""
strict=1
time=0
while [ $# -gt 0 ]; do
    case "$1" in
        --cc) cc="${2:?--cc needs a compiler}"; shift 2 ;;
        --allow-warnings) strict=0; shift ;;
        --time) time=1; shift ;;
        *) echo "unknown option: $1" >&2; exit 2 ;;
    esac
done
dotnet=${DOTNET:-dotnet}
command -v "$dotnet" > /dev/null || dotnet=~/.dotnet/dotnet
out=$(mktemp -d)
trap 'rm -rf "$out"' EXIT
args=(-c Release -p:NuGetAudit=false)
[ -n "$cc" ] && args+=(-p:CppCompilerAndLinker="$cc")

echo "== publish"
# (the trim analysis warnings come from compiling the libraries
# (IsAotCompatible), so they are rebuilt; and from ILC, which prints none of
# its output left from before)
rm -rf test/AotSmoke/obj/Release/net11.0/*/native
if ! { "$dotnet" build test/AotSmoke "${args[@]}" --no-incremental \
    && "$dotnet" publish test/AotSmoke "${args[@]}" -o "$out/native"; } > "$out/publish.log" 2>&1; then
    grep -E ": error " "$out/publish.log" | sort -u | head -40 || tail -30 "$out/publish.log"
    echo "FAILED: the publish"
    exit 1
fi
# (the compiler's, "file(line,col): warning ILnnnn: message [project]", once
# each (build and publish print them both); ILC's, "file(line): Trim analysis
# warning ILnnnn: message", or "ILC : ..." of no file, once each. Counted
# apart: ILC reports some of the compiler's again, of another line, and some
# of its own)
compiler=$(grep -E "warning IL[23][0-9]{3}" "$out/publish.log" | grep -vE "(Trim|AOT) analysis warning" \
    | sed -E 's/ \[[^]]*\]$//; s|^.*/src/|src/|; s|^.*/test/|test/|' | sort -u || true)
ilc=$(grep -E "(Trim|AOT) analysis warning IL[23][0-9]{3}" "$out/publish.log" \
    | sed -E 's/ \[[^]]*\]$//; s|^.*/src/|src/|; s|^.*/test/|test/|' | sort -u || true)
ncompiler=$(printf '%s' "$compiler" | grep -c . || true)
nilc=$(printf '%s' "$ilc" | grep -c . || true)
echo "IL2xxx/IL3xxx warnings: the compiler's $ncompiler, ILC's $nilc"
if [ "$ncompiler" -gt 0 ] || [ "$nilc" -gt 0 ]; then
    printf '%s\n' "$compiler" "$ilc" | grep . | sed -E 's/: warning (IL[0-9]+):.*/: \1/; s/: (Trim|AOT) analysis warning (IL[0-9]+):.*/: \2 (ILC)/' | head -80
    [ "$strict" = 1 ] && { echo "FAILED: IL2xxx/IL3xxx warnings (--allow-warnings to go on)"; exit 1; }
fi

echo "== self-test (native)"
passed=1
timeout 120 "$out/native/AotSmoke" > "$out/self-test.log" 2>&1 || passed=0
cat "$out/self-test.log"
grep -qx PASSED "$out/self-test.log" || passed=0

if [ "$time" = 1 ]; then
    "$dotnet" build test/AotSmoke "${args[@]}" -o "$out/jit" > "$out/build.log" 2>&1 \
        || { grep ": error " "$out/build.log" | head; exit 1; }
    median() {
        local times=() start end
        for _ in 1 2 3 4 5; do
            start=$(date +%s%N)
            timeout 60 "$@" --startup > /dev/null 2>&1 || true
            end=$(date +%s%N)
            times+=($(( (end - start) / 1000000 )))
        done
        printf '%s\n' "${times[@]}" | sort -n | sed -n 3p
    }
    timeout 60 "$out/jit/AotSmoke" --startup > /dev/null 2>&1 || true # (to warm the caches)
    native="(not timed: the self-test failed)"
    [ "$passed" = 1 ] && native="$(median "$out/native/AotSmoke") ms"
    echo "startup, median of 5: normal $(median "$out/jit/AotSmoke") ms, native $native"
    echo "native size: $(stat -c %s "$out/native/AotSmoke") bytes"
fi
[ "$passed" = 1 ] || { echo "FAILED: the native self-test"; exit 1; }
echo "PASSED"
