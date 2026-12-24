# Agent notes for GISharp

## Prerequisites

- The .NET SDK matching `GISharpTargetFramework` in `Directory.Build.props`.
- The GLib/GTK runtime libraries for running tests (installed with the `-dev` packages).
- `glib-compile-resources` for building `samples/WidgetFactory` (in
  `libglib2.0-dev-bin` on Debian/Ubuntu, which `libgtk-4-dev` pulls in).
- The GIR XML files (`/usr/share/gir-1.0/*.gir`) of all libraries in `src/Lib` (and
  their includes) for regenerating bindings. They are in the `-dev` packages (e.g.
  `gir1.2-glib-2.0-dev`, `libgtk-4-dev`, `libadwaita-1-dev` on Debian/Ubuntu); typelibs
  alone are not enough.

## Commands

- Build: `dotnet build GISharp.slnx`
- Test one library: `dotnet test test/Test.GLib-2.0` (`run-tests.sh` runs them all);
  one test: `dotnet test test/Test.GObject-2.0 --filter Name=TestReferences`
- Regenerate all bindings: `./update-generated.sh` (handles the dependency order; projects given as arguments run in the given order); one
  library: `./update-generated.sh GLib-2.0`
- After a change of the public API: `dotnet run --project tools/ApiList doc/api` writes
  the lists of signatures (`doc/api/*.txt`), which a test of `test/Test.CodeGen` compares.
- NativeAOT check: `test/aot-smoke.sh [--cc gcc] [--allow-warnings] [--time]` publishes
  `test/AotSmoke` (not in the solution) with NativeAOT and runs its self-test; it fails on
  any IL2xxx/IL3xxx warning (`--allow-warnings` only prints them) and, with `--time`,
  prints the startup of the normal and the native build and the native size.
- NuGet packages: `dotnet pack GISharp.slnx -o <folder>` makes one of each library (their
  metadata and version are in `src/Directory.Build.props`);
  `test/package-smoke.sh [--cc gcc] [--worktree] [--keep]` packs a clean clone (of the last
  commit) and builds, runs and publishes a new project with the packages. It publishes
  nothing.
- Format: `dotnet tool restore`, then `dotnet csharpier format <files>` for the files you
  changed (generated files are skipped).

## Generated code

- `*.Generated.cs`, `*.Generated.xmldoc`, `gir.xml` and `NativeLibraries.Generated.cs` are
  CodeGen output. Never edit them; change the hand-written partial (`Foo.cs`), the fixups,
  or the generator, then regenerate.
- `Foo.xmldoc` (without `.Generated`) is hand-maintained documentation, created once by
  CodeGen and then edited by hand.
- After changing CodeGen, regenerate all libraries and review the diff of the generated
  code, including files that were added or removed.

## Fixups (`src/Lib/*/gir-fixup/*.yml`)

- Format: `tools/CodeGen/Docs/fixup-file-format.rst`.
- `_default.yml` holds a `!generate` allowlist; top-level GIR elements that are not listed
  are not generated. New upstream API must be added there explicitly.
- CodeGen logs a warning for every fixup that matches nothing. After updating GLib/GTK,
  check these first: often the upstream annotation was fixed and the fixup can be deleted.

## Gotchas

- DllImport names are platform-neutral (`glib-2.0`, `gtk-4`) and are resolved by
  `GISharp.Runtime.NativeLibraryResolver`; don't use file names like `libgtk-4.so.1`.
- `GObject.Object` proxies use toggle references, qdata and GC handles across threads.
  Read the comments in `Object.cs` before changing its constructor, `Dispose` or
  `GetInstance`.

## Samples (`samples/`)

- `samples/WidgetFactory` is a C# port of GTK's widget-factory demo. It is
  LGPL-2.0-or-later (its own `COPYING`), as the GTK code it is ported from,
  unlike the rest of the code (MIT); `data/` is GTK's, unchanged but
  `widget-factory.gresource.xml` (no `xml-stripblanks`, which needs `xmllint`,
  and wrapped differently).
- Run it with `dotnet run --project samples/WidgetFactory`;
  `GTK_DEBUG_AUTO_QUIT=1` quits after half a second.

## Analyzers (`src/Analyzers`)

- Before writing or changing a diagnostic rule (`GI1001`, `GI1110`, ...), write its
  decision table: every input that matters, and the expected diagnostic, or none, for
  every combination that is valid C#, with the reason (what GLib or the generator
  actually does). For rules about GObject subclasses the inputs are typically: generic
  (and how many type arguments); sealed, abstract or intermediate; partial; primary
  constructor; handle constructor public, protected, private or absent; parent generated
  or registered in C#; constructors C# declares implicitly; extra constructor parameters.
- Test each row in `test/Test.Analyzers`, data-driven where practical, and keep the table
  beside the tests so that a reviewer can check the rows and look for missing ones.
- Word each message to claim only what the rule checks: "has no public handle
  constructor", not "GLib can't create it", unless the rule proves that.
- Rules written from a sentence and a few examples tend to miss combinations, and their
  messages tend to promise more than they check.

## Conventions

- Keep regenerated output in its own commit, separate from generator or fixup changes.
- Changes to object lifetime/ownership need a regression test that fails without the fix.
