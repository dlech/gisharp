// SPDX-License-Identifier: MIT

using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using GISharp.Lib.GObject;
using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.Adw.Docs;

// what doc/articles says of libadwaita (see BoundTypesTests and
// NamesTableTests of Test.Gtk-4.0 for the other libraries)
public class DocsTests
{
    static string Page(string name, [CallerFilePath] string path = "") =>
        File.ReadAllText(Path.Combine(Path.GetDirectoryName(path)!, "../../../doc/articles", name))
            .Replace("\r", "");

    static readonly Type[] types = typeof(Lib.Adw.Bin)
        .Assembly.GetExportedTypes()
        .Where(x => !x.IsNested && !x.IsSubclassOf(typeof(TypeClass)))
        .ToArray();

    // (of the .NET SDK)
    static readonly string[] implicitUsings =
    [
        "System",
        "System.Collections.Generic",
        "System.IO",
        "System.Linq",
        "System.Net.Http",
        "System.Threading",
        "System.Threading.Tasks",
    ];

    // the names in code in what follows a text, until the next empty line
    static string[] NamesAfter(string page, string text)
    {
        var match = Regex.Match(
            Page(page),
            Regex.Escape(text) + @"\s+(.*?)\n\n",
            RegexOptions.Singleline
        );
        Assert.That(match.Success, text);
        return Regex
            .Matches(match.Groups[1].Value, @"`(\w+)`")
            .Select(x => x.Groups[1].Value)
            .ToArray();
    }

    [Test]
    public void TestBoundTypes()
    {
        var expected = types
            .Where(x => x.IsSubclassOf(typeof(Opaque)))
            .Select(x => x.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.That(
            NamesAfter("bound-types.md", "in a package of its own (`GISharp.Lib.Adw.1`):"),
            Is.EqualTo(expected),
            string.Join(", ", expected.Select(x => $"`{x}`"))
        );
    }

    [Test]
    public void TestNames()
    {
        var others = new[]
        {
            typeof(Lib.GLib.MainLoop),
            typeof(Lib.GObject.Object),
            typeof(Lib.Gio.File),
            typeof(Lib.Gdk.Display),
            typeof(Lib.Gtk.Widget),
            typeof(Lib.Cairo.Context),
            typeof(Lib.Pango.FontDescription),
            typeof(Opaque),
        }
            .Select(x => x.Assembly)
            // (the reference assemblies of .NET, which forward its types)
            .Concat(
                new[]
                {
                    "netstandard",
                    "System.Runtime",
                    "System.Collections",
                    "System.Linq",
                    "System.Net.Http",
                    "System.Threading",
                }.Select(System.Reflection.Assembly.Load)
            )
            .SelectMany(x => x.GetExportedTypes().Concat(x.GetForwardedTypes()))
            .Where(x =>
                !x.IsNested
                && (
                    implicitUsings.Contains(x.Namespace)
                    || x.Namespace?.StartsWith("GISharp.", StringComparison.Ordinal) == true
                )
            )
            .Select(x => x.Name)
            .ToHashSet();
        var expected = types.Select(x => x.Name).Where(others.Contains).Order().ToArray();
        Assert.That(
            NamesAfter("names.md", "(libadwaita) too gets these names twice:"),
            Is.EqualTo(expected),
            string.Join(", ", expected.Select(x => $"`{x}`"))
        );
    }
}
