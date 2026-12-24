// SPDX-License-Identifier: MIT

using System.Linq;
using System.Text;
using System.Xml.Linq;
using GISharp.CodeGen;
using GISharp.CodeGen.Gir;
using GISharp.CodeGen.Syntax;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using NUnit.Framework;

namespace GISharp.Test.CodeGen
{
    public class GeneratorTests
    {
        static readonly XNamespace gi = "http://www.gtk.org/introspection/core/1.0";

        // (one, since the type resolver keeps the first repository of a
        // namespace, and another name than the other tests)
        // (shared by the tests, since TypeResolver keeps the first repository
        // of a namespace)
        static readonly System.Lazy<Namespace> @namespace = new(CreateNamespace);

        // a namespace of test GIR, which generating all of it changes (it
        // marks what fails to generate, which is then not generated), so a
        // test that does that uses its own one
        static Namespace CreateNamespace()
        {
            var gir = XDocument.Parse(
                """
                <repository version="1.2" xmlns="http://www.gtk.org/introspection/core/1.0"
                            xmlns:c="http://www.gtk.org/introspection/c/1.0"
                            xmlns:glib="http://www.gtk.org/introspection/glib/1.0"
                            xmlns:gs="http://gisharp.org/introspection/gisharp/1.0">
                  <namespace name="Gen" version="1.0" shared-library="libtest.so.0" c:identifier-prefixes="Test" c:symbol-prefixes="test">
                    <!-- a boxed type whose managed name is not its GIR name -->
                    <record name="RGBA" c:type="TestRGBA" glib:type-name="TestRGBA" glib:get-type="test_rgba_get_type" c:symbol-prefix="rgba">
                      <doc xml:space="preserve">A color with a @red component.</doc>
                      <field name="red" writable="1"><type name="gfloat"/></field>
                      <!-- an override of object.ToString() that is deprecated -->
                      <method name="to_string" c:identifier="test_rgba_to_string" deprecated="1" deprecated-version="1.2">
                        <return-value transfer-ownership="full"><type name="utf8" c:type="char*"/></return-value>
                        <parameters>
                          <instance-parameter name="rgba" transfer-ownership="none"><type name="RGBA" c:type="const TestRGBA*"/></instance-parameter>
                        </parameters>
                      </method>
                      <method name="copy" c:identifier="test_rgba_copy">
                        <return-value transfer-ownership="full"><type name="RGBA" c:type="TestRGBA*"/></return-value>
                        <parameters>
                          <instance-parameter name="rgba" transfer-ownership="none"><type name="RGBA" c:type="const TestRGBA*"/></instance-parameter>
                        </parameters>
                      </method>
                      <method name="free" c:identifier="test_rgba_free">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <instance-parameter name="rgba" transfer-ownership="none"><type name="RGBA" c:type="TestRGBA*"/></instance-parameter>
                        </parameters>
                      </method>
                      <method name="parse" c:identifier="test_rgba_parse">
                        <return-value transfer-ownership="none"><type name="gboolean"/></return-value>
                        <parameters>
                          <instance-parameter name="rgba" transfer-ownership="none"><type name="RGBA" c:type="TestRGBA*"/></instance-parameter>
                          <parameter name="spec" transfer-ownership="none"><type name="utf8" c:type="const char*"/></parameter>
                        </parameters>
                      </method>
                    </record>
                    <!-- a boxed type whose struct has no fields (an opaque struct) -->
                    <record name="Region" c:type="TestRegion" opaque="1" glib:type-name="TestRegion" glib:get-type="test_region_get_type" c:symbol-prefix="region">
                      <method name="copy" c:identifier="test_region_copy">
                        <return-value transfer-ownership="full"><type name="Region" c:type="TestRegion*"/></return-value>
                        <parameters>
                          <instance-parameter name="region" transfer-ownership="none"><type name="Region" c:type="const TestRegion*"/></instance-parameter>
                        </parameters>
                      </method>
                      <method name="free" c:identifier="test_region_free">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <instance-parameter name="region" transfer-ownership="none"><type name="Region" c:type="TestRegion*"/></instance-parameter>
                        </parameters>
                      </method>
                    </record>
                    <!-- a boxed type with an anonymous union, which UnmanagedStruct has not -->
                    <record name="Event" c:type="TestEvent" glib:type-name="TestEvent" glib:get-type="test_event_get_type" c:symbol-prefix="event">
                      <field name="type" writable="1"><type name="gint"/></field>
                      <union name="data" c:type="data">
                        <field name="x" writable="1"><type name="gint"/></field>
                        <field name="d" writable="1"><type name="gdouble"/></field>
                      </union>
                      <method name="copy" c:identifier="test_event_copy">
                        <return-value transfer-ownership="full"><type name="Event" c:type="TestEvent*"/></return-value>
                        <parameters>
                          <instance-parameter name="event" transfer-ownership="none"><type name="Event" c:type="const TestEvent*"/></instance-parameter>
                        </parameters>
                      </method>
                      <method name="free" c:identifier="test_event_free">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <instance-parameter name="event" transfer-ownership="none"><type name="Event" c:type="TestEvent*"/></instance-parameter>
                        </parameters>
                      </method>
                    </record>
                    <!-- an alias of a basic type -->
                    <alias name="Glyph" c:type="TestGlyph"><type name="guint32" c:type="guint32"/></alias>
                    <bitfield name="DragAction" c:type="TestDragAction" glib:type-name="TestDragAction" glib:get-type="test_drag_action_get_type">
                      <member name="copy" value="1" c:identifier="TEST_ACTION_COPY"/>
                    </bitfield>
                    <!-- a callback with a bool passed by reference -->
                    <callback name="Filter" c:type="TestFilter">
                      <return-value transfer-ownership="none"><type name="none"/></return-value>
                      <parameters>
                        <parameter name="keep" direction="out" caller-allocates="0" transfer-ownership="full"><type name="gboolean" c:type="gboolean*"/></parameter>
                        <parameter name="user_data" transfer-ownership="none" closure="1"><type name="gpointer" c:type="gpointer"/></parameter>
                      </parameters>
                    </callback>
                    <!-- a string with a length in bytes -->
                    <callback name="TextFunc" c:type="TestTextFunc">
                      <return-value transfer-ownership="none"><type name="none"/></return-value>
                      <parameters>
                        <parameter name="text" transfer-ownership="none" gs:utf8-length="len"><type name="utf8" c:type="const char*"/></parameter>
                        <parameter name="len" transfer-ownership="none"><type name="gssize" c:type="gssize"/></parameter>
                        <parameter name="user_data" transfer-ownership="none" closure="2"><type name="gpointer" c:type="gpointer"/></parameter>
                      </parameters>
                    </callback>
                    <!-- a buffer that the caller allocates, which the callback fills -->
                    <callback name="FillFunc" c:type="TestFillFunc">
                      <return-value transfer-ownership="none"><type name="none"/></return-value>
                      <parameters>
                        <parameter name="buffer" direction="out" caller-allocates="1" transfer-ownership="none">
                          <array length="1" zero-terminated="0" c:type="guint8*"><type name="guint8"/></array>
                        </parameter>
                        <parameter name="size" transfer-ownership="none"><type name="gsize" c:type="gsize"/></parameter>
                      </parameters>
                    </callback>
                    <!-- records with a ref method, which is Take(), unless custom -->
                    <record name="Counted" c:type="TestCounted">
                      <method name="ref" c:identifier="test_counted_ref" gs:special-func="ref">
                        <return-value transfer-ownership="full"><type name="Counted" c:type="TestCounted*"/></return-value>
                        <parameters>
                          <instance-parameter name="counted" transfer-ownership="none"><type name="Counted" c:type="TestCounted*"/></instance-parameter>
                        </parameters>
                      </method>
                    </record>
                    <record name="CustomCounted" c:type="TestCustomCounted" gs:custom-take="1">
                      <method name="ref" c:identifier="test_custom_counted_ref" gs:special-func="ref">
                        <return-value transfer-ownership="full"><type name="CustomCounted" c:type="TestCustomCounted*"/></return-value>
                        <parameters>
                          <instance-parameter name="counted" transfer-ownership="none"><type name="CustomCounted" c:type="TestCustomCounted*"/></instance-parameter>
                        </parameters>
                      </method>
                    </record>
                    <!-- a plain struct -->
                    <record name="Point" c:type="TestPoint">
                      <doc xml:space="preserve">A point with an @x coordinate.</doc>
                      <field name="x" writable="1"><type name="gint"/></field>
                    </record>
                    <!-- a struct with a GType, which is not valid if default -->
                    <record name="Vector" c:type="TestVector" glib:type-name="TestVector" glib:get-type="test_vector_get_type" c:symbol-prefix="vector" gs:check-valid="1">
                      <field name="x" writable="1"><type name="gint" c:type="int"/></field>
                      <field name="y"><type name="gint" c:type="int"/></field>
                      <method name="compare" c:identifier="test_vector_compare">
                        <return-value transfer-ownership="none"><type name="gint" c:type="int"/></return-value>
                        <parameters>
                          <instance-parameter name="a" transfer-ownership="none"><type name="Vector" c:type="const TestVector*"/></instance-parameter>
                          <parameter name="b" transfer-ownership="none"><type name="Vector" c:type="const TestVector*"/></parameter>
                        </parameters>
                      </method>
                      <method name="get_length" c:identifier="test_vector_get_length">
                        <return-value transfer-ownership="none"><type name="gint" c:type="int"/></return-value>
                        <parameters>
                          <instance-parameter name="vector" transfer-ownership="none"><type name="Vector" c:type="const TestVector*"/></instance-parameter>
                        </parameters>
                      </method>
                      <method name="move" c:identifier="test_vector_move">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <instance-parameter name="vector" transfer-ownership="none"><type name="Vector" c:type="TestVector*"/></instance-parameter>
                          <parameter name="by" transfer-ownership="none" gs:const="1"><type name="Vector" c:type="TestVector*"/></parameter>
                        </parameters>
                      </method>
                    </record>
                    <interface name="Paintable" c:symbol-prefix="paintable" c:type="TestPaintable" glib:type-name="TestPaintable" glib:get-type="test_paintable_get_type" glib:type-struct="PaintableInterface">
                      <method name="draw" c:identifier="test_paintable_draw">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <instance-parameter name="paintable" transfer-ownership="none"><type name="Paintable" c:type="TestPaintable*"/></instance-parameter>
                          <parameter name="point" transfer-ownership="none"><type name="Point" c:type="TestPoint"/></parameter>
                        </parameters>
                      </method>
                      <!-- (its parameters are fine, but those of its field are not) -->
                      <virtual-method name="snapshot">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <instance-parameter name="paintable" transfer-ownership="none"><type name="Paintable" c:type="TestPaintable*"/></instance-parameter>
                          <parameter name="point" transfer-ownership="none"><type name="Point" c:type="TestPoint"/></parameter>
                        </parameters>
                      </virtual-method>
                      <!-- structs, which a signal gets by reference (no c:type) -->
                      <glib:signal name="moved" when="last">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <parameter name="point" transfer-ownership="none"><type name="Point"/></parameter>
                        </parameters>
                      </glib:signal>
                      <virtual-method name="placed">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <instance-parameter name="paintable" transfer-ownership="none"><type name="Paintable" c:type="TestPaintable*"/></instance-parameter>
                          <parameter name="point" transfer-ownership="none"><type name="Point" c:type="const TestPoint*"/></parameter>
                        </parameters>
                      </virtual-method>
                      <glib:signal name="placed" when="last">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <parameter name="point" transfer-ownership="none"><type name="Point"/></parameter>
                        </parameters>
                      </glib:signal>
                      <glib:signal name="invalidate" when="last">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                      </glib:signal>
                      <!-- strings with a length in bytes, which managed code implements -->
                      <virtual-method name="label">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <instance-parameter name="paintable" transfer-ownership="none"><type name="Paintable" c:type="TestPaintable*"/></instance-parameter>
                          <parameter name="text" transfer-ownership="none" gs:utf8-length="len"><type name="utf8" c:type="const char*"/></parameter>
                          <parameter name="len" transfer-ownership="none"><type name="gint" c:type="gint"/></parameter>
                        </parameters>
                      </virtual-method>
                      <virtual-method name="caption">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <instance-parameter name="paintable" transfer-ownership="none"><type name="Paintable" c:type="TestPaintable*"/></instance-parameter>
                          <parameter name="text" transfer-ownership="none"><type name="utf8" c:type="const char*"/></parameter>
                          <parameter name="len" transfer-ownership="none"><type name="gint" c:type="gint"/></parameter>
                        </parameters>
                      </virtual-method>
                      <!-- (the virtual methods of the fields of PaintableInterface
                           whose parameters are passed by reference, which
                           the marshal class's Callback reads and writes) -->
                      <virtual-method name="expand">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <instance-parameter name="paintable" transfer-ownership="none"><type name="Paintable" c:type="TestPaintable*"/></instance-parameter>
                          <parameter name="expand_p" transfer-ownership="none"><type name="gboolean" c:type="gboolean*"/></parameter>
                        </parameters>
                      </virtual-method>
                      <virtual-method name="get_point">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <instance-parameter name="paintable" transfer-ownership="none"><type name="Paintable" c:type="TestPaintable*"/></instance-parameter>
                          <parameter name="point" direction="out" caller-allocates="1" transfer-ownership="none"><type name="Point" c:type="TestPoint*"/></parameter>
                        </parameters>
                      </virtual-method>
                      <virtual-method name="insert">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <instance-parameter name="paintable" transfer-ownership="none"><type name="Paintable" c:type="TestPaintable*"/></instance-parameter>
                          <parameter name="position" direction="inout" caller-allocates="0" transfer-ownership="full"><type name="gint" c:type="int*"/></parameter>
                          <parameter name="value" direction="out" caller-allocates="0" transfer-ownership="full"><type name="gdouble" c:type="double*"/></parameter>
                        </parameters>
                      </virtual-method>
                      <virtual-method name="query">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <instance-parameter name="paintable" transfer-ownership="none"><type name="Paintable" c:type="TestPaintable*"/></instance-parameter>
                          <parameter name="enabled" direction="out" caller-allocates="0" transfer-ownership="full"><type name="gboolean" c:type="gboolean*"/></parameter>
                          <parameter name="ch" direction="out" caller-allocates="0" transfer-ownership="full"><type name="gunichar" c:type="gunichar*"/></parameter>
                        </parameters>
                      </virtual-method>
                      <glib:signal name="typed" when="last">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <parameter name="text" transfer-ownership="none" gs:utf8-length="len"><type name="utf8"/></parameter>
                          <parameter name="len" transfer-ownership="none"><type name="gsize"/></parameter>
                        </parameters>
                      </glib:signal>
                      <!-- a signal with a type that can't be resolved -->
                      <glib:signal name="resize" when="last">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <parameter name="size" transfer-ownership="none"><type name="Missing"/></parameter>
                        </parameters>
                      </glib:signal>
                      <!-- an extension method (whose overload is not the function) -->
                      <method name="describe" c:identifier="test_paintable_describe">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <instance-parameter name="paintable" transfer-ownership="none"><type name="Paintable" c:type="TestPaintable*"/></instance-parameter>
                          <parameter name="text" transfer-ownership="none" gs:utf8-length="len"><type name="utf8" c:type="const char*"/></parameter>
                          <parameter name="len" transfer-ownership="none"><type name="gint" c:type="gint"/></parameter>
                        </parameters>
                      </method>
                      <function name="describe_all" c:identifier="test_paintable_describe_all" gs:managed-name="Describe">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <parameter name="text" transfer-ownership="none"><type name="utf8" c:type="const char*"/></parameter>
                        </parameters>
                      </function>
                      <!-- the getter of a property, which is an extension property -->
                      <method name="get_alignment" c:identifier="test_paintable_get_alignment" glib:get-property="xalign">
                        <return-value transfer-ownership="none"><type name="gfloat" c:type="float"/></return-value>
                        <parameters>
                          <instance-parameter name="paintable" transfer-ownership="none"><type name="Paintable" c:type="TestPaintable*"/></instance-parameter>
                        </parameters>
                      </method>
                      <property name="xalign" writable="1" transfer-ownership="none" getter="get_alignment"><type name="gfloat" c:type="gfloat"/></property>
                    </interface>
                    <record name="PaintableInterface" c:type="TestPaintableInterface" glib:is-gtype-struct-for="Paintable">
                      <!-- a virtual method with a bool passed by reference -->
                      <field name="expand">
                        <callback name="expand">
                          <return-value transfer-ownership="none"><type name="none"/></return-value>
                          <parameters>
                            <parameter name="paintable" transfer-ownership="none"><type name="Paintable" c:type="TestPaintable*"/></parameter>
                            <parameter name="expand_p" transfer-ownership="none"><type name="gboolean" c:type="gboolean*"/></parameter>
                          </parameters>
                        </callback>
                      </field>
                      <!-- a virtual method with a caller-allocated out parameter -->
                      <field name="get_point">
                        <callback name="get_point">
                          <return-value transfer-ownership="none"><type name="none"/></return-value>
                          <parameters>
                            <parameter name="paintable" transfer-ownership="none"><type name="Paintable" c:type="TestPaintable*"/></parameter>
                            <parameter name="point" direction="out" caller-allocates="1" transfer-ownership="none"><type name="Point" c:type="TestPoint*"/></parameter>
                          </parameters>
                        </callback>
                      </field>
                      <!-- (gs:utf8-length for the virtual method, with other names) -->
                      <field name="caption">
                        <callback name="caption">
                          <return-value transfer-ownership="none"><type name="none"/></return-value>
                          <parameters>
                            <parameter name="self" transfer-ownership="none"><type name="Paintable" c:type="TestPaintable*"/></parameter>
                            <parameter name="str" transfer-ownership="none" gs:utf8-length="n"><type name="utf8" c:type="const char*"/></parameter>
                            <parameter name="n" transfer-ownership="none"><type name="gint" c:type="gint"/></parameter>
                          </parameters>
                        </callback>
                      </field>
                      <!-- (gs:utf8-length of the virtual method) -->
                      <field name="label">
                        <callback name="label">
                          <return-value transfer-ownership="none"><type name="none"/></return-value>
                          <parameters>
                            <parameter name="paintable" transfer-ownership="none"><type name="Paintable" c:type="TestPaintable*"/></parameter>
                            <parameter name="text" transfer-ownership="none"><type name="utf8" c:type="const char*"/></parameter>
                            <parameter name="len" transfer-ownership="none"><type name="gint" c:type="gint"/></parameter>
                          </parameters>
                        </callback>
                      </field>
                      <!-- a virtual method with numbers passed by reference -->
                      <field name="insert">
                        <callback name="insert">
                          <return-value transfer-ownership="none"><type name="none"/></return-value>
                          <parameters>
                            <parameter name="paintable" transfer-ownership="none"><type name="Paintable" c:type="TestPaintable*"/></parameter>
                            <parameter name="position" direction="inout" caller-allocates="0" transfer-ownership="full"><type name="gint" c:type="int*"/></parameter>
                            <parameter name="value" direction="out" caller-allocates="0" transfer-ownership="full"><type name="gdouble" c:type="double*"/></parameter>
                          </parameters>
                        </callback>
                      </field>
                      <!-- a virtual method with a bool and a char passed by reference -->
                      <field name="query">
                        <callback name="query">
                          <return-value transfer-ownership="none"><type name="none"/></return-value>
                          <parameters>
                            <parameter name="paintable" transfer-ownership="none"><type name="Paintable" c:type="TestPaintable*"/></parameter>
                            <parameter name="enabled" direction="out" caller-allocates="0" transfer-ownership="full"><type name="gboolean" c:type="gboolean*"/></parameter>
                            <parameter name="ch" direction="out" caller-allocates="0" transfer-ownership="full"><type name="gunichar" c:type="gunichar*"/></parameter>
                          </parameters>
                        </callback>
                      </field>
                      <!-- a virtual method with a type that can't be resolved -->
                      <field name="snapshot">
                        <callback name="snapshot">
                          <return-value transfer-ownership="none"><type name="none"/></return-value>
                          <parameters>
                            <parameter name="paintable" transfer-ownership="none"><type name="Paintable" c:type="TestPaintable*"/></parameter>
                            <parameter name="snapshot" transfer-ownership="none"><type name="Missing" c:type="TestMissing*"/></parameter>
                          </parameters>
                        </callback>
                      </field>
                    </record>
                    <!-- an opaque record with a GType, but no copy or free function -->
                    <record name="Sequence" c:type="TestSequence" opaque="1" glib:type-name="TestSequence" glib:get-type="test_sequence_get_type" />
                    <class name="Texture" c:symbol-prefix="texture" c:type="TestTexture" abstract="1" glib:type-name="TestTexture" glib:get-type="test_texture_get_type">
                      <doc xml:space="preserve">See [method@Gen.Texture.download].</doc>
                      <implements name="Paintable"/>
                      <constructor name="new_for_point" c:identifier="test_texture_new_for_point">
                        <return-value transfer-ownership="full"><type name="Texture" c:type="TestTexture*"/></return-value>
                        <parameters>
                          <parameter name="point" transfer-ownership="none"><type name="Point" c:type="TestPoint"/></parameter>
                        </parameters>
                      </constructor>
                      <!-- the size of the buffer is in other parameters -->
                      <method name="download" c:identifier="test_texture_download">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <instance-parameter name="texture" transfer-ownership="none"><type name="Texture" c:type="TestTexture*"/></instance-parameter>
                          <parameter name="data" transfer-ownership="none">
                            <array zero-terminated="0" c:type="guchar*"><type name="guint8" c:type="guchar"/></array>
                          </parameter>
                        </parameters>
                      </method>
                      <!-- the getter of a property that has the name of the method -->
                      <method name="has_focus" c:identifier="test_texture_has_focus" glib:get-property="has-focus">
                        <return-value transfer-ownership="none"><type name="gboolean"/></return-value>
                        <parameters>
                          <instance-parameter name="texture" transfer-ownership="none"><type name="Texture" c:type="TestTexture*"/></instance-parameter>
                        </parameters>
                      </method>
                      <!-- the getter of a property that has another name -->
                      <method name="ref_formats" c:identifier="test_texture_ref_formats" glib:get-property="formats">
                        <return-value transfer-ownership="none"><type name="gint"/></return-value>
                        <parameters>
                          <instance-parameter name="texture" transfer-ownership="none"><type name="Texture" c:type="TestTexture*"/></instance-parameter>
                        </parameters>
                      </method>
                      <property name="has-focus" transfer-ownership="none" getter="has_focus"><type name="gboolean"/></property>
                      <property name="formats" transfer-ownership="none" getter="ref_formats"><type name="gint"/></property>
                      <!-- construct-only properties, readable and not -->
                      <property name="label" writable="1" construct-only="1" transfer-ownership="none"><type name="utf8"/></property>
                      <property name="seed" readable="0" writable="1" construct-only="1" transfer-ownership="none"><type name="gint"/></property>
                      <!-- a caller-allocated out parameter of a boxed type -->
                      <method name="get_rgba" c:identifier="test_texture_get_rgba">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <instance-parameter name="texture" transfer-ownership="none"><type name="Texture" c:type="TestTexture*"/></instance-parameter>
                          <parameter name="rgba" direction="out" caller-allocates="1" transfer-ownership="none"><type name="RGBA" c:type="TestRGBA*"/></parameter>
                        </parameters>
                      </method>
                      <!-- a caller-allocated out parameter of an opaque type -->
                      <method name="get_region" c:identifier="test_texture_get_region">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <instance-parameter name="texture" transfer-ownership="none"><type name="Texture" c:type="TestTexture*"/></instance-parameter>
                          <parameter name="region" direction="out" caller-allocates="1" transfer-ownership="none"><type name="Region" c:type="TestRegion*"/></parameter>
                        </parameters>
                      </method>
                      <!-- (and of a boxed type with an anonymous union) -->
                      <method name="get_event" c:identifier="test_texture_get_event">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <instance-parameter name="texture" transfer-ownership="none"><type name="Texture" c:type="TestTexture*"/></instance-parameter>
                          <parameter name="event" direction="out" caller-allocates="1" transfer-ownership="none"><type name="Event" c:type="TestEvent*"/></parameter>
                        </parameters>
                      </method>
                      <!-- an array of structs (not pointers) of a boxed type -->
                      <method name="set_palette" c:identifier="test_texture_set_palette">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <instance-parameter name="texture" transfer-ownership="none"><type name="Texture" c:type="TestTexture*"/></instance-parameter>
                          <parameter name="colors" transfer-ownership="none">
                            <array length="1" zero-terminated="0" c:type="TestRGBA*"><type name="RGBA" c:type="TestRGBA"/></array>
                          </parameter>
                          <parameter name="n_colors" transfer-ownership="none"><type name="gint" c:type="int"/></parameter>
                        </parameters>
                      </method>
                      <!-- a struct that the callee fills in, and one that it changes -->
                      <method name="get_origin" c:identifier="test_texture_get_origin">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <instance-parameter name="texture" transfer-ownership="none"><type name="Texture" c:type="TestTexture*"/></instance-parameter>
                          <parameter name="origin" direction="out" caller-allocates="1" transfer-ownership="none"><type name="Point" c:type="TestPoint*"/></parameter>
                        </parameters>
                      </method>
                      <method name="translate" c:identifier="test_texture_translate">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <instance-parameter name="texture" transfer-ownership="none"><type name="Texture" c:type="TestTexture*"/></instance-parameter>
                          <parameter name="point" direction="inout" caller-allocates="1" transfer-ownership="none"><type name="Point" c:type="TestPoint*"/></parameter>
                        </parameters>
                      </method>
                      <!-- a struct that can be NULL -->
                      <method name="nudge" c:identifier="test_texture_nudge">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <instance-parameter name="texture" transfer-ownership="none"><type name="Texture" c:type="TestTexture*"/></instance-parameter>
                          <parameter name="by" transfer-ownership="none" nullable="1"><type name="Point" c:type="const TestPoint*"/></parameter>
                        </parameters>
                      </method>
                      <!-- (one that is not const, which the callee may set, is ref) -->
                      <method name="shove" c:identifier="test_texture_shove">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <instance-parameter name="texture" transfer-ownership="none"><type name="Texture" c:type="TestTexture*"/></instance-parameter>
                          <parameter name="by" transfer-ownership="none" nullable="1"><type name="Point" c:type="TestPoint*"/></parameter>
                        </parameters>
                      </method>
                      <!-- pointers to a struct, which can be NULL, and which can't -->
                      <method name="find_anchor" c:identifier="test_texture_find_anchor">
                        <return-value transfer-ownership="none" nullable="1"><doc xml:space="preserve">the anchor, or %NULL</doc><type name="Point" c:type="const TestPoint*"/></return-value>
                        <parameters>
                          <instance-parameter name="texture" transfer-ownership="none"><type name="Texture" c:type="TestTexture*"/></instance-parameter>
                          <parameter name="index" transfer-ownership="none"><type name="gint" c:type="int"/></parameter>
                          <parameter name="near" transfer-ownership="none" nullable="1" gs:default="null"><doc xml:space="preserve">a texture to look near, or %NULL</doc><type name="Texture" c:type="TestTexture*"/></parameter>
                        </parameters>
                      </method>
                      <method name="get_anchor" c:identifier="test_texture_get_anchor">
                        <return-value transfer-ownership="none" nullable="1"><type name="Point" c:type="const TestPoint*"/></return-value>
                        <parameters>
                          <instance-parameter name="texture" transfer-ownership="none"><type name="Texture" c:type="TestTexture*"/></instance-parameter>
                        </parameters>
                      </method>
                      <method name="get_center" c:identifier="test_texture_get_center">
                        <return-value transfer-ownership="none"><type name="Point" c:type="const TestPoint*"/></return-value>
                        <parameters>
                          <instance-parameter name="texture" transfer-ownership="none"><type name="Texture" c:type="TestTexture*"/></instance-parameter>
                        </parameters>
                      </method>
                      <!-- a bool passed by reference -->
                      <method name="expand" c:identifier="test_texture_expand">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <instance-parameter name="texture" transfer-ownership="none"><type name="Texture" c:type="TestTexture*"/></instance-parameter>
                          <parameter name="expand_p" transfer-ownership="none"><type name="gboolean" c:type="gboolean*"/></parameter>
                        </parameters>
                      </method>
                      <!-- a bool passed by reference, inout -->
                      <method name="toggle" c:identifier="test_texture_toggle">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <instance-parameter name="texture" transfer-ownership="none"><type name="Texture" c:type="TestTexture*"/></instance-parameter>
                          <parameter name="value" direction="inout" caller-allocates="0" transfer-ownership="full"><type name="gboolean" c:type="gboolean*"/></parameter>
                        </parameters>
                      </method>
                      <!-- a getter that returns nothing -->
                      <method name="get_error" c:identifier="test_texture_get_error" throws="1">
                        <return-value transfer-ownership="none"><type name="none" c:type="void"/></return-value>
                        <parameters>
                          <instance-parameter name="texture" transfer-ownership="none"><type name="Texture" c:type="TestTexture*"/></instance-parameter>
                        </parameters>
                      </method>
                      <!-- a getter whose return value is skipped -->
                      <method name="get_valid" c:identifier="test_texture_get_valid" throws="1">
                        <return-value transfer-ownership="none"><type name="gboolean" c:type="gboolean"/></return-value>
                        <parameters>
                          <instance-parameter name="texture" transfer-ownership="none"><type name="Texture" c:type="TestTexture*"/></instance-parameter>
                        </parameters>
                      </method>
                      <!-- a static method that a subclass has too -->
                      <function name="from_name" c:identifier="test_texture_from_name">
                        <return-value transfer-ownership="full"><type name="Texture" c:type="TestTexture*"/></return-value>
                        <parameters>
                          <parameter name="name" transfer-ownership="none"><type name="utf8" c:type="const char*"/></parameter>
                        </parameters>
                      </function>
                      <!-- a custom annotation -->
                      <function name="get_all" c:identifier="test_texture_get_all">
                        <return-value transfer-ownership="none">
                          <attribute name="element-type" value="TestTexture"/>
                          <type name="Texture" c:type="TestTexture*"/>
                        </return-value>
                      </function>
                      <!-- a signal that returns flags, and one with an out parameter -->
                      <glib:signal name="enter" when="last">
                        <return-value transfer-ownership="none"><type name="DragAction"/></return-value>
                        <parameters>
                          <parameter name="x" transfer-ownership="none"><type name="gdouble" c:type="gdouble"/></parameter>
                        </parameters>
                      </glib:signal>
                      <glib:signal name="pick" when="last">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <parameter name="action" direction="out" caller-allocates="0" transfer-ownership="full"><type name="DragAction"/></parameter>
                        </parameters>
                      </glib:signal>
                      <!-- basic types without c:type, which are not pointers -->
                      <glib:signal name="resized" when="last">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <parameter name="width" transfer-ownership="none"><type name="gint"/></parameter>
                          <parameter name="glyph" transfer-ownership="none"><type name="Glyph"/></parameter>
                        </parameters>
                      </glib:signal>
                      <glib:signal name="input" when="last">
                        <return-value transfer-ownership="none"><type name="gint" c:type="gint"/></return-value>
                        <parameters>
                          <parameter name="new_value" direction="out" caller-allocates="0" transfer-ownership="full"><type name="gdouble" c:type="gpointer"/></parameter>
                        </parameters>
                      </glib:signal>
                      <!-- has a length and is zero-terminated too -->
                      <method name="get_points" c:identifier="test_texture_get_points">
                        <return-value transfer-ownership="none" nullable="1">
                          <array length="0" zero-terminated="1" c:type="const gint*"><type name="gint" c:type="gint"/></array>
                        </return-value>
                        <parameters>
                          <instance-parameter name="texture" transfer-ownership="none"><type name="Texture" c:type="TestTexture*"/></instance-parameter>
                          <parameter name="n_points" direction="out" caller-allocates="0" transfer-ownership="full" optional="1" allow-none="1"><type name="gsize" c:type="gsize*"/></parameter>
                        </parameters>
                      </method>
                    </class>
                    <!-- an interface whose prerequisite is a class, with an opaque struct -->
                    <interface name="Native" c:symbol-prefix="native" c:type="TestNative" glib:type-name="TestNative" glib:get-type="test_native_get_type" glib:type-struct="NativeInterface">
                      <prerequisite name="Texture"/>
                    </interface>
                    <record name="NativeInterface" c:type="TestNativeInterface" disguised="1" opaque="1" glib:is-gtype-struct-for="Native"/>
                    <!-- implements the interface of its parent too -->
                    <class name="MemoryTexture" c:symbol-prefix="memory_texture" c:type="TestMemoryTexture" parent="Texture" glib:type-name="TestMemoryTexture" glib:get-type="test_memory_texture_get_type">
                      <implements name="Paintable"/>
                      <function name="from_name" c:identifier="test_memory_texture_from_name">
                        <return-value transfer-ownership="full"><type name="Texture" c:type="TestTexture*"/></return-value>
                        <parameters>
                          <parameter name="name" transfer-ownership="none"><type name="utf8" c:type="const char*"/></parameter>
                        </parameters>
                      </function>
                    </class>
                    <!-- (only for TestStaticMethodOfParentThatIsNotGenerated) -->
                    <class name="Canvas" c:symbol-prefix="canvas" c:type="TestCanvas" glib:type-name="TestCanvas" glib:get-type="test_canvas_get_type">
                      <!-- (Board has methods with the same signatures) -->
                      <method name="tint" c:identifier="test_canvas_tint">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <instance-parameter name="canvas" transfer-ownership="none"><type name="Canvas" c:type="TestCanvas*"/></instance-parameter>
                          <parameter name="level" transfer-ownership="none"><type name="gint" c:type="gint"/></parameter>
                        </parameters>
                      </method>
                      <method name="shade" c:identifier="test_canvas_shade">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <instance-parameter name="canvas" transfer-ownership="none"><type name="Canvas" c:type="TestCanvas*"/></instance-parameter>
                          <parameter name="text" transfer-ownership="none" gs:utf8-length="len"><type name="utf8" c:type="const char*"/></parameter>
                          <parameter name="len" transfer-ownership="none"><type name="gint" c:type="gint"/></parameter>
                        </parameters>
                      </method>
                      <!-- a constructor whose return value is checked -->
                      <constructor name="new_from_spec" c:identifier="test_canvas_new_from_spec" gs:check-return="1">
                        <return-value transfer-ownership="full" nullable="1"><type name="Canvas" c:type="TestCanvas*"/></return-value>
                        <parameters>
                          <parameter name="spec" transfer-ownership="none"><type name="utf8" c:type="const char*"/></parameter>
                        </parameters>
                      </constructor>
                      <!-- strings with a length in bytes (gs:utf8-length) -->
                      <constructor name="new_from_text" c:identifier="test_canvas_new_from_text">
                        <return-value transfer-ownership="full"><type name="Canvas" c:type="TestCanvas*"/></return-value>
                        <parameters>
                          <parameter name="text" transfer-ownership="none" gs:utf8-length="length"><type name="utf8" c:type="const char*"/></parameter>
                          <parameter name="length" transfer-ownership="none"><type name="gssize" c:type="gssize"/></parameter>
                          <parameter name="scale" transfer-ownership="none"><type name="gint" c:type="gint"/></parameter>
                        </parameters>
                      </constructor>
                      <!-- (whose string overload would be Canvas(string spec)) -->
                      <constructor name="new_from_markup" c:identifier="test_canvas_new_from_markup">
                        <return-value transfer-ownership="full"><type name="Canvas" c:type="TestCanvas*"/></return-value>
                        <parameters>
                          <parameter name="markup" transfer-ownership="none" gs:utf8-length="length"><type name="utf8" c:type="const char*"/></parameter>
                          <parameter name="length" transfer-ownership="none"><type name="gssize" c:type="gssize"/></parameter>
                        </parameters>
                      </constructor>
                      <method name="insert_near" c:identifier="test_canvas_insert_near">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <instance-parameter name="canvas" transfer-ownership="none"><type name="Canvas" c:type="TestCanvas*"/></instance-parameter>
                          <parameter name="text" transfer-ownership="none" gs:utf8-length="len"><type name="utf8" c:type="const char*"/></parameter>
                          <parameter name="len" transfer-ownership="none"><type name="gint" c:type="gint"/></parameter>
                          <parameter name="near" transfer-ownership="none"><type name="Canvas" c:type="TestCanvas*"/></parameter>
                        </parameters>
                      </method>
                      <!-- (a Try method, which has no overload with strings) -->
                      <method name="find_text" c:identifier="test_canvas_find_text">
                        <return-value transfer-ownership="none" nullable="1"><type name="Point" c:type="const TestPoint*"/></return-value>
                        <parameters>
                          <instance-parameter name="canvas" transfer-ownership="none"><type name="Canvas" c:type="TestCanvas*"/></instance-parameter>
                          <parameter name="text" transfer-ownership="none" gs:utf8-length="len"><type name="utf8" c:type="const char*"/></parameter>
                          <parameter name="len" transfer-ownership="none"><type name="gint" c:type="gint"/></parameter>
                        </parameters>
                      </method>
                      <!-- (whose overload the one of Board hides) -->
                      <method name="put" c:identifier="test_canvas_put">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <instance-parameter name="canvas" transfer-ownership="none"><type name="Canvas" c:type="TestCanvas*"/></instance-parameter>
                          <parameter name="text" transfer-ownership="none" gs:utf8-length="len"><type name="utf8" c:type="const char*"/></parameter>
                          <parameter name="len" transfer-ownership="none"><type name="gint" c:type="gint"/></parameter>
                        </parameters>
                      </method>
                      <function name="mix" c:identifier="test_canvas_mix">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <parameter name="a" transfer-ownership="none" gs:utf8-length="a_len"><type name="utf8" c:type="const char*"/></parameter>
                          <parameter name="a_len" transfer-ownership="none"><type name="gint" c:type="gint"/></parameter>
                          <parameter name="b" transfer-ownership="none"><type name="utf8" c:type="const char*"/></parameter>
                        </parameters>
                      </function>
                      <!-- (internal and protected, which the ones of Board hide) -->
                      <function name="inner" c:identifier="test_canvas_inner" gs:access-modifiers="internal">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <parameter name="text" transfer-ownership="none"><type name="utf8" c:type="const char*"/></parameter>
                        </parameters>
                      </function>
                      <function name="locate" c:identifier="test_canvas_locate" gs:access-modifiers="protected">
                        <return-value transfer-ownership="none" nullable="1"><type name="Point" c:type="const TestPoint*"/></return-value>
                        <parameters>
                          <parameter name="text" transfer-ownership="none"><type name="utf8" c:type="const char*"/></parameter>
                        </parameters>
                      </function>
                      <!-- (private, which the one of Board does not hide) -->
                      <function name="hidden" c:identifier="test_canvas_hidden" gs:access-modifiers="private">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <parameter name="text" transfer-ownership="none"><type name="utf8" c:type="const char*"/></parameter>
                        </parameters>
                      </function>
                      <!-- (whose overload the Try method of Board does not hide) -->
                      <function name="seek" c:identifier="test_canvas_seek">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <parameter name="text" transfer-ownership="none" gs:utf8-length="len"><type name="utf8" c:type="const char*"/></parameter>
                          <parameter name="len" transfer-ownership="none"><type name="gint" c:type="gint"/></parameter>
                        </parameters>
                      </function>
                      <!-- (whose overload would be the other Tag(string text)) -->
                      <function name="tag" c:identifier="test_canvas_tag">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <parameter name="text" transfer-ownership="none" gs:utf8-length="len"><type name="utf8" c:type="const char*"/></parameter>
                          <parameter name="len" transfer-ownership="none"><type name="guint" c:type="guint"/></parameter>
                        </parameters>
                      </function>
                      <function name="tag_string" c:identifier="test_canvas_tag_string" gs:managed-name="Tag">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <parameter name="text" transfer-ownership="none"><type name="utf8" c:type="const char*"/></parameter>
                        </parameters>
                      </function>
                      <!-- (a string, which the one of Board hides) -->
                      <function name="label" c:identifier="test_canvas_label">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <parameter name="text" transfer-ownership="none"><type name="utf8" c:type="const char*"/></parameter>
                        </parameters>
                      </function>
                      <function name="measure" c:identifier="test_canvas_measure">
                        <return-value transfer-ownership="none"><type name="gint" c:type="gint"/></return-value>
                        <parameters>
                          <parameter name="text" transfer-ownership="none" gs:utf8-length="length"><type name="utf8" c:type="const char*"/></parameter>
                          <parameter name="length" transfer-ownership="none"><type name="gsize" c:type="gsize"/></parameter>
                        </parameters>
                      </function>
                      <method name="insert" c:identifier="test_canvas_insert">
                        <return-value transfer-ownership="none"><type name="gboolean" c:type="gboolean"/></return-value>
                        <parameters>
                          <instance-parameter name="canvas" transfer-ownership="none"><type name="Canvas" c:type="TestCanvas*"/></instance-parameter>
                          <parameter name="text" transfer-ownership="none" gs:utf8-length="len"><type name="utf8" c:type="const char*"/></parameter>
                          <parameter name="len" transfer-ownership="none"><type name="gint" c:type="gint"/></parameter>
                          <parameter name="position" direction="inout" caller-allocates="0" transfer-ownership="full"><type name="gint" c:type="gint*"/></parameter>
                        </parameters>
                      </method>
                      <function name="make" c:identifier="test_canvas_make">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <parameter name="missing" transfer-ownership="none"><type name="Missing" c:type="TestMissing*"/></parameter>
                        </parameters>
                      </function>
                      <!-- the length of an array whose name is a keyword in docs -->
                      <function name="load" c:identifier="test_canvas_load">
                        <doc xml:space="preserve">Loads @length bytes of @string.</doc>
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <parameter name="string" transfer-ownership="none">
                            <array length="1" c:type="const guint8*"><type name="guint8" c:type="guint8"/></array>
                          </parameter>
                          <parameter name="length" transfer-ownership="none"><type name="gsize" c:type="gsize"/></parameter>
                        </parameters>
                      </function>
                      <function name="parse" c:identifier="test_canvas_parse">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <parameter name="value" transfer-ownership="none"><type name="gint" c:type="gint"/></parameter>
                        </parameters>
                      </function>
                    </class>
                    <class name="Board" c:symbol-prefix="board" c:type="TestBoard" parent="Canvas" glib:type-name="TestBoard" glib:get-type="test_board_get_type">
                      <!-- (with the signatures of methods of Canvas) -->
                      <method name="tint" c:identifier="test_board_tint">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <instance-parameter name="board" transfer-ownership="none"><type name="Board" c:type="TestBoard*"/></instance-parameter>
                          <parameter name="level" transfer-ownership="none"><type name="gint" c:type="gint"/></parameter>
                        </parameters>
                      </method>
                      <method name="shade" c:identifier="test_board_shade">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <instance-parameter name="board" transfer-ownership="none"><type name="Board" c:type="TestBoard*"/></instance-parameter>
                          <parameter name="text" transfer-ownership="none" gs:utf8-length="len"><type name="utf8" c:type="const char*"/></parameter>
                          <parameter name="len" transfer-ownership="none"><type name="gint" c:type="gint"/></parameter>
                        </parameters>
                      </method>
                      <function name="make" c:identifier="test_board_make">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <parameter name="name" transfer-ownership="none"><type name="utf8" c:type="const char*"/></parameter>
                        </parameters>
                      </function>
                      <!-- (hides the string overload of the one of Canvas) -->
                      <function name="measure" c:identifier="test_board_measure">
                        <return-value transfer-ownership="none"><type name="gint" c:type="gint"/></return-value>
                        <parameters>
                          <parameter name="text" transfer-ownership="none"><type name="utf8" c:type="const char*"/></parameter>
                        </parameters>
                      </function>
                      <!-- (whose string overload hides the one of Canvas) -->
                      <function name="label" c:identifier="test_board_label">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <parameter name="text" transfer-ownership="none" gs:utf8-length="len"><type name="utf8" c:type="const char*"/></parameter>
                          <parameter name="len" transfer-ownership="none"><type name="gint" c:type="gint"/></parameter>
                        </parameters>
                      </function>
                      <function name="inner" c:identifier="test_board_inner">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <parameter name="text" transfer-ownership="none" gs:utf8-length="len"><type name="utf8" c:type="const char*"/></parameter>
                          <parameter name="len" transfer-ownership="none"><type name="gint" c:type="gint"/></parameter>
                        </parameters>
                      </function>
                      <function name="locate" c:identifier="test_board_locate">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <parameter name="text" transfer-ownership="none" gs:utf8-length="len"><type name="utf8" c:type="const char*"/></parameter>
                          <parameter name="len" transfer-ownership="none"><type name="gint" c:type="gint"/></parameter>
                        </parameters>
                      </function>
                      <function name="hidden" c:identifier="test_board_hidden">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <parameter name="text" transfer-ownership="none" gs:utf8-length="len"><type name="utf8" c:type="const char*"/></parameter>
                          <parameter name="len" transfer-ownership="none"><type name="gint" c:type="gint"/></parameter>
                        </parameters>
                      </function>
                      <function name="seek" c:identifier="test_board_seek">
                        <return-value transfer-ownership="none" nullable="1"><type name="Point" c:type="const TestPoint*"/></return-value>
                        <parameters>
                          <parameter name="text" transfer-ownership="none"><type name="utf8" c:type="const char*"/></parameter>
                        </parameters>
                      </function>
                      <!-- (Canvas has no overload with strings of it) -->
                      <function name="find_text" c:identifier="test_board_find_text">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <parameter name="text" transfer-ownership="none"><type name="utf8" c:type="const char*"/></parameter>
                        </parameters>
                      </function>
                      <!-- (hides the overload of the method of Canvas) -->
                      <method name="put" c:identifier="test_board_put">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <instance-parameter name="board" transfer-ownership="none"><type name="Board" c:type="TestBoard*"/></instance-parameter>
                          <parameter name="text" transfer-ownership="none"><type name="utf8" c:type="const char*"/></parameter>
                        </parameters>
                      </method>
                      <!-- (whose overload, not itself, hides the one of Canvas) -->
                      <function name="mix" c:identifier="test_board_mix">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <parameter name="a" transfer-ownership="none"><type name="utf8" c:type="const char*"/></parameter>
                          <parameter name="b" transfer-ownership="none" gs:utf8-length="b_len"><type name="utf8" c:type="const char*"/></parameter>
                          <parameter name="b_len" transfer-ownership="none"><type name="gint" c:type="gint"/></parameter>
                        </parameters>
                      </function>
                      <!-- an out parameter, which the one of the parent is not -->
                      <function name="parse" c:identifier="test_board_parse">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <parameter name="value" direction="out" caller-allocates="0" transfer-ownership="full"><type name="gint" c:type="gint*"/></parameter>
                        </parameters>
                      </function>
                    </class>
                    <class name="Loader" c:type="TestLoader" glib:type-name="TestLoader" glib:get-type="test_loader_get_type">
                      <function name="load_bytes" c:identifier="test_loader_load_bytes">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <parameter name="bytes" transfer-ownership="none"><array name="bytestring" c:type="const gchar*"><type name="guint8"/></array></parameter>
                        </parameters>
                      </function>
                      <method name="get_tags" c:identifier="test_loader_get_tags">
                        <return-value transfer-ownership="none"><array zero-terminated="1" c:type="const char**"><type name="utf8"/></array></return-value>
                        <parameters>
                          <instance-parameter name="loader" transfer-ownership="none"><type name="Loader" c:type="TestLoader*"/></instance-parameter>
                        </parameters>
                      </method>
                      <method name="set_tags" c:identifier="test_loader_set_tags">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <instance-parameter name="loader" transfer-ownership="none"><type name="Loader" c:type="TestLoader*"/></instance-parameter>
                          <parameter name="tags" transfer-ownership="none"><array zero-terminated="1" c:type="const char**"><type name="utf8"/></array></parameter>
                        </parameters>
                      </method>
                      <method name="get_marks" c:identifier="test_loader_get_marks">
                        <return-value transfer-ownership="none" nullable="1"><array zero-terminated="1" c:type="const char**"><type name="utf8"/></array></return-value>
                        <parameters>
                          <instance-parameter name="loader" transfer-ownership="none"><type name="Loader" c:type="TestLoader*"/></instance-parameter>
                        </parameters>
                      </method>
                      <method name="set_marks" c:identifier="test_loader_set_marks">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <instance-parameter name="loader" transfer-ownership="none"><type name="Loader" c:type="TestLoader*"/></instance-parameter>
                          <parameter name="marks" transfer-ownership="none" nullable="1"><array zero-terminated="1" c:type="const char**"><type name="utf8"/></array></parameter>
                        </parameters>
                      </method>
                      <method name="get_rules" c:identifier="test_loader_get_rules">
                        <return-value transfer-ownership="none"><array zero-terminated="1" c:type="const char**"><type name="utf8"/></array></return-value>
                        <parameters>
                          <instance-parameter name="loader" transfer-ownership="none"><type name="Loader" c:type="TestLoader*"/></instance-parameter>
                        </parameters>
                      </method>
                      <constructor name="new" c:identifier="test_loader_new">
                        <return-value transfer-ownership="full"><type name="Loader" c:type="TestLoader*"/></return-value>
                        <parameters>
                          <parameter name="names" transfer-ownership="none" nullable="1"><array zero-terminated="1" c:type="const char**"><type name="utf8"/></array></parameter>
                        </parameters>
                      </constructor>
                      <function name="count" c:identifier="test_loader_count">
                        <return-value transfer-ownership="none"><type name="gint" c:type="int"/></return-value>
                        <parameters>
                          <parameter name="text" transfer-ownership="none" gs:utf8-length="text_len"><type name="utf8" c:type="const char*"/></parameter>
                          <parameter name="text_len" transfer-ownership="none"><type name="gsize" c:type="gsize"/></parameter>
                          <parameter name="words" transfer-ownership="none"><array length="3" zero-terminated="0" c:type="const char**"><type name="utf8"/></array></parameter>
                          <parameter name="n_words" transfer-ownership="none"><type name="gsize" c:type="gsize"/></parameter>
                        </parameters>
                      </function>
                      <function name="find_names" c:identifier="test_loader_find_names">
                        <return-value transfer-ownership="full" nullable="1"><array zero-terminated="1"><type name="utf8"/></array></return-value>
                      </function>
                      <function name="skip" c:identifier="test_loader_skip" gs:string-array-overload="0">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <parameter name="words" transfer-ownership="none"><array zero-terminated="1" c:type="const char**"><type name="utf8"/></array></parameter>
                        </parameters>
                      </function>
                      <glib:signal name="failed" when="last">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <parameter name="reason" transfer-ownership="none"><type name="NotBound"/></parameter>
                        </parameters>
                      </glib:signal>
                      <glib:signal name="locate" when="last">
                        <return-value transfer-ownership="none"><type name="gboolean"/></return-value>
                        <parameters>
                          <parameter name="point" direction="out" caller-allocates="1" transfer-ownership="none"><type name="Point"/></parameter>
                        </parameters>
                      </glib:signal>
                      <property name="text" writable="1" transfer-ownership="none" nullable="0"><type name="utf8"/></property>
                      <property name="title" writable="1" transfer-ownership="none"><type name="utf8"/></property>
                      <function name="load" c:identifier="test_loader_load">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <parameter name="file" transfer-ownership="none"><type name="filename" c:type="const char*"/></parameter>
                          <parameter name="ids" transfer-ownership="none"><array zero-terminated="1" c:type="const char**"><type name="utf8"/></array></parameter>
                        </parameters>
                      </function>
                    </class>
                  </namespace>
                </repository>
                """
            );
            gir.ApplyBuiltinFixup();
            var repository = new Repository(gir);
            TypeResolver.AddRepository(repository);
            return repository.Namespace;
        }

        static Namespace NewNamespace() => @namespace.Value;

        static GIArg GetParameter(Namespace ns, string identifier, string name) =>
            ((GICallable)ns.FindNodeByCIdentifier(identifier)).Parameters.Single(x =>
                x.GirName == name
            );

        [Test]
        public void TestBoxedCopiedByGType()
        {
            // (copied and freed by its GType, since it has no functions of its
            // own, e.g. GdkEventSequence)
            var ns = NewNamespace();
            var sequence = ns
                .AllTypes.OfType<GISharp.CodeGen.Gir.Boxed>()
                .Single(x => x.GirName == "Sequence");
            static string strip(string s) => string.Concat(s.Where(x => !char.IsWhiteSpace(x)));
            var members = strip(Normalize(sequence.GetClassMembers()));
            Assert.That(members, Does.Contain(strip("this.handle = BoxedCopy(_GType, handle);")));
            Assert.That(members, Does.Contain(strip("BoxedFree(_GType, handle);")));
        }

        [Test]
        public void TestAbstractClassWithoutTypeStruct()
        {
            // (not sealed, which C# can't be with abstract, e.g. GdkDrag)
            var ns = NewNamespace();
            var texture = ns.Classes.Single(x => x.GirName == "Texture");
            var modifiers = texture.GetClassDeclaration().Modifiers.Select(x => x.ValueText);
            Assert.That(modifiers, Does.Contain("abstract"));
            Assert.That(modifiers, Does.Not.Contain("sealed"));
        }

        [Test]
        public void TestTypeNames()
        {
            var ns = NewNamespace();
            // the declaration of a boxed type has the managed name
            var rgba = GetParameter(ns, "test_rgba_parse", "rgba");
            Assert.That(rgba.Type.GetManagedType(), Is.EqualTo("GISharp.Lib.Gen.Rgba"));
            Assert.That(
                rgba.Type.GetUnmanagedType(),
                Is.EqualTo("GISharp.Lib.Gen.Rgba.UnmanagedStruct*")
            );
            // the unmanaged struct of an interface is in its static class
            var paintable = GetParameter(ns, "test_paintable_draw", "paintable");
            Assert.That(paintable.Type.GetManagedType(), Is.EqualTo("GISharp.Lib.Gen.IPaintable"));
            Assert.That(
                paintable.Type.GetUnmanagedType(),
                Is.EqualTo("GISharp.Lib.Gen.Paintable.UnmanagedStruct*")
            );
            // a record is declared with its GIR name
            var point = GetParameter(ns, "test_paintable_draw", "point");
            Assert.That(point.Type.GetManagedType(), Is.EqualTo("GISharp.Lib.Gen.Point"));
        }

        [Test]
        public void TestCrefOfBoxedMethod()
        {
            var builder = new StringBuilder("[method@Gen.RGBA.parse]");
            DocExtensions.ConvertGiDocgenLinks(builder, NewNamespace());
            Assert.That(builder.ToString(), Is.EqualTo("<see cref=\"Rgba.Parse(string)\"/>"));
        }

        [Test]
        public void TestArrayWithoutLength()
        {
            var ns = NewNamespace();
            // not changed to zero-terminated by the fixup
            var data = GetParameter(ns, "test_texture_download", "data");
            Assert.That(
                data.Element.Element(gi + "array")?.Attribute("zero-terminated")?.Value,
                Is.EqualTo("0")
            );
            Assert.That(
                () => data.GetSpecializedManagedType(),
                Throws.TypeOf<System.NotSupportedException>()
            );

            // the link in the docs of the type is not an error (which would
            // fail the type)
            var texture = ns.Classes.Single(x => x.GirName == "Texture");
            var docs = texture.Doc.GetDocCommentTrivia().ToFullString();
            Assert.That(docs, Does.Contain("See <c>Gen.Texture.download</c>."));
        }

        [Test]
        public void TestZeroTerminatedArrayWithLength()
        {
            var ns = NewNamespace();
            var method = (GICallable)ns.FindNodeByCIdentifier("test_texture_get_points");
            Assert.That(
                method.ReturnValue.GetSpecializedManagedType(),
                Is.EqualTo("System.ReadOnlySpan<int>")
            );
        }

        [Test]
        public void TestConstructOnlyProperty()
        {
            var ns = NewNamespace();
            var texture = ns.Classes.Single(x => x.GirName == "Texture");
            static string strip(string s) => string.Concat(s.Where(x => !char.IsWhiteSpace(x)));
            var members = strip(Normalize(texture.GetClassMembers()));
            // (no setter, which GLib refuses after the object is created)
            Assert.That(members, Does.Contain(strip("public string? Label { get =>")));
            Assert.That(members, Does.Not.Contain(strip("SetProperty(\"label\"")));
            // (and nothing for one that is not readable)
            Assert.That(members, Does.Not.Contain("\"seed\""));
        }

        [Test]
        public void TestUnusableProperty()
        {
            XNamespace gs = "http://gisharp.org/introspection/gisharp/1.0";
            var ns = NewNamespace();
            var texture = ns.Classes.Single(x => x.GirName == "Texture");
            var property = new Property(
                new XElement(
                    gi + "property",
                    new XAttribute("name", "child"),
                    new XAttribute(gs + "managed-name", "Child"),
                    new XAttribute("writable", "1"),
                    new XAttribute("transfer-ownership", "none"),
                    new XAttribute(gs + "unusable", "Use Content."),
                    new XElement(gi + "type", new XAttribute("name", "utf8"))
                ),
                texture
            );
            const string error = "[System.ObsoleteAttribute(\"Use Content.\", true)";
            var declaration = property.GetDeclaration().NormalizeWhitespace().ToString();
            Assert.That(declaration, Does.StartWith(error));
            Assert.That(declaration, Does.Contain("public new string? Child"));
            // (a member of ConstructProperties, a struct, hides nothing)
            var member = property.GetPropertiesMemberDeclaration("Child", ns);
            Assert.That(
                member.AttributeLists.First().NormalizeWhitespace().ToString(),
                Does.StartWith(error)
            );
            Assert.That(member.Modifiers.ToString(), Is.EqualTo("public"));
        }

        [Test]
        public void TestCustomTake()
        {
            var ns = NewNamespace();
            string members(string name) =>
                Normalize(
                    ns.AllTypes.OfType<Record>()
                        .Single(x => x.GirName == name)
                        .Methods.Single(x => x.GirName == "ref")
                        .GetClassMembers()
                );
            var take = members("Counted");
            Assert.That(take, Does.Contain("public override System.IntPtr Take()"));
            // (or the finalizer could release it before the call to ref)
            Assert.That(take, Does.Contain("System.GC.KeepAlive(this);"));
            // (gs:custom-take, for a hand-written one)
            Assert.That(members("CustomCounted"), Does.Not.Contain("Take()"));
        }

        [Test]
        public void TestDocOfProtected()
        {
            // (a function made protected by gs:access-modifiers has its doc
            // comments, as a public one, but not an internal one)
            var ns = NewNamespace();
            var canvas = ns.Classes.Single(x => x.GirName == "Canvas");
            var methods = canvas.GetClassMembers().OfType<MethodDeclarationSyntax>().ToList();
            var locate = methods.Single(x => x.Identifier.Text == "Locate");
            Assert.That(locate.HasAnnotations("extern doc"), Is.True);
            var inner = methods.Single(x => x.Identifier.Text == "Inner");
            Assert.That(inner.HasAnnotations("extern doc"), Is.False);
        }

        [Test]
        public void TestDocOfLengthOfArrayNamedWithKeyword()
        {
            var ns = NewNamespace();
            var canvas = ns.Classes.Single(x => x.GirName == "Canvas");
            static string strip(string s) => string.Concat(s.Where(x => !char.IsWhiteSpace(x)));
            var members = strip(Normalize(canvas.GetClassMembers())).Replace("///", "");
            // (not <paramref name="<paramref name="string"/>"/>)
            Assert.That(
                members,
                Does.Contain(
                    strip(
                        "Loads the length of <paramref name=\"string\"/> bytes of <paramref name=\"string\"/>."
                    )
                )
            );
        }

        [Test]
        public void TestUtf8Bytes()
        {
            var ns = NewNamespace();
            var canvas = ns.Classes.Single(x => x.GirName == "Canvas");
            static string strip(string s) => string.Concat(s.Where(x => !char.IsWhiteSpace(x)));
            var members = strip(Normalize(canvas.GetClassMembers()));
            // UTF-8 bytes, whose length is the length parameter
            Assert.That(
                members,
                Does.Contain(
                    strip("public bool Insert(System.ReadOnlySpan<byte> text, ref int position)")
                )
            );
            Assert.That(members, Does.Contain(strip("var len_ = (int)text.Length;")));
            // (a NUL-terminated copy, for code that reads up to a NUL, which
            // is "", not NULL, for an empty span)
            Assert.That(
                members,
                Does.Contain(
                    strip(
                        "scoped GISharp.Runtime.TemporaryUtf8Bytes textCopy_ = new(text, stackalloc byte[GISharp.Runtime.TemporaryUtf8Bytes.BufferSize]);"
                    )
                )
            );
            Assert.That(members, Does.Contain(strip("var text_ = (byte*)textCopy_.Pointer;")));
            Assert.That(members, Does.Contain(strip("textCopy_.Dispose();")));
            Assert.That(members, Does.Not.Contain(strip("textData_")));
            // and an overload with a string
            Assert.That(
                members,
                Does.Contain(
                    strip(
                        "public bool Insert(string text, ref int position)\n{\n    return Insert(System.Text.Encoding.UTF8.GetBytes(text ?? throw new System.ArgumentNullException(nameof(text))), ref position);\n}"
                    )
                )
            );
            // also of a constructor
            Assert.That(
                members,
                Does.Contain(
                    strip("public Canvas(System.ReadOnlySpan<byte> text, int scale) : this(")
                )
            );
            Assert.That(
                members,
                Does.Contain(
                    strip(
                        "public Canvas(string text, int scale) : this(System.Text.Encoding.UTF8.GetBytes(text ?? throw new System.ArgumentNullException(nameof(text))), scale)"
                    )
                )
            );
            // and of a static method (with a gsize length)
            Assert.That(
                members,
                Does.Contain(strip("public static int Measure(System.ReadOnlySpan<byte> text)"))
            );
            Assert.That(members, Does.Contain(strip("var length_ = (nuint)text.Length;")));
            Assert.That(members, Does.Contain(strip("public static int Measure(string text)")));
            // (the copy after other arguments, which can throw, so that it is
            // freed in finally)
            var insertNear = members[
                members.IndexOf(
                    strip(
                        "public void InsertNear(System.ReadOnlySpan<byte> text, GISharp.Lib.Gen.Canvas near)"
                    ),
                    System.StringComparison.Ordinal
                )..
            ];
            Assert.That(
                insertNear.IndexOf(strip("var near_ ="), System.StringComparison.Ordinal),
                Is.LessThan(
                    insertNear.IndexOf(
                        strip("scoped GISharp.Runtime.TemporaryUtf8Bytes textCopy_"),
                        System.StringComparison.Ordinal
                    )
                )
            );
            Assert.That(
                insertNear.IndexOf(strip("textCopy_ = new"), System.StringComparison.Ordinal),
                Is.LessThan(insertNear.IndexOf("try{", System.StringComparison.Ordinal))
            );
            Assert.That(insertNear, Does.Contain(strip("finally { textCopy_.Dispose(); }")));
            // new for an overload or a member that hides one of a parent
            var board = ns.Classes.Single(x => x.GirName == "Board");
            var boardMembers = strip(Normalize(board.GetClassMembers()));
            Assert.That(
                boardMembers,
                Does.Contain(strip("public static new int Measure(string text)"))
            );
            Assert.That(
                boardMembers,
                Does.Contain(strip("public static void Label(System.ReadOnlySpan<byte> text)"))
            );
            Assert.That(
                boardMembers,
                Does.Contain(strip("public static new void Label(string text)"))
            );
            // (not for an overload of a Try method, which there is not)
            Assert.That(
                members,
                Does.Contain(
                    strip("private GISharp.Lib.Gen.Point? FindText(System.ReadOnlySpan<byte> text)")
                )
            );
            Assert.That(members, Does.Not.Contain(strip("FindText(string text)")));
            Assert.That(
                boardMembers,
                Does.Contain(strip("public static void FindText(string text)"))
            );
            // (of an internal one, and of a protected one that is not a Try
            // method, which only public ones are)
            Assert.That(
                boardMembers,
                Does.Contain(strip("public static new void Inner(string text)"))
            );
            Assert.That(
                boardMembers,
                Does.Contain(strip("public static new void Locate(string text)"))
            );
            // (not of a member that a subclass doesn't see)
            Assert.That(
                boardMembers,
                Does.Contain(strip("public static void Hidden(string text)"))
            );
            // (the private method of a Try method hides it, not the Try method)
            Assert.That(
                boardMembers,
                Does.Contain(strip("private static new GISharp.Lib.Gen.Point? Seek(string text)"))
            );
            Assert.That(
                boardMembers,
                Does.Contain(
                    strip(
                        "public static bool TrySeek(string text, out GISharp.Lib.Gen.Point result)"
                    )
                )
            );
            // (an instance method that hides an overload)
            Assert.That(boardMembers, Does.Contain(strip("public new void Put(string text)")));
            // (methods with the signatures of methods of the parent, and the
            // overload with strings of one)
            Assert.That(boardMembers, Does.Contain(strip("public new void Tint(int level)")));
            Assert.That(
                boardMembers,
                Does.Contain(strip("public new void Shade(System.ReadOnlySpan<byte> text)"))
            );
            Assert.That(boardMembers, Does.Contain(strip("public new void Shade(string text)")));
            // (the overload, not the declaration, hides one)
            Assert.That(
                boardMembers,
                Does.Contain(strip("public static void Mix(string a, System.ReadOnlySpan<byte> b)"))
            );
            Assert.That(
                boardMembers,
                Does.Contain(strip("public static new void Mix(string a, string b)"))
            );
            // an extension method, whose overload is not taken for the static
            // function Describe(string text), which has no this parameter
            var paintable = (Interface)ns.AllTypes.Single(x => x.GirName == "Paintable");
            var ext = strip(Normalize(paintable.GetExtClassMembers()));
            Assert.That(
                ext,
                Does.Contain(
                    strip(
                        "public static void Describe(this GISharp.Lib.Gen.IPaintable paintable, string text)"
                    )
                )
            );
            // but not one that another member has, which would not compile
            // (also of a function, with a guint length)
            Assert.That(
                members,
                Does.Contain(strip("public static void Tag(System.ReadOnlySpan<byte> text)"))
            );
            Assert.That(members, Does.Contain(strip("var len_ = (uint)text.Length;")));
            Assert.That(
                System.Text.RegularExpressions.Regex.Count(
                    members,
                    System.Text.RegularExpressions.Regex.Escape(
                        strip("public static void Tag(string text)")
                    )
                ),
                Is.EqualTo(1)
            );
            Assert.That(
                members,
                Does.Contain(strip("public Canvas(System.ReadOnlySpan<byte> markup) : this("))
            );
            Assert.That(members, Does.Not.Contain(strip("public Canvas(string markup)")));
            Assert.That(members, Does.Contain(strip("public Canvas(string spec)")));
        }

        [TestCase(
            "<parameter name='text' gs:utf8-length='len' transfer-ownership='none' nullable='1'><type name='utf8'/></parameter><parameter name='len' transfer-ownership='none'><type name='gint'/></parameter>",
            "callback"
        )]
        [TestCase(
            "<parameter name='text' gs:utf8-length='len' transfer-ownership='none' nullable='1'><type name='utf8'/></parameter><parameter name='len' transfer-ownership='none'><type name='gint'/></parameter>",
            "function"
        )]
        [TestCase(
            "<parameter name='text' gs:utf8-length='len' transfer-ownership='none'><type name='utf8'/></parameter><parameter name='len' transfer-ownership='none'><type name='gdouble'/></parameter>",
            "function"
        )]
        [TestCase(
            "<parameter name='text' gs:utf8-length='size' transfer-ownership='none'><type name='utf8'/></parameter>",
            "function"
        )]
        [TestCase(
            "<parameter name='text' gs:utf8-length='len' transfer-ownership='none'><type name='utf8'/></parameter><parameter name='len' transfer-ownership='none'><type name='gint'/></parameter><parameter name='callback' transfer-ownership='none' scope='async'><type name='Gio.AsyncReadyCallback' c:type='GAsyncReadyCallback'/></parameter>",
            "function"
        )]
        [TestCase(
            "<parameter name='text' gs:utf8-length='len' transfer-ownership='full'><type name='utf8'/></parameter><parameter name='len' transfer-ownership='none'><type name='gint'/></parameter>",
            "function"
        )]
        [TestCase(
            "<parameter name='text' gs:utf8-length='len' transfer-ownership='none'><type name='utf8'/></parameter><parameter name='len' direction='out' transfer-ownership='full'><type name='gint'/></parameter>",
            "function"
        )]
        [TestCase(
            "<parameter name='a' gs:utf8-length='len' transfer-ownership='none'><type name='utf8'/></parameter><parameter name='b' gs:utf8-length='len' transfer-ownership='none'><type name='utf8'/></parameter><parameter name='len' transfer-ownership='none'><type name='gint'/></parameter>",
            "function"
        )]
        [TestCase(
            "<parameter name='text' gs:utf8-length='len' transfer-ownership='none'><type name='utf8'/></parameter><parameter name='data' transfer-ownership='none'><array length='2'><type name='guint8'/></array></parameter><parameter name='len' transfer-ownership='none'><type name='gint'/></parameter>",
            "function"
        )]
        [TestCase(
            "<parameter name='text' gs:utf8-length='len' transfer-ownership='none'><type name='utf8'/></parameter><parameter name='len' transfer-ownership='none'><type name='glong'/></parameter>",
            "function"
        )]
        [TestCase(
            "<parameter name='text' gs:utf8-length='len' transfer-ownership='none' nullable='1'><type name='utf8'/></parameter><parameter name='len' transfer-ownership='none'><type name='gint'/></parameter>",
            "virtual-method"
        )]
        [TestCase(
            "<instance-parameter name='text' gs:utf8-length='len' transfer-ownership='none'><type name='utf8'/></instance-parameter><parameter name='len' transfer-ownership='none'><type name='gint'/></parameter>",
            "method"
        )]
        [TestCase(
            "<parameter name='text' gs:utf8-length='len' transfer-ownership='none'><type name='utf8'/></parameter><parameter name='len' transfer-ownership='none'><type name='gint'/></parameter>",
            "function",
            "glib:finish-func='f_finish'"
        )]
        [TestCase(
            "<parameter name='text' gs:utf8-length='len' gs:default='default' transfer-ownership='none'><type name='utf8'/></parameter><parameter name='len' transfer-ownership='none'><type name='gint'/></parameter>",
            "function"
        )]
        [TestCase(
            "<parameter name='text' gs:utf8-length='len' gs:params='1' transfer-ownership='none'><type name='utf8'/></parameter><parameter name='len' transfer-ownership='none'><type name='gint'/></parameter>",
            "function"
        )]
        [TestCase(
            "<parameter name='text' gs:utf8-length='len' transfer-ownership='none'><type name='utf8'/></parameter><parameter name='len' transfer-ownership='none'><type name='gint'/></parameter>",
            "function",
            "gs:async='1'"
        )]
        [TestCase(
            "<parameter name='text' gs:utf8-length='len' transfer-ownership='none' direction='inout'><type name='utf8'/></parameter><parameter name='len' transfer-ownership='none'><type name='gint'/></parameter>",
            "function"
        )]
        public void TestUtf8LengthThatIsNotSupported(
            string parameters,
            string element,
            string attributes = ""
        )
        {
            var gir = XDocument.Parse(
                $"""
                <repository version="1.2" xmlns="http://www.gtk.org/introspection/core/1.0"
                            xmlns:c="http://www.gtk.org/introspection/c/1.0"
                            xmlns:glib="http://www.gtk.org/introspection/glib/1.0"
                            xmlns:gs="http://gisharp.org/introspection/gisharp/1.0">
                  <namespace name="Bad" version="1.0" shared-library="libbad.so.0" c:identifier-prefixes="Bad" c:symbol-prefixes="bad">
                    <{element} name="f" c:identifier="bad_f" {attributes}>
                      <return-value transfer-ownership="none"><type name="none"/></return-value>
                      <parameters>{parameters}</parameters>
                    </{element}>
                  </namespace>
                </repository>
                """
            );
            Assert.That(
                () => gir.ApplyBuiltinFixup(),
                Throws.TypeOf<System.NotSupportedException>()
            );
        }

        [Test]
        public void TestListOfAsyncMethod()
        {
            // (with the type of its elements, as the method that isn't async)
            var gir = XDocument.Parse(
                """
                <repository version="1.2" xmlns="http://www.gtk.org/introspection/core/1.0"
                            xmlns:c="http://www.gtk.org/introspection/c/1.0"
                            xmlns:glib="http://www.gtk.org/introspection/glib/1.0"
                            xmlns:gs="http://gisharp.org/introspection/gisharp/1.0">
                  <namespace name="Lists" version="1.0" shared-library="liblists.so.0" c:identifier-prefixes="Lists" c:symbol-prefixes="lists">
                    <function name="load_async" c:identifier="lists_load_async" glib:finish-func="load_finish">
                      <return-value transfer-ownership="none"><type name="none"/></return-value>
                      <parameters>
                        <parameter name="callback" transfer-ownership="none" nullable="1" scope="async" closure="1"><type name="Gio.AsyncReadyCallback" c:type="GAsyncReadyCallback"/></parameter>
                        <parameter name="user_data" transfer-ownership="none"><type name="gpointer" c:type="gpointer"/></parameter>
                      </parameters>
                    </function>
                    <function name="load_finish" c:identifier="lists_load_finish">
                      <return-value transfer-ownership="full"><type name="GLib.List" c:type="GList*"><type name="utf8"/></type></return-value>
                      <parameters>
                        <parameter name="result" transfer-ownership="none"><type name="Gio.AsyncResult" c:type="GAsyncResult*"/></parameter>
                      </parameters>
                    </function>
                  </namespace>
                </repository>
                """
            );
            gir.ApplyBuiltinFixup();
            var ns = new Repository(gir).Namespace;
            var load = (GICallable)ns.FindNodeByCIdentifier("lists_load_async");
            Assert.That(
                load.ReturnValue.GetManagedTypeName().ToString(),
                Is.EqualTo(
                    "System.Threading.Tasks.Task<GISharp.Lib.GLib.List<GISharp.Runtime.Utf8>>"
                )
            );
        }

        [Test]
        public void TestUtf8LengthOfVirtualMethodAndFieldThatDiffer()
        {
            var gir = XDocument.Parse(
                """
                <repository version="1.2" xmlns="http://www.gtk.org/introspection/core/1.0"
                            xmlns:c="http://www.gtk.org/introspection/c/1.0"
                            xmlns:glib="http://www.gtk.org/introspection/glib/1.0"
                            xmlns:gs="http://gisharp.org/introspection/gisharp/1.0">
                  <namespace name="Bad" version="1.0" shared-library="libbad.so.0" c:identifier-prefixes="Bad" c:symbol-prefixes="bad">
                    <class name="Obj" c:type="BadObj" glib:type-name="BadObj" glib:get-type="bad_obj_get_type" glib:type-struct="ObjClass">
                      <virtual-method name="f">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <instance-parameter name="obj" transfer-ownership="none"><type name="Obj"/></instance-parameter>
                          <parameter name="text" transfer-ownership="none" gs:utf8-length="len"><type name="utf8"/></parameter>
                          <parameter name="len" transfer-ownership="none"><type name="gint"/></parameter>
                          <parameter name="size" transfer-ownership="none"><type name="gint"/></parameter>
                        </parameters>
                      </virtual-method>
                    </class>
                    <record name="ObjClass" c:type="BadObjClass" glib:is-gtype-struct-for="Obj">
                      <field name="f">
                        <callback name="f">
                          <return-value transfer-ownership="none"><type name="none"/></return-value>
                          <parameters>
                            <parameter name="obj" transfer-ownership="none"><type name="Obj"/></parameter>
                            <parameter name="text" transfer-ownership="none" gs:utf8-length="size"><type name="utf8"/></parameter>
                            <parameter name="len" transfer-ownership="none"><type name="gint"/></parameter>
                            <parameter name="size" transfer-ownership="none"><type name="gint"/></parameter>
                          </parameters>
                        </callback>
                      </field>
                    </record>
                  </namespace>
                </repository>
                """
            );
            Assert.That(
                () => gir.ApplyBuiltinFixup(),
                Throws.TypeOf<System.NotSupportedException>()
            );
        }

        [Test]
        public void TestUtf8LengthOfReturnValue()
        {
            var gir = XDocument.Parse(
                """
                <repository version="1.2" xmlns="http://www.gtk.org/introspection/core/1.0"
                            xmlns:c="http://www.gtk.org/introspection/c/1.0"
                            xmlns:gs="http://gisharp.org/introspection/gisharp/1.0">
                  <namespace name="Bad" version="1.0" shared-library="libbad.so.0" c:identifier-prefixes="Bad" c:symbol-prefixes="bad">
                    <function name="f" c:identifier="bad_f">
                      <return-value transfer-ownership="none" gs:utf8-length="len"><type name="utf8"/></return-value>
                      <parameters><parameter name="len" transfer-ownership="none"><type name="gint"/></parameter></parameters>
                    </function>
                  </namespace>
                </repository>
                """
            );
            // (not ignored)
            Assert.That(
                () => gir.ApplyBuiltinFixup(),
                Throws.TypeOf<System.NotSupportedException>()
            );
        }

        [Test]
        public void TestUtf8StringWithLengthOfManagedImplementation()
        {
            var ns = NewNamespace();
            static string strip(string s) => string.Concat(s.Where(x => !char.IsWhiteSpace(x)));
            // a virtual method: a string, read with the length (or up to the
            // NUL for -1), without the length
            var record = (Record)ns.AllTypes.Single(x => x.GirName == "PaintableInterface");
            var marshal = strip(Normalize(record.GetGTypeStructClassMembers()));
            Assert.That(marshal, Does.Not.Contain("MethodInfo"));
            Assert.That(marshal, Does.Not.Contain("_Label"));
            Assert.That(
                marshal,
                Does.Contain(strip("RegisterVirtualMethod<UnmanagedLabel>(labelOffset);"))
            );
            Assert.That(
                marshal,
                Does.Contain(
                    strip(
                        "var text = (len_ < 0 ? System.Runtime.InteropServices.Marshal.PtrToStringUTF8((System.IntPtr)text_) : len_ == 0 ? \"\" : System.Runtime.InteropServices.Marshal.PtrToStringUTF8((System.IntPtr)text_, checked((int)len_)))!;"
                    )
                )
            );
            Assert.That(marshal, Does.Contain(strip(".DoLabel(text);")));
            var paintable = (Interface)ns.AllTypes.Single(x => x.GirName == "Paintable");
            var iface = strip(Normalize(paintable.GetImplementationInterfaceMembers()));
            Assert.That(iface, Does.Contain(strip("void DoLabel(string text);")));
            // (also of the field, whose parameters have other names)
            Assert.That(iface, Does.Contain(strip("void DoCaption(string text);")));
            // a callback that managed code calls (from a pointer), which gets
            // the length in bytes of the string
            var textFunc = ns.AllTypes.OfType<Callback>().Single(x => x.GirName == "TextFunc");
            var callback = strip(Normalize(textFunc.GetCallbackDelegateMarshalClassMembers()));
            Assert.That(
                callback,
                Does.Contain(
                    strip("var len_ = checked((nint)System.Text.Encoding.UTF8.GetByteCount(text));")
                )
            );
            // a signal (with an unsigned length, which is not -1)
            var signal = strip(Normalize(paintable.GetInterfaceMembers()));
            Assert.That(
                signal,
                Does.Contain(
                    strip(
                        "public delegate void TypedSignalHandler(GISharp.Lib.Gen.IPaintable paintable, string text);"
                    )
                )
            );
            Assert.That(
                signal,
                Does.Contain(
                    strip(
                        "var text = (len_ == 0 ? \"\" : System.Runtime.InteropServices.Marshal.PtrToStringUTF8((System.IntPtr)text_, checked((int)len_)))!;"
                    )
                )
            );
        }

        [Test]
        public void TestStructInSignal()
        {
            var ns = NewNamespace();
            static string strip(string s) => string.Concat(s.Where(x => !char.IsWhiteSpace(x)));
            var paintable = (Interface)ns.AllTypes.Single(x => x.GirName == "Paintable");
            var members = strip(Normalize(paintable.GetInterfaceMembers()));
            // by reference, the one of the caller (no c:type, which is not
            // const)
            Assert.That(
                members,
                Does.Contain(
                    strip(
                        "public delegate void MovedSignalHandler(GISharp.Lib.Gen.IPaintable paintable, ref GISharp.Lib.Gen.Point point);"
                    )
                )
            );
            Assert.That(
                members,
                Does.Contain(
                    strip(
                        "ref var point = ref System.Runtime.CompilerServices.Unsafe.AsRef<GISharp.Lib.Gen.Point>(point_);"
                    )
                )
            );
            Assert.That(members, Does.Contain(strip("(paintable, ref point);")));
            // in, if the one of its virtual method is const (gs:const)
            Assert.That(
                members,
                Does.Contain(
                    strip(
                        "public delegate void PlacedSignalHandler(GISharp.Lib.Gen.IPaintable paintable, in GISharp.Lib.Gen.Point point);"
                    )
                )
            );
        }

        [Test]
        public void TestNullableStructPointer()
        {
            var ns = NewNamespace();
            static string strip(string s) => string.Concat(s.Where(x => !char.IsWhiteSpace(x)));
            var texture = ns.Classes.Single(x => x.GirName == "Texture");
            var members = strip(Normalize(texture.GetClassMembers()));
            // a nullable value (a reference can't be null), a pointer to a
            // copy, or NULL
            Assert.That(
                members,
                Does.Contain(strip("public void Nudge(GISharp.Lib.Gen.Point? by)"))
            );
            Assert.That(members, Does.Contain(strip("var byValue_ = by.GetValueOrDefault();")));
            Assert.That(members, Does.Contain(strip("var by_ = by.HasValue ? &byValue_ : null;")));
            Assert.That(
                members,
                Does.Contain(strip("public void Shove(ref GISharp.Lib.Gen.Point by)"))
            );
        }

        [Test]
        public void TestStructMembers()
        {
            var ns = NewNamespace();
            static string strip(string s) => string.Concat(s.Where(x => !char.IsWhiteSpace(x)));
            var vector = (Record)ns.AllTypes.Single(x => x.GirName == "Vector");
            Assert.That(
                strip(vector.GetStructDeclaration().NormalizeWhitespace().ToFullString()),
                Does.Contain(strip("partial struct Vector : System.IComparable<Vector>"))
            );
            var members = strip(Normalize(vector.GetStructMembers()));
            // a writable field is not readonly (writable, not writeable)
            Assert.That(members, Does.Contain(strip("private int x;")));
            Assert.That(members, Does.Contain(strip("private readonly int y;")));
            // readonly, if its instance parameter is const (also its check
            // and its property, which has no setter)
            Assert.That(
                members,
                Does.Contain(strip("public readonly int Length { get => GetLength(); }"))
            );
            Assert.That(members, Does.Contain(strip("private readonly int GetLength()")));
            Assert.That(
                members,
                Does.Contain(strip("readonly partial void CheckGetLengthArgs();"))
            );
            Assert.That(
                members,
                Does.Contain(strip("public void Move(in GISharp.Lib.Gen.Vector by)"))
            );
            Assert.That(members, Does.Not.Contain(strip("readonly void Move(")));
            // gs:check-valid: checked before it is used (also this)
            Assert.That(
                members,
                Does.Contain(strip("GISharp.Lib.Gen.Vector.CheckValid(in this, \"this\");"))
            );
            Assert.That(
                members,
                Does.Contain(strip("GISharp.Lib.Gen.Vector.CheckValid(in by, nameof(by));"))
            );
        }

        [Test]
        public void TestConstructorOfAbstractClass()
        {
            var ns = NewNamespace();
            // a static method, since there can't be an instance of the class
            Assert.That(
                ns.FindNodeByCIdentifier("test_texture_new_for_point"),
                Is.TypeOf<Function>()
            );
        }

        [Test]
        public void TestVirtualMethodWithUnresolvableType()
        {
            var ns = NewNamespace();
            var iface = (Record)ns.AllTypes.Single(x => x.GirName == "PaintableInterface");
            var field = iface.Fields.Single(x => x.GirName == "snapshot");
            // a pointer of the same size, so that the layout of the struct
            // is right
            var declaration = field
                .GetDeclaration(forUnmanagedStruct: true)
                .NormalizeWhitespace()
                .ToFullString();
            Assert.That(declaration, Does.Contain("System.IntPtr Snapshot;"));
            Assert.That(field.IsNotGenerated(), Is.True);
        }

        [Test]
        public void TestVirtualMethodOfFieldThatIsNotGenerated()
        {
            var ns = NewNamespace();
            var iface = (Record)ns.AllTypes.Single(x => x.GirName == "PaintableInterface");
            // (as when the struct was generated)
            iface.Fields.Single(x => x.GirName == "snapshot").GetDeclaration(true);
            var paintable = (Interface)ns.AllTypes.Single(x => x.GirName == "Paintable");
            var snapshot = paintable.VirtualMethods.Single(x => x.GirName == "snapshot");
            // it would refer to the unmanaged delegate of the field
            Assert.That(
                () => snapshot.GetInterfaceDeclaration(),
                Throws.TypeOf<System.NotSupportedException>()
            );
        }

        [Test]
        public void TestCallerAllocatedOutParameterOfVirtualMethod()
        {
            var ns = NewNamespace();
            var iface = (Record)ns.AllTypes.Single(x => x.GirName == "PaintableInterface");
            var members = iface.GetGTypeStructClassMembers().ToFullString();
            var getPoint = iface.Fields.Single(x => x.GirName == "get_point");
            Assert.That(getPoint.IsNotGenerated(), Is.True);
            // and it is not registered
            Assert.That(members, Does.Not.Contain("GetPointMarshal"));
            Assert.That(members, Does.Not.Contain("RegisterVirtualMethod<UnmanagedGetPoint>"));
            Assert.That(members, Does.Not.Contain("UnmanagedGetPoint("));
            Assert.That(members, Does.Contain("UnmanagedInsert("));
            Assert.That(members, Does.Contain("RegisterVirtualMethod<UnmanagedInsert>"));
        }

        [Test]
        public void TestInterfaceWithClassPrerequisite()
        {
            var ns = NewNamespace();
            var native = (Interface)ns.AllTypes.Single(x => x.GirName == "Native");
            var baseList = native.GetInterfaceDeclaration().BaseList!.ToString();
            // the class is the type of the objects that implement it
            Assert.That(
                baseList,
                Is.EqualTo(":GISharp.Lib.GObject.GInterface<GISharp.Lib.Gen.Texture>")
            );
            // its struct is opaque
            var iface = (Record)ns.AllTypes.Single(x => x.GirName == "NativeInterface");
            Assert.That(iface.BaseType, Is.EqualTo("GISharp.Lib.GObject.TypeInterface"));
        }

        [Test]
        public void TestGetterThatHasTheNameOfTheProperty()
        {
            var ns = NewNamespace();
            var texture = ns.Classes.Single(x => x.GirName == "Texture");
            var hasFocus = (GIBase)ns.FindNodeByCIdentifier("test_texture_has_focus");
            Assert.That(hasFocus.ManagedName, Is.EqualTo("GetHasFocus"));
            Assert.That(
                texture.ManagedProperties.Select(x => x.ManagedName),
                Does.Contain("HasFocus")
            );
            // (not one that has another name)
            var refFormats = (GIBase)ns.FindNodeByCIdentifier("test_texture_ref_formats");
            Assert.That(refFormats.ManagedName, Is.EqualTo("RefFormats"));
            Assert.That(
                texture.ManagedProperties.Select(x => x.ManagedName),
                Does.Not.Contain("RefFormats")
            );
        }

        [TestCase("test_texture_get_region")]
        [TestCase("test_texture_get_event")]
        [TestCase("test_texture_set_palette")]
        [TestCase("test_texture_expand")]
        [TestCase("test_texture_toggle")]
        public void TestArgumentThatCantBeMarshalled(string identifier)
        {
            var ns = NewNamespace();
            var method = (Method)ns.FindNodeByCIdentifier(identifier);
            new[] { method }.GetMemberDeclarations();
            Assert.That(method.IsNotGenerated(), Is.True);
        }

        [Test]
        public void TestBoolByReferenceInVirtualMethod()
        {
            var ns = NewNamespace();
            var iface = (Record)ns.AllTypes.Single(x => x.GirName == "PaintableInterface");
            var members = iface.GetGTypeStructClassMembers().ToFullString();
            // (an override is called with a gboolean*)
            Assert.That(iface.Fields.Single(x => x.GirName == "expand").IsNotGenerated(), Is.True);
            Assert.That(members, Does.Not.Contain("ExpandMarshal"));
        }

        [Test]
        public void TestSignalOfInterfaceOfParent()
        {
            var ns = NewNamespace();
            static string[] getEvents(Class @class) =>
                @class
                    .GetClassMembers()
                    .OfType<EventDeclarationSyntax>()
                    .Select(x => x.Identifier.Text)
                    .ToArray();
            var texture = ns.Classes.Single(x => x.GirName == "Texture");
            Assert.That(getEvents(texture), Does.Contain("InvalidateSignal"));
            // not again in the subclass
            var memoryTexture = ns.Classes.Single(x => x.GirName == "MemoryTexture");
            Assert.That(getEvents(memoryTexture), Does.Not.Contain("InvalidateSignal"));
        }

        static string[] GetEvents(Class @class) =>
            @class
                .GetClassMembers()
                .OfType<EventDeclarationSyntax>()
                .Select(x => x.Identifier.Text)
                .ToArray();

        [Test]
        public void TestSignalOfInterfaceThatIsNotGenerated()
        {
            var ns = NewNamespace();
            var paintable = (Interface)ns.AllTypes.Single(x => x.GirName == "Paintable");
            // (as when the interface was generated)
            paintable.Signals.GetMemberDeclarations();
            var resize = paintable.Signals.Single(x => x.GirName == "resize");
            Assert.That(resize.IsNotGenerated(), Is.True);
            // it would refer to the handler delegate of the interface
            var texture = ns.Classes.Single(x => x.GirName == "Texture");
            Assert.That(GetEvents(texture), Does.Not.Contain("ResizeSignal"));
            Assert.That(GetEvents(texture), Does.Contain("InvalidateSignal"));
        }

        [Test]
        public void TestGetterThatReturnsNothing()
        {
            var ns = NewNamespace();
            var texture = ns.Classes.Single(x => x.GirName == "Texture");
            var getError = (GIBase)ns.FindNodeByCIdentifier("test_texture_get_error");
            Assert.That(getError.ManagedName, Is.EqualTo("GetError"));
            Assert.That(
                texture.ManagedProperties.Select(x => x.ManagedName),
                Does.Not.Contain("Error")
            );
            // (a gboolean of a function that throws is not returned)
            Assert.That(
                texture.ManagedProperties.Select(x => x.ManagedName),
                Does.Not.Contain("Valid")
            );
        }

        [Test]
        public void TestStaticMethodThatHidesOneOfParent()
        {
            var ns = NewNamespace();
            static string getModifiers(Class @class) =>
                string.Join(
                    " ",
                    @class
                        .GetClassMembers()
                        .OfType<MethodDeclarationSyntax>()
                        .Single(x => x.Identifier.Text == "FromName")
                        .Modifiers.Select(x => x.Text)
                );
            var texture = ns.Classes.Single(x => x.GirName == "Texture");
            Assert.That(getModifiers(texture), Is.EqualTo("public static"));
            var memoryTexture = ns.Classes.Single(x => x.GirName == "MemoryTexture");
            Assert.That(getModifiers(memoryTexture), Is.EqualTo("public static new"));
        }

        [Test]
        public void TestStaticMethodOfParentThatIsNotGenerated()
        {
            var ns = NewNamespace();
            // (before the parent, whose function is not marked yet)
            var board = ns.Classes.Single(x => x.GirName == "Board");
            var methods = board.GetClassMembers().OfType<MethodDeclarationSyntax>().ToList();
            var make = (Function)ns.FindNodeByCIdentifier("test_board_make");
            Assert.That(make.IsNotGenerated(), Is.False);
            static string getModifiers(MethodDeclarationSyntax m) =>
                string.Join(" ", m.Modifiers.Select(x => x.Text));
            Assert.That(
                getModifiers(methods.Single(x => x.Identifier.Text == "Make")),
                Is.EqualTo("public static")
            );
            // another signature (out int), which hides nothing
            Assert.That(
                getModifiers(methods.Single(x => x.Identifier.Text == "Parse")),
                Is.EqualTo("public static")
            );
        }

        [Test]
        public void TestCustomAnnotation()
        {
            var ns = NewNamespace();
            var getAll = (Function)ns.FindNodeByCIdentifier("test_texture_get_all");
            new[] { getAll }.GetMemberDeclarations();
            Assert.That(getAll.IsNotGenerated(), Is.False);
            // (not in the comment of the GIR type)
            Assert.That(
                getAll.ReturnValue.GetGirXmlTrivia().ToFullString(),
                Does.Not.Contain("attribute")
            );
        }

        static string Normalize(SyntaxList<MemberDeclarationSyntax> members) =>
            string.Join("\n", members.Select(x => x.NormalizeWhitespace().ToFullString()));

        [Test]
        public void TestNumbersByReferenceInVirtualMethod()
        {
            var ns = NewNamespace();
            var iface = (Record)ns.AllTypes.Single(x => x.GirName == "PaintableInterface");
            var members = Normalize(iface.GetGTypeStructClassMembers());
            Assert.That(iface.Fields.Single(x => x.GirName == "insert").IsNotGenerated(), Is.False);
            // inout: read before and written after calling the override
            Assert.That(
                members,
                Does.Contain("var position = position_ is null ? default(int) : (int)(*position_);")
            );
            Assert.That(
                members,
                Does.Match(@"\.DoInsert\(ref position,\s+out\s+var\s+value\s*\);")
            );
            Assert.That(members, Does.Contain("*position_ = (int)position;"));
            // out: written after
            Assert.That(members, Does.Contain("*value_ = (double)value;"));
            Assert.That(members, Does.Not.Contain("fixed"));
            // (not a bool or a char, which are not converted with a cast)
            Assert.That(members, Does.Contain("ToBoolean(enabled)"));
            Assert.That(members, Does.Contain("(uint)ch.Value"));
        }

        [Test]
        public void TestCallerAllocatedBufferOfCallbackPointer()
        {
            var ns = NewNamespace();
            var fill = ns.AllTypes.OfType<Callback>().Single(x => x.GirName == "FillFunc");
            // (the buffer itself, not a pointer to it, as for the parameters
            // of the marshaller, e.g. of a function pointer field of a vtable)
            Assert.That(
                fill.GetUnmanagedType(),
                Is.EqualTo("delegate* unmanaged[Cdecl]<byte*, nuint, void>")
            );
        }

        [Test]
        public void TestBoolByReferenceInCallback()
        {
            var ns = NewNamespace();
            var filter = ns.AllTypes.OfType<Callback>().Single(x => x.GirName == "Filter");
            var keep = filter.Parameters.Single(x => x.GirName == "keep");
            // (only an out parameter of a virtual method is written back)
            Assert.That(
                () => keep.GetCallbackMarshalInStatements().ToList(),
                Throws.TypeOf<System.NotSupportedException>()
            );
        }

        [Test]
        public void TestSignals()
        {
            var ns = NewNamespace();
            var texture = ns.Classes.Single(x => x.GirName == "Texture");
            var members = Normalize(texture.GetClassMembers());
            // flags are returned by value (a signal has no c:type for them)
            Assert.That(
                members,
                Does.Contain("public delegate GISharp.Lib.Gen.DragAction EnterSignalHandler(")
            );
            Assert.That(
                members,
                Does.Contain("private static GISharp.Lib.Gen.DragAction ManagedEnterSignalHandler(")
            );
            // an out parameter is written after calling the handler
            Assert.That(members, Does.Match(@"\(texture,\s+out\s+var\s+newValue\s*\);"));
            Assert.That(members, Does.Contain("*newValue_ = (double)newValue;"));
            // (an out one is a pointer, not a pointer of a pointer)
            Assert.That(members, Does.Contain("GISharp.Lib.Gen.DragAction* action_"));
            Assert.That(members, Does.Contain("*action_ = (GISharp.Lib.Gen.DragAction)action;"));
            // basic types are passed by value (signals have no c:type for
            // them in some GIRs), and none is void, not a reference to it
            Assert.That(members, Does.Not.Contain("ref readonly void"));
            Assert.That(
                members,
                Does.Contain(
                    "public delegate void ResizedSignalHandler(GISharp.Lib.Gen.Texture texture, int width, GISharp.Lib.Gen.Glyph glyph);"
                )
            );
            // (and the handler that C calls takes them by value too)
            Assert.That(
                members,
                Does.Contain(
                    "ManagedResizedSignalHandler(GISharp.Lib.Gen.Texture.UnmanagedStruct* texture_, int width_, GISharp.Lib.Gen.Glyph glyph_,"
                )
            );
            Assert.That(members, Does.Contain("public delegate void PickSignalHandler("));
            // (the callbacks, which the runtime gets by their registration,
            // not by reflection)
            Assert.That(
                members,
                Does.Contain("internal static void __RegisterTextureSignalCallbacks()")
            );
            var stripped = string.Concat(members.Where(x => !char.IsWhiteSpace(x)));
            Assert.That(
                stripped,
                Does.Contain(
                    "AddSignalCallback(typeof(ResizedSignalHandler),(System.IntPtr)(delegate*unmanaged[Cdecl]<GISharp.Lib.Gen.Texture.UnmanagedStruct*,int,GISharp.Lib.Gen.Glyph,System.IntPtr,void>)&ManagedResizedSignalHandler);"
                )
            );
            Assert.That(
                stripped,
                Does.Contain(
                    "AddSignalCallback(typeof(EnterSignalHandler),(System.IntPtr)(delegate*unmanaged[Cdecl]<GISharp.Lib.Gen.Texture.UnmanagedStruct*,double,System.IntPtr,GISharp.Lib.Gen.DragAction>)&ManagedEnterSignalHandler);"
                )
            );
        }

        // (of a type with signals, the call of its registration of their
        // callbacks, in the module initializer)
        [Test]
        public void TestRegistrationOfSignalCallbacks()
        {
            var unit = Microsoft.CodeAnalysis.CSharp.SyntaxFactory.ParseCompilationUnit(
                """
                namespace N
                {
                    [GISharp.Runtime.GTypeAttribute("NA")]
                    public partial class A
                    {
                        internal static void __RegisterASignalCallbacks() { }
                    }

                    [GISharp.Runtime.GTypeAttribute("NB")]
                    public partial class B
                    {
                        // (not of its name)
                        internal static void __RegisterASignalCallbacks() { }
                    }
                }
                """
            );
            var registrations = unit.GetGTypeRegistrations().ToList();
            Assert.That(registrations, Does.Contain("N.A.__RegisterASignalCallbacks();"));
            Assert.That(registrations.Count(x => x.Contains("SignalCallbacks")), Is.EqualTo(1));
        }

        // (the names of the managed properties of its GObject properties,
        // for PropertyChanged: of both spellings of the attribute; not of a
        // nested type's)
        // (of each closed type of a generic container of GLib that the code
        // names, its factory, once: in a type, a member access or a type
        // argument; not of a type that isn't a GLib container)
        // (of a type without a GType that has a constructor of a handle, its
        // factory; not of one without, an abstract one or a static one)
        // (of an interface with a nested proxy, the class that the proxy
        // derives from)
        [Test]
        public void TestRegistrationOfProxyBase()
        {
            var unit = Microsoft.CodeAnalysis.CSharp.SyntaxFactory.ParseCompilationUnit(
                """
                namespace N
                {
                    [GISharp.Runtime.GTypeAttribute("NI", IsProxyForUnmanagedType = true)]
                    public partial interface I
                    {
                        internal sealed class Proxy : GISharp.Lib.Gtk.Widget, N.I
                        {
                            public Proxy(System.IntPtr handle, GISharp.Runtime.Transfer ownership) : base(handle, ownership)
                            {
                            }
                        }
                    }
                }
                """
            );
            Assert.That(
                unit.GetGTypeRegistrations(),
                Is.EqualTo(
                    new[]
                    {
                        "GISharp.Runtime.GTypeRegistry.Register(\"NI\", typeof(N.I), null, static (handle, ownership) => new N.I.Proxy(handle, ownership), typeof(GISharp.Lib.Gtk.Widget));",
                    }
                )
            );
        }

        [Test]
        public void TestRegistrationOfFactoryWithoutGType()
        {
            var unit = Microsoft.CodeAnalysis.CSharp.SyntaxFactory.ParseCompilationUnit(
                """
                namespace N
                {
                    public sealed partial class R : GISharp.Runtime.Opaque
                    {
                        public R(System.IntPtr handle, GISharp.Runtime.Transfer ownership)
                            : base(handle) { }
                    }

                    public abstract partial class A : GISharp.Runtime.Opaque
                    {
                        public A(System.IntPtr handle, GISharp.Runtime.Transfer ownership)
                            : base(handle) { }
                    }

                    public sealed partial class B : GISharp.Runtime.Opaque
                    {
                        public B(System.IntPtr handle)
                            : base(handle) { }
                    }

                    public static partial class S { }
                }
                """
            );
            Assert.That(
                unit.GetGTypeRegistrations(),
                Is.EqualTo(
                    new[]
                    {
                        "GISharp.Runtime.Opaque.AddFactory(typeof(N.R), static (handle, ownership) => new N.R(handle, ownership));",
                    }
                )
            );
        }

        [Test]
        public void TestRegistrationOfGenericFactories()
        {
            var unit = Microsoft.CodeAnalysis.CSharp.SyntaxFactory.ParseCompilationUnit(
                """
                namespace N
                {
                    public partial class A
                    {
                        public GISharp.Lib.GLib.WeakList<GISharp.Lib.Gtk.Widget> F() =>
                            GISharp.Runtime.Opaque.GetInstance<GISharp.Lib.GLib.WeakList<GISharp.Lib.Gtk.Widget>>(default, default);

                        public GISharp.Lib.GLib.HashTable<GISharp.Runtime.Utf8, GISharp.Lib.GLib.PtrArray<GISharp.Runtime.Utf8?>> G() =>
                            GISharp.Lib.GLib.HashTable<GISharp.Runtime.Utf8, GISharp.Lib.GLib.PtrArray<GISharp.Runtime.Utf8?>>.GetInstance<GISharp.Lib.GLib.HashTable<GISharp.Runtime.Utf8, GISharp.Lib.GLib.PtrArray<GISharp.Runtime.Utf8?>>>(default, default);

                        public System.Collections.Generic.List<int> H() => new();

                        public GISharp.Lib.GLib.PtrArray<T> J<T>() where T : GISharp.Runtime.Opaque => default;

                        public System.Type K() => typeof(GISharp.Lib.GLib.PtrArray<>);

                        public GISharp.Lib.GLib.HashTable<GISharp.Runtime.Utf8, GISharp.Lib.GLib.PtrArray<T>> L<T>() where T : GISharp.Runtime.Opaque => default;

                        public global::GISharp.Lib.GLib.Strv<global::GISharp.Runtime.Utf8> M() => default;
                    }
                }
                """
            );
            var registrations = unit.GetGenericFactoryRegistrations().Distinct().ToList();
            Assert.That(
                registrations,
                Is.EquivalentTo(
                    new[]
                    {
                        "GISharp.Runtime.Opaque.AddFactory(typeof(GISharp.Lib.GLib.WeakList<GISharp.Lib.Gtk.Widget>), static (handle, ownership) => new GISharp.Lib.GLib.WeakList<GISharp.Lib.Gtk.Widget>(handle, ownership));",
                        "GISharp.Runtime.Opaque.AddFactory(typeof(GISharp.Lib.GLib.HashTable<GISharp.Runtime.Utf8, GISharp.Lib.GLib.PtrArray<GISharp.Runtime.Utf8>>), static (handle, ownership) => new GISharp.Lib.GLib.HashTable<GISharp.Runtime.Utf8, GISharp.Lib.GLib.PtrArray<GISharp.Runtime.Utf8>>(handle, ownership));",
                        "GISharp.Runtime.Opaque.AddFactory(typeof(GISharp.Lib.GLib.PtrArray<GISharp.Runtime.Utf8>), static (handle, ownership) => new GISharp.Lib.GLib.PtrArray<GISharp.Runtime.Utf8>(handle, ownership));",
                        "GISharp.Runtime.Opaque.AddFactory(typeof(global::GISharp.Lib.GLib.Strv<global::GISharp.Runtime.Utf8>), static (handle, ownership) => new global::GISharp.Lib.GLib.Strv<global::GISharp.Runtime.Utf8>(handle, ownership));",
                    }
                )
            );
        }

        [Test]
        public void TestRegistrationOfPropertyNames()
        {
            var unit = Microsoft.CodeAnalysis.CSharp.SyntaxFactory.ParseCompilationUnit(
                """
                namespace N
                {
                    [GISharp.Runtime.GTypeAttribute("NI")]
                    public partial interface I
                    {
                        [GISharp.Runtime.GPropertyAttribute("x-y")]
                        int XY { get; }
                    }

                    [GISharp.Runtime.GTypeAttribute("NA")]
                    public partial class A
                    {
                        [GISharp.Runtime.GPropertyAttribute("enabled")]
                        public bool Enabled { get; set; }

                        [GISharp.Runtime.GProperty("label")]
                        public string LabelText { get; set; }

                        public int NotAProperty { get; set; }

                        public sealed class ConstructProperties
                        {
                            [GISharp.Runtime.GProperty("enabled")]
                            public bool Enabled { init { } }
                        }
                    }

                    [GISharp.Runtime.GTypeAttribute("NB")]
                    public partial class B { }

                    [GISharp.Runtime.GTypeAttribute("NS")]
                    public partial struct S { }
                }
                """
            );
            var registrations = unit.GetGTypeRegistrations().ToList();
            // (of a struct, a boxed default value)
            Assert.That(
                registrations,
                Does.Contain(
                    "GISharp.Runtime.GTypeRegistry.AddStructFactory(typeof(N.S), static () => default(N.S));"
                )
            );
            Assert.That(registrations.Count(x => x.Contains("AddStructFactory")), Is.EqualTo(1));
            Assert.That(
                registrations,
                Does.Contain(
                    "GISharp.Lib.GObject.ObjectClass.AddPropertyNames(typeof(N.I), new string[] { \"x-y\" }, new string[] { \"XY\" });"
                )
            );
            Assert.That(
                registrations,
                Does.Contain(
                    "GISharp.Lib.GObject.ObjectClass.AddPropertyNames(typeof(N.A), new string[] { \"enabled\", \"label\" }, new string[] { \"Enabled\", \"LabelText\" });"
                )
            );
            Assert.That(registrations.Count(x => x.Contains("AddPropertyNames")), Is.EqualTo(2));
        }

        [Test]
        public void TestCrefOfExtensionProperty()
        {
            var builder = new StringBuilder("[property@Gen.Paintable:xalign]");
            DocExtensions.ConvertGiDocgenLinks(builder, NewNamespace());
            Assert.That(
                builder.ToString(),
                Is.EqualTo("<see cref=\"Paintable.extension(IPaintable).Alignment\"/>")
            );
        }

        [Test]
        public void TestCallerAllocatedBoxed()
        {
            var ns = NewNamespace();
            var texture = ns.Classes.Single(x => x.GirName == "Texture");
            // (without whitespace, which parsed expressions keep)
            static string strip(string s) => string.Concat(s.Where(x => !char.IsWhiteSpace(x)));
            var members = strip(Normalize(texture.GetClassMembers()));
            var getRgba = (Method)ns.FindNodeByCIdentifier("test_texture_get_rgba");
            Assert.That(getRgba.IsNotGenerated(), Is.False);
            // the callee fills in a struct on the stack, which the managed
            // object is a copy of
            Assert.That(
                members,
                Does.Contain(strip("public void GetRgba(out GISharp.Lib.Gen.Rgba rgba)"))
            );
            Assert.That(
                members,
                Does.Contain(
                    strip("var rgbaStruct_ = default(GISharp.Lib.Gen.Rgba.UnmanagedStruct);")
                )
            );
            Assert.That(members, Does.Contain(strip("var rgba_ = &rgbaStruct_;")));
            var call = members.IndexOf(
                strip("test_texture_get_rgba(texture_, rgba_);"),
                System.StringComparison.Ordinal
            );
            var copy = members.IndexOf(
                strip(
                    "rgba = GISharp.Lib.Gen.Rgba.GetInstance<GISharp.Lib.Gen.Rgba>((System.IntPtr)rgba_, GISharp.Runtime.Transfer.None)!;"
                ),
                System.StringComparison.Ordinal
            );
            // (a copy of what the callee filled in)
            Assert.That(call, Is.GreaterThan(0));
            Assert.That(copy, Is.GreaterThan(call));
        }

        static string GetMembersOfLoader()
        {
            var loader = NewNamespace().Classes.Single(x => x.GirName == "Loader");
            return Normalize(loader.GetClassMembers());
        }

        [Test]
        public void TestKeepAliveOfTemporaryArguments()
        {
            // (a Filename converted from a string, and the Strv that an
            // unowned array was converted from)
            var members = GetMembersOfLoader();
            Assert.That(members, Does.Contain("System.GC.KeepAlive(file);"));
            Assert.That(members, Does.Contain("System.GC.KeepAlive(ids.Owner);"));
            Assert.That(members, Does.Contain("System.GC.KeepAlive(bytes);"));
        }

        [Test]
        public void TestStructThatSignalHandlerFillsIn()
        {
            var members = GetMembersOfLoader();
            Assert.That(
                members,
                Does.Match(@"bool LocateSignalHandler\(.*, out GISharp\.Lib\.Gen\.Point point\);")
            );
            Assert.That(members, Does.Match(@"\(loader,\s*out\s+var\s+point\s*\);"));
            Assert.That(members, Does.Contain("*point_ = point;"));
        }

        [Test]
        public void TestSignalThatIsNotBound()
        {
            // (no event that takes a handler and never calls it)
            var members = GetMembersOfLoader();
            Assert.That(
                members,
                Does.Contain(
                    "[System.Obsolete(\"GISharp doesn't bind the signal \\\"failed\\\"\", true)]"
                )
            );
            Assert.That(
                members,
                Does.Match(
                    @"event System\.Action\? FailedSignal\s*\{\s*add => throw new System\.NotSupportedException\("
                )
            );
        }

        [Test]
        public void TestStringArrays()
        {
            static string strip(string s) => string.Concat(s.Where(x => !char.IsWhiteSpace(x)));
            var members = strip(GetMembersOfLoader());
            void contains(string code) => Assert.That(members, Does.Contain(strip(code)));

            const string Unowned =
                "GISharp.Runtime.UnownedZeroTerminatedCPtrArray<GISharp.Runtime.Utf8>";
            const string Priority =
                "[System.Runtime.CompilerServices.OverloadResolutionPriority(-1)]";
            const string Strv = "new GISharp.Lib.GLib.Strv<GISharp.Runtime.Utf8>";

            // (the overload, and the method itself, which it calls)
            contains($"public static void Load(GISharp.Runtime.Filename file, {Unowned} ids)");
            contains(
                $"{Priority} public static void Load(GISharp.Runtime.Filename file, string[] ids) {{ Load(file, {Strv}(ids ?? throw new System.ArgumentNullException(nameof(ids)))); }}"
            );
            // (also with a length, and of the overload with a string)
            contains(
                $"{Priority} public static int Count(System.ReadOnlySpan<byte> text, string[] words) {{ return Count(text, (GISharp.Runtime.UnownedCPtrArray<GISharp.Runtime.Utf8>){Strv}(words ?? throw new System.ArgumentNullException(nameof(words)))); }}"
            );
            contains($"{Priority} public static int Count(string text, string[] words)");
            // (NULL for null)
            contains(
                $"{Priority} public Loader(string[]? names) : this(names is null ? default({Unowned}) : {Strv}(names))"
            );
            Assert.That(members, Does.Not.Contain(strip("void Skip(string[] words)")));
        }

        [Test]
        public void TestStringArrayProperties()
        {
            static string strip(string s) => string.Concat(s.Where(x => !char.IsWhiteSpace(x)));
            var members = strip(GetMembersOfLoader());
            void contains(string code) => Assert.That(members, Does.Contain(strip(code)));

            const string Unowned =
                "GISharp.Runtime.UnownedZeroTerminatedCPtrArray<GISharp.Runtime.Utf8>";
            const string Strv = "new GISharp.Lib.GLib.Strv<GISharp.Runtime.Utf8>";
            contains(
                $"public string[] Tags {{ get {{ var ret = GISharp.Runtime.CPtrArrayExtensions.ToStringArray(GetTags()); System.GC.KeepAlive(this); return ret; }} set => SetTags({Strv}(value ?? throw new System.ArgumentNullException(nameof(value)))); }}"
            );
            contains(
                $"public string[]? Marks {{ get {{ var ret = GetMarks() is {{ UnsafeHandle: not 0 }} array ? GISharp.Runtime.CPtrArrayExtensions.ToStringArray(array) : null; System.GC.KeepAlive(this); return ret; }} set => SetMarks(value is null ? default : ({Unowned}){Strv}(value)); }}"
            );
            contains("a copy of the strings");
            // (one that can't be set)
            contains($"public {Unowned} Rules {{ get => GetRules(); }}");
        }

        [Test]
        public void TestNullableStringArrayReturn()
        {
            var members = string.Concat(GetMembersOfLoader().Where(x => !char.IsWhiteSpace(x)));
            Assert.That(members, Does.Contain("Strv<GISharp.Runtime.Utf8>?FindNames()"));
            Assert.That(
                members,
                Does.Contain(
                    "varret=ret_isnull?null:newGISharp.Lib.GLib.Strv<GISharp.Runtime.Utf8>("
                )
            );
        }

        [Test]
        public void TestPropertyThatIsNeverNull()
        {
            var members = GetMembersOfLoader();
            Assert.That(members, Does.Contain("public string Text"));
            Assert.That(members, Does.Contain("(string)GetProperty(\"text\")"));
            Assert.That(members, Does.Contain("public string? Title"));
        }

        [Test]
        public void TestCrefOfField()
        {
            var ns = NewNamespace();
            // the fields of a boxed type are in its UnmanagedStruct
            var rgba = ns.AllTypes.Single(x => x.GirName == "RGBA");
            Assert.That(
                rgba.Doc.GetDocCommentTrivia().ToFullString(),
                Does.Contain("<see cref=\"UnmanagedStruct.Red\"/>")
            );
            // (not the ones of a plain struct, which are private members)
            var point = ns.AllTypes.Single(x => x.GirName == "Point");
            Assert.That(
                point.Doc.GetDocCommentTrivia().ToFullString(),
                Does.Contain("<see cref=\"x\"/>")
            );
        }

        [Test]
        public void TestDeprecatedToString()
        {
            var ns = NewNamespace();
            var rgba = (Boxed)ns.AllTypes.Single(x => x.GirName == "RGBA");
            var toString = rgba.GetClassMembers()
                .OfType<MethodDeclarationSyntax>()
                .Single(x => x.Identifier.Text == "ToString");
            var attributes = toString
                .AttributeLists.SelectMany(x => x.Attributes)
                .Select(x => x.Name.ToString())
                .ToList();
            // an override can't be obsolete (CS0809)
            Assert.That(attributes, Does.Not.Contain("System.ObsoleteAttribute"));
            Assert.That(attributes, Does.Contain("GISharp.Runtime.DeprecatedSinceAttribute"));
        }

        // (a repository of a namespace GObject, whose Object the classes that get
        // ConstructProperties derive from; shared, as Gen is)
        static readonly System.Lazy<Namespace> gobject = new(CreateGObjectNamespace);

        static Namespace CreateGObjectNamespace()
        {
            var gir = XDocument.Parse(
                """
                <repository version="1.2" xmlns="http://www.gtk.org/introspection/core/1.0"
                            xmlns:c="http://www.gtk.org/introspection/c/1.0"
                            xmlns:glib="http://www.gtk.org/introspection/glib/1.0"
                            xmlns:gs="http://gisharp.org/introspection/gisharp/1.0">
                  <namespace name="GObject" version="2.0" shared-library="libgobject-2.0.so.0" c:identifier-prefixes="G" c:symbol-prefixes="g">
                    <class name="Object" c:type="GObject" glib:type-name="GObject" glib:get-type="g_object_get_type" glib:type-struct="ObjectClass"/>
                    <record name="ObjectClass" c:type="GObjectClass" glib:is-gtype-struct-for="Object"/>
                    <interface name="Sized" c:type="GSized" glib:type-name="GSized" glib:get-type="g_sized_get_type">
                      <property name="size" writable="1" transfer-ownership="none"><type name="gint"/></property>
                    </interface>
                    <class name="Thing" parent="Object" c:type="GThing" glib:type-name="GThing" glib:get-type="g_thing_get_type" glib:type-struct="ThingClass">
                      <implements name="Sized"/>
                      <property name="label" writable="1" construct-only="1" transfer-ownership="none"><type name="utf8"/></property>
                      <property name="names" readable="0" writable="1" construct-only="1" transfer-ownership="none">
                        <array zero-terminated="1"><type name="utf8"/></array>
                      </property>
                      <property name="busy" transfer-ownership="none"><type name="gboolean"/></property>
                    </class>
                    <record name="ThingClass" c:type="GThingClass" glib:is-gtype-struct-for="Thing"/>
                    <record name="Value" c:type="GValue"><field name="g_type" readable="0" private="1"><type name="gint"/></field></record>
                    <class name="Filled" parent="Object" c:type="GFilled" glib:type-name="GFilled" glib:get-type="g_filled_get_type">
                      <glib:signal name="fill" when="last">
                        <return-value transfer-ownership="none"><type name="none"/></return-value>
                        <parameters>
                          <parameter name="value" direction="out" caller-allocates="1" transfer-ownership="none"><type name="Value" c:type="GValue*"/></parameter>
                        </parameters>
                      </glib:signal>
                    </class>
                    <class name="SubThing" parent="Thing" c:type="GSubThing" glib:type-name="GSubThing" glib:get-type="g_sub_thing_get_type">
                      <property name="label" writable="1" transfer-ownership="none"><type name="utf8"/></property>
                    </class>
                    <class name="Shape" parent="Object" abstract="1" c:type="GShape" glib:type-name="GShape" glib:get-type="g_shape_get_type" glib:type-struct="ShapeClass">
                      <property name="color" writable="1" transfer-ownership="none"><type name="utf8"/></property>
                    </class>
                    <record name="ShapeClass" c:type="GShapeClass" glib:is-gtype-struct-for="Shape"/>
                    <class name="Square" parent="Shape" c:type="GSquare" glib:type-name="GSquare" glib:get-type="g_square_get_type" glib:type-struct="SquareClass"/>
                    <record name="SquareClass" c:type="GSquareClass" glib:is-gtype-struct-for="Square"/>
                    <callback name="CallFunc" c:type="GCallFunc">
                      <return-value transfer-ownership="none"><type name="none"/></return-value>
                      <parameters>
                        <parameter name="user_data" transfer-ownership="none" nullable="1" closure="0"><type name="gpointer"/></parameter>
                      </parameters>
                    </callback>
                    <class name="Caller" parent="Object" c:type="GCaller" glib:type-name="GCaller" glib:get-type="g_caller_get_type">
                      <constructor name="new" c:identifier="g_caller_new">
                        <return-value transfer-ownership="full"><type name="Caller" c:type="GCaller*"/></return-value>
                        <parameters>
                          <parameter name="func" transfer-ownership="none" scope="call" closure="1"><type name="CallFunc" c:type="GCallFunc"/></parameter>
                          <parameter name="user_data" transfer-ownership="none" nullable="1"><type name="gpointer"/></parameter>
                        </parameters>
                      </constructor>
                    </class>
                    <class name="MaybeCaller" parent="Object" c:type="GMaybeCaller" glib:type-name="GMaybeCaller" glib:get-type="g_maybe_caller_get_type">
                      <constructor name="new" c:identifier="g_maybe_caller_new">
                        <return-value transfer-ownership="full"><type name="MaybeCaller" c:type="GMaybeCaller*"/></return-value>
                        <parameters>
                          <parameter name="func" transfer-ownership="none" nullable="1" scope="notified" closure="1" destroy="2"><type name="CallFunc" c:type="GCallFunc"/></parameter>
                          <parameter name="user_data" transfer-ownership="none" nullable="1"><type name="gpointer"/></parameter>
                          <parameter name="done" transfer-ownership="none" scope="async"><type name="CallFunc" c:type="GCallFunc"/></parameter>
                        </parameters>
                      </constructor>
                    </class>
                  </namespace>
                </repository>
                """
            );
            gir.ApplyBuiltinFixup();
            var repository = new Repository(gir);
            TypeResolver.AddRepository(repository);
            return repository.Namespace;
        }

        [Test]
        public void TestPropertiesOfClass()
        {
            var ns = gobject.Value;
            static string strip(string s) => string.Concat(s.Where(x => !char.IsWhiteSpace(x)));
            string members(string name) =>
                strip(Normalize(ns.Classes.Single(x => x.GirName == name).GetClassMembers()));

            var thing = members("Thing");
            // a struct, with a member per property that can be set: its own
            // (construct-only, an array of strings) and of its interfaces
            Assert.That(thing, Does.Contain(strip("public struct ConstructProperties")));
            Assert.That(
                thing,
                Does.Contain(
                    strip(
                        "public string? Label { init => values = GISharp.Lib.GObject.Object.PropertyValues.With(values, \"label\", value); }"
                    )
                )
            );
            Assert.That(thing, Does.Contain(strip("public string[]? Names { init =>")));
            Assert.That(thing, Does.Contain(strip("public int Size { init =>")));
            Assert.That(thing, Does.Not.Contain(strip("Busy { init")));
            // the constructor, over another one of one argument, and the one
            // for subclasses
            Assert.That(
                thing,
                Does.Contain(
                    strip(
                        "[System.Runtime.CompilerServices.OverloadResolutionPriority(1)] public Thing(ConstructProperties properties) : this(properties.GetValues())"
                    )
                )
            );
            Assert.That(
                thing,
                Does.Contain(
                    strip(
                        "protected Thing(GISharp.Lib.GObject.Object.PropertyValues properties) : base(properties)"
                    )
                )
            );

            // (the caller may have initialized the GValue)
            var filled = members("Filled");
            Assert.That(filled, Does.Contain("FillSignal"));
            Assert.That(filled, Does.Not.Contain("outvarvalue"));
            Assert.That(filled, Does.Contain("ObsoleteAttribute").Or.Contain("Obsolete("));

            var sub = members("SubThing");
            // (hides the parent's; has the parent's properties, its own label
            // once; sealed: its constructor for values is private)
            Assert.That(sub, Does.Contain(strip("public new struct ConstructProperties")));
            Assert.That(sub, Does.Contain(strip("public string[]? Names { init =>")));
            Assert.That(sub.Split(strip("With(values, \"label\"")).Length - 1, Is.EqualTo(1));
            Assert.That(
                sub,
                Does.Contain(
                    strip(
                        "private SubThing(GISharp.Lib.GObject.Object.PropertyValues properties) : base(properties)"
                    )
                )
            );

            // an abstract class: a struct (for its subclasses defined in C#),
            // but no constructor that takes it (it can't be created), only the
            // constructor for subclasses, whose struct has its properties too
            var shape = members("Shape");
            Assert.That(shape, Does.Contain(strip("public struct ConstructProperties")));
            Assert.That(shape, Does.Contain(strip("public string? Color { init =>")));
            Assert.That(shape, Does.Not.Contain(strip("Shape(ConstructProperties properties)")));
            Assert.That(
                shape,
                Does.Contain(
                    strip(
                        "protected Shape(GISharp.Lib.GObject.Object.PropertyValues properties) : base(properties)"
                    )
                )
            );
            var square = members("Square");
            Assert.That(square, Does.Contain(strip("public new struct ConstructProperties")));
            Assert.That(square, Does.Contain(strip("public string? Color { init =>")));

            // one that needs a callback, which no property is: no constructor
            // without it, and no null
            var caller = members("Caller");
            Assert.That(caller, Does.Not.Contain(strip("Caller(ConstructProperties properties)")));
            Assert.That(
                caller,
                Does.Contain(strip("func ?? throw new System.ArgumentNullException(nameof(func))"))
            );
            var maybe = members("MaybeCaller");
            Assert.That(maybe, Does.Contain(strip("MaybeCaller(ConstructProperties properties)")));
            Assert.That(maybe, Does.Not.Contain("ArgumentNullException(nameof(func))"));
        }

        // Which properties of its interfaces are public properties of a class,
        // in made-up GIR (a table of clashes). Sized and Again have "size",
        // Fixed a read-only "size", Once a construct-only and Write a write-only
        // one, Named one that is Extent in C#; Scaled "scale", Size in C#.
        //
        // class: its interfaces, members | public or the report's clash
        static readonly object[][] interfacePropertyCases =
        [
            ["Plain", "", "Sized", "", "yes"],
            ["PlainSub", "Plain", "Sized", "", ""],
            ["PlainAgain", "Plain", "Again", "", ""],
            ["PlainScaled", "Plain", "Scaled", "", "IScaled: Plain.Size"],
            ["Both", "", "Sized Again", "", "yes"],
            ["FixedFirst", "", "Fixed Sized", "", "yes"],
            ["OnceFirst", "", "Once Sized", "", "yes"],
            ["WriteFirst", "", "Write Sized", "", "yes"],
            ["WriteFixedSized", "", "Write Fixed Sized", "", "yes"],
            ["FixedWriteSized", "", "Fixed Write Sized", "", "yes"],
            ["SizedWriteFixed", "", "Sized Write Fixed", "", "yes"],
            ["WriteFixed", "", "Write Fixed", "", "IWrite: IFixed.Size, IFixed: IWrite.Size"],
            ["Onc", "", "Once", "", "get"],
            ["OncSized", "Onc", "Sized", "", "ISized: Onc.Size"],
            ["Fix", "", "Fixed", "", "get"],
            ["FixSized", "Fix", "Sized", "", "ISized: Fix.Size"],
            // a property of the class or a parent
            ["Own", "", "Sized", "size", ""],
            ["OwnScaled", "", "Sized Scaled", "size", "IScaled: OwnScaled.Size"],
            ["Base", "", "", "size", ""],
            ["BaseSized", "Base", "Sized", "", ""],
            ["OwnOther", "", "Sized", "scale", "ISized: OwnOther.Size"],
            ["OwnInternal", "", "Sized", "internal", "ISized: OwnInternal.Size"],
            ["OwnNew", "", "Sized", "public-new", ""],
            ["OwnRenamed", "", "Sized", "renamed", "ISized: OwnRenamed.IsSize"],
            ["OwnMerged", "", "Sized", "merged", "ISized: OwnMerged.IsSize"],
            ["OwnRenamedScaled", "", "Scaled", "renamed", "scale"],
            ["OwnRenamedTwo", "", "Sized Scaled", "renamed", "ISized: OwnRenamedTwo.IsSize, scale"],
            ["OwnUnreadable", "", "Sized", "unreadable", "yes"],
            // another member, of the class, a parent or a subclass
            ["Method", "", "Sized", "method", "ISized: Method.Size"],
            ["MethodBase", "", "", "method", ""],
            ["MethodBaseSized", "MethodBase", "Sized", "", "ISized: MethodBase.Size"],
            ["PInvoke", "", "Sized", "pinvoke", "yes"],
            ["Failing", "", "Sized", "failing", "yes"],
            ["Par", "", "Sized", "", "ISized: Kid.Size"],
            ["Kid", "Par", "", "method", ""],
            ["Kid2", "Par", "Again", "", "yes"],
            ["Kid3", "Par", "Scaled", "", "scale"],
            // (the class's own name: left out, but no error)
            ["Size", "", "Sized", "", ""],
            // two interfaces
            ["Two", "", "Sized Scaled", "", "ISized: IScaled.Size, IScaled: ISized.Size"],
            ["TwoAgain", "Two", "Again", "", "yes"],
            ["TwoNames", "", "Sized Named", "", "ISized: INamed.Extent, INamed: ISized.Size"],
            // classes that aren't generated
            ["Survivor", "", "Sized", "", "yes"],
            ["Unresolved", "Missing", "", "method", "fails"],
            ["SurvivorSub", "Survivor", "Missing", "", "fails"],
            ["SurvivorResolve", "Survivor", "", "method resolve-only", "none"],
        ];

        [Test]
        public void TestInterfacePropertiesOfClass()
        {
            const string type = "transfer-ownership=\"none\"><type name=\"gint\"/></property>";
            const string size = $"<property name=\"size\" writable=\"1\" {type}";
            const string scale =
                $"<property name=\"scale\" gs:managed-name=\"Size\" writable=\"1\" {type}";
            static string iface(string name, string body) =>
                $"<interface name=\"{name}\" c:type=\"Ip{name}\" glib:type-name=\"Ip{name}\" glib:get-type=\"ip_{name.ToLowerInvariant()}_get_type\">{body}</interface>";
            static string method(string name, string attributes = "", string result = "none") =>
                $"<method name=\"size\" {attributes} c:identifier=\"ip_{name.ToLowerInvariant()}_size\"><return-value transfer-ownership=\"none\"><type name=\"{result}\"/></return-value><parameters><instance-parameter name=\"self\" transfer-ownership=\"none\"><type name=\"{name}\" c:type=\"Ip{name}*\"/></instance-parameter></parameters></method>";
            static string member(string name, string kind) =>
                kind switch
                {
                    "size" => size,
                    "scale" => scale,
                    "internal" => size.Replace(
                        "writable",
                        "gs:access-modifiers=\"internal\" writable"
                    ),
                    "public-new" => size.Replace(
                        "writable",
                        "gs:access-modifiers=\"public new\" writable"
                    ),
                    "merged" => size.Replace("writable", "getter=\"is_size\" writable")
                        + method(name, "", "gint")
                            .Replace("name=\"size\"", "name=\"is_size\" glib:get-property=\"size\"")
                            .Replace("_size\"", "_is_size\"")
                            .Replace("is_is_", "is_"),
                    "renamed" => size.Replace("writable", "gs:managed-name=\"IsSize\" writable"),
                    "unreadable" =>
                        $"<property name=\"scale\" gs:managed-name=\"Size\" readable=\"0\" writable=\"1\" construct-only=\"1\" {type}",
                    "method" => method(name),
                    "pinvoke" => method(name, "gs:pinvoke-only=\"1\""),
                    "failing" => method(name, "", "Missing"),
                    _ => "",
                };
            static string @class(object[] row)
            {
                var (name, parent) = ((string)row[0], (string)row[1]);
                var kinds = ((string)row[3]).Split(' ');
                var implements = ((string)row[2])
                    .Split(' ', System.StringSplitOptions.RemoveEmptyEntries)
                    .Select(x => $"<implements name=\"{x}\"/>");
                return $"<class name=\"{name}\" {(parent == "" ? "" : $"parent=\"{parent}\"")} {(kinds.Contains("resolve-only") ? "gs:resolve-only=\"1\"" : "")} c:type=\"Ip{name}\" glib:type-name=\"Ip{name}\" glib:get-type=\"ip_{name.ToLowerInvariant()}_get_type\">{string.Concat(implements)}{member(name, kinds[0])}</class>";
            }
            var gir = XDocument.Parse(
                $"""
                <repository version="1.2" xmlns="http://www.gtk.org/introspection/core/1.0"
                            xmlns:c="http://www.gtk.org/introspection/c/1.0"
                            xmlns:glib="http://www.gtk.org/introspection/glib/1.0"
                            xmlns:gs="http://gisharp.org/introspection/gisharp/1.0">
                  <namespace name="Ip" version="1.0" shared-library="libip.so.0" c:identifier-prefixes="Ip" c:symbol-prefixes="ip">
                    {iface("Sized", size)}
                    {iface("Again", size)}
                    {iface("Fixed", $"<property name=\"size\" {type}")}
                    {iface("Once", size.Replace("writable", "construct-only=\"1\" writable"))}
                    {iface("Write", size.Replace("writable", "readable=\"0\" writable"))}
                    {iface(
                    "Named",
                    size.Replace("writable", "gs:managed-name=\"Extent\" writable")
                )}
                    {iface("Scaled", scale)}
                    {string.Concat(interfacePropertyCases.Select(@class))}
                  </namespace>
                </repository>
                """
            );
            gir.ApplyBuiltinFixup();
            var repository = new Repository(gir);
            TypeResolver.AddRepository(repository);
            // (twice, as Program)
            _ = repository.GetCompilationUnits().ToArray();
            var units = repository.GetCompilationUnits().ToArray();
            const string ns = "GISharp.Lib.Ip.";
            var reports = repository
                .GetInterfacePropertyClashes()
                .Select(x => x.Replace(ns, ""))
                .ToList();
            static string describe(PropertyDeclarationSyntax property)
            {
                var code = string.Concat(
                        Normalize(
                                Microsoft.CodeAnalysis.CSharp.SyntaxFactory.SingletonList<MemberDeclarationSyntax>(
                                    property
                                )
                            )
                            .Where(x => !char.IsWhiteSpace(x))
                    )
                    .Replace(",Construct=GISharp.Runtime.GPropertyConstruct.Only", "");
                static string of(string name, string setter) =>
                    $"///<inheritdoc/>[GISharp.Runtime.GPropertyAttribute(\"{name}\")]publicintSize{{get=>(int)GetProperty(\"{name}\")!;{setter}}}";
                return code == of("size", "set=>SetProperty(\"size\",value);") ? "yes"
                    : code == of("size", "") ? "get"
                    : code == of("scale", "set=>SetProperty(\"scale\",value);") ? "scale"
                    : code;
            }
            Assert.Multiple(() =>
            {
                foreach (var row in interfacePropertyCases)
                {
                    var (name, expected) = ((string)row[0], (string)row[4]);
                    var declaration = units
                        .SelectMany(x => x.Item2.DescendantNodes())
                        .OfType<ClassDeclarationSyntax>()
                        .SingleOrDefault(x => x.Identifier.Text == name);
                    var actual = declaration is null
                        ? expected is "fails" or "none"
                            ? expected
                            : "not generated"
                        : string.Join(
                            ", ",
                            reports
                                .Where(x => x.Contains($" is not a public property of {name}: "))
                                .Select(x =>
                                    x.Split('.')[0] + ": " + x.Split("it clashes with ")[1]
                                )
                                .Concat(
                                    declaration
                                        .Members.OfType<PropertyDeclarationSyntax>()
                                        // (not the class's own, whose docs
                                        // are in a file)
                                        .Where(x =>
                                            x.GetLeadingTrivia()
                                                .ToFullString()
                                                .Contains("inheritdoc")
                                        )
                                        .Select(describe)
                                )
                        );
                    Assert.That(actual, Is.EqualTo(expected), name);
                }
                Assert.That(
                    reports,
                    Has.Count.EqualTo(
                        interfacePropertyCases.Sum(x => ((string)x[4]).Split(": ").Length - 1)
                    )
                );
            });
        }

        [Test]
        public void TestObsoleteWarningsInGeneratedCode()
        {
            // (its own one, see CreateNamespace(), after the shared one, which
            // TypeResolver then keeps)
            _ = NewNamespace();
            var ns = CreateNamespace();
            var repository = (Repository)ns.ParentNode;
            foreach (var (_, unit) in repository.GetCompilationUnits())
            {
                // generated code wraps obsolete API, which is not using it
                Assert.That(
                    unit.ToFullString(),
                    Does.Contain("#pragma warning disable CS0612, CS0618")
                );
            }
        }

        [Test]
        public void TestCheckReturnOfConstructor()
        {
            var ns = NewNamespace();
            var canvas = ns.Classes.Single(x => x.GirName == "Canvas");
            static string strip(string s) => string.Concat(s.Where(x => !char.IsWhiteSpace(x)));
            var members = strip(Normalize(canvas.GetClassMembers()));
            // the check gets the unmanaged pointer as the handle (e.g. to throw
            // for NULL, which a constructor can't return)
            Assert.That(
                members,
                Does.Contain(
                    strip("static partial void CheckNewFromSpecReturn(System.IntPtr ret_);")
                )
            );
            Assert.That(
                members,
                Does.Contain(strip("CheckNewFromSpecReturn((System.IntPtr)ret_);"))
            );
        }

        [Test]
        public void TestOutStruct()
        {
            var ns = NewNamespace();
            var texture = ns.Classes.Single(x => x.GirName == "Texture");
            static string strip(string s) => string.Concat(s.Where(x => !char.IsWhiteSpace(x)));
            var members = strip(Normalize(texture.GetClassMembers()));
            Assert.That(
                members,
                Does.Contain(strip("public void GetOrigin(out GISharp.Lib.Gen.Point origin)"))
            );
            // the callee gets the caller's variable, which is not cleared
            // (only a GValue), since it can be the same variable as an in one
            var clear = members.IndexOf(
                strip("System.Runtime.CompilerServices.Unsafe.SkipInit(out origin);"),
                System.StringComparison.Ordinal
            );
            var call = members.IndexOf(
                strip("test_texture_get_origin(texture_, origin_);"),
                System.StringComparison.Ordinal
            );
            Assert.That(clear, Is.GreaterThan(0));
            Assert.That(call, Is.GreaterThan(clear));
            // (not one that the callee changes)
            Assert.That(
                members,
                Does.Contain(strip("public void Translate(ref GISharp.Lib.Gen.Point point)"))
            );
            Assert.That(members, Does.Not.Contain(strip("point = default;")));
        }

        [Test]
        public void TestNullableStructPointerReturn()
        {
            var ns = NewNamespace();
            var texture = ns.Classes.Single(x => x.GirName == "Texture");
            static string strip(string s) => string.Concat(s.Where(x => !char.IsWhiteSpace(x)));
            var members = strip(Normalize(texture.GetClassMembers()));
            // a copy, or null for NULL (a reference can't be null), which a Try
            // method gives
            Assert.That(
                members,
                Does.Contain(
                    strip(
                        "private GISharp.Lib.Gen.Point? FindAnchor(int index, GISharp.Lib.Gen.Texture? near = null)"
                    )
                )
            );
            Assert.That(
                members,
                Does.Contain(
                    strip("var ret = ret_ is null ? null : (GISharp.Lib.Gen.Point?)(*ret_);")
                )
            );
            Assert.That(
                members,
                Does.Contain(
                    strip(
                        "public bool TryFindAnchor(int index, out GISharp.Lib.Gen.Point result, GISharp.Lib.Gen.Texture? near = null) "
                            + "{ var ret_ = FindAnchor(index, near); result = ret_.GetValueOrDefault(); return ret_.HasValue; }"
                    )
                )
            );
            // the docs of the result say default for NULL, and the ones of a
            // parameter still say null
            Assert.That(
                members,
                Does.Contain(
                    strip(
                        "<param name=\"near\">/// a texture to look near, or <c>null</c>/// </param>"
                    )
                )
            );
            Assert.That(
                members,
                Does.Contain(
                    strip("<param name=\"result\">/// the anchor, or <c>default</c>/// </param>")
                )
            );
            // (a property, for a getter, which is a copy or null, since a
            // property can't be a Try method)
            Assert.That(
                members,
                Does.Contain(strip("public GISharp.Lib.Gen.Point? Anchor { get => GetAnchor(); }"))
            );
            Assert.That(members, Does.Not.Contain(strip("TryGetAnchor")));
            // (a reference, for one that can't be NULL)
            Assert.That(
                members,
                Does.Contain(strip("private ref readonly GISharp.Lib.Gen.Point GetCenter()"))
            );
            Assert.That(
                members,
                Does.Contain(
                    strip(
                        "public ref readonly GISharp.Lib.Gen.Point Center { get => ref GetCenter(); }"
                    )
                )
            );
        }

        // a class of one namespace whose parent is of another
        [Test]
        public void TestSubclassOfOtherNamespace()
        {
            _ = gobject.Value;
            static Namespace add(string xml)
            {
                var gir = XDocument.Parse(
                    $"""
                    <repository version="1.2" xmlns="http://www.gtk.org/introspection/core/1.0"
                                xmlns:c="http://www.gtk.org/introspection/c/1.0"
                                xmlns:glib="http://www.gtk.org/introspection/glib/1.0">
                    {xml}
                    </repository>
                    """
                );
                gir.ApplyBuiltinFixup();
                var repository = new Repository(gir);
                TypeResolver.AddRepository(repository);
                return repository.Namespace;
            }

            // (of its own class struct each, as GtkListBoxRow and AdwActionRow)
            static string activate(string prefix, string type) => $"""
                <virtual-method name="activate">
                  <return-value transfer-ownership="none"><type name="none" c:type="void"/></return-value>
                  <parameters>
                    <instance-parameter name="self" transfer-ownership="none"><type name="{type}" c:type="{prefix}{type}*"/></instance-parameter>
                  </parameters>
                </virtual-method>
                """;
            static string activateField(string prefix, string type) => $"""
                <field name="activate">
                  <callback name="activate">
                    <return-value transfer-ownership="none"><type name="none" c:type="void"/></return-value>
                    <parameters>
                      <parameter name="self" transfer-ownership="none"><type name="{type}" c:type="{prefix}{type}*"/></parameter>
                    </parameters>
                  </callback>
                </field>
                """;

            var parent = add(
                $"""
                <namespace name="Low" version="1.0" shared-library="liblow.so.0" c:identifier-prefixes="Low" c:symbol-prefixes="low">
                  <class name="Row" parent="GObject.Object" c:type="LowRow" glib:type-name="LowRow" glib:get-type="low_row_get_type" glib:type-struct="RowClass">
                    {activate("Low", "Row")}
                    <property name="label" writable="1" transfer-ownership="none">
                      <doc xml:space="preserve">The label of a #LowRow, see [class@Row] and [property@Low.Row:label].</doc>
                      <type name="utf8"/>
                    </property>
                  </class>
                  <record name="RowClass" c:type="LowRowClass" glib:is-gtype-struct-for="Row">
                    <field name="parent_class"><type name="GObject.ObjectClass" c:type="GObjectClass"/></field>
                    {activateField("Low", "Row")}
                  </record>
                </namespace>
                """
            );
            var ns = add(
                $"""
                <namespace name="High" version="1" shared-library="libhigh-1.so.0" c:identifier-prefixes="High" c:symbol-prefixes="high">
                  <class name="ActionRow" parent="Low.Row" c:type="HighActionRow" glib:type-name="HighActionRow" glib:get-type="high_action_row_get_type" glib:type-struct="ActionRowClass">
                    {activate("High", "ActionRow")}
                  </class>
                  <record name="ActionRowClass" c:type="HighActionRowClass" glib:is-gtype-struct-for="ActionRow">
                    <field name="parent_class"><type name="Low.RowClass" c:type="LowRowClass"/></field>
                    {activateField("High", "ActionRow")}
                  </record>
                </namespace>
                """
            );
            static string strip(string s) => string.Concat(s.Where(x => !char.IsWhiteSpace(x)));
            static string members(Namespace x) =>
                strip(Normalize(x.Classes.Single().GetClassMembers()));
            static string structMembers(Namespace x) =>
                strip(Normalize(x.Records.Single().GetGTypeStructClassMembers()));

            // the virtual method and the types of its class struct hide those
            // of the parent
            const string Method = "protected internal {0} virtual void DoActivate()";
            const string Delegate = "public {0} unsafe delegate void UnmanagedActivate(";
            const string Marshal = "public {0} static unsafe class ActivateMarshal";
            // the docs of the inherited property refer to the namespace of the
            // parent, in the code of the class
            const string Type = "The label of a <see cref=\"{0}Row\"/>, see <see cref=\"{0}Row\"/>";
            const string Property = "and <see cref=\"{0}Row.Label\"/>";
            static string format(string format, string arg) =>
                strip(string.Format(null, format, arg)).Replace("///", "");
            foreach (
                var (x, modifier, qualifier) in new[] { (parent, "", ""), (ns, "new", "Low.") }
            )
            {
                Assert.That(members(x), Does.Contain(format(Method, modifier)));
                Assert.That(structMembers(x), Does.Contain(format(Delegate, modifier)));
                Assert.That(structMembers(x), Does.Contain(format(Marshal, modifier)));
                var docs = members(x).Replace("///", "");
                Assert.That(docs, Does.Contain(format(Type, qualifier)));
                Assert.That(docs, Does.Contain(format(Property, qualifier)));
            }
        }
    }
}
