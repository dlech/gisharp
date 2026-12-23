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
        public void TestKeepName()
        {
            var gir = XDocument.Parse(
                """
                <repository version="1.2" xmlns="http://www.gtk.org/introspection/core/1.0"
                            xmlns:c="http://www.gtk.org/introspection/c/1.0"
                            xmlns:gs="http://gisharp.org/introspection/gisharp/1.0">
                  <namespace name="KeepName" version="1.0">
                    <constant name="KEY_a" value="1" c:type="KEY_a"><type name="gint"/></constant>
                    <constant name="KEY_b" value="2" c:type="KEY_b" gs:keep-name="1"><type name="gint"/></constant>
                    <constant name="0_b" value="3" c:type="0_b" gs:keep-name="1"><type name="gint"/></constant>
                  </namespace>
                </repository>
                """
            );
            gir.ApplyBuiltinFixup();
            XNamespace gs = "http://gisharp.org/introspection/gisharp/1.0";
            Assert.That(
                gir.Descendants(gi + "constant")
                    .Select(x => x.Attribute(gs + "managed-name")?.Value),
                Is.EqualTo(new[] { "KeyA", "KEY_b", "_0_b" })
            );
        }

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

        [Test]
        public void TestOpaqueRecordWithGTypeIsBoxed()
        {
            // (e.g. GdkEventSequence, which has no copy or ref method)
            var gir = XDocument.Parse(
                """
                <repository xmlns="http://www.gtk.org/introspection/core/1.0"
                            xmlns:c="http://www.gtk.org/introspection/c/1.0"
                            xmlns:glib="http://www.gtk.org/introspection/glib/1.0">
                  <namespace name="Test" shared-library="libtest.so.0">
                    <record name="Sequence" c:type="TestSequence" opaque="1" glib:type-name="TestSequence" glib:get-type="test_sequence_get_type" />
                    <record name="Point" c:type="TestPoint" glib:type-name="TestPoint" glib:get-type="test_point_get_type">
                      <field name="x"><type name="gint" c:type="int"/></field>
                    </record>
                    <record name="Opaque" c:type="TestOpaque" opaque="1" />
                    <!-- (one with a free function, but no copy function, e.g.
                         GskRenderReplay, whose GType is a pointer type) -->
                    <record name="Replay" c:type="TestReplay" opaque="1" glib:type-name="TestReplay" glib:get-type="test_replay_get_type">
                      <method name="free" c:identifier="test_replay_free">
                        <return-value transfer-ownership="none"><type name="none" c:type="void"/></return-value>
                        <parameters>
                          <instance-parameter name="replay" transfer-ownership="full"><type name="Replay" c:type="TestReplay*"/></instance-parameter>
                        </parameters>
                      </method>
                    </record>
                  </namespace>
                </repository>
                """
            );
            gir.ApplyBuiltinFixup();
            Assert.That(
                gir.Descendants(glib + "boxed").Select(x => x.Attribute("name")!.Value),
                Is.EqualTo(new[] { "Sequence" })
            );
            // (not a struct with fields, nor an opaque one without a GType,
            // nor one with a free function but no copy function)
            Assert.That(
                gir.Descendants(gi + "record").Select(x => x.Attribute("name")!.Value),
                Is.EqualTo(new[] { "Point", "Opaque", "Replay" })
            );
        }

        [Test]
        public void TestAsyncFinishFunc()
        {
            var gir = XDocument.Parse(
                """
                <repository xmlns="http://www.gtk.org/introspection/core/1.0"
                            xmlns:c="http://www.gtk.org/introspection/c/1.0"
                            xmlns:glib="http://www.gtk.org/introspection/glib/1.0">
                  <namespace name="Test" shared-library="libtest.so.0">
                    <class name="Thing" glib:type-name="TestThing" glib:get-type="test_thing_get_type">
                      <method name="open" c:identifier="test_thing_open" glib:finish-func="open_finish">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <instance-parameter name="thing" transfer-ownership="none"><type name="Thing"/></instance-parameter>
                          <parameter name="callback" transfer-ownership="none" scope="async" closure="1">
                            <type name="Gio.AsyncReadyCallback" c:type="GAsyncReadyCallback"/>
                          </parameter>
                          <parameter name="user_data" transfer-ownership="none"><type name="gpointer"/></parameter>
                        </parameters>
                      </method>
                      <method name="open_finish" c:identifier="test_thing_open_finish">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <instance-parameter name="thing" transfer-ownership="none"><type name="Thing"/></instance-parameter>
                          <parameter name="result" transfer-ownership="none"><type name="Gio.AsyncResult" c:type="GAsyncResult*"/></parameter>
                        </parameters>
                      </method>
                      <method name="load_at_scale_async" c:identifier="test_thing_load_at_scale_async" glib:finish-func="test_thing_load_finish">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <instance-parameter name="thing" transfer-ownership="none"><type name="Thing"/></instance-parameter>
                          <parameter name="callback" transfer-ownership="none" scope="async" closure="1">
                            <type name="Gio.AsyncReadyCallback" c:type="GAsyncReadyCallback"/>
                          </parameter>
                          <parameter name="user_data" transfer-ownership="none"><type name="gpointer"/></parameter>
                        </parameters>
                      </method>
                      <method name="load_finish" c:identifier="test_thing_load_finish">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <instance-parameter name="thing" transfer-ownership="none"><type name="Thing"/></instance-parameter>
                          <parameter name="result" transfer-ownership="none"><type name="Gio.AsyncResult" c:type="GAsyncResult*"/></parameter>
                        </parameters>
                      </method>
                    </class>
                  </namespace>
                </repository>
                """
            );
            gir.ApplyBuiltinFixup();

            XNamespace gs = "http://gisharp.org/introspection/gisharp/1.0";
            XElement Method(string name) =>
                gir.Descendants(gi + "method").Single(x => x.Attribute("name")!.Value == name);

            // paired by glib:finish-func, also without the "_async" suffix
            Assert.That(Method("open").Attribute(gs + "async")?.Value, Is.EqualTo("1"));
            Assert.That(
                Method("open").Attribute(gs + "managed-name")!.Value,
                Is.EqualTo("OpenAsync")
            );
            Assert.That(Method("open_finish").Attribute(gs + "finish")?.Value, Is.EqualTo("1"));
            // and by C identifier, also when the names don't match
            Assert.That(
                Method("load_at_scale_async").Attribute(gs + "async-finish")!.Value,
                Is.EqualTo("LoadFinish")
            );
            Assert.That(Method("load_finish").Attribute(gs + "finish")?.Value, Is.EqualTo("1"));
        }

        [Test]
        public void TestPropertySetterAttribute()
        {
            var gir = XDocument.Parse(
                """
                <repository xmlns="http://www.gtk.org/introspection/core/1.0"
                            xmlns:c="http://www.gtk.org/introspection/c/1.0"
                            xmlns:glib="http://www.gtk.org/introspection/glib/1.0">
                  <namespace name="Test" shared-library="libtest.so.0">
                    <class name="Image" glib:type-name="TestImage" glib:get-type="test_image_get_type">
                      <property name="icon-name" writable="1" transfer-ownership="none" getter="get_icon_name" setter="set_from_icon_name">
                        <type name="utf8"/>
                      </property>
                      <method name="get_icon_name" c:identifier="test_image_get_icon_name">
                        <return-value transfer-ownership="none"><type name="utf8"/></return-value>
                        <parameters>
                          <instance-parameter name="image" transfer-ownership="none"><type name="Image"/></instance-parameter>
                        </parameters>
                      </method>
                      <method name="set_from_icon_name" c:identifier="test_image_set_from_icon_name">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <instance-parameter name="image" transfer-ownership="none"><type name="Image"/></instance-parameter>
                          <parameter name="icon_name" transfer-ownership="none"><type name="utf8"/></parameter>
                        </parameters>
                      </method>
                    </class>
                  </namespace>
                </repository>
                """
            );
            gir.ApplyBuiltinFixup();

            XNamespace gs = "http://gisharp.org/introspection/gisharp/1.0";
            var setter = gir.Descendants(gi + "method")
                .Single(x => x.Attribute("name")!.Value == "set_from_icon_name");
            // the setter of the IconName property, though not "set_icon_name"
            Assert.That(
                setter.Attribute(gs + "property-setter-for")?.Value,
                Is.EqualTo("IconName")
            );
        }

        [Test]
        public void TestSpecialFuncsNamedByGir()
        {
            var gir = XDocument.Parse(
                """
                <repository xmlns="http://www.gtk.org/introspection/core/1.0"
                            xmlns:c="http://www.gtk.org/introspection/c/1.0"
                            xmlns:glib="http://www.gtk.org/introspection/glib/1.0">
                  <namespace name="Test" shared-library="libtest.so.0">
                    <!-- like PangoAttribute -->
                    <record name="Attribute" c:type="TestAttribute" copy-function="test_attribute_copy" free-function="test_attribute_destroy">
                      <method name="copy" c:identifier="test_attribute_copy">
                        <return-value transfer-ownership="full"><type name="Attribute"/></return-value>
                        <parameters>
                          <instance-parameter name="attr" transfer-ownership="none"><type name="Attribute"/></instance-parameter>
                        </parameters>
                      </method>
                      <method name="destroy" c:identifier="test_attribute_destroy">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <instance-parameter name="attr" transfer-ownership="full"><type name="Attribute"/></instance-parameter>
                        </parameters>
                      </method>
                    </record>
                  </namespace>
                </repository>
                """
            );
            gir.ApplyBuiltinFixup();

            XNamespace gs = "http://gisharp.org/introspection/gisharp/1.0";
            string? specialFunc(string name) =>
                gir.Descendants(gi + "method")
                    .Single(x => x.Attribute("name")!.Value == name)
                    .Attribute(gs + "special-func")
                    ?.Value;
            Assert.That(specialFunc("copy"), Is.EqualTo("copy"));
            // by the free-function attribute, since it is not named "free"
            Assert.That(specialFunc("destroy"), Is.EqualTo("free"));
        }

        // (a reference counted type is copied by ref: its copy, which makes
        // a new object, is a method like any other)
        [Test]
        public void TestCopyOfReferenceCountedType()
        {
            static string method(string name) => $"""
                <method name="{name}" c:identifier="test_set_{name}">
                  <return-value transfer-ownership="full"><type name="Set"/></return-value>
                  <parameters>
                    <instance-parameter name="self" transfer-ownership="none"><type name="Set"/></instance-parameter>
                  </parameters>
                </method>
                """;
            // (like GtkBitset, whose copy comes before its ref)
            var gir = XDocument.Parse(
                $"""
                <repository xmlns="http://www.gtk.org/introspection/core/1.0"
                            xmlns:c="http://www.gtk.org/introspection/c/1.0"
                            xmlns:glib="http://www.gtk.org/introspection/glib/1.0">
                  <namespace name="Test" shared-library="libtest.so.0">
                    <record name="Set" c:type="TestSet" glib:type-name="TestSet" glib:get-type="test_set_get_type">
                      {method("copy")}
                      {method("ref")}
                      {method("unref")}
                    </record>
                  </namespace>
                </repository>
                """
            );
            gir.ApplyBuiltinFixup();

            XNamespace gs = "http://gisharp.org/introspection/gisharp/1.0";
            XElement find(string name) =>
                gir.Descendants(gi + "method").Single(x => x.Attribute("name")!.Value == name);
            Assert.That(find("ref").Attribute(gs + "special-func")?.Value, Is.EqualTo("ref"));
            Assert.That(find("copy").Attribute(gs + "special-func"), Is.Null);
            Assert.That(find("copy").Attribute(gs + "pinvoke-only"), Is.Null);
        }
    }
}
