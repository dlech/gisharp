// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.ComponentModel;
using GISharp.Lib.GObject;
using GISharp.Runtime;
using NUnit.Framework;
using static System.Reflection.BindingFlags;
using Object = GISharp.Lib.GObject.Object;

namespace GISharp.Test.GObject
{
    public partial class ObjectPropertiesTests
    {
        static uint RefCount(Object obj) =>
            (uint)typeof(Object).GetProperty("RefCount", Instance | NonPublic)!.GetValue(obj)!;

        [Test]
        public void TestClassDefinedInCSharp()
        {
            using var obj = new TestObjectWithProperties(5);
            Assert.That(obj.Number, Is.EqualTo(5));
            // (GLib's object has this C# object, not another one)
            Assert.That(Object.GetInstance(obj.UnsafeHandle, Transfer.None), Is.SameAs(obj));
            Assert.That(RefCount(obj), Is.EqualTo(1));
            // field initializers, then (in g_object_new()) the construct
            // property and DoConstructed(), then the constructor body
            Assert.That(
                string.Join(", ", obj.Events),
                Is.EqualTo("field, set label x, constructed, body 5")
            );
            Assert.That(obj.Label, Is.EqualTo("x"));
        }

        [Test]
        public void TestGeneratedCode()
        {
            // (the class is partial: the source generator made its constructor
            // for a handle, and the code that GLib's set_property and
            // get_property call, not reflection)
            var set = typeof(TestObjectWithProperties).GetMethod(
                "TrySetGProperty",
                Instance | NonPublic,
                [typeof(string), typeof(Value).MakeByRefType()]
            );
            Assert.That(set!.DeclaringType, Is.EqualTo(typeof(TestObjectWithProperties)));
            Assert.That(
                typeof(TestObjectWithProperties).GetConstructor([typeof(IntPtr), typeof(Transfer)]),
                Is.Not.Null
            );
            // (a construct-only property: set by GLib at creation)
            using var obj = new TestObjectWithProperties(1);
            Assert.That(obj.GetProperty("label"), Is.EqualTo("x"));
        }

        [Test]
        public void TestClassDefinedInCSharpByReflection()
        {
            // (as above, of a class without the generated code)
            using var obj = new TestObjectWithPropertiesByReflection(5);
            Assert.That(
                string.Join(", ", obj.Events),
                Is.EqualTo("field, set label x, constructed, body 5")
            );
            Assert.That(obj.GetProperty("label"), Is.EqualTo("x"));
        }

        [Test]
        public void TestClassDefinedInCSharpMadeByGLib()
        {
            // (by g_object_new(), as by GtkBuilder: the constructor for a handle,
            // no constructor body, DoConstructed() once)
#pragma warning disable GI1302 // (on purpose: by g_object_new(), as GtkBuilder)
            using var obj = Object.CreateInstance<TestObjectWithProperties>("label", "y");
#pragma warning restore GI1302
            Assert.That(
                string.Join(", ", obj.Events),
                Is.EqualTo("field, set label y, constructed")
            );
            Assert.That(obj.Number, Is.Zero);
        }

        [Test]
        public void TestPropertyOfGType()
        {
            // (a GParamSpecGType: GType's own GType is a gpointer, of
            // which a GParamSpecPointer can't hold a GType)
            using var obj = new TestGTypeProperty();
            obj.SetProperty("Type", GType.Int);
            Assert.That(obj.Type, Is.EqualTo(GType.Int));
            Assert.That(obj.GetProperty("Type"), Is.EqualTo(GType.Int));
        }

        // (the messages of an exception and of its inner ones)
        static string Messages(Exception? e)
        {
            var messages = "";
            for (; e is not null; e = e.InnerException)
            {
                messages += e.Message + "\n";
            }
            return messages;
        }

        [Test]
        public void TestDefaultValueOfAnotherType()
        {
            // (an exception that names the property, not an
            // InvalidCastException, nor a critical of GLib's)
            var e = Assert.Catch(() => new WithDefaultValueOfAnotherType());
            Assert.That(
                Messages(e),
                Does.Contain(
                    "The [DefaultValue] of the property GISharp.Test.GObject.ObjectPropertiesTests+WithDefaultValueOfAnotherType.Number is a System.Int32, not a System.Int64"
                )
            );
        }

        [Test]
        public void TestDefaultValueOfOverride()
        {
            using var obj = new WithDefaultValueOfOverride();
            obj.SetProperty("Number", 2L);
            Assert.That(obj.Number, Is.EqualTo(2));
        }

        [Test]
        public void TestOverrideWithOwnName()
        {
            // (it registers: GLib overrides "value", which it gets and sets
            // by the override; no property "other")
            using var obj = new WithOverrideName();
            obj.SetProperty("value", 3);
            Assert.That(obj.Value, Is.EqualTo(3));
            Assert.That(obj.GetProperty("value"), Is.EqualTo(3));
            var objClass = (ObjectClass)TypeClass.Get(obj.GetGType());
            Assert.That(objClass.FindProperty("other"), Is.Null);
            Assert.That(
                objClass.FindProperty("value")!.Flags.HasFlag(ParamFlags.Construct),
                Is.False
            );
        }

        [Test]
        public void TestDefaultValueNotOfEnum()
        {
            var e = Assert.Catch(() => new WithDefaultValueNotOfEnum());
            Assert.That(
                Messages(e),
                Does.Contain(
                    "The default value of the property GISharp.Test.GObject.ObjectPropertiesTests+WithDefaultValueNotOfEnum.Value, 0, is not a value of the enum"
                )
            );
        }

        [Test]
        public void TestDefaultValueNotOfFlags()
        {
            var e = Assert.Catch(() => new WithDefaultValueNotOfFlags());
            Assert.That(
                Messages(e),
                Does.Contain(
                    "The default value of the property GISharp.Test.GObject.ObjectPropertiesTests+WithDefaultValueNotOfFlags.Value, 2, has bits that no value of the flags"
                )
            );
        }

        [Test]
        public void TestClassDefinedInCSharpInitiallyUnowned()
        {
            // (its floating reference is taken, as of a class from C)
            using var obj = new TestUnowned();
            Assert.That(obj.IsFloating, Is.False);
            Assert.That(RefCount(obj), Is.EqualTo(1));
        }

        [Test]
        public void TestCallbackThrows()
        {
            // (a construct-only setter that throws while GLib creates the
            // object: the exception, and the object and its C# object are
            // freed, not kept)
            Assert.That(() => new TestThrowing(), Throws.Exception);
            for (var i = 0; i < 3; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
            Assert.That(TestThrowing.Last!.IsAlive, Is.False);
        }

        [Test]
        public void TestCreateInstanceThrows()
        {
            // (its C# object can't be made: GLib gets no object back from its
            // constructor, and the exception is the one of its initializer)
            Assert.That(
                () => Object.CreateInstance<TestInitializerThrows>(),
                Throws
                    .Exception.With.Message.Contains("initializer")
                    .Or.InnerException.With.Message.Contains("initializer")
                    .Or.InnerException.InnerException.With.Message.Contains("initializer")
            );
        }

        [Test]
        public void TestClassWithoutGType()
        {
            Assert.That(() => new TestWithoutGType(), Throws.TypeOf<NotSupportedException>());
        }

        [Test]
        public void TestCreateInstanceOddParameters()
        {
            Assert.That(
                // (a property that exists, without its value)
#pragma warning disable GI1302 // (on purpose: a property without its value)
                () => Object.CreateInstance<Binding>("source"),
#pragma warning restore GI1302
                Throws.ArgumentException);
        }

        [Test]
        public void TestPropertyValuesWith()
        {
            // (a new instance each time, so copies don't share their values)
            var one = Object.PropertyValues.With(null, "a", 1);
            var two = Object.PropertyValues.With(one, "b", 2);
            Assert.That(two, Is.Not.SameAs(one));
            Assert.That(
                () => Object.PropertyValues.With(one, null!, 3),
                Throws.ArgumentNullException
            );
        }

        [Test]
        public void TestPropertyValuesWithValues()
        {
            var one = Object.PropertyValues.With(null, "a", 1);
            one = Object.PropertyValues.With(one, "b", 2);
            var more = Object.PropertyValues.With(null, "b", 3);
            more = Object.PropertyValues.With(more, "c", 4);
            // (b replaced, c added; one is not changed)
            var all = Object.PropertyValues.With(one, more);
            Assert.That(
                ValuesOf(all),
                Is.EqualTo(new (string, object?)[] { ("a", 1), ("b", 3), ("c", 4) })
            );
            Assert.That(ValuesOf(one), Is.EqualTo(new (string, object?)[] { ("a", 1), ("b", 2) }));
            Assert.That(
                ValuesOf(Object.PropertyValues.With(null, more)),
                Is.EqualTo(ValuesOf(more))
            );
        }

        static IReadOnlyList<(string Name, object? Value)> ValuesOf(Object.PropertyValues values) =>
            (IReadOnlyList<(string Name, object? Value)>)
                typeof(Object.PropertyValues)
                    .GetProperty("Values", Instance | NonPublic)!
                    .GetValue(values)!;

        [Test]
        public void TestPropertyDispatch()
        {
            // (as by the code of the source generator: GLib's set_property
            // and get_property of the class call it, a property that it
            // doesn't have is set by reflection)
            using var obj = new TestDispatch();
            obj.SetProperty("count", 3);
            Assert.That(obj.Count, Is.EqualTo(3));
            Assert.That(obj.GetProperty("count"), Is.EqualTo(3));
            obj.SetProperty("other", "x");
            Assert.That(obj.Other, Is.EqualTo("x"));
            Assert.That(obj.GetProperty("other"), Is.EqualTo("x"));
            Assert.That(
                string.Join(", ", obj.Events),
                Is.EqualTo("set count, get count, set other, get other")
            );
        }

        [Test]
        public void TestPropertyDispatchOfHidden()
        {
            // (a subclass without the code of the generator whose property
            // hides one of its parent, which has it: the subclass's, by
            // reflection, not the parent's, by its code)
            using var obj = new TestHideB();
            obj.SetProperty("count", 3);
            Assert.That(obj.Count, Is.EqualTo(3));
            Assert.That(((TestHideA)obj).Count, Is.Zero);
            Assert.That(obj.GetProperty("count"), Is.EqualTo(3));
        }

        [GType]
#pragma warning disable GI1001 // (not partial: the runtime's reflection path)
        class TestHideA : Object
#pragma warning restore GI1001
        {
            [GProperty("count")]
            public int Count { get; set; }

            public TestHideA()
                : base(PropertyValues.Empty) { }

            public TestHideA(IntPtr handle, Transfer ownership)
                : base(handle, ownership) { }

            protected override bool TrySetGProperty(string name, ref Value value)
            {
                switch (name)
                {
                    case "count":
                        Count = value.Get<int>();
                        return true;
                }
                return base.TrySetGProperty(name, ref value);
            }

            protected override bool TryGetGProperty(string name, ref Value value)
            {
                switch (name)
                {
                    case "count":
                        value.Set(Count);
                        return true;
                }
                return base.TryGetGProperty(name, ref value);
            }
        }

        [GType]
#pragma warning disable GI1001 // (not partial: the runtime's reflection path)
        sealed class TestHideB : TestHideA
#pragma warning restore GI1001
        {
            [GProperty("count")]
            public new int Count { get; set; }

            public TestHideB() { }

            public TestHideB(IntPtr handle, Transfer ownership)
                : base(handle, ownership) { }
        }

        [GType]
#pragma warning disable GI1001 // (not partial: the runtime's reflection path)
        sealed class TestDispatch : Object
#pragma warning restore GI1001
        {
            public List<string> Events { get; } = [];

            [GProperty("count")]
            public int Count { get; set; }

            [GProperty("other")]
            public string? Other { get; set; }

            public TestDispatch()
                : base(PropertyValues.Empty) { }

            public TestDispatch(IntPtr handle, Transfer ownership)
                : base(handle, ownership) { }

            protected override bool TrySetGProperty(string name, ref Value value)
            {
                Events.Add($"set {name}");
                switch (name)
                {
                    case "count":
                        Count = value.Get<int>();
                        return true;
                }
                return base.TrySetGProperty(name, ref value);
            }

            protected override bool TryGetGProperty(string name, ref Value value)
            {
                Events.Add($"get {name}");
                switch (name)
                {
                    case "count":
                        value.Set(Count);
                        return true;
                }
                return base.TryGetGProperty(name, ref value);
            }
        }

        [GType]
        sealed partial class TestObjectWithProperties : Object
        {
            public List<string> Events { get; } = ["field"];

            string? label;

            [GProperty("label", Construct = GPropertyConstruct.Only)]
            public string? Label
            {
                get => label;
                set
                {
                    label = value;
                    Events.Add($"set label {value}");
                }
            }

            public int Number { get; }

            public TestObjectWithProperties(int number)
                : this(new ConstructProperties { Label = "x" })
            {
                Number = number;
                Events.Add($"body {number}");
            }

            protected override void DoConstructed()
            {
                base.DoConstructed();
                Events.Add("constructed");
            }
        }

        [Test]
        public void TestUnderscoreName()
        {
            // (GLib's name has '-' for '_', by which it sets and gets it)
#pragma warning disable GI1302 // (on purpose: by GLib's name)
            using var obj = Object.CreateInstance<TestUnderscore>("my_prop", 3);
#pragma warning restore GI1302
            Assert.That(obj.MyProp, Is.EqualTo(3));
            obj.SetProperty("my-prop", 4);
            Assert.That(obj.GetProperty("my_prop"), Is.EqualTo(4));
            using var other = new TestUnderscore(
                new TestUnderscore.ConstructProperties { MyProp = 5 }
            );
            Assert.That(other.MyProp, Is.EqualTo(5));
        }

        [Test]
        public void TestUnderscoreNameByReflection()
        {
            using var obj = Object.CreateInstance<TestUnderscoreByReflection>("my_prop", 3);
            Assert.That(obj.MyProp, Is.EqualTo(3));
            obj.SetProperty("my-prop", 4);
            Assert.That(obj.GetProperty("my_prop"), Is.EqualTo(4));
        }

        [GType]
        sealed partial class TestUnderscore : Object
        {
            [GProperty("my_prop")]
            public int MyProp { get; set; }
        }

        // (not partial: by reflection)
        [GType]
#pragma warning disable GI1001 // (not partial: the runtime's reflection path)
        sealed class TestUnderscoreByReflection : Object
#pragma warning restore GI1001
        {
            [GProperty("my_prop")]
            public int MyProp { get; set; }

            public TestUnderscoreByReflection(IntPtr handle, Transfer ownership)
                : base(handle, ownership) { }
        }

        // (not partial: by reflection)
        [GType]
#pragma warning disable GI1001 // (not partial: the runtime's reflection path)
        sealed class TestObjectWithPropertiesByReflection : Object
#pragma warning restore GI1001
        {
            public List<string> Events { get; } = ["field"];

            string? label;

            [GProperty("label", Construct = GPropertyConstruct.Only)]
            public string? Label
            {
                get => label;
                set
                {
                    label = value;
                    Events.Add($"set label {value}");
                }
            }

            public TestObjectWithPropertiesByReflection(int number)
                : base(PropertyValues.With(null, "label", "x"))
            {
                Events.Add($"body {number}");
            }

            public TestObjectWithPropertiesByReflection(IntPtr handle, Transfer ownership)
                : base(handle, ownership) { }

            protected override void DoConstructed()
            {
                base.DoConstructed();
                Events.Add("constructed");
            }
        }

        [GType]
        sealed partial class TestUnowned : InitiallyUnowned { }

        [GType]
        sealed partial class TestThrowing : Object
        {
            public static WeakReference? Last;

            [GProperty("value", Construct = GPropertyConstruct.Only)]
            public string? Value
            {
                get => null;
                set
                {
                    Last = new WeakReference(this);
                    throw new InvalidOperationException("test");
                }
            }
        }

        [Test]
        public void TestParentConstructor()
        {
            // (a constructor of its own, with parameters, which chains to a
            // generated one, and sets a construct property)
            using var parent = new TestParentConstructorParent(2);
            Assert.That(parent.Ran, Is.True);
            Assert.That(parent.Mode, Is.EqualTo(2));
            // (the generated one without parameters of a subclass: an object
            // of the subclass's GType)
            using var obj = new TestParentConstructorChild();
            Assert.That(obj.GetGType(), Is.EqualTo(typeof(TestParentConstructorChild).ToGType()));
            Assert.That(obj.Ran, Is.False);
            Assert.That(obj.Mode, Is.EqualTo(0));
        }

        [GType]
        partial class TestParentConstructorParent : Object
        {
            [GProperty("mode", Construct = GPropertyConstruct.Only)]
            public int Mode { get; set; }

            public bool Ran { get; }

            public TestParentConstructorParent(int mode)
                : this(new ConstructProperties { Mode = mode })
            {
                Ran = true;
            }
        }

        [GType]
        sealed partial class TestParentConstructorChild : TestParentConstructorParent { }

        [GType]
        sealed partial class TestGTypeProperty : Object
        {
            [GProperty]
            public GType Type { get; set; }
        }

        // (on purpose: the runtime's exceptions of default values that GLib
        // doesn't take)
#pragma warning disable GI1214
        [GType]
        sealed partial class WithDefaultValueOfAnotherType : Object
        {
            [GProperty, DefaultValue(1)]
            public long Number { get; set; }
        }

        [GType]
        public enum TestEnumWithoutZero
        {
            One = 1,
        }

        [GType]
        sealed partial class WithDefaultValueNotOfEnum : Object
        {
            [GProperty]
            public TestEnumWithoutZero Value { get; set; } = TestEnumWithoutZero.One;
        }

        [GType, Flags]
        public enum TestFlagsOfOne
        {
            One = 1,
        }

        [GType]
        sealed partial class WithDefaultValueNotOfFlags : Object
        {
            [GProperty, DefaultValue((TestFlagsOfOne)2)]
            public TestFlagsOfOne Value { get; set; }
        }
#pragma warning restore GI1214

        [GType]
        partial class WithDefaultValueParent : Object
        {
            [GProperty]
            public virtual long Number { get; set; }
        }

        // (GLib overrides the property with the parent's ParamSpec: the
        // override's [DefaultValue] makes none)
#pragma warning disable GI1213 // (of no effect: what the test checks)
        [GType]
        sealed partial class WithDefaultValueOfOverride : WithDefaultValueParent
        {
            [DefaultValue(1)]
            public override long Number { get; set; }
        }

        [GType]
        partial class WithOverrideNameParent : Object
        {
            [GProperty("value")]
            public virtual int Value { get; set; }
        }

        // (GLib overrides the parent's "value", by its name, with its
        // ParamSpec: the override's own name and Construct have no effect)
        [GType]
        sealed partial class WithOverrideName : WithOverrideNameParent
        {
            [GProperty("other", Construct = GPropertyConstruct.Yes)]
            public override int Value { get; set; }
        }
#pragma warning restore GI1213

        [GType]
        sealed partial class TestInitializerThrows : Object
        {
            public int Value { get; } = Throw();

            static int Throw() => throw new InvalidOperationException("initializer");
        }

        // (which the analyzer reports too)
#pragma warning disable GI1101
        sealed class TestWithoutGType : Object
        {
            public TestWithoutGType()
                : base(PropertyValues.Empty) { }
        }
#pragma warning restore GI1101
    }
}
