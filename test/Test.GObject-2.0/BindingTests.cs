// SPDX-License-Identifier: MIT
// Copyright (c) 2016-2020 David Lechner <david@lechnology.com>

using System;
using System.ComponentModel;
using GISharp.Lib.GObject;
using GISharp.Runtime;
using NUnit.Framework;
using Object = GISharp.Lib.GObject.Object;

// (by GLib's names, with '_', which the check of required properties takes)
#pragma warning disable GI1302

namespace GISharp.Test.GObject
{
    public class BindingTests
    {
        [Test]
        public void TestNewWithoutProperties()
        {
            // (GLib aborts the process of a binding without them: an
            // exception instead, which names them)
            var ex = Assert.Throws<ArgumentException>(() => new Binding(new() { }));
            Assert.That(
                ex!.Message,
                Does.StartWith(
                    "A 'GBinding' can't be created without 'source' (Source), 'target' (Target), 'source-property' (SourceProperty), 'target-property' (TargetProperty) (the library would abort or crash the process)"
                )
            );
            using var obj1 = TestObject.New();
            // (a null value is none)
            ex = Assert.Throws<ArgumentException>(() =>
                new Binding(
                    new()
                    {
                        Source = obj1,
                        Target = null,
                        SourceProperty = "int-value",
                        TargetProperty = "int-value",
                    }
                )
            );
            Assert.That(ex!.Message, Does.Contain("without 'target' (Target) (the library"));
            // (of a property given twice, the first, which GLib takes)
            ex = Assert.Throws<ArgumentException>(() =>
                Object.CreateInstance<Binding>(
                    "source",
                    obj1,
                    "target",
                    obj1,
                    "source-property",
                    "nope",
                    "target-property",
                    "int-value",
                    "source_property",
                    "int-value"
                )
            );
            Assert.That(ex!.Message, Does.Contain("'source-property' (SourceProperty) 'nope'"));
            ex = Assert.Throws<ArgumentException>(() =>
                Object.CreateInstance<Binding>(
                    "target",
                    null!,
                    "source",
                    obj1,
                    "target",
                    obj1,
                    "source-property",
                    "int-value",
                    "target-property",
                    "int-value"
                )
            );
            Assert.That(ex!.Message, Does.Contain("without 'target' (Target) (the library"));
            // (an empty one is none)
            ex = Assert.Throws<ArgumentException>(() =>
                new Binding(
                    new()
                    {
                        Source = obj1,
                        Target = obj1,
                        SourceProperty = "",
                        TargetProperty = "int-value",
                    }
                )
            );
            Assert.That(
                ex!.Message,
                Does.Contain("without 'source-property' (SourceProperty) (the library")
            );
            // (of a property that the object doesn't have)
            ex = Assert.Throws<ArgumentException>(() =>
                new Binding(
                    new()
                    {
                        Source = obj1,
                        Target = obj1,
                        SourceProperty = "int-value",
                        TargetProperty = "nope",
                    }
                )
            );
            Assert.That(
                ex!.Message,
                Does.StartWith(
                    "A 'GBinding' can't be created with 'target-property' (TargetProperty) 'nope': its target"
                )
            );
            // (with them, it is created)
            using var obj2 = TestObject.New();
            using var binding = new Binding(
                new()
                {
                    Source = obj1,
                    Target = obj2,
                    SourceProperty = "int-value",
                    TargetProperty = "int-value",
                    Flags = BindingFlags.SyncCreate,
                }
            );
            obj1.IntValue = 3;
            Assert.That(obj2.IntValue, Is.EqualTo(3));
            using var obj3 = TestObject.New();
            using var byGLibNames = Object.CreateInstance<Binding>(
                "source",
                obj1,
                "target",
                obj3,
                "source_property",
                "int-value",
                "target_property",
                "int-value",
                "flags",
                BindingFlags.SyncCreate
            );
            obj1.IntValue = 4;
            Assert.That(obj3.IntValue, Is.EqualTo(4));
        }

        // (the check is of the values in OwnedValues, which GLib gets)
        [Test]
        public void TestNewOfOwnedValues()
        {
            using var obj1 = TestObject.New();
            using var obj2 = TestObject.New();
            using var source = new OwnedValue(obj1.GetGType(), obj1);
            using var property = new OwnedValue(GType.String, "int-value");
            using var nope = new OwnedValue(GType.String, "nope");
            using var none = new OwnedValue(GType.String, null);
            Binding create(OwnedValue sourceProperty) =>
                Object.CreateInstance<Binding>(
                    "source",
                    source,
                    "target",
                    obj2,
                    "source-property",
                    sourceProperty,
                    "target-property",
                    property
                );
            using var binding = create(property);
            obj1.IntValue = 5;
            Assert.That(obj2.IntValue, Is.EqualTo(5));
            var ex = Assert.Throws<ArgumentException>(() => create(nope));
            Assert.That(ex!.Message, Does.Contain("'source-property' (SourceProperty) 'nope'"));
            ex = Assert.Throws<ArgumentException>(() => create(none));
            Assert.That(ex!.Message, Does.Contain("without 'source-property' (SourceProperty)"));
        }

        [Test]
        public void TestBindProperty()
        {
            using var obj1 = TestObject.New();
            using var obj2 = TestObject.New();
            using var binding = obj1.BindProperty(
                "int-value",
                obj2,
                "int-value",
                BindingFlags.Default
            );
            Assume.That(obj1.IntValue, Is.EqualTo(0));
            Assume.That(obj2.IntValue, Is.EqualTo(0));

            // test that binding is in effect
            obj1.IntValue = 1;
            Assert.That(obj2.IntValue, Is.EqualTo(1));

            // test that binding is no longer effect
            binding.Unbind();
            obj1.IntValue = 2;
            Assert.That(obj2.IntValue, Is.EqualTo(1));
        }

        // (GLib would only log a critical)
        [Test]
        public void TestBindPropertyOfNoSuchProperty()
        {
            using var obj1 = TestObject.New();
            using var obj2 = TestObject.New();
            var ex = Assert.Throws<ArgumentException>(() =>
                obj1.BindProperty(
                    nameof(TestObject.IntValue),
                    obj2,
                    "int-value",
                    BindingFlags.Default
                )
            );
            Assert.That(ex!.ParamName, Is.EqualTo("sourceProperty"));
            Assert.That(
                ex.Message,
                Does.StartWith(
                    "No such property \"IntValue\": the GObject name of the property is \"int-value\""
                )
            );
            ex = Assert.Throws<ArgumentException>(() =>
                obj1.BindProperty("int-value", obj2, "nope", BindingFlags.Default, Plus5, null)
            );
            Assert.That(ex!.ParamName, Is.EqualTo("targetProperty"));
            Assert.That(ex.Message, Does.StartWith("No such property \"nope\" ("));
            // (which Notify() takes)
            var name = $"{obj1.GetGType().Name}::int-value";
            obj1.Notify(name);
            ex = Assert.Throws<ArgumentException>(() =>
                obj1.BindProperty(name, obj2, "int-value", BindingFlags.Default)
            );
            Assert.That(ex!.ParamName, Is.EqualTo("sourceProperty"));
        }

        [System.Runtime.CompilerServices.MethodImpl(
            System.Runtime.CompilerServices.MethodImplOptions.NoInlining
        )]
        static WeakReference BindAndUnbind(TestObject obj1, TestObject obj2)
        {
            var binding = obj1.BindProperty("int-value", obj2, "int-value", BindingFlags.Default);
            // (which GLib frees with the GBinding)
            var ofHandler = new object();
            binding.NotifySignal += (_, _) => GC.KeepAlive(ofHandler);
            binding.Unbind();
            Assert.Throws<ObjectDisposedException>(binding.Unbind);
            return new(ofHandler);
        }

        static Binding NewBinding(TestObject obj1, TestObject obj2) =>
            new(
                new()
                {
                    Source = obj1,
                    SourceProperty = "int-value",
                    Target = obj2,
                    TargetProperty = "int-value",
                }
            );

        [System.Runtime.CompilerServices.MethodImpl(
            System.Runtime.CompilerServices.MethodImplOptions.NoInlining
        )]
        static WeakReference NewAndUnbind(TestObject obj1, TestObject obj2)
        {
            var binding = NewBinding(obj1, obj2);
            var ofHandler = new object();
            binding.NotifySignal += (_, _) => GC.KeepAlive(ofHandler);
            obj1.IntValue = 3;
            Assert.That(obj2.IntValue, Is.EqualTo(3));
            binding.Unbind();
            obj1.IntValue = 4;
            Assert.That(obj2.IntValue, Is.EqualTo(3));
            return new(ofHandler);
        }

        // (as one of BindProperty(): the reference that it is created with is
        // the binding's own)
        [Test]
        public void TestUnbindOfNew()
        {
            using var obj1 = TestObject.New();
            using var obj2 = TestObject.New();
            var ofHandler = NewAndUnbind(obj1, obj2);
            for (var i = 0; i < 5 && ofHandler.IsAlive; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
            Assert.That(ofHandler.IsAlive, Is.False);
        }

        [Test]
        public void TestNewOfDisposedSource()
        {
            using var obj2 = TestObject.New();
            var obj1 = TestObject.New();
            using var binding = NewBinding(obj1, obj2);
            obj1.Dispose();
            Assert.That(binding.TargetProperty.ToString(), Is.EqualTo("int-value"));
            binding.Unbind();
        }

        [System.Runtime.CompilerServices.MethodImpl(
            System.Runtime.CompilerServices.MethodImplOptions.NoInlining
        )]
        static WeakReference NewAndDrop(TestObject obj1, TestObject obj2) =>
            new(NewBinding(obj1, obj2));

        // (it lasts as long as its source and target)
        [Test]
        public void TestNewWithoutReference()
        {
            using var obj1 = TestObject.New();
            using var obj2 = TestObject.New();
            NewAndDrop(obj1, obj2);
            for (var i = 0; i < 5; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
            obj1.IntValue = 5;
            Assert.That(obj2.IntValue, Is.EqualTo(5));
        }

        [Test]
        public void TestUnbindFreesBinding()
        {
            using var obj1 = TestObject.New();
            using var obj2 = TestObject.New();
            var ofHandler = BindAndUnbind(obj1, obj2);
            for (var i = 0; i < 5 && ofHandler.IsAlive; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
            Assert.That(ofHandler.IsAlive, Is.False);
        }

        static bool Plus5(Binding binding, in Value fromValue, ref Value toValue)
        {
            toValue.Set((int)fromValue + 5);
            return true;
        }

        [Test]
        public void TestBindPropertyFull()
        {
            using var obj1 = TestObject.New();
            using var obj2 = TestObject.New();
            using var binding = obj1.BindProperty(
                "int-value",
                obj2,
                "int-value",
                BindingFlags.Default,
                Plus5,
                null
            );
            Assume.That(obj1.IntValue, Is.EqualTo(0));
            Assume.That(obj2.IntValue, Is.EqualTo(0));

            // test that binding is in effect
            obj1.IntValue = 1;
            Assert.That(obj2.IntValue, Is.EqualTo(6));

            // test that binding is no longer effect
            binding.Unbind();
            obj1.IntValue = 2;
            Assert.That(obj2.IntValue, Is.EqualTo(6));
        }
    }

    [GType]
    sealed partial class TestObject : Object
    {
        int _IntValue;

        [GProperty]
        public int IntValue
        {
            get { return _IntValue; }
            set
            {
                _IntValue = value;
                Notify("int-value");
            }
        }

        public static TestObject New()
        {
            return CreateInstance<TestObject>();
        }
    }
}
