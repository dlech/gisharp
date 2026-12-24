// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using NUnit.Framework;

namespace GISharp.Test.CodeGen;

public class IncludedDocTests
{
    static string LibDirectory([CallerFilePath] string path = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, "..", "..", "src", "Lib"));

    // the members by name, with whether they have a text
    static ILookup<string, bool> Members(string path) =>
        (File.Exists(path) ? XDocument.Load(path).Root!.Elements("member") : []).ToLookup(
            x => x.Attribute("name")!.Value,
            x => x.HasElements
        );

    /// <summary>
    /// The generator writes Foo.xmldoc only once. The text of a member that is bound
    /// later has to be copied there from Foo.Generated.xmldoc.
    /// </summary>
    [Test]
    public void TestNoTextIsMissing()
    {
        var count = 0;
        var wrong = new List<string>();
        var members = new Dictionary<string, ILookup<string, bool>>();
        ILookup<string, bool> GetMembers(string path)
        {
            if (!members.TryGetValue(path, out var value))
            {
                members.Add(path, value = Members(path));
            }
            return value;
        }

        foreach (
            var source in Directory
                .EnumerateDirectories(LibDirectory())
                .SelectMany(x => Directory.EnumerateFiles(x, "*.cs"))
        )
        {
            foreach (
                var include in Regex
                    .Matches(
                        File.ReadAllText(source),
                        @"<include file=""([^""]+)\.xmldoc"" path=""declaration/member\[@name='([^']+)'\]"
                    )
                    .Select(x =>
                        (File: x.Groups[1].Value, Member: WebUtility.HtmlDecode(x.Groups[2].Value))
                    )
                    .Distinct()
            )
            {
                count++;
                var path = Path.Combine(Path.GetDirectoryName(source)!, include.File);
                var texts = GetMembers(path + ".xmldoc")[include.Member].ToArray();
                if (texts.Length != 1)
                {
                    wrong.Add($"{include.File}.xmldoc has {texts.Length} of {include.Member}");
                }
                // (many have none in the GIR file either)
                else if (
                    !texts[0] && GetMembers(path + ".Generated.xmldoc")[include.Member].Any(x => x)
                )
                {
                    wrong.Add($"{include.File}.xmldoc has no text for {include.Member}");
                }
            }
        }
        Assert.That(wrong, Is.Empty);
        // (that the expression still finds them)
        Assert.That(count, Is.GreaterThan(10_000));
    }
}
