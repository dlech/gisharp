// SPDX-License-Identifier: MIT
// Copyright (c) 2015-2021 David Lechner <david@lechnology.com>

using System;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using GISharp.Lib.GIRepository;
using GISharp.Lib.GLib;
using GISharp.Lib.GObject;
using GISharp.Runtime;
using NUnit.Framework;
using Object = GISharp.Lib.GObject.Object;
using Transfer = GISharp.Runtime.Transfer;

namespace GISharp.Test.GObject
{
    public partial class ObjectTests
    {
        [Test]
        public void TestGType()
        {
            var gtype = typeof(Object).ToGType();
            Assert.That(gtype, Is.EqualTo(GType.Object));
            Assert.That(gtype.Name, Is.EqualTo("GObject"));
            var info = (ObjectInfo)Repository.Default.FindByGtype(gtype);
            Assert.That(
                Marshal.SizeOf<ObjectClass.UnmanagedStruct>(),
                Is.EqualTo(info.ClassStruct!.Size)
            );
        }

        [Test]
        public void TestListWithNull()
        {
            // (without a critical of GLib, which the tests throw)
            var list = new List<Object?>();
            list.Append(null);
            Assert.That(list.Single(), Is.Null);
            Assert.That(list.Dispose, Throws.Nothing);
        }

        // (a container that owns its elements)
        [Test]
        public unsafe void TestListOfObjects([Values] bool isDerived)
        {
            // (a derived class uses the functions of Object)
            using var o = isDerived ? TestObjectSignal.New() : new Object();
            // (after the g_type_instance)
            uint GetRefCount() => ((uint*)(o.UnsafeHandle + IntPtr.Size))[0];
            var count = GetRefCount();
            if (isDerived)
            {
                using var list = new List<TestObjectSignal>();
                list.Append((TestObjectSignal)o);
                Assert.That(GetRefCount(), Is.EqualTo(count + 1));
                Assert.That(list.Single(), Is.SameAs(o));
            }
            else
            {
                using var array = new PtrArray<Object>();
                array.Add(o);
                Assert.That(GetRefCount(), Is.EqualTo(count + 1));
                Assert.That(array[0], Is.SameAs(o));
            }
            Assert.That(GetRefCount(), Is.EqualTo(count));
        }

        [Test]
        public void TestReferences()
        {
            using var o1 = new Object();
            var handle = o1.UnsafeHandle;

            // getting an object that already exists should return that object
            var o2 = Object.GetInstance(handle, Transfer.None)!;
            try
            {
                Assert.That(ReferenceEquals(o1, o2), Is.True);

                // Simulate unmanaged code taking a reference so that the handle is
                // not freed when o1 is disposed.
                g_object_ref(handle);

                // After an object is disposed we should get a new object rather
                // than the disposed object.
                o1.Dispose();

                // Normally, we would not dispose an object if there is a possibility
                // that it could be used again because it will loose any state that
                // is stored in the managed object. Instead, a GCHandle will keep
                // the object alive as long as unmanaged code has a reference to the
                // object.

                // Transfer.All means the new object takes ownership of the reference
                // from the manual call to g_object_ref(), so we don't need to call
                // g_object_unref() manually.
                o2 = Object.GetInstance(handle, Transfer.Full)!;
                Assert.That(ReferenceEquals(o1, o2), Is.False);
            }
            finally
            {
                o2.Dispose();
            }
        }

        [Test]
        public void TestToggleRef()
        {
            WeakReference? weakRef = null;

            new Action(() => weakRef = new WeakReference(new Object())).Invoke();

            // first make sure our testing method is sane and Object is really GC'ed
            GC.Collect();
            GC.WaitForPendingFinalizers();
            Assume.That(weakRef!.IsAlive, Is.False);

            // Now for the actual test.

            IntPtr handle = IntPtr.Zero;
            new Action(() =>
            {
                var o = new Object();
                weakRef = new(o);
                // Simulate unmanaged code taking a reference. This should trigger
                // the toggle reference which prevents the object from being GC'ed
                handle = o.UnsafeHandle;
                g_object_ref(handle);
            }).Invoke();

            GC.Collect();
            GC.WaitForPendingFinalizers();
            Assert.That(weakRef!.IsAlive, Is.True);

            // Simulates unmanaged code releasing the last reference. This should
            // free the GCHandle.
            g_object_unref(handle);

            GC.Collect();
            GC.WaitForPendingFinalizers();
            Assert.That(weakRef!.IsAlive, Is.False);
        }

        [Test]
        public void TestSubclassOfUnregisteredProxy()
        {
            // (the error names the parent's registration, not [GType])
            Assert.That(
                () => typeof(GenericOfUnregisteredProxy<int>).ToGType(),
                Throws
                    .ArgumentException.With.Message.Contains(
                        "has the GType of its parent 'GISharp.Test.GObject.ObjectTests+UnregisteredProxy', but: "
                    )
                    .And.Message.Contains(
                        "GTypeRegistry.Register(\"GisharpTestUnregisteredProxy\", typeof(GISharp.Test.GObject.ObjectTests.UnregisteredProxy), static () => <its GType, e.g. of its C get_type() function>, static (handle, ownership) => new GISharp.Test.GObject.ObjectTests.UnregisteredProxy(handle, ownership))"
                    )
            );
            // (not of a type that registering the parent wouldn't give
            // a GType: not generic, or whose parent has no [GType] of its
            // own)
            Assert.That(
                () => typeof(SubclassOfUnregisteredProxy).ToGType(),
                Throws.ArgumentException.With.Message.Contains("has no [GType] of its own")
            );
            Assert.That(
                () => typeof(GenericOfSubclassOfUnregisteredProxy<int>).ToGType(),
                Throws.ArgumentException.With.Message.Contains("has no [GType] of its own")
            );
            // (of an interface, with its proxy base)
            Assert.That(
                () => typeof(IUnregisteredProxy).ToGType(),
                Throws.ArgumentException.With.Message.Contains(
                    "typeof(GISharp.Test.GObject.ObjectTests.IUnregisteredProxy), static () => <its GType, e.g. of its C get_type() function>, null, typeof(<the class that wraps the objects of private classes of it>), if it has one)"
                )
            );
        }

        [Test]
        public void TestSubclass()
        {
            // Test that a subclass is properly registered with the GObject
            // type system.

            // Objects without the GType attribute will fail.
            Assert.That(
                () => typeof(TestObject1).ToGType(),
                Throws.ArgumentException.With.Message.Contains("has no [GType] of its own")
            );

            // Objects that do not inherit from GISharp.Lib.GObject.Object fail
            Assert.That(() => typeof(TestObject2).ToGType(), Throws.ArgumentException);

            // this one should actually work since it is setup correctly
            var testObject3GType = typeof(TestObject3).ToGType();
            Assert.That(testObject3GType, Is.Not.EqualTo(GType.Invalid));

            Assert.That(() => TestObject3.New().Dispose(), Throws.Nothing);
        }

        [Test]
        public void TestSubclassPropertyRegistration()
        {
            using var obj = TestObjectPropertiesBase.New();
            // check if setting properties from unmanged code works
            Assume.That(obj.IntValue, Is.EqualTo(0));
            obj.SetProperty("int-value", 1);
            Assert.That(obj.IntValue, Is.EqualTo(1));

            // also make sure that non-GTypes get boxed
            Assume.That(obj.ObjectProperty, Is.Null);
            var expectedObj = new object();
            obj.SetProperty("object-property", new Boxed<object?>(expectedObj));
            Assert.That(obj.ObjectProperty?.Value, Is.SameAs(expectedObj));
        }

        [Test]
        public void TestSubclassPropertyOverride()
        {
            using var obj = TestObjectPropertiesSubclass.New();
            // the new keyword does not override a property, just hides it...

            Assume.That(obj.IntValue, Is.EqualTo(0));
            obj.SetProperty("int-value", 1);
            Assert.That(obj.IntValue, Is.EqualTo(1));

            Assert.That(((TestObjectPropertiesBase)obj).IntValue, Is.EqualTo(0));

            using var baseObjClass = (ObjectClass)
                TypeClass.Get(typeof(TestObjectPropertiesBase).ToGType());
            using var subclassObjClass = (ObjectClass)
                TypeClass.Get(typeof(TestObjectPropertiesSubclass).ToGType());
            using (var baseIntValueProp = baseObjClass.FindProperty("int-value")!)
            using (var subclassIntValueProp = subclassObjClass.FindProperty("int-value")!)
            {
                // ...so ParamSpecs should not be the same
                Assert.That(
                    baseIntValueProp.UnsafeHandle,
                    Is.Not.EqualTo(subclassIntValueProp.UnsafeHandle)
                );
            }

            // But the override keyword replaces property...

            Assume.That(obj.BoolValue, Is.False);
            obj.SetProperty("bool-value", true);
            Assert.That(obj.BoolValue, Is.True);

            using var baseBoolValueProp = baseObjClass.FindProperty("bool-value")!;
            using var subclassBoolValueProp = subclassObjClass.FindProperty("bool-value")!;
            // ...so ParamSpecs should be the same
            Assert.That(
                baseBoolValueProp.UnsafeHandle,
                Is.EqualTo(subclassBoolValueProp.UnsafeHandle)
            );
        }

        [Test]
        public void TestPropertyChangeNotification()
        {
            using var obj = TestObjectPropertiesBase.New();
            var notificationCount = 0;

            var names = new System.Collections.Generic.List<string?>();
            ((INotifyPropertyChanged)obj).PropertyChanged += (sender, e) =>
            {
                names.Add(e.PropertyName);
                notificationCount++;
            };

            // IntValue, partial, which the generator implements, notifies of
            // a change, once, in C# or by GLib, and not of the same value
            obj.IntValue = 1;
            obj.IntValue = 1;
            obj.SetProperty("int-value", 1);
            Assert.That(names, Is.EqualTo(new[] { nameof(obj.IntValue) }));
            obj.SetProperty("int-value", 2);
            Assert.That(obj.IntValue, Is.EqualTo(2));
            Assert.That(names, Has.Count.EqualTo(2));
            names.Clear();
            notificationCount = 0;

            // DoubleValue does notify
            obj.DoubleValue = 1;
            Assert.That(notificationCount, Is.EqualTo(1));

            // also make sure changing the property from unmanged code
            // notifies and that it only notifies once
            obj.SetProperty("double-value", 1.0);
            Assert.That(notificationCount, Is.EqualTo(2));
            Assert.That(names, Is.All.EqualTo(nameof(obj.DoubleValue)));
        }

        [Test]
        public void TestPropertyComponentModelAttributes()
        {
            // check that ComponentModel attributes map to ParamSpec
            using (var baseObj = TestObjectPropertiesBase.New())
            using (var baseObjClass = TypeClass.GetInstance<ObjectClass>(baseObj.GetGType()))
            using (var basePspec = baseObjClass.FindProperty("bool-value")!)
            {
                Assert.That<string>(
                    basePspec.Name,
                    Is.EqualTo(TestObjectPropertiesBase.BoolValuePropertyName)
                );
                Assert.That<string>(
                    basePspec.Nick,
                    Is.EqualTo(TestObjectPropertiesBase.BoolValuePropertyNick)
                );
                Assert.That<string?>(
                    basePspec.Blurb,
                    Is.EqualTo(TestObjectPropertiesBase.BoolValuePropertyBlurb)
                );
                Assert.That(
                    basePspec.DefaultValue,
                    Is.EqualTo(TestObjectPropertiesBase.BoolValuePropertyDefaultValue)
                );
            }

            // The subclass will inherit the values of the parent class.
            // If the subclass tries to declare an attribute again, it will
            // be ignored as is the case with DefaultValueAttribute here.
            using var subObj = TestObjectPropertiesSubclass.New();
            using var subObjClass = TypeClass.GetInstance<ObjectClass>(subObj.GetGType());
            using var subPspec = subObjClass.FindProperty("bool-value")!;
            Assert.That<string>(
                subPspec.Name,
                Is.EqualTo(TestObjectPropertiesBase.BoolValuePropertyName)
            );
            Assert.That<string>(
                subPspec.Nick,
                Is.EqualTo(TestObjectPropertiesBase.BoolValuePropertyNick)
            );
            Assert.That<string?>(
                subPspec.Blurb,
                Is.EqualTo(TestObjectPropertiesBase.BoolValuePropertyBlurb)
            );
            Assert.That(
                subPspec.DefaultValue,
                Is.EqualTo(TestObjectPropertiesBase.BoolValuePropertyDefaultValue)
            );
        }

        [Test]
        public void TestEventSignal()
        {
            using var obj = new Object();
            var id = Signal.Lookup<Object>("notify");
            Assume.That(id, Is.Not.Zero);
            Assume.That(() => Signal.HandlerFind(obj, id), Throws.Exception);

            static void notify(Object gobject, ParamSpec pspec) { }

            // adding event handler should connect signal
            obj.NotifySignal += notify;
            Assert.That(Signal.HandlerFind(obj, id), Is.Not.Null);

            // removing event handler should disconnect signal
            obj.NotifySignal -= notify;
            Assert.That(() => Signal.HandlerFind(obj, id), Throws.Exception);

            // removing non-added event should throw
            Assert.That(() => obj.NotifySignal -= notify, Throws.Exception);
        }

        [Test]
        public void TestSignalRegistration()
        {
            using var obj = TestObjectSignal.New();
            var eventCount = 0;

            obj.EventHappened += () => eventCount++;

            // check that emitting the signal from unmanaged code fires the event
            obj.OnEventHappened();

            Assert.That(eventCount, Is.EqualTo(1));
        }

        [Test]
        public void TestFinalizeAfterConstructorThrows()
        {
            static void Construct() => _ = new TestThrowingObject();
            Assert.That(Construct, Throws.InvalidOperationException);
            // the finalizer of the half-constructed object must not crash
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        sealed class TestThrowingObject : Object
        {
            public TestThrowingObject()
                : this(Throw()) { }

            TestThrowingObject(IntPtr handle)
                : base(handle, Transfer.Full) { }

            static IntPtr Throw() => throw new InvalidOperationException();
        }

        [Test]
        public void TestPropertyOfTwoInterfaces()
        {
            // registering looks for the interface property of each property
            using var obj = TestTwoInterfaces.New();
            Assert.That(((ITestInterfaceA)obj).Value, Is.EqualTo(1));
        }

        interface ITestInterfaceA
        {
            int Value { get; }
        }

        interface ITestInterfaceB
        {
            int Value { get; }
        }

        [GType]
        sealed partial class TestTwoInterfaces : Object, ITestInterfaceA, ITestInterfaceB
        {
            public static TestTwoInterfaces New() => CreateInstance<TestTwoInterfaces>();

            // implements both
            public int Value => 1;
        }

        [Test]
        public void TestUtf8Property()
        {
            // Value.Get() returns strings as System.String
            using var obj = TestUtf8PropertyObject.New();
            obj.SetProperty("value", "test");
            Assert.That(obj.Value?.ToString(), Is.EqualTo("test"));
            Assert.That(obj.GetProperty("value"), Is.TypeOf<string>().And.EqualTo("test"));
        }

        [Test]
        public void TestFilenameProperty()
        {
            using var obj = TestFilenamePropertyObject.New();
            obj.SetProperty("value", "/tmp/test");
            Assert.That(obj.Value?.ToString(), Is.EqualTo("/tmp/test"));
            obj.Value = new Filename("/tmp/test2");
            Assert.That(obj.GetProperty("value"), Is.EqualTo("/tmp/test2"));
        }

        [GType]
        sealed partial class TestFilenamePropertyObject : Object
        {
            public static TestFilenamePropertyObject New() =>
                CreateInstance<TestFilenamePropertyObject>();

            [GProperty("value")]
            public partial Filename? Value { get; set; }
        }

        [Test]
        public void TestStringProperty()
        {
            using var obj = TestStringPropertyObject.New();
            obj.SetProperty("value", "test");
            Assert.That(obj.Value, Is.EqualTo("test"));
            obj.Value = "test2";
            Assert.That(obj.GetProperty("value"), Is.TypeOf<string>().And.EqualTo("test2"));
        }

        [GType]
        sealed partial class TestStringPropertyObject : Object
        {
            public static TestStringPropertyObject New() =>
                CreateInstance<TestStringPropertyObject>();

            [GProperty("value")]
            public partial string? Value { get; set; }
        }

        [Test]
        public void TestStringSignals()
        {
            // string arguments of managed signals are given as declared
            using var obj = TestStringSignalObject.New();
            string? utf8Arg = null;
            string? stringArg = null;
            obj.Utf8Happened += x => utf8Arg = x.ToString();
            obj.StringHappened += x => stringArg = x;
            obj.Emit(
                Signal.Lookup<TestStringSignalObject>(nameof(obj.Utf8Happened)),
                default,
                new Utf8("utf8")
            );
            obj.Emit(
                Signal.Lookup<TestStringSignalObject>(nameof(obj.StringHappened)),
                default,
                "string"
            );
            Assert.That(utf8Arg, Is.EqualTo("utf8"));
            Assert.That(stringArg, Is.EqualTo("string"));
        }

        [GType]
        sealed partial class TestStringSignalObject : Object
        {
            [GSignal]
            public event Action<Utf8>? Utf8Happened;

            [GSignal]
            public event Action<string>? StringHappened;

            public static TestStringSignalObject New() => CreateInstance<TestStringSignalObject>();
        }

        [Test]
        public void TestGenericBoxedPropertyAndSignal()
        {
            // a GPtrArray is read as the declared PtrArray<T> of a property or
            // a signal parameter, whichever PtrArray<T> was registered last
            using var obj = TestPtrArrayObject.New();
            using var array = new PtrArray<Utf8> { new Utf8("x") };
            _ = typeof(PtrArray<TestPtrArrayObject>).ToGType();

            obj.SetProperty("array", array);
            Assert.That(obj.Array, Has.Count.EqualTo(1));
            using var got = obj.GetProperty<PtrArray<Utf8>>("array");
            Assert.That(got[0].ToString(), Is.EqualTo("x"));

            PtrArray<Utf8>? arg = null;
            obj.ArrayHappened += x => arg = x;
            obj.Emit(Signal.Lookup<TestPtrArrayObject>(nameof(obj.ArrayHappened)), default, array);
            Assert.That(arg, Has.Count.EqualTo(1));
        }

        [GType]
        sealed partial class TestPtrArrayObject : Object
        {
            public static TestPtrArrayObject New() => CreateInstance<TestPtrArrayObject>();

            [GProperty("array")]
            public partial PtrArray<Utf8>? Array { get; set; }

            [GSignal]
            public event Action<PtrArray<Utf8>>? ArrayHappened;
        }

        [Test]
        public void TestStrvProperty()
        {
            // a GStrv property of type Strv<Utf8> is set (by a Strv<Utf8> or
            // a string array) and read as declared
            using var obj = TestStrvPropertyObject.New();
            using var strv = new Strv<Utf8>("a", "b");
            obj.SetProperty("strv", strv);
            Assert.That(obj.Strv?.Select(x => x.ToString()), Is.EqualTo(new[] { "a", "b" }));
            obj.SetProperty("strv", new[] { "c" });
            Assert.That(obj.Strv?.Select(x => x.ToString()), Is.EqualTo(new[] { "c" }));
            using var got = obj.GetProperty<Strv<Utf8>>("strv");
            Assert.That(got.Select(x => x.ToString()), Is.EqualTo(new[] { "c" }));
            // (Value.Get() of a GStrv is a string array)
            Assert.That(obj.GetProperty("strv"), Is.EqualTo(new[] { "c" }));
            obj.SetProperty("strv", null);
            Assert.That(obj.Strv, Is.Null);

            // (and as a parameter of a signal)
            string[]? arg = null;
            obj.StrvHappened += x => arg = x.Select(y => y.ToString()).ToArray();
            obj.Emit(
                Signal.Lookup<TestStrvPropertyObject>(nameof(obj.StrvHappened)),
                default,
                strv
            );
            Assert.That(arg, Is.EqualTo(new[] { "a", "b" }));
            using var converted = Value.ConvertTo<Strv<Utf8>>(new[] { "d" });
            Assert.That(converted.Select(x => x.ToString()), Is.EqualTo(new[] { "d" }));
            Assert.That(
                () => Value.ConvertTo<Strv<Utf8>>(new string?[] { null }),
                Throws.TypeOf<InvalidCastException>()
            );

            // (a Strv<Filename> keeps its bytes, which needn't be UTF-8, as a
            // property and as a parameter of a signal)
            using var filenames = new Strv<Filename>(new byte[] { 0xff, 0x41 });
            obj.SetProperty("filenames", filenames);
            using var expected = new ByteString(new byte[] { 0xff, 0x41 });
            Assert.That(obj.Filenames!.Single().Equals(expected), Is.True);
            bool? same = null;
            obj.FilenamesHappened += x => same = x.Single().Equals(expected);
            obj.Emit(
                Signal.Lookup<TestStrvPropertyObject>(nameof(obj.FilenamesHappened)),
                default,
                filenames
            );
            Assert.That(same, Is.True);
        }

        [GType]
        sealed partial class TestStrvPropertyObject : Object
        {
            public static TestStrvPropertyObject New() => CreateInstance<TestStrvPropertyObject>();

            [GProperty("strv")]
            public partial Strv<Utf8>? Strv { get; set; }

            [GSignal]
            public event Action<Strv<Utf8>>? StrvHappened;

            [GProperty("filenames")]
            public partial Strv<Filename>? Filenames { get; set; }

            [GSignal]
            public event Action<Strv<Filename>>? FilenamesHappened;
        }

        [GType]
        sealed partial class TestUtf8PropertyObject : Object
        {
            public static TestUtf8PropertyObject New() => CreateInstance<TestUtf8PropertyObject>();

            [GProperty("value")]
            public partial Utf8? Value { get; set; }
        }

        // This will fail because it lacks the GTypeAttribute
        // (which the analyzer reports too)
#pragma warning disable GI1101
        sealed class TestObject1 : Object { }

        // a hand-written proxy that isn't registered, and a C# class that has
        // its GType
        [GType("GisharpTestUnregisteredProxy", IsProxyForUnmanagedType = true)]
        public class UnregisteredProxy : Object
        {
            public UnregisteredProxy(IntPtr handle, Transfer ownership)
                : base(handle, ownership) { }
        }

        public class SubclassOfUnregisteredProxy : UnregisteredProxy
        {
            public SubclassOfUnregisteredProxy(IntPtr handle, Transfer ownership)
                : base(handle, ownership) { }
        }

        public class GenericOfSubclassOfUnregisteredProxy<T> : SubclassOfUnregisteredProxy
        {
            public GenericOfSubclassOfUnregisteredProxy(IntPtr handle, Transfer ownership)
                : base(handle, ownership) { }
        }

        public class GenericOfUnregisteredProxy<T> : UnregisteredProxy
        {
            public GenericOfUnregisteredProxy(IntPtr handle, Transfer ownership)
                : base(handle, ownership) { }
        }

        [GType("GisharpTestUnregisteredInterface", IsProxyForUnmanagedType = true)]
        public interface IUnregisteredProxy { }
#pragma warning restore GI1101

        // This will fail because it does not inherit from GISharp.Lib.GObject.Object
        // (which the analyzer reports too)
#pragma warning disable GI1108
        [GType]
        sealed partial class TestObject2 { }
#pragma warning restore GI1108

        [GType]
        sealed partial class TestObject3 : Object
        {
            public static TestObject3 New()
            {
                return CreateInstance<TestObject3>();
            }
        }

        [GType]
        partial class TestObjectPropertiesBase : Object
        {
            [GProperty]
            public partial int IntValue { get; set; }

            public const string BoolValuePropertyName = "bool-value";
            public const string BoolValuePropertyNick = "Boolean Value";
            public const string BoolValuePropertyBlurb = "A boolean value for testing stuff.";
            public const bool BoolValuePropertyDefaultValue = true;

            [GProperty(BoolValuePropertyName)]
            [DisplayName(BoolValuePropertyNick)]
            [System.ComponentModel.Description(BoolValuePropertyBlurb)]
            [DefaultValue(BoolValuePropertyDefaultValue)]
            public virtual partial bool BoolValue { get; set; }

            double _DoubleValue;

            [GProperty]
            public double DoubleValue
            {
                get { return _DoubleValue; }
                set
                {
                    _DoubleValue = value;
                    Notify("double-value");
                }
            }

            [GProperty]
            public partial Boxed<object?>? ObjectProperty { get; set; }

            public static TestObjectPropertiesBase New()
            {
                return CreateInstance<TestObjectPropertiesBase>();
            }
        }

        [GType]
        sealed partial class TestObjectPropertiesSubclass : TestObjectPropertiesBase
        {
            // (the parent's name, given: derived, it is GI1205)
            [GProperty("int-value")]
            public new partial int IntValue { get; set; }

            // PropertyAttribute is inherited, so GObject property name will be "bool-value"
            // ComponentModel attributes are ignored on overridden properties though,
            // so setting DefaultValueAttribute here will not have an effect on
            // the default value as far as the GObject type system is concerned.
#pragma warning disable GI1213 // (of no effect: what the test checks)
            [DefaultValue(!BoolValuePropertyDefaultValue)]
            public override partial bool BoolValue { get; set; }
#pragma warning restore GI1213

            public static new TestObjectPropertiesSubclass New()
            {
                return CreateInstance<TestObjectPropertiesSubclass>();
            }
        }

        [Test]
        public void TestRegisteredByGeneratedCode()
        {
            // a class defined in C# is in the registry by its generated module
            // initializer, whose GetGType gets its GType, registering it with
            // GLib once (by its generated class init)
            Assert.That(
                GTypeRegistry.TryGet(typeof(TestNoHandlerSignalObject), out var entry),
                Is.True
            );
            Assert.That(entry!.Name, Is.EqualTo(typeof(TestNoHandlerSignalObject).GetGTypeName()));
            var gtype = entry.GetGType!();
            Assert.That(entry.GetGType(), Is.EqualTo(gtype));
            Assert.That(typeof(TestNoHandlerSignalObject).ToGType(), Is.EqualTo(gtype));
            Assert.That(entry.Factory, Is.Not.Null);
        }

        [Test]
        public void TestSignalEmissionStage()
        {
            // (without When, the stage is EmissionStage.First, its default)
            static SignalFlags Flags(string name) =>
                Signal.Query(Signal.Lookup<TestNoHandlerSignalObject>(name)).SignalFlags;
            Assert.That(Flags("happened") & SignalFlags.RunFirst, Is.EqualTo(SignalFlags.RunFirst));
            Assert.That(Flags("happened") & SignalFlags.RunLast, Is.EqualTo(default(SignalFlags)));
            Assert.That(Flags("asked-last") & SignalFlags.RunLast, Is.EqualTo(SignalFlags.RunLast));
            Assert.That(
                Flags("asked-last") & SignalFlags.RunFirst,
                Is.EqualTo(default(SignalFlags))
            );
        }

        [Test]
        public void TestEmitWithoutHandler()
        {
            // a signal of an event without a handler is emitted all the same
            // (e.g. from C): the class closure calls nothing, and a signal
            // that returns a value returns the default
            using var obj = TestNoHandlerSignalObject.New();
            Assert.That(
                () => obj.Emit(Signal.Lookup<TestNoHandlerSignalObject>("happened")),
                Throws.Nothing
            );
            Assert.That(
                () => obj.Emit(Signal.Lookup<TestNoHandlerSignalObject>("asked")),
                Throws.Nothing
            );
            Assert.That(
                () => obj.Emit(Signal.Lookup<TestNoHandlerSignalObject>("named")),
                Throws.Nothing
            );

            // (the return value is left alone: GLib's, zeroed, if no handler
            // ran, or that of a handler that ran before the class closure)
            Assert.That(obj.Emit<int>(Signal.Lookup<TestNoHandlerSignalObject>("asked")), Is.Zero);
            Assert.That(
                obj.Emit<string>(Signal.Lookup<TestNoHandlerSignalObject>("named")),
                Is.Null
            );
            Signal.Connect(obj, "asked-last", new Closure(_ => 5));
            Assert.That(
                obj.Emit<int>(Signal.Lookup<TestNoHandlerSignalObject>("asked-last")),
                Is.EqualTo(5)
            );

            var asked = 0;
            obj.Asked += () => ++asked;
            obj.Emit(Signal.Lookup<TestNoHandlerSignalObject>("asked"));
            Assert.That(asked, Is.EqualTo(1));
        }

        [Test]
        public void TestNotRegisteredWithoutGeneratedCode()
        {
            // (a class defined in C# is registered by its generated code
            // only: not one that isn't partial, nor one with only a parent's
            // [GType])
            Assert.That(
                () => typeof(TestNotPartialObject).ToGType(),
                Throws.ArgumentException.With.Message.Contains("no registration generated")
            );
            Assert.That(
                () => typeof(TestInheritedGTypeObject).ToGType(),
                Throws.ArgumentException.With.Message.Contains("no registration generated")
            );
        }

        // (which the analyzer reports: GI1001, GI1101)
#pragma warning disable GI1001
        [GType]
        sealed class TestNotPartialObject : Object
        {
            public TestNotPartialObject(IntPtr handle, Transfer ownership)
                : base(handle, ownership) { }
        }
#pragma warning restore GI1001

        [GType]
        partial class TestGTypeParentObject : Object { }

#pragma warning disable GI1101
        sealed class TestInheritedGTypeObject : TestGTypeParentObject
        {
            public TestInheritedGTypeObject(IntPtr handle, Transfer ownership)
                : base(handle, ownership) { }
        }
#pragma warning restore GI1101

        [Test]
        public void TestDuplicateGTypeName()
        {
            // (the class registered first keeps the name; the other fails,
            // by its name and the first's)
            var failed = 0;
            foreach (var type in new[] { typeof(TestSameNameA), typeof(TestSameNameB) })
            {
                try
                {
                    Assert.That(type.ToGType().Name, Is.EqualTo("TestSameGTypeName"));
                }
                catch (GTypeException e)
                {
                    failed++;
                    Assert.That(e.Message, Does.Contain("TestSameGTypeName"));
                    Assert.That(e.Message, Does.Contain(nameof(TestSameNameA)));
                    Assert.That(e.Message, Does.Contain(nameof(TestSameNameB)));
                }
            }
            Assert.That(failed, Is.EqualTo(1));
        }

        [Test]
        public void TestRegistrationWaitsForItsName()
        {
            // (the register function of a class is got under the lock under
            // which AddManagedClass() decides whether the class keeps its
            // name, so it is never one of a name that a binding took in
            // between: the race itself isn't reproducible, this is its lock)
            var managedClasses = typeof(ObjectClass)
                .GetField(
                    "managedClasses",
                    System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic
                )!
                .GetValue(null)!;
            System.Threading.Tasks.Task<GType> registration;
            lock (managedClasses)
            {
                registration = System.Threading.Tasks.Task.Run(() =>
                    typeof(TestRegisteredLater).ToGType()
                );
                Assert.That(registration.Wait(500), Is.False);
            }
            Assert.That(registration.Wait(10000), Is.True);
            Assert.That(registration.Result, Is.Not.EqualTo(GType.Invalid));
        }

        [GType]
        sealed partial class TestRegisteredLater : Object { }

        // (which the analyzer reports: GI1104)
#pragma warning disable GI1104
        [GType("TestSameGTypeName")]
        sealed partial class TestSameNameA : Object { }

        [GType("TestSameGTypeName")]
        sealed partial class TestSameNameB : Object { }
#pragma warning restore GI1104

        [Test]
        public void TestPropertyOfOwnType()
        {
            // (its class init, which installs the property, gets the GType of
            // the class that it registers)
            var gtype = typeof(TestSelfPropertyObject).ToGType();
            using var objClass = (ObjectClass)TypeClass.Get(gtype);
            using var pspec = objClass.FindProperty("other");
            Assert.That(pspec, Is.Not.Null);
            Assert.That(pspec!.ValueType, Is.EqualTo(gtype));
        }

        [Test]
        public void TestPropertiesOfEachOther()
        {
            // (the class init of each registers the other, whose class init
            // gets the GType of the first)
            var a = typeof(TestMutualA).ToGType();
            var b = typeof(TestMutualB).ToGType();
            using var aClass = (ObjectClass)TypeClass.Get(a);
            using var bClass = (ObjectClass)TypeClass.Get(b);
            using var aProperty = aClass.FindProperty("b");
            using var bProperty = bClass.FindProperty("a");
            Assert.That(aProperty!.ValueType, Is.EqualTo(b));
            Assert.That(bProperty!.ValueType, Is.EqualTo(a));
        }

        [GType]
        sealed partial class TestMutualA : Object
        {
            [GProperty("b")]
            public partial TestMutualB? B { get; set; }
        }

        [GType]
        sealed partial class TestMutualB : Object
        {
            [GProperty("a")]
            public partial TestMutualA? A { get; set; }
        }

        [GType]
        sealed partial class TestSelfPropertyObject : Object
        {
            [GProperty("other")]
            public partial TestSelfPropertyObject? Other { get; set; }
        }

        [Test]
        public void TestRegisteredPrivateNestedClass()
        {
            // (the module initializer, in the outermost type, registers a
            // class that only the type it is nested in can use)
            Assert.That(TestMid.IsRegistered(), Is.True);
        }

        private sealed partial class TestMid
        {
            [GType]
            private sealed partial class TestPrivateObject : Object { }

            public static bool IsRegistered() =>
                GTypeRegistry.TryGet(typeof(TestPrivateObject), out var entry)
                && entry.GetGType!() == typeof(TestPrivateObject).ToGType()
                && typeof(TestPrivateObject).ToGType().IsA(GType.Object);
        }

        [Test]
        public void TestProxyOfClassWithRequiredMembers()
        {
            // (the factory of a class with a required member, its own or a
            // parent's, makes a proxy of an object that GLib creates)
            var gtype = typeof(TestRequiredDerivedObject).ToGType();
            Assert.That(
                GTypeRegistry.TryGet(typeof(TestRequiredDerivedObject), out var entry),
                Is.True
            );
            Assert.That(entry!.Factory, Is.Not.Null);
            Assert.That(GTypeRegistry.TryGet(typeof(TestRequiredObject), out entry), Is.True);
            Assert.That(entry!.Factory, Is.Not.Null);
#pragma warning disable GI1302 // (on purpose: by g_object_new(), as GtkBuilder)
            using var obj = Object.CreateInstance<TestRequiredDerivedObject>();
#pragma warning restore GI1302
            Assert.That(obj, Is.InstanceOf<TestRequiredDerivedObject>());
            Assert.That(obj.GetGType(), Is.EqualTo(gtype));
        }

        [GType]
        partial class TestRequiredObject : Object
        {
            public required string Name { get; init; } = "";
        }

        [GType]
        sealed partial class TestRequiredDerivedObject : TestRequiredObject { }

        [Test]
        public void TestSignalOfOverrideEvent()
        {
            // (an override with [GSignal] of an event without it registers
            // the signal; one of an event with it doesn't, its parent does)
            Assert.That(Signal.Lookup<TestOverrideEventObject>("overriding"), Is.Not.Zero);
            Assert.That(Signal.Lookup<TestVirtualEventObject>("overriding"), Is.Zero);
            Assert.That(Signal.Lookup<TestVirtualEventObject>("virtual"), Is.Not.Zero);
            Assert.That(Signal.Lookup<TestOverrideEventObject>("virtual"), Is.Not.Zero);

            var raised = 0;
            using var obj = TestOverrideEventObject.New();
            obj.Overriding += () => ++raised;
            obj.Emit(Signal.Lookup<TestOverrideEventObject>("overriding"));
            Assert.That(raised, Is.EqualTo(1));
        }

#pragma warning disable CS0067 // (emitted by GLib only)
        [GType]
        partial class TestVirtualEventObject : Object
        {
            public virtual event Action? Overriding;

            [GSignal("virtual")]
            public virtual event Action? Virtual;
        }

        [GType]
        sealed partial class TestOverrideEventObject : TestVirtualEventObject
        {
            [GSignal("overriding")]
            public override event Action? Overriding;

            // (no field-like override of Virtual, nor of an event with
            // [GSignal]: its handlers wouldn't run, GI1216)
            // (an override with accessors that call the parent's)
            public override event Action? Virtual
            {
                add => base.Virtual += value;
                remove => base.Virtual -= value;
            }

            public static TestOverrideEventObject New() =>
                CreateInstance<TestOverrideEventObject>();
        }
#pragma warning restore CS0067

        [GType]
        sealed partial class TestNoHandlerSignalObject : Object
        {
#pragma warning disable CS0067 // (emitted by GLib only)
            [GSignal("happened")]
            public event Action? Happened;

            [GSignal("asked")]
            public event System.Func<int>? Asked;

            [GSignal("named")]
            public event System.Func<string>? Named;

            [GSignal("asked-last", When = EmissionStage.Last)]
            public event System.Func<int>? AskedLast;
#pragma warning restore CS0067

            public static TestNoHandlerSignalObject New() =>
                CreateInstance<TestNoHandlerSignalObject>();
        }

        [GType]
        sealed partial class TestObjectSignal : Object
        {
            [GSignal]
            public event Action? EventHappened;

            readonly uint eventHappendSignalId = Signal.Lookup<TestObjectSignal>(
                nameof(EventHappened)
            );

            public void OnEventHappened()
            {
                this.Emit(eventHappendSignalId);
            }

            public static TestObjectSignal New()
            {
                return CreateInstance<TestObjectSignal>();
            }
        }

        [DllImport("gobject-2.0", CallingConvention = CallingConvention.Cdecl)]
        static extern IntPtr g_object_ref(IntPtr @object);

        [DllImport("gobject-2.0", CallingConvention = CallingConvention.Cdecl)]
        static extern void g_object_unref(IntPtr @object);
    }
}
