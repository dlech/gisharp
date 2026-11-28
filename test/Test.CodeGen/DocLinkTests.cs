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
                    <class name="Thing" c:symbol-prefix="thing" c:type="TestThing" glib:type-name="TestThing" glib:get-type="test_thing_get_type">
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
                      <property name="label" writable="1" transfer-ownership="none">
                        <type name="utf8"/>
                      </property>
                      <glib:signal name="changed" when="last">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                      </glib:signal>
                    </class>
                    <enumeration name="Color" c:type="TestColor">
                      <!-- before "red", whose C identifier is a suffix of its -->
                      <member name="dark_red" value="2" c:identifier="TEST_COLOR_DARK_RED"/>
                      <member name="red" value="0" c:identifier="TEST_COLOR_RED"/>
                      <!-- renamed, e.g. by a fixup -->
                      <member name="green" value="1" c:identifier="TEST_COLOR_LIGHT_GREEN"/>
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
    }
}
