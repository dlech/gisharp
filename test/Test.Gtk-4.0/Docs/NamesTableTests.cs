// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace GISharp.Test.Gtk.Docs;

// the table of doc/articles/names.md has every name that is ambiguous with
// the implicit usings of the .NET SDK, or between the bindings
public class NamesTableTests
{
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

    static readonly string[] bindings =
    [
        "GISharp.Lib.Cairo",
        "GISharp.Lib.GLib",
        "GISharp.Lib.GObject",
        "GISharp.Lib.Gdk",
        "GISharp.Lib.Gio",
        "GISharp.Lib.Gtk",
        "GISharp.Lib.Pango",
        "GISharp.Runtime",
    ];

    static string Page([CallerFilePath] string path = "") =>
        File.ReadAllText(
            Path.Combine(Path.GetDirectoryName(path)!, "../../../doc/articles/names.md")
        );

    [Test]
    public void TestTable()
    {
        var types = new[]
        {
            typeof(object),
            typeof(Enumerable),
            typeof(System.Net.Http.HttpClient),
            typeof(Lib.GLib.MainLoop),
            typeof(Lib.GObject.Object),
            typeof(Lib.Gio.File),
            typeof(Lib.Gdk.Display),
            typeof(Lib.Gtk.Widget),
            typeof(Lib.Cairo.Context),
            typeof(Lib.Pango.FontDescription),
            typeof(Runtime.Opaque),
        }
            .SelectMany(x => x.Assembly.GetExportedTypes().Concat(x.Assembly.GetForwardedTypes()))
            // (the reference assemblies' types, wherever they are)
            .Concat(
                new[] { "netstandard", "System.Runtime", "System.Collections", "System.Threading" }
                    .Select(System.Reflection.Assembly.Load)
                    .SelectMany(x => x.GetExportedTypes().Concat(x.GetForwardedTypes()))
            )
            .Where(x => !x.IsNested && x.Namespace is not null)
            // (the class structs, which the page mentions together)
            .Where(x => !x.IsSubclassOf(typeof(Lib.GObject.TypeClass)))
            .Where(x => implicitUsings.Contains(x.Namespace) || bindings.Contains(x.Namespace))
            .Distinct();
        // (a type with another number of type parameters is another name)
        var expected = types
            .GroupBy(x => x.Name)
            .Select(x =>
                (Name: x.Key, Namespaces: x.Select(y => y.Namespace!).Distinct().Order().ToArray())
            )
            .Where(x => x.Namespaces.Length > 1 && x.Namespaces.Any(y => bindings.Contains(y)))
            .Select(x =>
                $"{Regex.Replace(x.Name, "`1$", "<T>")}: {string.Join(", ", x.Namespaces)}"
            )
            .Order()
            .ToArray();
        var actual = Regex
            .Matches(
                Page().Replace("\r", ""),
                @"^\| `([\w<>]+)` \| (.*) \|$",
                RegexOptions.Multiline
            )
            .Select(x =>
                $"{x.Groups[1].Value}: "
                + string.Join(
                    ", ",
                    Regex.Matches(x.Groups[2].Value, "`([^`]+)`").Select(y => y.Groups[1].Value)
                )
            )
            .Order()
            .ToArray();
        Assert.That(actual, Is.EqualTo(expected), string.Join("\n", expected));
    }
}
