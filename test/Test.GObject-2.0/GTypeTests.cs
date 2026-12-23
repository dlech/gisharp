// SPDX-License-Identifier: MIT
// Copyright (c) 2015-2021 David Lechner <david@lechnology.com>

using System;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using GISharp.Lib.GLib;
using GISharp.Lib.GObject;
using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.GObject
{
    public class GTypeTests
    {
        [Test]
        public void TestNone()
        {
            Assert.That(GType.None.ToType(), Is.EqualTo(typeof(void)));
        }

        [Test]
        public void TestInterface()
        {
            Assert.That(() => GType.Interface.ToType(), Is.EqualTo(typeof(GInterface<>)));
        }

        [Test]
        public void TestChar()
        {
            Assert.That(GType.Char.ToType(), Is.EqualTo(typeof(sbyte)));
        }

        [Test]
        public void TestUChar()
        {
            Assert.That(GType.UChar.ToType(), Is.EqualTo(typeof(byte)));
        }

        [Test]
        public void TestBoolean()
        {
            Assert.That(GType.Boolean.ToType(), Is.EqualTo(typeof(bool)));
        }

        [Test]
        public void TestInt()
        {
            Assert.That(GType.Int.ToType(), Is.EqualTo(typeof(int)));
        }

        [Test]
        public void TestUInt()
        {
            Assert.That(GType.UInt.ToType(), Is.EqualTo(typeof(uint)));
        }

        [Test]
        public void TestLong()
        {
            Assert.That(() => GType.Long.ToType(), Is.EqualTo(typeof(CLong)));
        }

        [Test]
        public void TestULong()
        {
            Assert.That(() => GType.ULong.ToType(), Is.EqualTo(typeof(CULong)));
        }

        [Test]
        public void TestInt64()
        {
            Assert.That(GType.Int64.ToType(), Is.EqualTo(typeof(long)));
        }

        [Test]
        public void TestUInt64()
        {
            Assert.That(GType.UInt64.ToType(), Is.EqualTo(typeof(ulong)));
        }

        [Test]
        public void TestEnum()
        {
            Assert.That(GType.Enum.ToType(), Is.EqualTo(typeof(System.Enum)));
        }

        [Test]
        public void TestFlags()
        {
            Assert.That(() => GType.Flags.ToType(), Is.EqualTo(typeof(System.Enum)));
        }

        [Test]
        public void TestFloat()
        {
            Assert.That(GType.Float.ToType(), Is.EqualTo(typeof(float)));
        }

        [Test]
        public void TestDouble()
        {
            Assert.That(GType.Double.ToType(), Is.EqualTo(typeof(double)));
        }

        [Test]
        public void TestString()
        {
            Assert.That(GType.String.ToType(), Is.EqualTo(typeof(ByteString)));
        }

        [Test]
        public void TestPointer()
        {
            Assert.That(GType.Pointer.ToType(), Is.EqualTo(typeof(IntPtr)));
        }

        [Test]
        public void TestBoxed()
        {
            Assert.That(GType.Boxed.ToType(), Is.EqualTo(typeof(Boxed)));
        }

        [Test]
        public void TestParam()
        {
            Assert.That(GType.Param.ToType(), Is.EqualTo(typeof(ParamSpec)));
        }

        [Test]
        public void TestObject()
        {
            Assert.That(GType.Object.ToType(), Is.EqualTo(typeof(Lib.GObject.Object)));
        }

        [Test]
        public void TestGType()
        {
            Assert.That(GType.Type.ToType(), Is.EqualTo(typeof(GType)));
        }

        [Test]
        public void TestVariant()
        {
            Assert.That(GType.Variant.ToType(), Is.EqualTo(typeof(Variant)));
        }

        [Test]
        public void TestIsFundamental()
        {
            Assert.That(GType.Object.IsFundamental, Is.True);
            Assert.That(GType.Object.IsDerived, Is.False);
            Assert.That(GType.Variant.IsFundamental, Is.True);

            // fundamental type IDs go up to G_TYPE_FUNDAMENTAL_MAX (255 << 2)
            static GType FromValue(nuint value) =>
                System.Runtime.CompilerServices.Unsafe.BitCast<nuint, GType>(value);
            Assert.That(FromValue(255 << 2).IsFundamental, Is.True);
            Assert.That(FromValue((255 << 2) + 1).IsFundamental, Is.False);
            Assert.That(FromValue(300).IsDerived, Is.False);

            // derived types are pointer-sized values
            var derived = typeof(InitiallyUnowned).ToGType();
            Assert.That(derived.IsDerived, Is.True);
            Assert.That(derived.IsFundamental, Is.False);
        }

        [Test]
        public void TestGetGTypeName()
        {
            Assert.That(typeof(GType).GetGTypeName(), Is.EqualTo("GType"));
        }

        [Test]
        public void TestName()
        {
            Assert.That(GType.Invalid.Name, Is.Null);
            Assert.That(GType.None.Name, Is.EqualTo("void"));
        }

        [Test]
        public void TestParent()
        {
            Assert.That(GType.Invalid.Parent, Is.EqualTo(GType.Invalid));
            Assert.That(GType.None.Parent, Is.EqualTo(GType.Invalid));
            // TODO: would be nice to have a test case that does not return Invalid
        }

        [Test]
        public void TestChildren()
        {
            Assert.That(GType.Invalid.Children, Is.Null);
            Assert.That(GType.None.Children!.IsEmpty);
            // TODO: would be nice to have a test case that does not return null or empty
        }

        [Test]
        public void TestIsA()
        {
            Assert.That(GType.Invalid.IsA(GType.Invalid), Is.True);
            Assert.That(GType.None.IsA(GType.None), Is.True);
            Assert.That(GType.None.IsA(GType.Boolean), Is.False);
        }

        [Test]
        public void TestFromName()
        {
            Assert.That(GType.FromName("void"), Is.EqualTo(GType.None));
            Assert.That(
                GType.FromName("there-should-never-be-a-type-with-this-name"),
                Is.EqualTo(GType.Invalid)
            );
            Assert.That(
                () => GType.FromName("name has invalid characters"),
                Throws.ArgumentException
            );
        }

        [Test]
        public void TestEqualityOperator()
        {
            Assert.That(GType.Invalid == GType.Invalid, Is.True);
            Assert.That(GType.Invalid == GType.None, Is.False);
        }

        [Test]
        public void TestInequalityOperator()
        {
            Assert.That(GType.Invalid != GType.None, Is.True);
            Assert.That(GType.Invalid != GType.Invalid, Is.False);
        }

        [Test]
        public void TestEquals()
        {
            Assert.That(GType.Invalid.Equals(GType.Invalid), Is.True);
            Assert.That(GType.Invalid.Equals(GType.None), Is.False);
            Assert.That(GType.Invalid.Equals(new object()), Is.False);
        }

        [Test]
        public void TestTypeOfUnregisteredManagedType()
        {
            // This tests that if a GType is received from unmanged code
            // that has never been initialized in managed code.

            const string testName = "TestTypeOfUnregisteredManagedType";

            // first we register the type in unmanged code: without a matching
            // type in managed code, it is wrapped with the type of its parent
            // (cached until an assembly is loaded or a type is registered, so
            // the managed type below, in a new assembly, is found)

            var gtype = GetDummyGType();
            Assert.That(gtype.ToType(), Is.EqualTo(gtype.Parent.ToType()));

            // then we dynamically generate a matching managed type

            var asmBuilder = AssemblyBuilder.DefineDynamicAssembly(
                new AssemblyName(testName + "_assembly"),
                AssemblyBuilderAccess.Run
            );
            var modBuilder = asmBuilder.DefineDynamicModule(testName + "_module");
            var typeBuilder = modBuilder.DefineType(testName + "_type", TypeAttributes.Public);
            var gtypeAttribute = typeof(GTypeAttribute);
            typeBuilder.SetCustomAttribute(
                new CustomAttributeBuilder(
                    gtypeAttribute.GetConstructors().Single(),
                    new object[] { dummyTypeName },
                    new PropertyInfo[] { gtypeAttribute.GetProperty("IsProxyForUnmanagedType")! },
                    new object[]
                    {
                        true, // IsProxyForUnmanagedType
                    }
                )
            );
            var gtypeStructAttribute = typeof(GTypeStructAttribute);
            typeBuilder.SetCustomAttribute(
                new CustomAttributeBuilder(
                    gtypeStructAttribute.GetConstructors().Single(),
                    new object[] { typeof(ObjectClass) },
                    System.Array.Empty<FieldInfo>(),
                    System.Array.Empty<object>()
                )
            );

            // define a private static readonly field named _GType
            var gtypeField = typeBuilder.DefineField(
                "_GType",
                typeof(GType),
                FieldAttributes.Private | FieldAttributes.Static | FieldAttributes.InitOnly
            );

            // define a static constructor that sets the value of _GType to GetDummyGType()
            var staticCtor = typeBuilder.DefineConstructor(
                MethodAttributes.Private
                    | MethodAttributes.HideBySig
                    | MethodAttributes.SpecialName
                    | MethodAttributes.RTSpecialName
                    | MethodAttributes.Static,
                CallingConventions.Standard,
                null
            );
            var getDummyGType = GetType().GetMethod(nameof(GetDummyGType))!;
            var generator = staticCtor.GetILGenerator();
            generator.Emit(OpCodes.Call, getDummyGType);
            generator.Emit(OpCodes.Stsfld, gtypeField);
            generator.Emit(OpCodes.Ret);

            var expectedType = typeBuilder.CreateType();

            // and try the test again

            var actualType = gtype.ToType();
            Assert.That(actualType, Is.EqualTo(expectedType));
        }

        [Test]
        public void TestTypeRegisteredLater()
        {
            // like a type of generated bindings whose assembly has loaded, but
            // whose module initializer has not run yet
            var gtype = g_type_register_static_simple(
                GType.Object,
                GMarshal.StringToUtf8Ptr(registeredLaterTypeName),
                new UIntPtr(256),
                IntPtr.Zero,
                new UIntPtr(32),
                IntPtr.Zero,
                0
            );
            Assert.That(gtype.ToType(), Is.EqualTo(typeof(GISharp.Lib.GObject.Object)));
            // again, so that it is cached with the versions after the first
            // lookup (which may have loaded assemblies)
            Assert.That(gtype.ToType(), Is.EqualTo(typeof(GISharp.Lib.GObject.Object)));

            GTypeRegistry.Register(
                registeredLaterTypeName,
                typeof(TestRegisteredLater),
                () => gtype,
#pragma warning disable GI1301 // (on purpose: a factory, as generated code registers)
                static (handle, ownership) => new TestRegisteredLater(handle, ownership)
#pragma warning restore GI1301
            );
            Assert.That(gtype.ToType(), Is.EqualTo(typeof(TestRegisteredLater)));
        }

        [Test]
        public void TestGenericStrvKeepsTheManagedTypeOfGStrv()
        {
            // (Value handles GStrv as Strv: a string array)
            var gtype = typeof(Strv).ToGType();
            Assert.That(typeof(Strv<Utf8>).ToGType(), Is.EqualTo(gtype));
            Assert.That(gtype.ToType(), Is.EqualTo(typeof(Strv)));
            var value = new Value(gtype);
            value.Set(new[] { "a" });
            Assert.That(value.Get(), Is.EqualTo(new[] { "a" }));
        }

        [Test]
        public void TestGenericBoxedProxyKeepsTheManagedTypeOfItsGType()
        {
            // each PtrArray<T> (Array<T>, HashTable<TKey, TValue>) maps to the
            // GType, which keeps its own managed type (not the last one
            // registered)
            var gtype = typeof(PtrArray).ToGType();
            Assert.That(typeof(PtrArray<Utf8>).ToGType(), Is.EqualTo(gtype));
            Assert.That(typeof(PtrArray<TestGenericSubclass<int>>).ToGType(), Is.EqualTo(gtype));
            Assert.That(gtype.ToType(), Is.EqualTo(typeof(PtrArray)));

            var arrayGType = typeof(GISharp.Lib.GLib.Array).ToGType();
            Assert.That(typeof(GISharp.Lib.GLib.Array<int>).ToGType(), Is.EqualTo(arrayGType));
            Assert.That(typeof(GISharp.Lib.GLib.Array<long>).ToGType(), Is.EqualTo(arrayGType));
            Assert.That(arrayGType.ToType(), Is.EqualTo(typeof(GISharp.Lib.GLib.Array)));

            var hashTableGType = typeof(HashTable).ToGType();
            Assert.That(typeof(HashTable<Utf8, Utf8>).ToGType(), Is.EqualTo(hashTableGType));
            Assert.That(
                typeof(HashTable<Utf8, TestGenericSubclass<int>>).ToGType(),
                Is.EqualTo(hashTableGType)
            );
            Assert.That(hashTableGType.ToType(), Is.EqualTo(typeof(HashTable)));
        }

        sealed class BoxedFirstByType { }

        // (the GType of a Boxed<T> asked for before any instance is made, by
        // the GType it registers, is that of its instances)
        [Test]
        public void TestBoxedGTypeBeforeInstance()
        {
            var gtype = typeof(Boxed<BoxedFirstByType>).ToGType();
            Assert.That(gtype.Fundamental, Is.EqualTo(GType.Boxed));
            Assert.That(gtype.ToType(), Is.EqualTo(typeof(Boxed<BoxedFirstByType>)));
            var obj = new BoxedFirstByType();
            using var boxed = new Boxed<BoxedFirstByType>(obj);
            var value = new Value(gtype);
            try
            {
                value.Set(boxed);
                using var got = value.Get<Boxed<BoxedFirstByType>>();
                Assert.That(got.Value, Is.SameAs(obj));
            }
            finally
            {
                value.Unset();
            }
            Assert.That(
                () => Boxed.GetManagedGType(typeof(PtrArray<Utf8>)),
                Throws.ArgumentException
            );
        }

        [Test]
        public void TestGenericBoxedProxyInValue()
        {
            // a value is read as the declared type, whichever PtrArray<T> was
            // registered last
            using var array = new PtrArray<Utf8> { new Utf8("x") };
            var value = new Value(typeof(PtrArray<Utf8>).ToGType());
            try
            {
                value.Set(array);
                // (of a closed generic container that nothing registers, by
                // its factory, which the error names; PtrArray<Utf8> a
                // class of this assembly registers, but not only for this)
                Assert.That(
                    () => value.Get<PtrArray<Filename>>(),
                    Throws
                        .TypeOf<InvalidCastException>()
                        .With.Message.Contains(
                            "Opaque.AddFactory(typeof(GISharp.Lib.GLib.PtrArray<GISharp.Runtime.Filename>), static (handle, ownership) => new GISharp.Lib.GLib.PtrArray<GISharp.Runtime.Filename>(handle, ownership))"
                        )
                );
                // (and once it is registered, by it: not a failure cached)
                Opaque.AddFactory(typeof(PtrArray<Filename>), static (handle, ownership) =>
                    new PtrArray<Filename>(handle, ownership)
                );
                using (var gotFilenames = value.Get<PtrArray<Filename>>())
                {
                    Assert.That(gotFilenames, Has.Count.EqualTo(1));
                }
                Opaque.AddFactory(typeof(PtrArray<Utf8>), static (handle, ownership) =>
                    new PtrArray<Utf8>(handle, ownership)
                );
                _ = typeof(PtrArray<TestGenericSubclass<int>>).ToGType();
                using var got = value.Get<PtrArray<Utf8>>();
                Assert.That(got, Has.Count.EqualTo(1));
                Assert.That(got[0].ToString(), Is.EqualTo("x"));
                // (as by reflection, of a property's type)
                var type = typeof(PtrArray<Utf8>);
                using var gotByType = (PtrArray<Utf8>)value.Get(type)!;
                Assert.That(gotByType, Has.Count.EqualTo(1));
                // (without a declared type, it has no other managed
                // representation: PtrArray is abstract)
                using var owned = (OwnedValue)value.Get()!;
                using var gotOwned = owned.Get<PtrArray<Utf8>>();
                Assert.That(gotOwned, Has.Count.EqualTo(1));
                using var converted = Value.ConvertTo<PtrArray<Utf8>>(owned);
                Assert.That(converted, Has.Count.EqualTo(1));
                // (not a proxy that can wrap a handle, nor the abstract type)
                Assert.That(
                    () => value.Get<WeakPtrArray<Utf8>>(),
                    Throws.TypeOf<InvalidCastException>()
                );
                Assert.That(
                    () => value.Get<PtrArray>(),
                    Throws
                        .TypeOf<InvalidCastException>()
                        .With.Message.Contains("read it as a generic")
                );
                Assert.That(() => (Boxed?)value, Throws.TypeOf<InvalidCastException>());
                // (not initialized: as before, not a lookup of no GType)
                Assert.That(
                    () => (Boxed?)default(Value),
                    Throws
                        .TypeOf<InvalidCastException>()
                        .With.InnerException.TypeOf<InvalidOperationException>()
                );
                // (none: null, as Get() of it)
                var none = new Value(typeof(PtrArray).ToGType());
                Assert.That((Boxed?)none, Is.Null);
                none.Unset();
                // (a disposed copy is not a GPtrArray any more)
                var disposed = (OwnedValue)value.Get()!;
                disposed.Dispose();
                Assert.That(
                    () => Value.ConvertTo<PtrArray<Utf8>>(disposed),
                    Throws.TypeOf<InvalidCastException>()
                );
                var open = typeof(PtrArray<>);
                using var notOpen = (OwnedValue)value.Get(open)!;
            }
            finally
            {
                value.Unset();
            }
        }

        [Test]
        public void TestGenericArrayOfOtherElementSizeInValue()
        {
            // (an Array<T> of the wrong T would read past the end of the GArray)
            using var array = new GISharp.Lib.GLib.Array<int> { 1, 2 };
            var value = new Value(typeof(GISharp.Lib.GLib.Array<int>).ToGType());
            try
            {
                value.Set(array);
                // (closed generic containers that nothing registers)
                Opaque.AddFactory(typeof(GISharp.Lib.GLib.Array<int>), static (handle, ownership) =>
                    new GISharp.Lib.GLib.Array<int>(handle, ownership)
                );
                Opaque.AddFactory(
                    typeof(GISharp.Lib.GLib.Array<long>),
                    static (handle, ownership) =>
                        new GISharp.Lib.GLib.Array<long>(handle, ownership)
                );
                Assert.That(
                    () => value.Get<GISharp.Lib.GLib.Array<long>>(),
                    Throws.TypeOf<InvalidCastException>().With.Message.Contains("4 bytes")
                );
                using var got = value.Get<GISharp.Lib.GLib.Array<int>>();
                Assert.That(got.Data.ToArray(), Is.EqualTo(new[] { 1, 2 }));
            }
            finally
            {
                value.Unset();
            }
        }

        [Test]
        public void TestAbstractBoxedTypeWithTypeResolverInValue()
        {
            // (an abstract boxed type with a type resolver, as GIBaseInfo, is
            // read as its subclass, unlike a generic container)
            var info = GISharp.Lib.GIRepository.Repository.Default.FindByGtype(
                typeof(GISharp.Lib.GObject.Object).ToGType()
            );
            var value = new Value(typeof(GISharp.Lib.GIRepository.BaseInfo).ToGType());
            try
            {
                value.Set(info);
                Assert.That(value.Get(), Is.InstanceOf<GISharp.Lib.GIRepository.ObjectInfo>());
                Assert.That(
                    value.Get<GISharp.Lib.GIRepository.BaseInfo>(),
                    Is.InstanceOf<GISharp.Lib.GIRepository.ObjectInfo>()
                );
                Assert.That(
                    value.Get<GISharp.Lib.GIRepository.ObjectInfo>(),
                    Is.InstanceOf<GISharp.Lib.GIRepository.ObjectInfo>()
                );
            }
            finally
            {
                value.Unset();
            }
        }

        [Test]
        public void TestGenericSubclassOfProxyKeepsTheManagedTypeOfItsGType()
        {
            var gtype = typeof(InitiallyUnowned).ToGType();
            Assert.That(typeof(TestGenericSubclass<int>).ToGType(), Is.EqualTo(gtype));
            Assert.That(gtype.ToType(), Is.EqualTo(typeof(InitiallyUnowned)));
        }

        [Test]
        public void TestSubclassOfGenericSubclassOfProxy()
        {
            // (registering it registers its parent, a generic class without
            // [GType] of a proxy, by the proxy's GType: GI1109 doesn't report
            // it)
            var gtype = typeof(GTypeTestSubclassOfGeneric).ToGType();
            Assert.That(gtype.Name, Is.EqualTo("GTypeTestSubclassOfGeneric"));
            Assert.That(gtype.Parent, Is.EqualTo(typeof(InitiallyUnowned).ToGType()));
        }

        // (the analyzer reports it: GLib can't register it, but it can map
        // to its parent's GType)
#pragma warning disable GI1101, GI1102, GI1109
        sealed class TestGenericSubclass<T> : InitiallyUnowned
        {
            public TestGenericSubclass(IntPtr handle, Transfer ownership)
                : base(handle, ownership) { }
        }
#pragma warning restore GI1101, GI1102, GI1109

        const string registeredLaterTypeName = "GTypeTestRegisteredLaterType";

        // not public, so the search of the loaded assemblies doesn't find it
        [GType(registeredLaterTypeName, IsProxyForUnmanagedType = true)]
        [GTypeStruct(typeof(ObjectClass))]
        sealed class TestRegisteredLater : GISharp.Lib.GObject.Object
        {
            public TestRegisteredLater(IntPtr handle, Transfer ownership)
                : base(handle, ownership) { }
        }

        const string dummyTypeName = "GTypeTestDummyType";
        static GType _dummyGType;

        public static GType GetDummyGType()
        {
            if (_dummyGType == GType.Invalid)
            {
                _dummyGType = g_type_register_static_simple(
                    GType.Object,
                    GMarshal.StringToUtf8Ptr(dummyTypeName),
                    new UIntPtr(256),
                    IntPtr.Zero,
                    new UIntPtr(32),
                    IntPtr.Zero,
                    0
                );
            }

            return _dummyGType;
        }

        [DllImport("gobject-2.0", CallingConvention = CallingConvention.Cdecl)]
        static extern GType g_type_register_static_simple(
            GType parentType,
            IntPtr typeName,
            UIntPtr classSize,
            IntPtr classInit,
            UIntPtr instanceSize,
            IntPtr instanceInit,
            uint flags
        );
    }

    // (a generic class without [GType] of a proxy, of which a class
    // registered in C# is a subclass; it gets GI1101 itself, of a
    // constructor that creates an object)
#pragma warning disable GI1101
    class GTypeTestGenericParent<T> : InitiallyUnowned
    {
        protected GTypeTestGenericParent(PropertyValues values)
            : base(values) { }

        public GTypeTestGenericParent(IntPtr handle, Transfer ownership)
            : base(handle, ownership) { }
    }
#pragma warning restore GI1101

    [GType("GTypeTestSubclassOfGeneric")]
    sealed partial class GTypeTestSubclassOfGeneric : GTypeTestGenericParent<int> { }
}
