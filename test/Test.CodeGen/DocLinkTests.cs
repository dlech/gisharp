// SPDX-License-Identifier: MIT

using System.Linq;
using System.Text;
using System.Xml.Linq;
using GISharp.CodeGen;
using GISharp.CodeGen.Gir;
using GISharp.CodeGen.Syntax;
using NUnit.Framework;

namespace GISharp.Test.CodeGen
{
    public class DocLinkTests
    {
        static Namespace NewNamespace()
        {
            var gir = XDocument.Parse(
                """
                <repository version="1.2" xmlns="http://www.gtk.org/introspection/core/1.0"
                            xmlns:c="http://www.gtk.org/introspection/c/1.0"
                            xmlns:glib="http://www.gtk.org/introspection/glib/1.0">
                  <namespace name="Test" version="1.0" shared-library="libtest.so.0" c:identifier-prefixes="Test" c:symbol-prefixes="test">
                    <class name="Thing" c:symbol-prefix="thing" c:type="TestThing" glib:type-name="TestThing" glib:get-type="test_thing_get_type" glib:type-struct="ThingClass">
                      <doc xml:space="preserve">Override @activate to do it.</doc>
                      <method name="foreach" c:identifier="test_thing_foreach">
                        <doc xml:space="preserve">Calls @func with @user_data.</doc>
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <instance-parameter name="thing" transfer-ownership="none"><type name="Thing"/></instance-parameter>
                          <parameter name="func" transfer-ownership="none" scope="call" closure="1"><type name="ThingFunc"/></parameter>
                          <parameter name="user_data" transfer-ownership="none" nullable="1" allow-none="1"><type name="gpointer"/></parameter>
                        </parameters>
                      </method>
                      <!-- with a type that can't be resolved -->
                      <method name="bad" c:identifier="test_thing_bad">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <instance-parameter name="thing" transfer-ownership="none"><type name="Thing"/></instance-parameter>
                          <parameter name="missing" transfer-ownership="none"><type name="Missing" c:type="TestMissing*"/></parameter>
                        </parameters>
                      </method>
                      <virtual-method name="activate">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <instance-parameter name="thing" transfer-ownership="none"><type name="Thing"/></instance-parameter>
                        </parameters>
                      </virtual-method>
                      <method name="do_it" c:identifier="test_thing_do_it">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <instance-parameter name="thing" transfer-ownership="none"><type name="Thing"/></instance-parameter>
                        </parameters>
                      </method>
                      <method name="get_size" c:identifier="test_thing_get_size">
                        <return-value transfer-ownership="none"><type name="gint"/></return-value>
                        <parameters>
                          <instance-parameter name="thing" transfer-ownership="none"><type name="Thing"/></instance-parameter>
                        </parameters>
                      </method>
                      <method name="unref" c:identifier="test_thing_unref">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <instance-parameter name="thing" transfer-ownership="full"><type name="Thing"/></instance-parameter>
                        </parameters>
                      </method>
                      <property name="label" writable="1" transfer-ownership="none" default-value="NULL">
                        <doc xml:space="preserve">The label, see test_thing_bad().</doc>
                        <type name="utf8"/>
                      </property>
                      <property name="visible" writable="1" transfer-ownership="none" default-value="TRUE">
                        <doc xml:space="preserve">Whether it is visible.</doc>
                        <type name="gboolean"/>
                      </property>
                      <property name="font" writable="1" transfer-ownership="none" default-value="Sans @p [class@Test.Thing] &lt;10&gt;">
                        <doc xml:space="preserve">The font.&#10;</doc>
                        <type name="utf8"/>
                      </property>
                      <property name="zero-text" writable="1" transfer-ownership="none" default-value="0">
                        <doc xml:space="preserve">The zero-text.&#10;</doc>
                        <type name="utf8"/>
                      </property>
                      <property name="count" writable="1" transfer-ownership="none" default-value="9007199254740993">
                        <doc xml:space="preserve">The count.&#10;</doc>
                        <type name="gint64"/>
                      </property>
                      <property name="max-count" writable="1" transfer-ownership="none" default-value="9223372036854775807">
                        <doc xml:space="preserve">The max-count.</doc>
                        <type name="gint64"/>
                      </property>
                      <property name="max-size" writable="1" transfer-ownership="none" default-value="18446744073709551615">
                        <doc xml:space="preserve">The max-size.</doc>
                        <type name="guint64"/>
                      </property>
                      <property name="max-depth" writable="1" transfer-ownership="none" default-value="2147483647">
                        <doc xml:space="preserve">The max-depth.</doc>
                        <type name="gint"/>
                      </property>
                      <property name="position" writable="1" transfer-ownership="none" default-value="4294967295">
                        <doc xml:space="preserve">The position.</doc>
                        <type name="guint"/>
                      </property>
                      <property name="min-offset" writable="1" transfer-ownership="none" default-value="-2147483648">
                        <doc xml:space="preserve">The min-offset.</doc>
                        <type name="gint"/>
                      </property>
                      <property name="max-ratio" writable="1" transfer-ownership="none" default-value="179769313486231570000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000000.000000">
                        <doc xml:space="preserve">The max-ratio.</doc>
                        <type name="gdouble"/>
                      </property>
                      <property name="min-scale" writable="1" transfer-ownership="none" default-value="-340282346638528859811704183484516925440.000000">
                        <doc xml:space="preserve">The min-scale.</doc>
                        <type name="gfloat"/>
                      </property>
                      <property name="ratio" writable="1" transfer-ownership="none" default-value="0.500000">
                        <doc xml:space="preserve">The ratio.&#10;</doc>
                        <type name="gdouble"/>
                      </property>
                      <property name="color" writable="1" transfer-ownership="none" default-value="TEST_COLOR_RED">
                        <doc xml:space="preserve">The color.&#10;</doc>
                        <type name="Color"/>
                      </property>
                      <property name="shade" writable="1" transfer-ownership="none" default-value="TEST_COLOR_DARK_RED">
                        <doc xml:space="preserve">The shade.&#10;</doc>
                        <type name="Color"/>
                      </property>
                      <!-- (moved to a type by a fixup, else it is not generated) -->
                      <constant name="INVALID_POSITION" value="4294967295" c:type="TEST_INVALID_POSITION">
                        <type name="guint" c:type="guint"/>
                      </constant>
                      <!-- private -->
                      <constant name="UNSET" value="2147483647" c:type="TEST_UNSET" xmlns:gs="http://gisharp.org/introspection/gisharp/1.0" gs:access-modifiers="private">
                        <type name="gint" c:type="gint"/>
                      </constant>
                      <!-- the limit itself -->
                      <constant name="MAXINT64" value="9223372036854775807" c:type="TEST_MAXINT64">
                        <type name="gint64" c:type="gint64"/>
                      </constant>
                      <glib:signal name="changed" when="last">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                      </glib:signal>
                    </class>
                    <callback name="ThingFunc" c:type="TestThingFunc">
                      <return-value transfer-ownership="none"><type name="none"/></return-value>
                      <parameters>
                        <parameter name="user_data" transfer-ownership="none" nullable="1" allow-none="1" closure="0"><type name="gpointer"/></parameter>
                      </parameters>
                    </callback>
                    <record name="ThingClass" c:type="TestThingClass" glib:is-gtype-struct-for="Thing">
                      <field name="activate">
                        <callback name="activate">
                          <return-value transfer-ownership="none"><type name="none"/></return-value>
                          <parameters>
                            <parameter name="thing" transfer-ownership="none"><type name="Thing"/></parameter>
                          </parameters>
                        </callback>
                      </field>
                    </record>
                    <enumeration name="Color" c:type="TestColor">
                      <!-- before "red", whose C identifier is a suffix of its -->
                      <member name="dark_red" value="2" c:identifier="TEST_COLOR_DARK_RED"/>
                      <member name="red" value="0" c:identifier="TEST_COLOR_RED"/>
                      <!-- renamed, e.g. by a fixup -->
                      <member name="green" value="1" c:identifier="TEST_COLOR_LIGHT_GREEN"/>
                      <!-- (made a method by a fixup) -->
                      <method name="to_string" c:identifier="test_color_to_string">
                        <doc xml:space="preserve">Gets @color as a string.</doc>
                        <return-value transfer-ownership="full"><type name="utf8"/></return-value>
                        <parameters>
                          <instance-parameter name="color" transfer-ownership="none"><type name="Color"/></instance-parameter>
                        </parameters>
                      </method>
                    </enumeration>
                  </namespace>
                </repository>
                """
            );
            gir.ApplyBuiltinFixup();
            return new Repository(gir).Namespace;
        }

        static string Convert(string text)
        {
            var builder = new StringBuilder(text);
            DocExtensions.ConvertGiDocgenLinks(builder, NewNamespace());
            return builder.ToString();
        }

        [TestCase("[class@Test.Thing]", "<see cref=\"Thing\"/>")]
        [TestCase("[class@Thing]", "<see cref=\"Thing\"/>")]
        [TestCase("[class@Test.Thing#anchor]", "<see cref=\"Thing\"/>")]
        [TestCase("[method@Test.Thing.do_it]", "<see cref=\"Thing.DoIt()\"/>")]
        [TestCase("[enum@Test.Color]", "<see cref=\"Color\"/>")]
        [TestCase("[enum@Test.Color.RED]", "<see cref=\"Color.Red\"/>")]
        [TestCase("[enum@Test.Color.red]", "<see cref=\"Color.Red\"/>")]
        [TestCase("[signal@Test.Thing::changed]", "<see cref=\"Thing.ChangedSignal\"/>")]
        [TestCase("[enum@Test.Color.LIGHT_GREEN]", "<see cref=\"Color.Green\"/>")]
        [TestCase("[property@Test.Thing:label]", "<see cref=\"Thing.Label\"/>")]
        // a getter is the property
        [TestCase("[method@Test.Thing.get_size]", "<see cref=\"Thing.Size\"/>")]
        // (pinvoke-only)
        [TestCase("[method@Test.Thing.unref]", "<c>Test.Thing.unref</c>")]
        [TestCase("[method@Other.Thing.do_it]", "<c>Other.Thing.do_it</c>")]
        // no managed member
        [TestCase("[vfunc@Test.Thing.do_it]", "<c>Test.Thing.do_it</c>")]
        [TestCase("[enum@Test.Color.BLUE]", "<c>Test.Color.BLUE</c>")]
        [TestCase("[class@Other.Thing]", "<c>Other.Thing</c>")]
        // upstream typo without "]"
        [TestCase("a [class@Test.Thing is", "a <see cref=\"Thing\"/> is")]
        public void TestConvert(string link, string expected)
        {
            Assert.That(Convert(link), Is.EqualTo(expected));
        }

        [Test]
        public void TestPropertyDefaultValue()
        {
            var ns = NewNamespace();
            var properties = ns.Classes.Single().Properties.ToList();
            var docs = properties[0].Doc.GetDocCommentTrivia().ToFullString();
            // the default of the C# type goes without saying
            Assert.That(docs, Does.Not.Contain("default value"));
            docs = properties[1].Doc.GetDocCommentTrivia().ToFullString();
            Assert.That(docs, Does.Contain("The default value is <c>true</c>."));
        }

        [TestCase("font", "The default value is <c>\"Sans @p [class@Test.Thing] &lt;10&gt;\"</c>.")]
        // not the default of the C# type (null)
        [TestCase("zero-text", "The default value is <c>\"0\"</c>.")]
        // not rounded to a double
        [TestCase("count", "The default value is 9007199254740993.")]
        // the C# constants for the limits
        [TestCase("max-count", "The default value is <see cref=\"long.MaxValue\"/>.")]
        [TestCase("max-size", "The default value is <see cref=\"ulong.MaxValue\"/>.")]
        // the constant of the API for it
        // not a private constant
        [TestCase("max-depth", "The default value is <see cref=\"int.MaxValue\"/>.")]
        [TestCase("position", "The default value is <see cref=\"Thing.InvalidPosition\"/>.")]
        [TestCase("min-offset", "The default value is <see cref=\"int.MinValue\"/>.")]
        [TestCase("max-ratio", "The default value is <see cref=\"double.MaxValue\"/>.")]
        [TestCase("min-scale", "The default value is <see cref=\"float.MinValue\"/>.")]
        [TestCase("ratio", "The default value is 0.5.")]
        [TestCase("color", null)]
        [TestCase("shade", "The default value is <see cref=\"Color.DarkRed\"/>.")]
        public void TestPropertyDefaultValueByType(string name, string? expected)
        {
            var ns = NewNamespace();
            var property = ns.Classes.Single().Properties.Single(x => x.GirName == name);
            var docs = property.Doc.GetDocCommentTrivia().ToFullString();
            if (expected is null)
            {
                Assert.That(docs, Does.Not.Contain("default value"));
            }
            else
            {
                Assert.That(docs, Does.Contain(expected));
                // no empty paragraph from the trailing newline of the doc
                Assert.That(docs, Does.Not.Contain("<para>\n/// </para>"));
            }
        }

        // as in the GIR (g_strescape())
        [TestCase(@"Sans 10", "\"Sans 10\"")]
        [TestCase(@"Dialog is locked.\nClick", "\"Dialog is locked.\\nClick\"")]
        [TestCase(@"caf\303\251", "\"café\"")]
        [TestCase(@"\""quoted\"" \\ back", "\"\\\"quoted\\\" \\\\ back\"")]
        [TestCase(@"bell\007", "\"bell\\u0007\"")]
        [TestCase(@"a\342\200\250b", "\"a\\u2028b\"")]
        [TestCase(@"emoji 😀 \t", "\"emoji 😀 \\t\"")]
        [TestCase(@"trailing\", "\"trailing\\\\\"")]
        public void TestDefaultStringLiteral(string escaped, string expected)
        {
            Assert.That(
                DocExtensions.ToCSharpLiteral(DocExtensions.CUnescape(escaped)),
                Is.EqualTo(expected)
            );
        }

        [Test]
        public void TestNoCrefToWhatFailedToGenerate()
        {
            var ns = NewNamespace();
            var thing = ns.Classes.Single();
            // as when the generator could not generate them
            ns.AllTypes.Single(x => x.GirName == "Color")
                .LogException(new System.InvalidOperationException());
            ((GIBase)ns.FindNodeByCIdentifier("test_thing_do_it")).LogException(
                new System.InvalidOperationException()
            );
            thing
                .Properties.Single(x => x.GirName == "label")
                .LogException(new System.InvalidOperationException());

            var builder = new StringBuilder(
                "[enum@Test.Color] [enum@Test.Color.RED] [method@Test.Thing.do_it] "
                    + "[property@Test.Thing:label] [class@Test.Thing] [property@Test.Thing:visible]"
            );
            DocExtensions.ConvertGiDocgenLinks(builder, ns);
            Assert.That(
                builder.ToString(),
                Is.EqualTo(
                    "<c>Test.Color</c> <c>Test.Color.RED</c> <c>Test.Thing.do_it</c> "
                        + "<c>Test.Thing:label</c> <see cref=\"Thing\"/> <see cref=\"Thing.Visible\"/>"
                )
            );
        }

        [Test]
        public void TestNoCrefToVirtualMethodThatFailedToGenerate()
        {
            var ns = NewNamespace();
            var thing = ns.Classes.Single();
            var docs = thing.Doc.GetDocCommentTrivia().ToFullString();
            Assert.That(docs, Does.Contain("<see cref=\"DoActivate\"/>"));

            thing.VirtualMethods.Single().LogException(new System.InvalidOperationException());
            docs = thing.Doc.GetDocCommentTrivia().ToFullString();
            Assert.That(docs, Does.Contain("<c>activate</c>"));
        }

        [Test]
        public void TestNoCrefToUnresolvableCallable()
        {
            var ns = NewNamespace();
            var label = ns.Classes.Single().Properties.Single(x => x.GirName == "label");
            // not an exception (the member of the docs would fail to generate)
            var docs = label.Doc.GetDocCommentTrivia().ToFullString();
            Assert.That(docs, Does.Contain("see test_thing_bad()."));
        }

        [Test]
        public void TestNoCrefToResolveOnly()
        {
            var ns = NewNamespace();
            var color = ns.AllTypes.Single(x => x.GirName == "Color");
            color.Element.SetAttributeValue(
                (System.Xml.Linq.XNamespace)GISharp.CodeGen.Globals.GISharpNamespace
                    + "resolve-only",
                "1"
            );
            var builder = new StringBuilder("[enum@Test.Color] [class@Test.Thing]");
            DocExtensions.ConvertGiDocgenLinks(builder, ns);
            Assert.That(builder.ToString(), Is.EqualTo("<c>Test.Color</c> <see cref=\"Thing\"/>"));
            // and it is not declared
            var units = new Repository(ns.Element.Document!).GetCompilationUnits();
            Assert.That(units.Select(x => x.name), Does.Not.Contain("Color"));
        }

        [Test]
        public void TestNoParamrefToUnmanagedParameter()
        {
            var ns = NewNamespace();
            var method = ns.Classes.Single().Methods.Single(x => x.GirName == "foreach");
            var docs = method.Doc.GetDocCommentTrivia().ToFullString();
            // the user data is not a parameter of the managed method
            Assert.That(
                docs,
                Does.Contain("Calls <paramref name=\"func\"/> with <c>userData</c>.")
            );
        }

        [Test]
        public void TestParamrefToReceiver()
        {
            var ns = NewNamespace();
            // a function of an enum is an extension method, whose receiver
            // is a parameter
            var method = (Method)ns.FindNodeByCIdentifier("test_color_to_string");
            Assert.That(method.IsExtensionMethod, Is.True);
            var docs = method.Doc.GetDocCommentTrivia().ToFullString();
            Assert.That(docs, Does.Contain("Gets <paramref name=\"color\"/> as a string."));
        }
    }
}
