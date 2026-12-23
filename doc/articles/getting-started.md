# Getting started

A GTK 4 program needs .NET 11, one NuGet package, and GTK itself.

## Install GTK

The packages don't contain the native libraries. Install them from your Linux
distribution, also on the machines that only run the program:

- Debian, Ubuntu: `sudo apt install libgtk-4-1`
- Fedora: `sudo dnf install gtk4`
- Arch Linux: `sudo pacman -S gtk4`
- openSUSE: `sudo zypper install libgtk-4-1`
- Alpine: `sudo apk add gtk4.0`

The bindings are generated from GTK 4.22 and GLib 2.88, and tested with
those. With an older version, a member that it doesn't have fails when it is
called.

## Make the packages

The packages aren't on nuget.org yet. Make them from a clone of the
[repository](https://github.com/dlech/gisharp), into a folder of your choice
(here `packages`, in the clone): `dotnet pack GISharp.slnx -o packages`.

Then tell NuGet to take GISharp's packages from that folder, and any others
from nuget.org, by a file `nuget.config` next to your project file:

```xml
<?xml version="1.0" encoding="utf-8"?>
<configuration>
  <packageSources>
    <clear />
    <add key="gisharp" value="/path/to/gisharp/packages" />
    <add key="nuget" value="https://api.nuget.org/v3/index.json" />
  </packageSources>
  <packageSourceMapping>
    <packageSource key="gisharp">
      <package pattern="GISharp.*" />
    </packageSource>
    <packageSource key="nuget">
      <package pattern="*" />
    </packageSource>
  </packageSourceMapping>
</configuration>
```

NuGet keeps a copy of each version of a package that it has used. After
packing the same version again, delete `gisharp.*` in `~/.nuget/packages`.

## Make a project

`dotnet new console -o Hello` makes a project. Reference `GISharp.Lib.Gtk.4.0`
in its project file:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net11.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="GISharp.Lib.Gtk.4.0" Version="0.1.0-preview.1" />
  </ItemGroup>
</Project>
```

The bindings of GDK, Gio, GObject and GLib come with it, and so do the
source generator and the analyzer for [GObject classes defined in
C#](define-a-class.md). A program without GTK can reference only
`GISharp.Lib.Gio.2.0` or `GISharp.Lib.GObject.2.0`.

## Write the program

This `Program.cs` shows a button that counts its clicks; `dotnet run` runs
it:

```csharp
using GISharp.Lib.GObject;
using GISharp.Lib.Gtk;
using GISharp.Runtime;
using Application = GISharp.Lib.Gtk.Application; // (not GISharp.Lib.Gio.Application)
using Object = GISharp.Lib.GObject.Object; // (not System.Object)

[GType("HelloCounter")]
public sealed partial class Counter : Object
{
    [GProperty("count")]
    public partial int Count { get; set; }
}

[GType("HelloApplication")]
public sealed partial class HelloApplication : Application
{
    protected override void DoActivate()
    {
        base.DoActivate();
        var counter = new Counter();
        var button = new Button();
        // (GLib converts the number to a string)
        counter.BindProperty("count", button, "label", BindingFlags.SyncCreate);
        button.ClickedSignal += _ => counter.Count++;
        new ApplicationWindow(this) { Title = "Hello", Child = button }.Present();
    }
}

public static class Program
{
    public static int Main(string[] args)
    {
        using var app = new HelloApplication();
        return app.Run(args);
    }
}
```

- `Counter` is a GObject class: the source generator implements its property
  `count`, which notifies of its changes, so the button's label follows it.
- [Writing an application](application.md) goes on from here.

## Publish it

With `<PublishAot>true</PublishAot>` in the project file's `PropertyGroup`,
`dotnet publish` makes a native executable, which needs no .NET runtime. (Set
it there, not on the command line.) Publishing needs a C compiler, `clang` or
`gcc`.

The program still needs GTK, and ICU as any .NET program does: distributions
have it as `libicu` or similar, but a minimal installation, as in a
container, may lack it. With
`<InvariantGlobalization>true</InvariantGlobalization>` it needs none, and
formats and compares text without regard to the user's language.
