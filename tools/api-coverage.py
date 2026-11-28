#!/usr/bin/env python3
# SPDX-License-Identifier: MIT
"""Reports how much of each library's GIR API is generated.

For each project in src/Lib, compares the public API in the system GIR file
(non-deprecated, introspectable functions, methods and constructors) with
the project's generated gir.xml. Also counts the generated APIs with
annotations that need a careful review (callbacks, arrays, container
transfer, caller-allocated out parameters).

Prints a Markdown report (e.g. for $GITHUB_STEP_SUMMARY). With --risky, also
lists the generated APIs with those annotations.
"""

import argparse
import os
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
    args = parser.parse_args()

    if not args.gir_dir.is_dir():
        print(f"error: {args.gir_dir} is not a directory", file=sys.stderr)
        return 1

    # e.g. the Cairo-1.0 project uses cairo-1.0.gir
    system_girs = {p.name.lower(): p for p in args.gir_dir.glob("*.gir")}

    rows = []
    risky = []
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
    return 0


if __name__ == "__main__":
    try:
        sys.exit(main())
    except ET.ParseError as ex:
        print(f"error: can't read a GIR file: {ex}", file=sys.stderr)
        sys.exit(1)
