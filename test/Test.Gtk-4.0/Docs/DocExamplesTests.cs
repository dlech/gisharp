// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using NUnit.Framework;

namespace GISharp.Test.Gtk.Docs;

// every example of doc/articles (its ```csharp and ```xml blocks) is
// consecutive lines of a source file of the tests: of this folder, or the
// define-a-class guide of Test.GObject-2.0 (it is to be code that a test
// compiles and runs, not a comment)
public partial class DocExamplesTests
{
    static string Root([CallerFilePath] string path = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, "..", "..", ".."));

    // (the lines without their indentation and without blank lines; of a
    // source file, also without file-scoped namespace declarations, which
    // the examples leave out)
    static string[] Lines(string text, bool source = false) =>
        text.Replace("\r", "")
            .Split('\n')
            .Select(x => x.Trim())
            .Where(x => x.Length > 0 && !(source && Regex.IsMatch(x, @"^namespace [\w.]+;$")))
            .ToArray();

    static IEnumerable<string[]> Sources()
    {
        var root = Root();
        var files = Directory
            .GetFiles(Path.Combine(root, "test", "Test.Gtk-4.0", "Docs"))
            .Append(Path.Combine(root, "test", "Test.GObject-2.0", "DefineAClassGuide.cs"));
        return files.Select(x => Lines(File.ReadAllText(x), source: true));
    }

    static bool Contains(string[] source, string[] block) =>
        block.Length <= source.Length
        && Enumerable
            .Range(0, source.Length - block.Length + 1)
            .Any(i => source.Skip(i).Take(block.Length).SequenceEqual(block));

    public static IEnumerable<TestCaseData> Blocks()
    {
        var articles = Path.Combine(Root(), "doc", "articles");
        foreach (var file in Directory.GetFiles(articles, "*.md").Order())
        {
            var text = File.ReadAllText(file).Replace("\r", "");
            var matches = Regex.Matches(
                text,
                @"^```(csharp|xml)\n(.*?)^```$",
                RegexOptions.Multiline | RegexOptions.Singleline
            );
            for (var i = 0; i < matches.Count; i++)
            {
                yield return new TestCaseData(matches[i].Groups[2].Value).SetName(
                    $"TestExample({Path.GetFileName(file)}, {i + 1})"
                );
            }
        }
    }

    [TestCaseSource(nameof(Blocks))]
    public void TestExample(string block)
    {
        var lines = Lines(block);
        Assert.That(lines, Is.Not.Empty);
        Assert.That(
            Sources().Any(x => Contains(x, lines)),
            Is.True,
            "the example isn't in a source file of the tests, as it is:\n" + block
        );
    }

    [Test]
    public void TestFences()
    {
        // (every code block of the articles is one that TestExample checks:
        // ```csharp or ```xml, at the start of a line)
        var articles = Path.Combine(Root(), "doc", "articles");
        foreach (var file in Directory.GetFiles(articles, "*.md"))
        {
            var fences = Regex
                .Matches(
                    File.ReadAllText(file).Replace("\r", ""),
                    @"^.*(```|~~~).*$",
                    RegexOptions.Multiline
                )
                .Select(x => x.Value)
                .ToArray();
            for (var i = 0; i < fences.Length; i += 2)
            {
                Assert.That(fences[i], Is.EqualTo("```csharp").Or.EqualTo("```xml"), file);
                Assert.That(fences.ElementAtOrDefault(i + 1), Is.EqualTo("```"), file);
            }
        }
    }

    [Test]
    public void TestTableOfContents()
    {
        // (every article is in toc.yml, and every entry of it exists)
        var articles = Path.Combine(Root(), "doc", "articles");
        var entries = Regex
            .Matches(File.ReadAllText(Path.Combine(articles, "toc.yml")), @"href: (\S+)")
            .Select(x => x.Groups[1].Value)
            .ToArray();
        Assert.That(
            entries,
            Is.EquivalentTo(Directory.GetFiles(articles, "*.md").Select(Path.GetFileName))
        );
    }
}

public class NamesGuideTests
{
    [Test]
    public void TestNames()
    {
        using var app = new GISharp.Lib.Gtk.Application((string?)null, default);
        var task = NamesGuide.Example.WaitAndNameAsync(app);
        while (!task.IsCompleted)
        {
            GISharp.Lib.GLib.MainContext.Default.Iteration(true);
        }
        Assert.That(task.Result, Is.EqualTo(new[] { "Application", "File" }));
    }
}
