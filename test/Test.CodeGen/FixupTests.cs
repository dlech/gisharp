// SPDX-License-Identifier: MIT

using System.IO;
using System.Linq;
using System.Xml.Linq;
using GISharp.CodeGen;
using NUnit.Framework;

namespace GISharp.Test.CodeGen
{
    public class FixupTests
    {
        static readonly XNamespace gi = "http://www.gtk.org/introspection/core/1.0";
        static readonly XNamespace glib = "http://www.gtk.org/introspection/glib/1.0";

        static XDocument NewGir() =>
            XDocument.Parse(
                """
                <repository xmlns="http://www.gtk.org/introspection/core/1.0"
                            xmlns:c="http://www.gtk.org/introspection/c/1.0"
                            xmlns:glib="http://www.gtk.org/introspection/glib/1.0">
                  <namespace name="Test">
                    <class name="Thing" glib:type-name="TestThing"/>
                  </namespace>
                </repository>
                """
            );

        static int Apply(XDocument gir, string yaml) =>
            gir.ApplyFixup(Fixup.Parse(new StringReader(yaml)).ToList());

        [Test]
        public void TestChangeNamespacedAttribute()
        {
            var gir = NewGir();
            var misses = Apply(
                gir,
                """
                - !change-attribute
                  name: glib:type-name
                  regex: Test(.*)
                  replace: My$1
                  xpath: gi:repository/gi:namespace/gi:class[@name='Thing']
                """
            );
            var thing = gir.Descendants(gi + "class").Single();
            Assert.That(misses, Is.Zero);
            Assert.That(thing.Attribute(glib + "type-name")?.Value, Is.EqualTo("MyThing"));
            // not added as a separate attribute without the namespace
            Assert.That(thing.Attribute("type-name"), Is.Null);
        }

        [Test]
        public void TestFixupThatMatchesNothingIsCounted()
        {
            var gir = NewGir();
            var misses = Apply(
                gir,
                """
                - !set-attribute
                  name: introspectable
                  value: 0
                  xpath: gi:repository/gi:namespace/gi:class[@name='NoSuchThing']
                """
            );
            Assert.That(misses, Is.EqualTo(1));
        }
    }
}
