// SPDX-License-Identifier: MIT

using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using GISharp.Lib.GObject;
using GISharp.Runtime;
using NUnit.Framework;
using Object = GISharp.Lib.GObject.Object;

namespace GISharp.Test.Gtk.Docs;

// doc/articles/bound-types.md lists every class and interface that is bound
public class BoundTypesTests
{
    static string Page([CallerFilePath] string path = "") =>
        File.ReadAllText(
                Path.Combine(Path.GetDirectoryName(path)!, "../../../doc/articles/bound-types.md")
            )
            .Replace("\r", "");

    static bool IsObsolete(Type type) => type.IsDefined(typeof(ObsoleteAttribute), inherit: false);

    static bool IsWidget(Type type) => type.IsAssignableTo(typeof(Lib.Gtk.Widget));

    static readonly object[] sections =
    [
        new object[] { "Widgets", typeof(Lib.Gtk.Widget), (Func<Type, bool>)IsWidget },
        new object[]
        {
            "Other types of GTK",
            typeof(Lib.Gtk.Widget),
            (Func<Type, bool>)(x => !IsWidget(x)),
        },
        new object[] { "GDK", typeof(Lib.Gdk.Display), (Func<Type, bool>)(_ => true) },
        new object[] { "Gio", typeof(Lib.Gio.File), (Func<Type, bool>)(_ => true) },
        new object[] { "Pango", typeof(Lib.Pango.FontDescription), (Func<Type, bool>)(_ => true) },
        new object[] { "cairo", typeof(Lib.Cairo.Context), (Func<Type, bool>)(_ => true) },
    ];

    [TestCaseSource(nameof(sections))]
    public void TestSection(string title, Type ofAssembly, Func<Type, bool> isListed)
    {
        var expected = ofAssembly
            .Assembly.GetExportedTypes()
            .Where(x => !x.IsNested && !IsObsolete(x) && isListed(x))
            .Where(x =>
                x.IsInterface
                    ? x.IsDefined(typeof(GTypeAttribute), inherit: false)
                    : x.IsSubclassOf(typeof(Opaque))
                        && !x.IsAssignableTo(typeof(TypeClass))
                        && !x.IsAssignableTo(typeof(TypeInterface))
            )
            .Select(x => x.Name)
            .Order(StringComparer.Ordinal)
            .Select(x => $"`{x}`")
            .ToArray();
        var section = Regex.Match(
            Page(),
            $@"^## {title}\n(.*?)(?=^## |\z)",
            RegexOptions.Multiline | RegexOptions.Singleline
        );
        Assert.That(section.Success, title);
        var actual = Regex.Matches(section.Groups[1].Value, "`[^`]+`").Select(x => x.Value);
        Assert.That(
            actual,
            Is.EqualTo(expected),
            "SECTION " + title + ": " + string.Join(", ", expected)
        );
    }
}
