// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using GISharp.Lib.Gtk;
using NUnit.Framework;

namespace GISharp.Test.Gtk
{
    public class CssProviderTests
    {
        [SetUp]
        public void SetUp() => GtkDisplay.InitOrIgnore();

        [Test]
        public void TestPriorities()
        {
            Assert.That(StyleProviderPriority.Application, Is.EqualTo(600u));
            Assert.That(StyleProviderPriority.User, Is.EqualTo(800u));
        }

        [Test]
        public void TestParsingErrorSignal()
        {
            var errors = new List<(int Line, int Char, bool IsParserError)>();
            var provider = new CssProvider();
            provider.ParsingErrorSignal += (_, section, error) =>
                errors.Add(
                    (
                        section.StartLocation.Lines,
                        section.StartLocation.LineChars,
                        error.Matches(CssParserError.UnknownValue)
                    )
                );
            provider.LoadFromString("label { color: red; }");
            Assert.That(errors, Is.Empty);
            provider.LoadFromString("label {\n  colour: red;\n}");
            Assert.That(errors, Has.Count.EqualTo(1));
            Assert.That(errors[0].Line, Is.EqualTo(1));
            Assert.That(errors[0].Char, Is.EqualTo(2));
            Assert.That(errors[0].IsParserError, Is.True);
        }

        [Test]
        public void TestSection()
        {
            using var section = new CssSection(
                null,
                new CssLocation { Lines = 1, LineChars = 2 },
                new CssLocation { Lines = 3 }
            );
            Assert.That(section.StartLocation.LineChars, Is.EqualTo(2));
            Assert.That(section.EndLocation.Lines, Is.EqualTo(3));
            Assert.That(section.File, Is.Null);
        }
    }
}
