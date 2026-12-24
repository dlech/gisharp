// SPDX-License-Identifier: MIT

using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using GISharp.ApiList;
using NUnit.Framework;

namespace GISharp.Test.CodeGen;

// doc/api/*.txt lists the public API of the libraries as it is
public class ApiListTests
{
    static string Folder([CallerFilePath] string path = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, "..", "..", "doc", "api"));

    [Test]
    public void TestUpToDate()
    {
        var lists = ApiList.ApiList.GetLists().ToArray();
        Assert.That(
            Directory.GetFiles(Folder(), "*.txt").Select(Path.GetFileName),
            Is.EquivalentTo(lists.Select(x => x.Name))
        );
        foreach (var (name, text) in lists)
        {
            var expected = text.Split('\n');
            var actual = File.ReadAllText(Path.Combine(Folder(), name))
                .Replace("\r", "")
                .Split('\n');
            // (the first line that differs: the lists are long)
            var i = expected.Zip(actual).TakeWhile(x => x.First == x.Second).Count();
            Assert.That(
                (actual.ElementAtOrDefault(i), actual.Length),
                Is.EqualTo((expected.ElementAtOrDefault(i), expected.Length)),
                $"line {i + 1} of {name}: run `dotnet run --project tools/ApiList doc/api`"
            );
        }
    }

    [TestCase("GISharp.Lib.Gtk.4.0", "public class Button : Widget, IActionable")]
    [TestCase("GISharp.Lib.Gtk.4.0", "    public Button(string label)")]
    [TestCase("GISharp.Lib.Gtk.4.0", "    public string? IconName { get; set; }")]
    [TestCase("GISharp.Lib.Gtk.4.0", "    public event Button.ClickedSignalHandler ClickedSignal")]
    [TestCase(
        "GISharp.Lib.Gtk.4.0",
        "    public delegate void Button.ClickedSignalHandler(Button button)"
    )]
    [TestCase("GISharp.Lib.Gtk.4.0", "    protected internal virtual void DoClicked()")]
    [TestCase(
        "GISharp.Lib.Gtk.4.0",
        "public delegate int CustomSorterFunc(GObject.Object a, GObject.Object b)"
    )]
    [TestCase(
        "GISharp.Lib.GLib.2.0",
        "public sealed class Strv<T> : Strv, IEnumerable<T> where T : ByteString"
    )]
    [TestCase("GISharp.Lib.Gio.2.0", "    extension(IFile file)")]
    [TestCase("GISharp.Lib.Gio.2.0", "        public string Uri { get; }")]
    [TestCase("GISharp.Lib.Gio.2.0", "    Object = 1", false)]
    [TestCase("GISharp.Lib.Gdk.4.0", "    Copy = 1")]
    [TestCase("GISharp.Lib.Gio.2.0", "    static IFile NewForPath(Filename path)")]
    [TestCase(
        "GISharp.Lib.Gtk.4.0",
        "    [DisallowNull] public Widget? VisibleChild { get; set; }"
    )]
    [TestCase("GISharp.Lib.Gtk.4.0", "    [AllowNull] public TextBuffer Buffer { get; set; }")]
    [TestCase("GISharp.Lib.Gio.2.0", "public interface IFile : GObject.GInterface<GObject.Object>")]
    // (hidden from completion, or for the bindings only)
    [TestCase("GISharp.Runtime", "    public static object? BeginCallback()", false)]
    [TestCase("GISharp.Lib.Gtk.4.0", "    public struct UnmanagedStruct", false)]
    public void TestLine(string library, string line, bool isListed = true)
    {
        var (_, text) = ApiList.ApiList.GetLists().Single(x => x.Name == library + ".txt");
        Assert.That(text.Split('\n').Contains(line), Is.EqualTo(isListed));
    }
}
