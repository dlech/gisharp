#!/usr/bin/env python3
# SPDX-License-Identifier: MIT
"""Reports how much of each library's GIR API is generated.

For each project in src/Lib, compares the public API in the system GIR file
(non-deprecated, introspectable functions, methods and constructors) with
the project's generated gir.xml. Also counts the generated APIs with
annotations that need a careful review (callbacks, arrays, container
transfer, caller-allocated out parameters).

Prints a Markdown report (e.g. for $GITHUB_STEP_SUMMARY). With --risky, also
lists the generated APIs with those annotations. With --used-by, also lists
the APIs that the given C source files use (e.g. an app to port) that are
not generated yet, by library and type (also deprecated and not
introspectable ones, which need fixups). Macros (e.g. g_signal_connect) are
not in the GIR files, so the functions they call are only found where they
are called by name.
"""

import argparse
import re
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

CORE = "{http://www.gtk.org/introspection/core/1.0}"
C = "{http://www.gtk.org/introspection/c/1.0}"
CALLABLES = ("function", "method", "constructor")


def parse(path):
    try:
        return ET.parse(path).getroot()
    except ET.ParseError as ex:
        raise ET.ParseError(f"{path}: {ex}") from ex


def public_callables(path):
    """Yields (c_identifier, element) for the public API in a GIR file."""
    root = parse(path)
    for e in root.iter():
        if not e.tag.startswith(CORE) or e.tag[len(CORE):] not in CALLABLES:
            continue
        if e.get("introspectable") == "0" or e.get("deprecated") == "1":
            continue
        yield e.get(C + "identifier") or e.get("name"), e


def all_identifiers(path):
    """Gets the C identifiers of every callable in a GIR file."""
    root = parse(path)
    return {
        e.get(C + "identifier")
        for e in root.iter()
        if e.tag.startswith(CORE) and e.tag[len(CORE):] in CALLABLES and e.get(C + "identifier")
    }


def callables_by_type(path):
    """Yields (c_identifier, type name or "", note) for every callable in a
    GIR file, where note says if it is deprecated or not introspectable."""
    for namespace in parse(path).iter(CORE + "namespace"):
        for top in namespace:
            if top.tag[len(CORE):] in CALLABLES:
                pairs = [("", top)]
            else:
                pairs = [(top.get("name"), e) for e in top if e.tag[len(CORE):] in CALLABLES]
            for type_name, e in pairs:
                if not e.get(C + "identifier"):
                    continue
                note = (
                    "not introspectable" if e.get("introspectable") == "0"
                    else "deprecated" if e.get("deprecated") == "1"
                    else ""
                )
                yield e.get(C + "identifier"), type_name, note


def used_identifiers(path):
    """Gets the identifiers in a C source file (not in comments or strings)."""
    text = path.read_text(errors="replace")
    # (a // comment goes on after a line that ends with a backslash, and a
    # literal does not span lines, e.g. for an apostrophe in #error text)
    text = re.sub(
        r"/\*.*?\*/|//(?:\\.|[^\\\n])*|\"(?:\\.|[^\"\\\n])*\"|'(?:\\.|[^'\\\n])*'",
        " ",
        text,
        flags=re.S,
    )
    return set(re.findall(r"\b[a-z][a-z0-9]*_[a-z0-9_]+\b", text))


def risks(e):
    """Gets the annotations of a callable that need a careful review."""
    params = list(e.iter(CORE + "parameter")) + list(e.iter(CORE + "instance-parameter"))
    ret = e.find(CORE + "return-value")
    nodes = params + ([ret] if ret is not None else [])
    found = []
    if any(p.get("scope") for p in params):
        found.append("callback")
    if any(n.find(CORE + "array") is not None for n in nodes):
        found.append("array")
    if any(n.get("transfer-ownership") == "container" for n in nodes):
        found.append("container transfer")
    if any(p.get("caller-allocates") == "1" for p in params):
        found.append("caller-allocates")
    return found


def main():
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument("--repo", type=Path, default=Path(__file__).resolve().parent.parent)
    parser.add_argument("--gir-dir", type=Path, default=Path("/usr/share/gir-1.0"))
    parser.add_argument("--risky", action="store_true", help="list the generated APIs that need review")
    parser.add_argument(
        "--used-by",
        type=Path,
        nargs="+",
        metavar="FILE",
        help="list the APIs that these C source files use that are not generated",
    )
    args = parser.parse_args()

    if not args.gir_dir.is_dir():
        print(f"error: {args.gir_dir} is not a directory", file=sys.stderr)
        return 1
    for path in args.used_by or []:
        if not path.is_file():
            print(f"error: {path} is not a file", file=sys.stderr)
            return 1

    # e.g. the Cairo-1.0 project uses cairo-1.0.gir
    system_girs = {p.name.lower(): p for p in args.gir_dir.glob("*.gir")}

    rows = []
    risky = []
    # C identifier -> (library, type name or "", note) of the APIs that are not
    # generated (only for --used-by)
    missing = {}
    for project in sorted(p for p in (args.repo / "src/Lib").iterdir() if p.is_dir()):
        system_gir = system_girs.get(f"{project.name}.gir".lower())
        generated_gir = project / "gir.xml"
        if system_gir is None:
            print(f"warning: no system GIR file for {project.name}", file=sys.stderr)
            continue
        available = dict(public_callables(system_gir))
        in_system = all_identifiers(system_gir)
        generated = dict(public_callables(generated_gir)) if generated_gir.exists() else {}
        # the generator adds functions (e.g. *_get_type) that aren't in the GIR
        generated = {k: e for k, e in generated.items() if k in in_system}
        n_generated = sum(1 for k in generated if k in available)
        # not introspectable (or deprecated) upstream, but enabled by fixups
        n_fixups = len(generated) - n_generated
        project_risky = [(k, risks(e)) for k, e in generated.items()]
        project_risky = [(k, r) for k, r in project_risky if r]
        risky.extend((project.name, k, r) for k, r in project_risky)
        rows.append((project.name, n_generated, len(available), n_fixups, len(project_risky)))
        if args.used_by:
            for k, type_name, note in callables_by_type(system_gir):
                if k not in generated:
                    missing[k] = (project.name, type_name, note)

    if not rows:
        print(f"error: no projects with GIR files in {args.gir_dir}", file=sys.stderr)
        return 1

    total_generated = sum(r[1] for r in rows)
    total_available = sum(r[2] for r in rows)
    print("## API coverage\n")
    print(
        f"{total_generated} of {total_available} public functions, methods and constructors "
        f"({total_generated * 100 // max(total_available, 1)}%) are generated. "
        "Counts non-deprecated, introspectable APIs in the system GIR files.\n"
    )
    print("| Library | Generated | In GIR | Coverage | Enabled by fixups | Need review |")
    print("| --- | ---: | ---: | ---: | ---: | ---: |")
    for name, gen, avail, n_fixups, n_risky in sorted(rows, key=lambda r: -r[2]):
        print(
            f"| {name} | {gen} | {avail} | {gen * 100 // max(avail, 1)}% | {n_fixups} | {n_risky} |"
        )
    print(
        "\n\"Enabled by fixups\": generated although not introspectable (or deprecated) "
        "upstream. \"Need review\": generated APIs with callbacks, arrays, container "
        "transfer or caller-allocated out parameters, where ownership and lifetime are "
        "easy to get wrong."
    )

    if args.risky:
        print("\n### Generated APIs that need review\n")
        for name, identifier, r in risky:
            print(f"- {name}: `{identifier}` ({', '.join(r)})")

    if args.used_by:
        used = set()
        for path in args.used_by:
            used.update(used_identifiers(path))
        needed = sorted((*missing[k], k) for k in used if k in missing)
        print(f"\n### Not generated, used by {', '.join(p.name for p in args.used_by)}\n")
        print(f"{len(needed)} APIs.\n")
        last = None
        for library, type_name, note, identifier in needed:
            if (library, type_name) != last:
                print(f"- {library}: {type_name or '(functions)'}")
                last = (library, type_name)
            print(f"  - `{identifier}`" + (f" ({note})" if note else ""))
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main())
    except ET.ParseError as ex:
        print(f"error: can't read a GIR file: {ex}", file=sys.stderr)
        sys.exit(1)
