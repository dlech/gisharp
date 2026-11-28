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

        [Test]
        public void TestInterfaceGetterProperties()
        {
            var gir = XDocument.Parse(
                """
                <repository xmlns="http://www.gtk.org/introspection/core/1.0"
                            xmlns:c="http://www.gtk.org/introspection/c/1.0"
                            xmlns:glib="http://www.gtk.org/introspection/glib/1.0">
                  <namespace name="Test" shared-library="libtest.so.0">
                    <interface name="Thing" glib:type-name="TestThing" glib:get-type="test_thing_get_type">
                      <property name="name" transfer-ownership="none">
                        <type name="utf8"/>
                      </property>
                      <function name="parse_name" c:identifier="test_thing_parse_name">
                        <return-value transfer-ownership="full"><type name="Thing"/></return-value>
                        <parameters>
                          <parameter name="name" transfer-ownership="none"><type name="utf8"/></parameter>
                        </parameters>
                      </function>
                      <method name="get_path" c:identifier="test_thing_get_path">
                        <return-value transfer-ownership="full"><type name="utf8"/></return-value>
                        <parameters>
                          <instance-parameter name="thing" transfer-ownership="none"><type name="Thing"/></instance-parameter>
                        </parameters>
                      </method>
                      <method name="get_name" c:identifier="test_thing_get_name">
                        <return-value transfer-ownership="none"><type name="utf8"/></return-value>
                        <parameters>
                          <instance-parameter name="thing" transfer-ownership="none"><type name="Thing"/></instance-parameter>
                        </parameters>
                      </method>
                      <method name="get_parse_name" c:identifier="test_thing_get_parse_name">
                        <return-value transfer-ownership="full"><type name="utf8"/></return-value>
                        <parameters>
                          <instance-parameter name="thing" transfer-ownership="none"><type name="Thing"/></instance-parameter>
                        </parameters>
                      </method>
                      <method name="get_parent" c:identifier="test_thing_get_parent">
                        <return-value transfer-ownership="full"><type name="Thing"/></return-value>
                        <parameters>
                          <instance-parameter name="thing" transfer-ownership="none"><type name="Thing"/></instance-parameter>
                        </parameters>
                      </method>
                    </interface>
                  </namespace>
                </repository>
                """
            );
            gir.ApplyBuiltinFixup();

            XNamespace gs = "http://gisharp.org/introspection/gisharp/1.0";
            var properties = gir.Descendants(gs + "managed-property")
                .Select(x => x.Attribute(gs + "managed-name")!.Value);
            // Name: the GObject property; ParseName: the static function;
            // Parent: a new reference
            Assert.That(properties, Is.EqualTo(new[] { "Path" }));
        }
    }
}
