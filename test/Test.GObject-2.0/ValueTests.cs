// SPDX-License-Identifier: MIT
// Copyright (c) 2015-2021 David Lechner <david@lechnology.com>

using System;
using System.Runtime.InteropServices;
using GISharp.Lib.GLib;
using GISharp.Lib.GObject;
using GISharp.Runtime;
using NUnit.Framework;
using Object = GISharp.Lib.GObject.Object;

namespace GISharp.Test.GObject
{
    public class ValueTests
    {
        [Test]
        public void TestIntegers()
        {
            // (any integer that fits, e.g. an int literal for a guint or a glong)
            var v = new Value(GType.UInt);
            v.Set(5);
            Assert.That(v.Get(), Is.EqualTo(5u));
            v.Set(5L);
            Assert.That(v.Get(), Is.EqualTo(5u));
            Assert.That(() => v.Set(-1), Throws.ArgumentException);
            Assert.That(() => v.Set("5"), Throws.ArgumentException);
            Assert.That(() => v.Set(5.0), Throws.ArgumentException);
            Assert.That(() => v.Set((object?)null), Throws.ArgumentException);
            v.Unset();
            v = new Value(GType.Long);
            v.Set(5);
            Assert.That(v.Get(), Is.EqualTo(new CLong(5)));
            v.Unset();
            v = new Value(GType.Char);
            Assert.That(() => v.Set(200), Throws.ArgumentException);
            v.Unset();
            v = new Value(GType.Double);
            v.Set(5);
            Assert.That(v.Get(), Is.EqualTo(5.0));
            v.Set(0.5f);
            Assert.That(v.Get(), Is.EqualTo(0.5));
            v.Unset();
        }

        [Test]
        public void TestFlagsAndEnums()
        {
            // (BindingFlags is uint-based, which an int cast failed for)
            var v = new Value(typeof(BindingFlags).ToGType());
            v.Set(BindingFlags.Bidirectional | BindingFlags.SyncCreate);
            Assert.That(v.Get(), Is.EqualTo(BindingFlags.Bidirectional | BindingFlags.SyncCreate));
            v.Set(1);
            Assert.That(v.Get(), Is.EqualTo(BindingFlags.Bidirectional));
            v.Unset();
        }

        [DllImport("gobject-2.0")]
        static extern GType g_boxed_type_register_static(IntPtr name, IntPtr copy, IntPtr free);

        [DllImport("gobject-2.0")]
        static extern void g_value_set_boxed(ref Value value, IntPtr boxed);

        [DllImport("gobject-2.0")]
        static extern IntPtr g_value_get_boxed(in Value value);

        static GType unmanagedBoxedType;

        // a boxed type without a managed type (a string, copied by g_strdup())
        static GType UnmanagedBoxedType
        {
            get
            {
                if (unmanagedBoxedType == GType.Invalid)
                {
                    var glib = NativeLibrary.Load("libglib-2.0.so.0");
                    // (the name is not freed: GLib keeps it)
                    unmanagedBoxedType = g_boxed_type_register_static(
                        Marshal.StringToCoTaskMemUTF8("GISharpTestUnmanagedBoxed"),
                        NativeLibrary.GetExport(glib, "g_strdup"),
                        NativeLibrary.GetExport(glib, "g_free")
                    );
                }
                return unmanagedBoxedType;
            }
        }

        [Test]
        public void TestOwnedValue()
        {
            // (a value without a managed representation is an OwnedValue)
            var v = new Value(UnmanagedBoxedType);
            Assert.That(v.Get(), Is.Null);
            var str = Marshal.StringToCoTaskMemUTF8("abc");
            g_value_set_boxed(ref v, str);
            Marshal.FreeCoTaskMem(str);
            var owned = (OwnedValue)v.Get()!;
            v.Unset();
            Assert.That(owned.ValueGType, Is.EqualTo(UnmanagedBoxedType));
            Assert.That(owned.ToString(), Is.EqualTo("OwnedValue(GISharpTestUnmanagedBoxed)"));
            // (which sets a value of its type, a copy)
            var v2 = new Value(UnmanagedBoxedType);
            v2.Set(owned);
            Assert.That(Marshal.PtrToStringUTF8(g_value_get_boxed(v2)), Is.EqualTo("abc"));
            v2.Unset();
            // (but not one of another type)
            var v3 = new Value(GType.String);
            Assert.That(() => v3.Set(owned), Throws.ArgumentException);
            v3.Unset();
            owned.Dispose();
            Assert.That(() => owned.Get(), Throws.InstanceOf<ObjectDisposedException>());
            owned.Dispose();
        }

        [Test]
        public void TestGetT()
        {
            var v = new Value(GType.UInt, 5u);
            Assert.That(v.Get<int>(), Is.EqualTo(5));
            Assert.That(v.Get<long?>(), Is.EqualTo(5L));
            Assert.That(v.Get<double>(), Is.EqualTo(5.0));
            Assert.That(v.Get<CULong>(), Is.EqualTo(new CULong(5)));
            Assert.That(v.Get<BindingFlags>(), Is.EqualTo((BindingFlags)5));
            Assert.That(() => v.Get<string>(), Throws.InstanceOf<InvalidCastException>());
            v.Unset();
            v = new Value(GType.Int, -1);
            Assert.That(() => v.Get<uint>(), Throws.InstanceOf<OverflowException>());
            v.Unset();
            v = new Value(typeof(BindingFlags).ToGType(), BindingFlags.SyncCreate);
            Assert.That(v.Get<uint>(), Is.EqualTo((uint)BindingFlags.SyncCreate));
            v.Unset();
            v = new Value(GType.String, "s");
            Assert.That(v.Get<string>(), Is.EqualTo("s"));
            using (var utf8 = v.Get<Utf8>())
            {
                Assert.That(utf8.ToString(), Is.EqualTo("s"));
            }
            v.Set((object?)null);
            Assert.That(v.Get<string?>(), Is.Null);
            v.Unset();
            v = new Value(GType.Object);
            Assert.That(() => v.Get<int>(), Throws.InstanceOf<InvalidCastException>());
            Assert.That(v.Get<int?>(), Is.Null);
            v.Unset();
            Assert.That(Value.ConvertTo<int>(5u), Is.EqualTo(5));
            // (checked for the underlying type of an enum, and for a float)
            Assert.That(
                () => Value.ConvertTo<BindingFlags>(-1),
                Throws.InstanceOf<OverflowException>()
            );
            Assert.That(
                () => Value.ConvertTo<float>(1e300),
                Throws.InstanceOf<OverflowException>()
            );
            Assert.That(
                Value.ConvertTo<float>(double.PositiveInfinity),
                Is.EqualTo(float.PositiveInfinity)
            );
        }

        [Test]
        public void TestCopyOfAnotherType()
        {
            var v = new Value(GType.String, "s");
            var v2 = new Value(GType.Int);
            Assert.That(() => v.Copy(ref v2), Throws.ArgumentException);
            var v3 = default(Value);
            Assert.That(() => v.Copy(ref v3), Throws.ArgumentException);
            v.Unset();
            v2.Unset();
        }

        [Test]
        public void TestNullOfValueType()
        {
            // (an ArgumentException, not a NullReferenceException)
            foreach (var type in new[] { GType.Boolean, GType.Type, GType.Int })
            {
                var v = new Value(type);
                Assert.That(() => v.Set((object?)null), Throws.ArgumentException, type.Name);
                v.Unset();
            }
        }

        [Test]
        public void TestNullPointer()
        {
            // (NULL, as a null string or object)
            var v = new Value(GType.Pointer, (IntPtr)1);
            v.Set((object?)null);
            Assert.That(v.Get(), Is.EqualTo(IntPtr.Zero));
            v.Unset();
        }

        [Test]
        public void TestNullString()
        {
            var v = new Value(GType.String, "s");
            v.Set((object?)null);
            Assert.That(v.Get(), Is.Null);
            // (null is Set(object?), not SetInstance(TypeInstance?))
            v.Set("s");
            v.Set(null);
            Assert.That(v.Get(), Is.Null);
            v.Unset();
        }

        [Test]
        public void TestStrv()
        {
            // (a GStrv is a string array, since Strv is abstract)
            var v = new Value(typeof(Strv).ToGType());
            Assert.That(v.Get(), Is.Null);
            v.Set(new[] { "a", "b" });
            Assert.That(v.Get(), Is.EqualTo(new[] { "a", "b" }));
            v.Set(System.Array.Empty<string>());
            Assert.That(v.Get(), Is.Empty);
            v.Set(null);
            Assert.That(v.Get(), Is.Null);
            Assert.That(() => v.Set(new[] { "a", null! }), Throws.ArgumentException);
            v.Unset();
            // (not for another boxed type)
            var v2 = new Value(typeof(Bytes).ToGType());
            Assert.That(() => v2.Set(new[] { "a" }), Throws.ArgumentException);
            v2.Unset();
        }

        [Test]
        public void TestAbstractType()
        {
            // (GInitiallyUnowned is abstract, as the type of a property can be)
            var v = new Value(typeof(InitiallyUnowned).ToGType());
            Assert.That(v.Get(), Is.Null);
            v.Unset();
            // (but not a type that a GValue can't hold)
            Assert.That(() => new Value(GType.Interface), Throws.ArgumentException);
        }

        [Test]
        public void TestBoolean()
        {
            var v = new Value(GType.Boolean);
            Assert.That(v.ValueGType, Is.EqualTo(GType.Boolean));

            Assume.That((bool)v, Is.False);
            Assert.That(v.Get(), Is.False);
            v.Set(true);
            Assert.That((bool)v, Is.True);
            Assert.That(v.Get(), Is.True);

            Assert.That(
                () =>
                {
                    var v2 = new Value(GType.Char);
                    v2.Set(true);
                },
                Throws.ArgumentException
            );
            Assert.That(
                () =>
                {
                    var v2 = new Value(GType.Char);
                    var _ = (bool)v2;
                },
                Throws.InstanceOf<InvalidCastException>()
            );
        }

        [Test]
        public void TestChar()
        {
            var v = new Value(GType.Char);
            Assert.That(v.ValueGType, Is.EqualTo(GType.Char));
            sbyte expected = 1;
            v.Set(expected);
            Assert.That((sbyte)v, Is.EqualTo(expected));
            Assert.That(v.Get(), Is.EqualTo(expected));

            Assert.That(
                () =>
                {
                    var v2 = new Value(GType.Boolean);
                    v2.Set((sbyte)1);
                },
                Throws.ArgumentException
            );
            Assert.That(
                () =>
                {
                    var v2 = new Value(GType.Boolean);
                    var _ = (sbyte)v2;
                },
                Throws.InstanceOf<InvalidCastException>()
            );
        }

        [Test]
        public void TestUChar()
        {
            var v = new Value(GType.UChar);
            Assert.That(v.ValueGType, Is.EqualTo(GType.UChar));
            byte expected = 1;
            v.Set(expected);
            Assert.That((byte)v, Is.EqualTo(expected));
            Assert.That(v.Get(), Is.EqualTo(expected));

            Assert.That(
                () =>
                {
                    var v2 = new Value(GType.Boolean);
                    v2.Set((byte)1);
                },
                Throws.ArgumentException
            );
            Assert.That(
                () =>
                {
                    var v2 = new Value(GType.Boolean);
                    var _ = (byte)v2;
                },
                Throws.InstanceOf<InvalidCastException>()
            );
        }

        [Test]
        public void TestInt()
        {
            var v = new Value(GType.Int);
            Assert.That(v.ValueGType, Is.EqualTo(GType.Int));
            int expected = 1;
            v.Set(expected);
            Assert.That((int)v, Is.EqualTo(expected));
            Assert.That(v.Get(), Is.EqualTo(expected));

            Assert.That(
                () =>
                {
                    var v2 = new Value(GType.Boolean);
                    v2.Set(1);
                },
                Throws.ArgumentException
            );
            Assert.That(
                () =>
                {
                    var v2 = new Value(GType.Boolean);
                    var _ = (int)v2;
                },
                Throws.InstanceOf<InvalidCastException>()
            );
        }

        [Test]
        public void TestUInt()
        {
            var v = new Value(GType.UInt);
            Assert.That(v.ValueGType, Is.EqualTo(GType.UInt));
            uint expected = 1;
            v.Set(expected);
            Assert.That((uint)v, Is.EqualTo(expected));
            Assert.That(v.Get(), Is.EqualTo(expected));

            Assert.That(
                () =>
                {
                    var v2 = new Value(GType.Boolean);
                    v2.Set(1U);
                },
                Throws.ArgumentException
            );
            Assert.That(
                () =>
                {
                    var v2 = new Value(GType.Boolean);
                    var _ = (uint)v2;
                },
                Throws.InstanceOf<InvalidCastException>()
            );
        }

        [Test]
        public void TestLong()
        {
            var v = new Value(GType.Long);
            Assert.That(v.ValueGType, Is.EqualTo(GType.Long));
            CLong expected = new(1);
            v.Set(expected);
            Assert.That((CLong)v, Is.EqualTo(expected));
            Assert.That(v.Get(), Is.EqualTo(expected));

            Assert.That(
                () =>
                {
                    var v2 = new Value(GType.Boolean);
                    v2.Set(1L);
                },
                Throws.ArgumentException
            );
            Assert.That(
                () =>
                {
                    var v2 = new Value(GType.Boolean);
                    var _ = (CLong)v2;
                },
                Throws.InstanceOf<InvalidCastException>()
            );
        }

        [Test]
        public void TestULong()
        {
            var v = new Value(GType.ULong);
            Assert.That(v.ValueGType, Is.EqualTo(GType.ULong));
            CULong expected = new(1);
            v.Set(expected);
            Assert.That((CULong)v, Is.EqualTo(expected));
            Assert.That(v.Get(), Is.EqualTo(expected));

            Assert.That(
                () =>
                {
                    var v2 = new Value(GType.Boolean);
                    v2.Set(1UL);
                },
                Throws.ArgumentException
            );
            Assert.That(
                () =>
                {
                    var v2 = new Value(GType.Boolean);
                    var _ = (CULong)v2;
                },
                Throws.InstanceOf<InvalidCastException>()
            );
        }

        [Test]
        public void TestInt64()
        {
            var v = new Value(GType.Int64);
            Assert.That(v.ValueGType, Is.EqualTo(GType.Int64));
            long expected = 1;
            v.Set(expected);
            Assert.That((long)v, Is.EqualTo(expected));
            Assert.That(v.Get(), Is.EqualTo(expected));

            Assert.That(
                () =>
                {
                    var v2 = new Value(GType.Boolean);
                    v2.Set(1L);
                },
                Throws.ArgumentException
            );
            Assert.That(
                () =>
                {
                    var v2 = new Value(GType.Boolean);
                    var _ = (long)v2;
                },
                Throws.InstanceOf<InvalidCastException>()
            );
        }

        [Test]
        public void TestUInt64()
        {
            var v = new Value(GType.UInt64);
            Assert.That(v.ValueGType, Is.EqualTo(GType.UInt64));
            ulong expected = 1;
            v.Set(expected);
            Assert.That((ulong)v, Is.EqualTo(expected));
            Assert.That(v.Get(), Is.EqualTo(expected));

            Assert.That(
                () =>
                {
                    var v2 = new Value(GType.Boolean);
                    v2.Set(1UL);
                },
                Throws.ArgumentException
            );
            Assert.That(
                () =>
                {
                    var v2 = new Value(GType.Boolean);
                    var _ = (ulong)v2;
                },
                Throws.InstanceOf<InvalidCastException>()
            );
        }

        [Test]
        public void TestFloat()
        {
            var v = new Value(GType.Float);
            Assert.That(v.ValueGType, Is.EqualTo(GType.Float));
            float expected = 1;
            v.Set(expected);
            Assert.That((float)v, Is.EqualTo(expected));
            Assert.That(v.Get(), Is.EqualTo(expected));

            Assert.That(
                () =>
                {
                    var v2 = new Value(GType.Boolean);
                    v2.Set(1.0);
                },
                Throws.ArgumentException
            );
            Assert.That(
                () =>
                {
                    var v2 = new Value(GType.Boolean);
                    var _ = (float)v2;
                },
                Throws.InstanceOf<InvalidCastException>()
            );
        }

        [Test]
        public void TestDouble()
        {
            var v = new Value(GType.Double);
            Assert.That(v.ValueGType, Is.EqualTo(GType.Double));
            double expected = 1;
            v.Set(expected);
            Assert.That((double)v, Is.EqualTo(expected));
            Assert.That(v.Get(), Is.EqualTo(expected));

            Assert.That(
                () =>
                {
                    var v2 = new Value(GType.Boolean);
                    v2.Set(1F);
                },
                Throws.ArgumentException
            );
            Assert.That(
                () =>
                {
                    var v2 = new Value(GType.Boolean);
                    var _ = (double)v2;
                },
                Throws.InstanceOf<InvalidCastException>()
            );
        }

        [GType]
        enum ValueTestEnum
        {
            Value = 1,
        }

        [Test]
        public void TestEnum()
        {
            // Can't have enum without implementation
            Assert.That(() => new Value(GType.Enum), Throws.ArgumentException);

            var gtype = typeof(ValueTestEnum).ToGType();
            Assume.That(gtype.Fundamental, Is.EqualTo(GType.Enum));
            var v = new Value(gtype);
            Assert.That(v.ValueGType, Is.EqualTo(gtype));
            var expected = ValueTestEnum.Value;
            v.Set(expected);
            // Assert.That ((ValueTestEnum)v, Is.EqualTo (expected));
            Assert.That(v.Get(), Is.EqualTo(expected));

            Assert.That(
                () =>
                {
                    var v2 = new Value(GType.Boolean);
                    v2.Set(ValueTestEnum.Value);
                },
                Throws.ArgumentException
            );
            // Assert.That (() => (ValueTestEnum)v2, Throws.InstanceOf<InvalidCastException> ());
        }

        [Flags, GType]
        enum ValueTestFlags
        {
            Value = 2,
        }

        [Test]
        public void TestFlags()
        {
            // Can't have flags without implementation
            Assert.That(() => new Value(GType.Flags), Throws.ArgumentException);

            var gtype = typeof(ValueTestFlags).ToGType();
            Assume.That(gtype.Fundamental, Is.EqualTo(GType.Flags));
            var v = new Value(gtype);
            Assert.That(v.ValueGType, Is.EqualTo(gtype));
            var expected = ValueTestFlags.Value;
            v.Set(expected);
            // Assert.That ((ValueTestFlags)v, Is.EqualTo (expected));
            Assert.That(v.Get(), Is.EqualTo(expected));

            Assert.That(
                () =>
                {
                    var v2 = new Value(GType.Boolean);
                    v2.Set(ValueTestFlags.Value);
                },
                Throws.ArgumentException
            );
            // Assert.That (() => (ValueTestFlags)v2, Throws.InstanceOf<InvalidCastException> ());
        }

        [GType]
        enum ValueTestUIntEnum : uint
        {
            Low = 1,
            High = 0x80000000,
        }

        enum ValueTestLongEnum : long
        {
            High = 0x80000000,
        }

        [Flags]
        enum ValueTestShortFlags : short
        {
            All = -1,
        }

        [Flags, GType]
        enum ValueTestIntFlags
        {
            Low = 1,
            High = int.MinValue,
        }

        [Test]
        public void TestEnumAndFlagsWithHighBit()
        {
            // (the gint of a GEnum and the guint of a GFlags are the bits of
            // a uint-based enum's value or an int-based enum's value)
            var enumType = typeof(ValueTestUIntEnum).ToGType();
            var v = new Value(enumType);
            v.Set(ValueTestUIntEnum.High);
            Assert.That(v.Get(), Is.EqualTo(ValueTestUIntEnum.High));
            Assert.That(v.Get<ValueTestUIntEnum>(), Is.EqualTo(ValueTestUIntEnum.High));
            Assert.That(v.Get<int>(), Is.EqualTo(int.MinValue));
            Assert.That(v.Get<uint>(), Is.EqualTo(0x80000000));
            // (only of a uint-based enum: a long-based one is checked)
            Assert.That(() => v.Set(ValueTestLongEnum.High), Throws.ArgumentException);
            v.Unset();
            Assert.That(
                GISharp.Lib.GObject.Enum.ToString(enumType, ValueTestUIntEnum.High),
                Is.EqualTo("High")
            );
            using var enumSpec = new ParamSpecEnum(
                "e",
                null,
                null,
                enumType,
                ValueTestUIntEnum.High,
                ParamFlags.Readwrite
            );
            Assert.That(enumSpec.DefaultValue, Is.EqualTo(ValueTestUIntEnum.High));

            var flagsType = typeof(ValueTestIntFlags).ToGType();
            v = new Value(flagsType);
            v.Set(ValueTestIntFlags.High | ValueTestIntFlags.Low);
            Assert.That(v.Get(), Is.EqualTo(ValueTestIntFlags.High | ValueTestIntFlags.Low));
            Assert.That(v.Get<uint>(), Is.EqualTo(0x80000001));
            Assert.That(v.Get<int>(), Is.EqualTo(int.MinValue + 1));
            // (only of an int-based enum: a short-based one is checked)
            Assert.That(() => v.Set(ValueTestShortFlags.All), Throws.ArgumentException);
            v.Unset();
            Assert.That(Flags.ToString(flagsType, ValueTestIntFlags.High), Is.EqualTo("High"));
            using var flagsSpec = new ParamSpecFlags(
                "f",
                null,
                null,
                flagsType,
                ValueTestIntFlags.High,
                ParamFlags.Readwrite
            );
            Assert.That(flagsSpec.DefaultValue, Is.EqualTo(ValueTestIntFlags.High));
        }

        [Test]
        public void TestString()
        {
            var v = new Value(GType.String);
            Assert.That(v.ValueGType, Is.EqualTo(GType.String));
            var expected = "1";
            v.Set(expected);
            Assert.That((string?)v, Is.EqualTo(expected));
            Assert.That(v.Get(), Is.EqualTo(expected));

            Assert.That(
                () =>
                {
                    var v2 = new Value(GType.Boolean);
                    v2.Set("1");
                },
                Throws.ArgumentException
            );
            Assert.That(
                () =>
                {
                    var v2 = new Value(GType.Boolean);
                    var _ = (string?)v2;
                },
                Throws.InstanceOf<InvalidCastException>()
            );
        }

        [Test]
        public void TestParam()
        {
            var v = new Value(typeof(ParamSpecBoolean).ToGType());
            Assert.That(v.ValueGType, Is.Not.EqualTo(GType.Param));
            Assert.That(v.ValueGType.Fundamental, Is.EqualTo(GType.Param));
            using var expected = new ParamSpecBoolean("test", "test", "test", false, default);
            v.Set(expected);
            Assert.That((ParamSpec?)v, Is.EqualTo(expected));
            Assert.That(v.Get(), Is.EqualTo(expected));

            Assert.That(
                () =>
                {
                    var v2 = new Value(GType.Boolean);
                    v2.Set(expected);
                },
                Throws.ArgumentException
            );
            Assert.That(
                () =>
                {
                    var v2 = new Value(GType.Boolean);
                    var _ = (ParamSpec?)v2;
                },
                Throws.InstanceOf<InvalidCastException>()
            );
        }

        [Test]
        public void TestBoxed()
        {
            var v = new Value(typeof(MainContext).ToGType());
            Assert.That(v.ValueGType, Is.Not.EqualTo(GType.Boxed));
            Assert.That(v.ValueGType.Fundamental, Is.EqualTo(GType.Boxed));
            using var expected = MainContext.Default;
            v.Set(expected);
            Assert.That((Boxed?)v, Is.EqualTo(expected));
            Assert.That(v.Get(), Is.EqualTo(expected));

            Assert.That(
                () =>
                {
                    var v2 = new Value(GType.Boolean);
                    v2.Set(IntPtr.Zero);
                },
                Throws.ArgumentException
            );
            Assert.That(
                () =>
                {
                    var v2 = new Value(GType.Boolean);
                    var _ = (Boxed?)v2;
                },
                Throws.InstanceOf<InvalidCastException>()
            );
        }

        [Test]
        public void TestPointer()
        {
            var v = new Value(GType.Pointer);
            Assert.That(v.ValueGType, Is.EqualTo(GType.Pointer));
            var expected = (IntPtr)1;
            v.Set(expected);
            Assert.That((IntPtr)v, Is.EqualTo(expected));
            Assert.That(v.Get(), Is.EqualTo(expected));

            Assert.That(
                () =>
                {
                    var v2 = new Value(GType.Boolean);
                    v2.Set(IntPtr.Zero);
                },
                Throws.ArgumentException
            );
            Assert.That(
                () =>
                {
                    var v2 = new Value(GType.Boolean);
                    var _ = (IntPtr)v2;
                },
                Throws.InstanceOf<InvalidCastException>()
            );
        }

        [Test]
        public void TestObject()
        {
            var v = new Value(GType.Object);
            Assert.That(v.ValueGType, Is.EqualTo(GType.Object));
            using var expected = new Object();
            v.Set(expected);
            Assert.That((Object?)v, Is.EqualTo(expected));
            Assert.That(v.Get(), Is.EqualTo(expected));

            Assert.That(
                () =>
                {
                    var v2 = new Value(GType.Boolean);
                    v2.Set(expected);
                },
                Throws.ArgumentException
            );
            Assert.That(
                () =>
                {
                    var v2 = new Value(GType.Boolean);
                    var _ = (Object?)v2;
                },
                Throws.InstanceOf<InvalidCastException>()
            );
        }

        [Test]
        public void TestType()
        {
            var v = new Value(GType.Type);
            Assert.That(v.ValueGType, Is.EqualTo(GType.Type));
            var expected = GType.None;
            v.Set(expected);
            Assert.That((GType)v, Is.EqualTo(expected));
            Assert.That(v.Get(), Is.EqualTo(expected));

            Assert.That(
                () =>
                {
                    var v2 = new Value(GType.Boolean);
                    v2.Set(GType.Boolean);
                },
                Throws.ArgumentException
            );
            Assert.That(
                () =>
                {
                    var v2 = new Value(GType.Boolean);
                    var _ = (GType)v2;
                },
                Throws.InstanceOf<InvalidCastException>()
            );
        }

        [Test]
        public void TestVariant()
        {
            var v = new Value(GType.Variant);
            Assert.That(v.ValueGType, Is.EqualTo(GType.Variant));
            using var expected = (Variant)1;
            v.Set(expected);
            Assert.That((Variant?)v, Is.EqualTo(expected));
            Assert.That(v.Get(), Is.EqualTo(expected));

            Assert.That(
                () =>
                {
                    var v2 = new Value(GType.Boolean);
                    v2.Set(expected);
                },
                Throws.ArgumentException
            );
            Assert.That(
                () =>
                {
                    var v2 = new Value(GType.Boolean);
                    var _ = (Variant?)v2;
                },
                Throws.InstanceOf<InvalidCastException>()
            );
        }
    }
}
