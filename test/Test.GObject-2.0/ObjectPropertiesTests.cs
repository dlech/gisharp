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
            // (and again: GLib keeps the class, which lacks the property)
            var again = Assert.Catch(() => typeof(WithDefaultValueOfAnotherType).ToGType());
            Assert.That(Messages(again), Does.Contain("is a System.Int32, not a System.Int64"));
        }

        [Test]
        public void TestObjectOfFailedClass()
        {
            // (GLib creates no object of the class, by its GType, as
            // GtkBuilder does: its C# object, which GetGType() would map,
            // fails as the class)
            Assert.Catch(() => typeof(WithDefaultValueOfAnotherType2).ToGType());
            var gtype = GType.FromName(
                "GISharp-Test-GObject-ObjectPropertiesTests+WithDefaultValueOfAnotherType2"
            );
            Assert.That(gtype, Is.Not.EqualTo(GType.Invalid));
#pragma warning disable CS0618
            var e = Assert.Catch(() => new Object(gtype, []));
#pragma warning restore CS0618
            Assert.That(Messages(e), Does.Contain("is a System.Int32, not a System.Int64"));
        }

        [Test]
        public void TestPropertyOfFailedClass()
        {
            // (it fails by its own name, and that of the class that failed)
            for (var i = 0; i < 2; i++)
            {
                var e = Assert.Catch(() => typeof(WithPropertyOfFailedClass).ToGType());
                Assert.That(e!.Message, Does.Contain(nameof(WithPropertyOfFailedClass)));
                Assert.That(e.Message, Does.Contain(nameof(WithDefaultValueOfAnotherType)));
                Assert.That(Messages(e), Does.Contain("is a System.Int32, not a System.Int64"));
            }
        }

        [Test]
        public void TestSubclassOfFailedClass()
        {
            // (it fails, each time, by its own name and its parent's; a
            // class that uses it, by its name)
            for (var i = 0; i < 2; i++)
            {
                var e = Assert.Catch(() => typeof(SubclassOfFailedClass).ToGType());
                Assert.That(e!.Message, Does.Contain(nameof(SubclassOfFailedClass)));
                Assert.That(e.Message, Does.Contain(nameof(FailedParentClass)));
                Assert.That(Messages(e), Does.Contain("is a System.Int32, not a System.Int64"));
                var uses = Assert.Catch(() =>
                    typeof(WithPropertyOfSubclassOfFailedClass).ToGType()
                );
                Assert.That(
                    uses!.Message,
                    Does.Contain(nameof(WithPropertyOfSubclassOfFailedClass))
                );
                Assert.That(uses.Message, Does.Contain(nameof(SubclassOfFailedClass)));
            }
        }

        [Test]
        public void TestPropertyOfSubclass()
        {
            // (the parent's class init registers the subclass, for the
            // ParamSpec of its property, but initializes it after its own)
            var parent = typeof(ParentWithPropertyOfSubclass).ToGType();
            var subclass = typeof(SubclassAsPropertyType).ToGType();
            Assert.That(subclass.Parent, Is.EqualTo(parent));
            using var obj = new SubclassAsPropertyType();
            using var other = new SubclassAsPropertyType();
            obj.SetProperty(nameof(obj.Other), other);
            Assert.That(obj.Other, Is.SameAs(other));
        }

        [Test]
        public void TestPropertyOfSubclassFirst()
        {
            // (the subclass first: its parent's class init registers it,
            // before the subclass's registration would)
            var subclass = typeof(SubclassAsPropertyType2).ToGType();
            var parent = typeof(ParentWithPropertyOfSubclass2).ToGType();
            Assert.That(subclass.Parent, Is.EqualTo(parent));
            using var obj = new SubclassAsPropertyType2();
            using var other = new SubclassAsPropertyType2();
            obj.SetProperty(nameof(obj.Other), other);
            Assert.That(obj.Other, Is.SameAs(other));
        }

        [Test]
        public void TestPropertyOfFailedSubclass()
        {
            // (the subclass, initialized after its parent's class init, fails
            // by itself, each time, though it has a GType)
            Assert.That(
                typeof(ParentWithPropertyOfFailedSubclass).ToGType(),
                Is.Not.EqualTo(GType.Invalid)
            );
            for (var i = 0; i < 2; i++)
            {
                var e = Assert.Catch(() => typeof(FailedSubclassAsPropertyType).ToGType());
                Assert.That(Messages(e), Does.Contain("is a System.Int32, not a System.Int64"));
            }
        }

        [Test]
        public void TestPropertyOfSubclassFirstOfFailedParent()
        {
            // (the subclass first, which registers the parent before itself:
            // the parent's class init registers the subclass and fails, and
            // the subclass fails by its own name and the parent's, the first
            // time too)
            for (var i = 0; i < 2; i++)
            {
                var sub = Assert.Catch(() =>
                    typeof(SubclassOfFailedParentAsPropertyType2).ToGType()
                );
                Assert.That(
                    sub!.Message,
                    Does.Contain(nameof(SubclassOfFailedParentAsPropertyType2))
                );
                Assert.That(sub.Message, Does.Contain(nameof(FailedParentWithPropertyOfSubclass2)));
                Assert.That(Messages(sub), Does.Contain("is a System.Int32, not a System.Int64"));
            }
        }

        [Test]
        public void TestPropertyOfSubclassOfFailedParent()
        {
            // (the subclass, registered by the parent's class init, which
            // fails, fails by the parent's name)
            for (var i = 0; i < 2; i++)
            {
                var e = Assert.Catch(() => typeof(FailedParentWithPropertyOfSubclass).ToGType());
                Assert.That(Messages(e), Does.Contain("is a System.Int32, not a System.Int64"));
                var sub = Assert.Catch(() =>
                    typeof(SubclassOfFailedParentAsPropertyType).ToGType()
                );
                Assert.That(
                    sub!.Message,
                    Does.Contain(nameof(SubclassOfFailedParentAsPropertyType))
                );
                Assert.That(sub.Message, Does.Contain(nameof(FailedParentWithPropertyOfSubclass)));
            }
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
        public void TestDefaultValueNaN()
        {
            var e = Assert.Catch(() => new WithDefaultValueNaN());
            Assert.That(
                Messages(e),
                Does.Contain(
                    "The [DefaultValue] of the property GISharp.Test.GObject.ObjectPropertiesTests+WithDefaultValueNaN.Value is NaN"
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
            // (by the code of the source generator: GLib's set_property and
            // get_property of the class call it; a property that it can't
            // use, obsolete as an error, by an UnsafeAccessor of it)
            using var obj = new TestDispatch();
            obj.SetProperty("count", 3);
            Assert.That(obj.Count, Is.EqualTo(3));
            Assert.That(obj.GetProperty("count"), Is.EqualTo(3));
            obj.SetProperty("other", "x");
            Assert.That(obj.GetProperty("other"), Is.EqualTo("x"));
        }

        [Test]
        public void TestPropertyDispatchOfHidden()
        {
            // (a subclass whose property hides one of its parent: the
            // subclass's, not the parent's)
            using var obj = new TestHideB();
            obj.SetProperty("count", 3);
            Assert.That(obj.Count, Is.EqualTo(3));
            Assert.That(((TestHideA)obj).Count, Is.Zero);
            Assert.That(obj.GetProperty("count"), Is.EqualTo(3));
        }

        [GType]
        partial class TestHideA : Object
        {
            [GProperty("count")]
            public partial int Count { get; set; }
        }

        [GType]
        sealed partial class TestHideB : TestHideA
        {
            [GProperty("count")]
            public new partial int Count { get; set; }
        }

        [GType]
        sealed partial class TestDispatch : Object
        {
            [GProperty("count")]
            public partial int Count { get; set; }

            [GProperty("other")]
            [Obsolete("by an UnsafeAccessor", true)]
            public partial string? Other { get; set; }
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

        [GType]
        sealed partial class TestUnderscore : Object
        {
            [GProperty("my_prop")]
            public partial int MyProp { get; set; }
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
        public void TestInfiniteValues()
        {
            // (a ParamSpec of any value of the C# property, infinite ones and
            // NaN too, as default values (not NaN) and through GObject:
            // without a critical)
            var oclass = (ObjectClass)TypeClass.Get(typeof(TestInfiniteProperties).ToGType());
            var d = (ParamSpecDouble)oclass.FindProperty("Double");
            Assert.That(d.DefaultValue, Is.EqualTo(double.PositiveInfinity));
            Assert.That(d.Minimum, Is.EqualTo(double.NegativeInfinity));
            var f = (ParamSpecFloat)oclass.FindProperty("Float");
            Assert.That(f.DefaultValue, Is.EqualTo(float.NegativeInfinity));
            Assert.That(f.Maximum, Is.EqualTo(float.PositiveInfinity));
            using var obj = new TestInfiniteProperties();
            obj.SetProperty("Double", double.NegativeInfinity);
            obj.SetProperty("Float", float.PositiveInfinity);
            Assert.That(obj.Double, Is.EqualTo(double.NegativeInfinity));
            Assert.That(obj.Float, Is.EqualTo(float.PositiveInfinity));
            obj.SetProperty("Double", double.NaN);
            obj.SetProperty("Float", float.NaN);
            Assert.That(obj.Double, Is.NaN);
            Assert.That(obj.Float, Is.NaN);
            Assert.That(obj.GetProperty("Double"), Is.NaN);
        }

        [Test]
        public void TestCLongValues()
        {
            // (a ParamSpec of C's long, which is 64 bits on LP64, as CLong)
            var oclass = (ObjectClass)TypeClass.Get(typeof(TestCLongProperties).ToGType());
            var l = (ParamSpecLong)oclass.FindProperty("Long");
            var u = (ParamSpecULong)oclass.FindProperty("ULong");
            var windows = OperatingSystem.IsWindows();
            Assert.That(l.Minimum.Value, Is.EqualTo(windows ? int.MinValue : nint.MinValue));
            Assert.That(l.Maximum.Value, Is.EqualTo(windows ? int.MaxValue : nint.MaxValue));
            Assert.That(u.Minimum.Value, Is.EqualTo((nuint)0));
            Assert.That(u.Maximum.Value, Is.EqualTo(windows ? uint.MaxValue : nuint.MaxValue));
            // (any value of the C# property, through GObject)
            using var obj = new TestCLongProperties();
            obj.SetProperty("Long", new System.Runtime.InteropServices.CLong(l.Minimum.Value));
            obj.SetProperty("ULong", new System.Runtime.InteropServices.CULong(u.Maximum.Value));
            Assert.That(obj.Long.Value, Is.EqualTo(l.Minimum.Value));
            Assert.That(obj.ULong.Value, Is.EqualTo(u.Maximum.Value));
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
        sealed partial class TestInfiniteProperties : Object
        {
            [GProperty, DefaultValue(double.PositiveInfinity)]
            public partial double Double { get; set; }

            [GProperty, DefaultValue(float.NegativeInfinity)]
            public partial float Float { get; set; }
        }

        [GType]
        sealed partial class TestCLongProperties : Object
        {
            [GProperty]
            public partial System.Runtime.InteropServices.CLong Long { get; set; }

            [GProperty]
            public partial System.Runtime.InteropServices.CULong ULong { get; set; }
        }

        [GType]
        sealed partial class TestGTypeProperty : Object
        {
            [GProperty]
            public partial GType Type { get; set; }
        }

        // (on purpose: the runtime's exceptions of default values that GLib
        // doesn't take)
#pragma warning disable GI1214
        [GType]
        sealed partial class WithDefaultValueOfAnotherType : Object
        {
            [GProperty, DefaultValue(1)]
            public partial long Number { get; set; }
        }

        [GType]
        partial class FailedParentClass : Object
        {
            [GProperty, DefaultValue(1)]
            public partial long Number { get; set; }
        }

        [GType]
        sealed partial class SubclassOfFailedClass : FailedParentClass { }

        [GType]
        sealed partial class WithPropertyOfSubclassOfFailedClass : Object
        {
            [GProperty]
            public partial SubclassOfFailedClass? Other { get; set; }
        }

        [GType]
        sealed partial class WithPropertyOfFailedClass : Object
        {
            [GProperty]
            public partial WithDefaultValueOfAnotherType? Other { get; set; }
        }

        [GType]
        sealed partial class WithDefaultValueOfAnotherType2 : Object
        {
            [GProperty, DefaultValue(1)]
            public partial long Number { get; set; }
        }

        [GType]
        public enum TestEnumWithoutZero
        {
            One = 1,
        }

        [GType]
        sealed partial class WithDefaultValueNotOfEnum : Object
        {
            // (an initializer, not [DefaultValue], as the test is of its
            // ParamSpec's default)
#pragma warning disable GI1220
            [GProperty]
            public TestEnumWithoutZero Value { get; set; } = TestEnumWithoutZero.One;
#pragma warning restore GI1220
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
            public partial TestFlagsOfOne Value { get; set; }
        }

        [GType]
        sealed partial class WithDefaultValueNaN : Object
        {
            [GProperty, DefaultValue(double.NaN)]
            public partial double Value { get; set; }
        }

        [GType]
        partial class ParentWithPropertyOfFailedSubclass : Object
        {
            [GProperty]
            public partial FailedSubclassAsPropertyType? Other { get; set; }
        }

        [GType]
        sealed partial class FailedSubclassAsPropertyType : ParentWithPropertyOfFailedSubclass
        {
            [GProperty, DefaultValue(1)]
            public partial long Number { get; set; }
        }

        [GType]
        partial class FailedParentWithPropertyOfSubclass : Object
        {
            // (first: the subclass is registered before the class init fails)
            [GProperty]
            public partial SubclassOfFailedParentAsPropertyType? Other { get; set; }

            [GProperty, DefaultValue(1)]
            public partial long Number { get; set; }
        }

        [GType]
        sealed partial class SubclassOfFailedParentAsPropertyType
            : FailedParentWithPropertyOfSubclass { }

        [GType]
        partial class FailedParentWithPropertyOfSubclass2 : Object
        {
            // (first: the subclass is registered before the class init fails)
            [GProperty]
            public partial SubclassOfFailedParentAsPropertyType2? Other { get; set; }

            [GProperty, DefaultValue(1)]
            public partial long Number { get; set; }
        }

        [GType]
        sealed partial class SubclassOfFailedParentAsPropertyType2
            : FailedParentWithPropertyOfSubclass2 { }
#pragma warning restore GI1214

        [GType]
        partial class ParentWithPropertyOfSubclass : Object
        {
            [GProperty]
            public partial SubclassAsPropertyType? Other { get; set; }
        }

        [GType]
        sealed partial class SubclassAsPropertyType : ParentWithPropertyOfSubclass { }

        [GType]
        partial class ParentWithPropertyOfSubclass2 : Object
        {
            [GProperty]
            public partial SubclassAsPropertyType2? Other { get; set; }
        }

        [GType]
        sealed partial class SubclassAsPropertyType2 : ParentWithPropertyOfSubclass2 { }

        [GType]
        partial class WithDefaultValueParent : Object
        {
            [GProperty]
            public virtual partial long Number { get; set; }
        }

        // (GLib overrides the property with the parent's ParamSpec: the
        // override's [DefaultValue] makes none)
#pragma warning disable GI1213 // (of no effect: what the test checks)
        [GType]
        sealed partial class WithDefaultValueOfOverride : WithDefaultValueParent
        {
            [DefaultValue(1)]
            public override partial long Number { get; set; }
        }

        [GType]
        partial class WithOverrideNameParent : Object
        {
            [GProperty("value")]
            public virtual partial int Value { get; set; }
        }

        // (GLib overrides the parent's "value", by its name, with its
        // ParamSpec: the override's own name and Construct have no effect)
        [GType]
        sealed partial class WithOverrideName : WithOverrideNameParent
        {
            [GProperty("other", Construct = GPropertyConstruct.Yes)]
            public override partial int Value { get; set; }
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
