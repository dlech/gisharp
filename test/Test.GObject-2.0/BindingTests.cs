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

        const BindingFlags Both = BindingFlags.Bidirectional;

        // (GLib would only log a critical, and give no binding)
        [TestCase("both", "read", BindingFlags.Default, "targetProperty: isn't writable")]
        [TestCase("both", "construct", BindingFlags.Default, "targetProperty: can only be set")]
        [TestCase("write", "both", BindingFlags.Default, "sourceProperty: isn't readable")]
        [TestCase("both", "write", Both, "targetProperty: isn't readable")]
        [TestCase("read", "both", Both, "sourceProperty: isn't writable")]
        [TestCase("construct", "both", Both, "sourceProperty: can only be set")]
        [TestCase("both", "both", BindingFlags.Default, null)]
        [TestCase("both", "both", Both, null)]
        [TestCase("both", "write", BindingFlags.Default, null)]
        [TestCase("read", "both", BindingFlags.Default, null)]
        [TestCase("construct", "both", BindingFlags.Default, null)]
        public void TestBindPropertyFlags(
            string source,
            string target,
            BindingFlags flags,
            string? expected
        )
        {
            using var obj1 = new BindingFlagsObject();
            using var obj2 = new BindingFlagsObject();
            using var transform = new Closure((Func<object?[], object?>)(_ => true));
            foreach (
                var bind in new Func<Binding>[]
                {
                    () => obj1.BindProperty(source, obj2, target, flags),
                    () => obj1.BindProperty(source, obj2, target, flags, Plus5, null),
                    () => obj1.BindProperty(source, obj2, target, flags, transform, transform),
                }
            )
            {
                if (expected is null)
                {
                    bind().Unbind();
                    continue;
                }
                var ex = Assert.Throws<ArgumentException>(() => bind());
                Assert.That(
                    ex!.ParamName + ": " + ex.Message.Split("\" ")[1],
                    Does.StartWith(expected)
                );
            }
        }

        [Test]
        public void TestBindPropertyToItself()
        {
            using var obj = new BindingFlagsObject();
            var ex = Assert.Throws<ArgumentException>(() =>
                obj.BindProperty("both", obj, "both", BindingFlags.Default)
            );
            Assert.That(ex!.ParamName, Is.EqualTo("targetProperty"));
            Assert.That(
                ex.Message,
                Does.StartWith("The property \"both\" can't be bound to itself")
            );
            // (another one of the same object can)
            using var binding = obj.BindProperty("both", obj, "other", BindingFlags.Default);
            obj.Both = 3;
            Assert.That(obj.Other, Is.EqualTo(3));
        }

        [Test]
        public void TestBindPropertyInvertBoolean()
        {
            using var obj1 = new BindingFlagsObject { Flag = true };
            using var obj2 = new BindingFlagsObject { OtherFlag = true };
            const BindingFlags flags = BindingFlags.InvertBoolean | BindingFlags.SyncCreate;
            using var binding = obj1.BindProperty("flag", obj2, "other-flag", flags);
            Assert.That(obj2.OtherFlag, Is.False);
            var ex = Assert.Throws<ArgumentException>(() =>
                obj1.BindProperty("both", obj2, "flag", flags)
            );
            Assert.That(ex!.ParamName, Is.EqualTo("sourceProperty"));
            Assert.That(ex.Message, Does.StartWith("The property \"both\" isn't a bool"));
            ex = Assert.Throws<ArgumentException>(() =>
                obj1.BindProperty("flag", obj2, "both", flags)
            );
            Assert.That(ex!.ParamName, Is.EqualTo("targetProperty"));
            // (GLib ignores the flag with a transform function)
            using var other = obj1.BindProperty("both", obj2, "both", flags, Plus5, null);
            Assert.That(obj2.Both, Is.EqualTo(5));
        }

        // (GLib has freed the GBinding, which crashed the process)
        [Test]
        public void TestBindPropertyEndedByCallback(
            [Values(0, 1, 2)] int overload,
            [Values("source", "target", "run-dispose", "unbind")] string end,
            [Values] bool throws
        )
        {
            Assume.That(end != "unbind" || overload != 0);
            var obj1 = new BindingFlagsObject { Both = 1 };
            var obj2 = new BindingFlagsObject();
            Binding? inTransform = null;
            using var closure = new Closure(
                (Func<object?[], object?>)(
                    args =>
                    {
                        inTransform = (Binding)args[0]!;
                        return true;
                    }
                )
            );
            obj2.OnSetCalled = () =>
            {
                switch (end)
                {
                    case "source":
                        obj1.Dispose();
                        break;
                    case "target":
                        obj2.Dispose();
                        break;
                    case "run-dispose":
                        obj2.RunDispose();
                        break;
                    default:
                        inTransform!.Unbind();
                        break;
                }
                if (throws)
                {
                    throw new TimeoutException();
                }
            };
            Binding bind() =>
                overload switch
                {
                    0 => obj1.BindProperty("both", obj2, "calls", BindingFlags.SyncCreate),
                    1 => obj1.BindProperty(
                        "both",
                        obj2,
                        "calls",
                        BindingFlags.SyncCreate,
                        (Binding binding, in Value from, ref Value to) =>
                        {
                            inTransform = binding;
                            return true;
                        },
                        null
                    ),
                    _ => obj1.BindProperty(
                        "both",
                        obj2,
                        "calls",
                        BindingFlags.SyncCreate,
                        closure,
                        closure
                    ),
                };
            if (throws)
            {
                var ex = Assert.Throws<UnhandledException>(() => bind());
                Assert.That(ex!.InnerException, Is.TypeOf<TimeoutException>());
            }
            else if (overload == 0)
            {
                Assert.Throws<InvalidOperationException>(() => bind());
            }
            else
            {
                // (ended, but its C# object, which the transform got, isn't
                // freed)
                Assert.That(bind(), Is.SameAs(inTransform));
            }
            obj1.Dispose();
            obj2.Dispose();
        }

        // (which releases the C# object only: the binding lasts)
        [Test]
        public void TestBindPropertyWhoseTransformDisposesBinding(
            [Values(1, 2)] int overload,
            [Values] bool throws
        )
        {
            using var obj1 = new BindingFlagsObject { Both = 1 };
            using var obj2 = new BindingFlagsObject();
            using var closure = new Closure(
                (Func<object?[], object?>)(
                    args =>
                    {
                        ((Binding)args[0]!).Dispose();
                        return !throws ? true : throw new TimeoutException();
                    }
                )
            );
            const BindingFlags flags = BindingFlags.SyncCreate;
            Binding bind() =>
                overload == 2
                    ? obj1.BindProperty("both", obj2, "write", flags, closure, closure)
                    : obj1.BindProperty(
                        "both",
                        obj2,
                        "write",
                        flags,
                        (Binding binding, in Value from, ref Value to) =>
                        {
                            binding.Dispose();
                            return !throws ? true : throw new TimeoutException();
                        },
                        null
                    );
            obj2.Sets = -1;
            if (throws)
            {
                var ex = Assert.Throws<UnhandledException>(() => bind());
                Assert.That(ex!.InnerException, Is.TypeOf<TimeoutException>());
            }
            else
            {
                var binding = bind();
                Assert.That(obj2.Sets, Is.Zero);
                binding.Unbind();
            }
            obj2.Sets = -1;
            obj1.Both = 2;
            Assert.That(obj2.Sets, Is.EqualTo(-1));
        }

        [Test]
        public void TestBindPropertyOfDisposedClosure()
        {
            using var obj1 = new BindingFlagsObject();
            using var obj2 = new BindingFlagsObject();
            var calls = 0;
            var closure = new Closure((Func<object?[], object?>)(_ => ++calls > 0));
            var binding = obj1.BindProperty(
                "both",
                obj2,
                "other",
                BindingFlags.Bidirectional,
                closure,
                closure
            );
            closure.Dispose();
            obj1.Both = 1;
            obj2.Other = 1;
            Assert.That(calls, Is.EqualTo(2));
            binding.Unbind();
            obj1.Both = 2;
            Assert.That(calls, Is.EqualTo(2));
        }

        [Test]
        public unsafe void TestBindPropertyOfClosureDisposedBefore([Values] bool first)
        {
            using var obj1 = new BindingFlagsObject();
            using var obj2 = new BindingFlagsObject();
            using var closure = new Closure((Func<object?[], object?>)(_ => true));
            var disposed = new Closure((Func<object?[], object?>)(_ => true));
            disposed.Dispose();
            var refCount = ((uint*)closure.UnsafeHandle)[0] & 0x7fff;
            Assert.Throws<ObjectDisposedException>(() =>
                obj1.BindProperty(
                    "both",
                    obj2,
                    "both",
                    BindingFlags.Default,
                    first ? disposed : closure,
                    first ? closure : disposed
                )
            );
            // (the other one isn't leaked)
            Assert.That(((uint*)closure.UnsafeHandle)[0] & 0x7fff, Is.EqualTo(refCount));
        }

        [System.Runtime.InteropServices.DllImport("gobject-2.0")]
        static extern unsafe IntPtr g_cclosure_new(
            delegate* unmanaged[Cdecl]<IntPtr, Value*, Value*, IntPtr, int> callback,
            IntPtr userData,
            IntPtr destroyData
        );

        [System.Runtime.InteropServices.UnmanagedCallersOnly(
            CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) }
        )]
        static unsafe int Plus10(IntPtr binding, Value* from, Value* to, IntPtr userData)
        {
            to->Set((int)from->Get()! + 10);
            return 1;
        }

        // (without a marshaller, which GLib adds)
        [Test]
        public unsafe void TestBindPropertyOfNativeClosure()
        {
            using var obj1 = new BindingFlagsObject { Both = 1 };
            using var obj2 = new BindingFlagsObject();
            using var closure = new Closure(
                g_cclosure_new(&Plus10, IntPtr.Zero, IntPtr.Zero),
                Transfer.None
            );
            var refCount = ((uint*)closure.UnsafeHandle)[0] & 0x7fff;
            var binding = obj1.BindProperty(
                "both",
                obj2,
                "both",
                BindingFlags.SyncCreate,
                closure,
                closure
            );
            Assert.That(obj2.Both, Is.EqualTo(11));
            obj1.Both = 2;
            Assert.That(obj2.Both, Is.EqualTo(12));
            binding.Unbind();
            Assert.That(((uint*)closure.UnsafeHandle)[0] & 0x7fff, Is.EqualTo(refCount));
        }

        [Test]
        public void TestBindPropertyOfClosures()
        {
            using var obj1 = new BindingFlagsObject { Both = 1 };
            using var obj2 = new BindingFlagsObject { Both = 2 };
            var calls = new System.Collections.Generic.List<string>();
            var result = true;
            Closure closure(string name) =>
                new(
                    (Func<object?[], object?>)(
                        args =>
                        {
                            calls.Add(
                                $"{name} {args.Length} {((Binding)args[0]!).SourceProperty} {args[1]?.GetType().Name}"
                            );
                            return result;
                        }
                    )
                );
            using var to = closure("to");
            using var from = closure("from");
            using var binding = obj1.BindProperty(
                "both",
                obj2,
                "other",
                BindingFlags.Bidirectional,
                to,
                from
            );
            obj1.Both = 3;
            obj2.Other = 4;
            Assert.That(calls, Is.EqualTo(new[] { "to 3 both Value", "from 3 both Value" }));
            // (which left the value as it was: the default)
            Assert.That(obj1.Both, Is.Zero);
            obj1.Both = 5;
            obj2.Other = 6;
            result = false;
            obj1.Both = 7;
            Assert.That(obj2.Other, Is.EqualTo(6));
        }

        // (the caller doesn't get the binding, so there must be none)
        [Test]
        public void TestBindPropertyOfThrowingSetter([Values(0, 1, 2)] int overload)
        {
            using var obj1 = new BindingFlagsObject { Both = 1 };
            using var obj2 = new BindingFlagsObject();
            using var transform = new Closure(
                (Func<object?[], object?>)(_ => throw new TimeoutException())
            );
            var ex = Assert.Throws<UnhandledException>(() =>
            {
                _ = overload switch
                {
                    0 => obj1.BindProperty("both", obj2, "throws", BindingFlags.SyncCreate),
                    1 => obj1.BindProperty(
                        "both",
                        obj2,
                        "throws",
                        BindingFlags.SyncCreate,
                        Plus5,
                        null
                    ),
                    _ => obj1.BindProperty(
                        "both",
                        obj2,
                        "both",
                        BindingFlags.SyncCreate,
                        transform,
                        transform
                    ),
                };
            });
            Assert.That(ex!.InnerException, Is.TypeOf<TimeoutException>());
            obj1.Both = 2;
            Assert.That(obj2.Sets, Is.EqualTo(overload == 2 ? 0 : 1));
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

    [GType("TestBindingFlagsObject")]
    sealed partial class BindingFlagsObject : Object
    {
        public int Sets;
        public Action? OnSetCalled;

        [GProperty("flag")]
        public partial bool Flag { get; set; }

        [GProperty("other-flag")]
        public partial bool OtherFlag { get; set; }

        [GProperty("calls")]
        public int Calls
        {
            get => 0;
            set => OnSetCalled?.Invoke();
        }

        [GProperty("both")]
        public partial int Both { get; set; }

        [GProperty("other")]
        public partial int Other { get; set; }

        [GProperty("read")]
        public int Read => Both;

        [GProperty("write")]
        public int Write
        {
            set => Sets = value;
        }

        [GProperty("construct", Construct = GPropertyConstruct.Only)]
        public partial int Construct { get; private set; }

        [GProperty("throws")]
        public int Throws
        {
            get => 0;
            set
            {
                Sets++;
                throw new TimeoutException();
            }
        }
    }
}
