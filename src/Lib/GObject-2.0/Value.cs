// SPDX-License-Identifier: MIT
// Copyright (c) 2015-2021 David Lechner <david@lechnology.com>

using System;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using GISharp.Lib.GLib;
using GISharp.Runtime;

namespace GISharp.Lib.GObject
{
    [DebuggerDisplay("{ToString()}")]
    unsafe partial struct Value
    {
        /// <summary>
        /// The maximum number of #GTypeCValues which can be collected for a
        /// single #GValue.
        /// </summary>
        const int CollectFormatMaxLength = 8;

        /// <summary>
        /// If passed to G_VALUE_COLLECT(), allocated data won't be copied
        /// but used verbatim. This does not affect ref-counted types like
        /// objects.
        /// </summary>
        const int NocopyContents = 134217728;

        /// <summary>
        /// Gets the value as <paramref name="type"/>, which may also be a
        /// native string type for a string (<see cref="Utf8"/> or
        /// <see cref="Filename"/>), which <see cref="Get()"/> returns as
        /// <see cref="string"/>, or a generic proxy of a generic container
        /// (e.g. <see cref="PtrArray{T}"/> of a GPtrArray), which
        /// <see cref="Get()"/> can't choose, or a <see cref="Strv{T}"/> of a
        /// GStrv, which <see cref="Get()"/> returns as a string array.
        /// A string as a <see cref="Filename"/> is a copy of its bytes,
        /// which needn't be UTF-8, under any filename encoding (unlike
        /// <see cref="Filename(string)"/> of the <see cref="string"/> of
        /// <see cref="Get()"/>, which converts it from UTF-8).
        /// </summary>
        /// <remarks>
        /// GLib doesn't know the types of the elements of a container, so
        /// they must be those of the proxy: e.g. a GPtrArray of objects read
        /// as a <see cref="PtrArray{T}"/> of <see cref="Utf8"/> is read
        /// wrongly. Only the size of the elements of a GArray is checked.
        /// </remarks>
        public object? Get(Type type)
        {
            ArgumentNullException.ThrowIfNull(type);
            AssertInitialized();
            if (IsBoxedProxy(ValueGType, type))
            {
                CheckElementSize(type);
                return GetBoxed(type);
            }
            if (type == typeof(Filename) && ValueGType.Fundamental == GType.String)
            {
                // (a copy of its bytes, which needn't be UTF-8, not of the
                // string of Get(), which replaces those that aren't)
                fixed (Value* value_ = &this)
                {
                    var ret = g_value_get_string(value_);
                    return ret is null ? null : new Filename((IntPtr)ret, Transfer.None);
                }
            }
            return ConvertString(Get(), type);
        }

        [DllImport("glib-2.0", CallingConvention = CallingConvention.Cdecl)]
        static extern uint g_array_get_element_size(IntPtr array);

        /// <summary>
        /// Throws if <paramref name="type"/> is an <see cref="Array{T}"/>
        /// whose T is not of the size of the elements of the GArray of this
        /// value, which it would read wrongly, or past its end.
        /// </summary>
        void CheckElementSize(Type type)
        {
            if (type.GetGenericTypeDefinition() != typeof(Array<>))
            {
                // (a PtrArray<T> or HashTable<TKey, TValue> holds pointers,
                // whose types GLib doesn't know)
                return;
            }
            fixed (Value* value_ = &this)
            {
                var array_ = g_value_get_boxed(value_);
                GMarshal.PopUnhandledException();
                if (array_ == IntPtr.Zero)
                {
                    return;
                }
                var elementSize = g_array_get_element_size(array_);
                var elementType = type.GetGenericArguments()[0];
                var size = RuntimeHelpers.SizeOf(elementType.TypeHandle);
                if (elementSize != size)
                {
                    throw new InvalidCastException(
                        $"The GArray has elements of {elementSize} bytes, which can't be read as {type}, of {size} bytes."
                    );
                }
            }
        }

        /// <summary>
        /// Whether a value of <paramref name="gtype"/> is read as
        /// <paramref name="type"/>, a generic proxy of a generic container
        /// (e.g. <see cref="PtrArray{T}"/>, of any T, of a GPtrArray), or a
        /// <see cref="Strv{T}"/> of a GStrv (which <see cref="Get()"/>
        /// reads as a string array), that can wrap a handle.
        /// </summary>
        static bool IsBoxedProxy(GType gtype, Type type) =>
            gtype.Fundamental == GType.Boxed
            && type.IsGenericType
            && boxedProxies.GetOrAdd((gtype, type), static key =>
                !key.Type.IsAbstract
                && !key.Type.ContainsGenericParameters
                && TypeExtensions.TryToType(key.GType, out var managedType)
                && (IsGenericContainer(managedType) || managedType == typeof(Strv))
                && key.Type.IsSubclassOf(managedType)
            )
            // (not cached: its factory can be registered later)
            && Opaque.TryGetFactory(type, out _);

        static readonly System.Collections.Concurrent.ConcurrentDictionary<
            (GType GType, Type Type),
            bool
        > boxedProxies = new();

        /// <summary>
        /// Whether <paramref name="type"/> is the abstract managed type of a
        /// generic container, which only a generic proxy of it (as
        /// <see cref="PtrArray{T}"/>), of the declared T, can wrap.
        /// </summary>
        static bool IsGenericContainer(Type type) =>
            type == typeof(PtrArray)
            || type == typeof(GISharp.Lib.GLib.Array)
            || type == typeof(HashTable);

        /// <summary>
        /// Converts a string (as returned by <see cref="Get()"/>) to a native
        /// string type if <paramref name="type"/> is one, a string array (of
        /// a GStrv) to a <see cref="Strv{T}"/> if it is one, and a boxed value
        /// that has no other managed representation (an
        /// <see cref="OwnedValue"/>, e.g. a GPtrArray) to
        /// <paramref name="type"/> if it is a generic proxy of it (e.g.
        /// <see cref="PtrArray{T}"/>).
        /// </summary>
        internal static object? ConvertString(object? value, Type type)
        {
            if (
                value is OwnedValue { IsDisposed: false } owned
                && IsBoxedProxy(owned.ValueGType, type)
            )
            {
                return owned.Get(type);
            }
            if (
                value is string[] strings
                && type.IsGenericType
                && type.GetGenericTypeDefinition() == typeof(Strv<>)
                && !strings.Contains(null)
            )
            {
                // (a GStrv, as Get() returns it, as a Strv<T>: a copy, in
                // UTF-8, of the strings)
                return Strv.FromStrings(type, strings);
            }
            if (value is string str)
            {
                if (type == typeof(Utf8))
                {
                    return new Utf8(str);
                }
                if (type == typeof(Filename))
                {
                    return new Filename(str);
                }
            }
            return value;
        }

        /// <summary>
        /// Gets the value.
        /// </summary>
        /// <remarks>
        /// Strings are returned as <see cref="string"/>, numbers as the CLR
        /// type of their GType (e.g. <see cref="uint"/> for a guint, see
        /// <see cref="Get{T}()"/> to convert them), an enum or flags without
        /// a managed type as its <see cref="int"/> or <see cref="uint"/>
        /// value, a GStrv as a <see cref="string"/> array, and a value that
        /// has no other managed representation (e.g. a boxed type without a
        /// managed type, or a generic container, as a GPtrArray, which
        /// <see cref="Get(Type)"/> reads as a <see cref="PtrArray{T}"/>) as
        /// an <see cref="OwnedValue"/> (a copy).
        /// </remarks>
        public object? Get()
        {
            AssertInitialized();
            var gtype = ValueGType.Fundamental;
            if (gtype == GType.Boolean)
            {
                return Boolean;
            }
            if (gtype == GType.Boxed)
            {
                return BoxedObject;
            }
            if (gtype == GType.Char)
            {
                return Char;
            }
            if (gtype == GType.UChar)
            {
                return UChar;
            }
            if (gtype == GType.Double)
            {
                return Double;
            }
            if (gtype == GType.Float)
            {
                return Float;
            }
            if (gtype == GType.Enum)
            {
                // (the value, of an enum without a managed type)
                return TypeExtensions.TryToType(ValueGType, out var enumType)
                    ? System.Enum.ToObject(enumType, Enum)
                    : Enum;
            }
            if (gtype == GType.Flags)
            {
                return TypeExtensions.TryToType(ValueGType, out var flagsType)
                    ? System.Enum.ToObject(flagsType, Flags)
                    : Flags;
            }
            if (gtype == GType.Int)
            {
                return Int;
            }
            if (gtype == GType.UInt)
            {
                return UInt;
            }
            if (gtype == GType.Int64)
            {
                return Int64;
            }
            if (gtype == GType.UInt64)
            {
                return UInt64;
            }
            if (gtype == GType.Long)
            {
                return Long;
            }
            if (gtype == GType.ULong)
            {
                return ULong;
            }
            if (gtype == GType.Object)
            {
                return Object;
            }
            if (IsObjectInterface)
            {
                return GetObjectOfInterface();
            }
            if (gtype == GType.Param)
            {
                return Param;
            }
            if (ValueGType == GType.Type)
            {
                // GType has fundamental type of void, so we can't check the
                // fundamental type here and also the check has to be before
                // Pointer (which is void)
                return GType;
            }
            if (gtype == GType.Pointer)
            {
                return Pointer;
            }
            if (gtype == GType.String)
            {
                return String;
            }
            if (gtype == GType.Variant)
            {
                return Variant;
            }
            if (TryGetTypeInstance(out var instance))
            {
                return instance;
            }
            // (no other managed representation, e.g. a custom fundamental
            // type: a copy that keeps the value and its GType)
            return new OwnedValue(this);
        }

        /// <summary>
        /// Gets the value converted to <typeparamref name="T"/>.
        /// </summary>
        /// <remarks>
        /// Unlike a cast of the result of <see cref="Get()"/>, numbers are
        /// converted (checked) to the requested numeric type, e.g.
        /// <c>Get&lt;int&gt;()</c> of a guint, and enums and flags to and
        /// from integers. A string is converted to <see cref="Utf8"/> if
        /// <typeparamref name="T"/> is one, or copied (its bytes) to a
        /// <see cref="Filename"/> (see <see cref="Get(Type)"/>). A
        /// generic container (e.g. a GPtrArray) is read only as a generic
        /// proxy of it (e.g. <see cref="PtrArray{T}"/>, see
        /// <see cref="Get(Type)"/>), not as its abstract type or an
        /// interface, and a GStrv as a <see cref="Strv{T}"/> if
        /// <typeparamref name="T"/> is one (a copy of its bytes).
        /// </remarks>
        /// <exception cref="InvalidCastException">
        /// The value can't be converted to <typeparamref name="T"/>.
        /// </exception>
        /// <exception cref="OverflowException">
        /// The number doesn't fit in <typeparamref name="T"/>.
        /// </exception>
        public T Get<T>()
        {
            // (the gint of a GEnum, or the guint of a GFlags, as it is, not
            // converted from the value of its enum type, e.g. a uint-based
            // enum's value that has the high bit)
            var target = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);
            if (target == typeof(int) && gType.Fundamental == GType.Enum)
            {
                return (T)(object)Enum;
            }
            if (target == typeof(uint) && gType.Fundamental == GType.Flags)
            {
                return (T)(object)Flags;
            }
            var value = Get(typeof(T));
            try
            {
                return ConvertTo<T>(value, gType);
            }
            catch
            {
                // (a copy that isn't returned, e.g. of a generic container
                // for a type that isn't a generic proxy of it)
                (value as OwnedValue)?.Dispose();
                throw;
            }
        }

        /// <summary>
        /// Converts a value as returned by <see cref="Get()"/> (e.g. of
        /// <see cref="Object.GetProperty(string)"/>) to
        /// <typeparamref name="T"/>, as <see cref="Get{T}()"/> does, but
        /// from the value that <see cref="Get()"/> returns: e.g. a GStrv
        /// from a string array, to a <see cref="Strv{T}"/> of a copy of its
        /// strings in UTF-8 (which must not be null).
        /// </summary>
        /// <exception cref="InvalidCastException">
        /// The value can't be converted to <typeparamref name="T"/>.
        /// </exception>
        /// <exception cref="OverflowException">
        /// The number doesn't fit in <typeparamref name="T"/>.
        /// </exception>
        public static T ConvertTo<T>(object? value) => ConvertTo<T>(value, GType.Invalid);

        // (a struct of a binding, of a boxed GType, not an enum)
        static bool IsProxyStruct(Type type) =>
            type.IsValueType
            && !type.IsEnum
            && System.Reflection.CustomAttributeExtensions.GetCustomAttribute<GTypeAttribute>(type)
                is { IsProxyForUnmanagedType: true };

        static T ConvertTo<T>(object? value, GType gtype)
        {
            if (value is T t)
            {
                return t;
            }
            var target = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);
            var of = gtype == GType.Invalid ? "" : $" of GType {gtype.Name}";
            if (value is null)
            {
                if (!typeof(T).IsValueType || target != typeof(T) || IsProxyStruct(target))
                {
                    // (of a proxy struct, NULL of a boxed GValue, e.g. a
                    // boxed ParamSpec's default, or g_object_set() with
                    // NULL: default(T), as the struct can't be null)
                    return default!;
                }
                throw new InvalidCastException(
                    $"The value{of} is null, which {typeof(T)} can't be; use {typeof(T)}? instead."
                );
            }
            if (ConvertString(value, target) is T str)
            {
                return str;
            }
            try
            {
                object? converted = target switch
                {
                    _ when target == typeof(sbyte) => ToInteger<sbyte>(value),
                    _ when target == typeof(byte) => ToInteger<byte>(value),
                    _ when target == typeof(short) => ToInteger<short>(value),
                    _ when target == typeof(ushort) => ToInteger<ushort>(value),
                    _ when target == typeof(int) => ToInteger<int>(value),
                    _ when target == typeof(uint) => ToInteger<uint>(value),
                    _ when target == typeof(long) => ToInteger<long>(value),
                    _ when target == typeof(ulong) => ToInteger<ulong>(value),
                    _ when target == typeof(nint) => ToInteger<nint>(value),
                    _ when target == typeof(nuint) => ToInteger<nuint>(value),
                    _ when target == typeof(CLong) => new CLong(ToInteger<nint>(value)),
                    _ when target == typeof(CULong) => new CULong(ToInteger<nuint>(value)),
                    _ when target == typeof(double) => ToFloatingPoint<double>(value),
                    _ when target == typeof(float) => ToFloatingPoint<float>(value),
                    { IsEnum: true } when GetInteger(value) is { } bits => System.Enum.ToObject(
                        target,
                        ToEnumValue(target, bits)
                    ),
                    _ => null,
                };
                if (converted is T result)
                {
                    return result;
                }
            }
            catch (InvalidCastException)
            {
                // (the message below says more)
            }
            // (a generic container, e.g. a GPtrArray, is read only as a
            // generic proxy of it, of the declared T, which has a factory)
            var hint =
                value is OwnedValue { IsDisposed: false } owned
                && TypeExtensions.TryToType(owned.ValueGType, out var managedType)
                && IsGenericContainer(managedType)
                    ? typeof(T).IsGenericType
                    && !typeof(T).IsAbstract
                    && typeof(T).IsSubclassOf(managedType)
                        ? $"; {Opaque.NoFactory(typeof(T)).Message}"
                        : $"; read it as a generic {managedType} of the type of its elements (that can wrap a handle)"
                    : "";
            throw new InvalidCastException(
                $"The value{of} is a {value.GetType()}, which can't be converted to {typeof(T)}{hint}."
            );
        }

        /// <summary>
        /// Gets the object of a value of an interface type, which implements
        /// the managed interface: its proxy, or a view of it (see
        /// Object.GetView()), e.g. an IInitable of a GCharsetConverter, whose
        /// proxy is an IConverter.
        /// </summary>
        object? GetObjectOfInterface()
        {
            if (
                !TypeExtensions.TryToType(gType, out var interfaceType)
                || !interfaceType.IsInterface
            )
            {
                return Object;
            }
            fixed (Value* value_ = &this)
            {
                var ret_ = g_value_get_object(value_);
                GMarshal.PopUnhandledException();
                return Opaque.GetInstance(interfaceType, (IntPtr)ret_, Transfer.None);
            }
        }

        /// <summary>
        /// Tests if the value holds an interface whose instances are objects
        /// (it has GObject as a prerequisite, e.g. GIcon), which is held as an
        /// object (g_value_get_object()).
        /// </summary>
        readonly bool IsObjectInterface =>
            gType.Fundamental == GType.Interface && gType.IsA(GType.Object);

        // the value holds an instance of a fundamental type of a library, as
        // GtkExpression
        readonly bool IsInstance =>
            gType.Fundamental is var type
            && type != GType.Object
            && type != GType.Param
            && type.IsInstantiatable;

        /// <summary>
        /// Gets the instance of a fundamental type of a library, as
        /// GtkExpression, if it has a managed type.
        /// </summary>
        bool TryGetTypeInstance(out TypeInstance? instance)
        {
            instance = null;
            if (!IsInstance || !TypeExtensions.TryToType(ValueGType, out _))
            {
                return false;
            }
            fixed (Value* value_ = &this)
            {
                var instance_ = (TypeInstance.UnmanagedStruct*)g_value_peek_pointer(value_);
                GMarshal.PopUnhandledException();
                if (instance_ is null)
                {
                    return true;
                }
                // (of the most derived class with a managed type)
                var type = instance_->GClass->GType;
                Type? managedType;
                while (!TypeExtensions.TryToType(type, out managedType))
                {
                    type = type.Parent;
                }
                instance = (TypeInstance?)
                    Opaque.GetInstance(managedType, (IntPtr)instance_, Transfer.None);
                return true;
            }
        }

        [DllImport("gobject-2.0", CallingConvention = CallingConvention.Cdecl)]
        static extern IntPtr* g_type_value_table_peek(GType type);

        /// <summary>
        /// Sets the value to an instance of a fundamental type of a library,
        /// as GtkExpression, with the function of the type that varargs
        /// functions as g_object_set() use.
        /// </summary>
        void SetTypeInstance(TypeInstance instance)
        {
            if (!IsInstance || !instance.GetGType().IsA(ValueGType))
            {
                throw new InvalidCastException($"it is a {instance.GetGType().Name}");
            }
            // (GTypeValueTable.collect_value, the sixth of its fields)
            var collect = (delegate* unmanaged[Cdecl]<Value*, uint, long*, uint, IntPtr>)
                g_type_value_table_peek(ValueGType)[5];
            var value = new Value(ValueGType);
            try
            {
                // (a GTypeCValue, a union of 8 bytes)
                long cValue = 0;
                *(IntPtr*)&cValue = instance.UnsafeHandle;
                var error_ = collect(&value, 1, &cValue, 0);
                GMarshal.PopUnhandledException();
                GC.KeepAlive(instance);
                if (error_ != IntPtr.Zero)
                {
                    throw new InvalidCastException(GMarshal.PtrToStringUTF8AndFree(error_));
                }
                fixed (Value* value_ = &this)
                {
                    g_value_copy(&value, value_);
                    GMarshal.PopUnhandledException();
                }
            }
            finally
            {
                value.Unset();
            }
        }

        /// <summary>
        /// Sets the value, which holds a GValue, to a GValue of the GType of
        /// the managed value (e.g. of an object's class) that holds it.
        /// </summary>
        void SetGValueOf(object obj)
        {
            GType type;
            try
            {
                type = obj switch
                {
                    string => GType.String,
                    string[] => typeof(Strv).ToGType(),
                    OwnedValue owned => owned.ValueGType,
                    _ => obj.GetGType(),
                };
            }
            catch (ArgumentException ex)
            {
                // (e.g. a short, which could be of several GTypes)
                throw new ArgumentException(
                    $"Can't set a {obj.GetType()} to a value of GValue, since it has no GType: use an OwnedValue of the GType that it is to have",
                    nameof(obj),
                    ex
                );
            }
            var value = new Value(type);
            try
            {
                value.Set(obj);
                fixed (Value* value_ = &this)
                {
                    g_value_set_boxed(value_, (IntPtr)(&value));
                    GMarshal.PopUnhandledException();
                }
            }
            finally
            {
                value.Unset();
            }
        }

        /// <summary>
        /// Sets the value.
        /// </summary>
        /// <remarks>
        /// A value that holds a GValue, e.g. an argument of a signal as
        /// <c>GtkDropTarget::drop</c>, is set to one that holds
        /// <paramref name="obj"/>, of the GType of its type.
        /// </remarks>
        public void Set(object? obj)
        {
            AssertInitialized();
            if (
                obj is not (null or Value)
                && gType.Fundamental == GType.Boxed
                && ValueGType == typeof(Value).ToGType()
                && (obj as OwnedValue)?.ValueGType != ValueGType
            )
            {
                // (a value that holds a GValue, e.g. a parameter of a signal
                // that handlers get as an object?)
                SetGValueOf(obj);
                return;
            }
            if (obj is OwnedValue owned)
            {
                // (e.g. a value that has no other managed representation)
                owned.CopyTo(ref this);
                return;
            }
            var fundamentalType = gType.Fundamental;
            try
            {
                if (fundamentalType == GType.Boolean)
                {
                    Boolean = Unbox<bool>(obj);
                }
                else if (fundamentalType == GType.Boxed)
                {
                    BoxedObject = obj;
                }
                else if (fundamentalType == GType.Char)
                {
                    Char = ToInteger<sbyte>(obj);
                }
                else if (fundamentalType == GType.UChar)
                {
                    UChar = ToInteger<byte>(obj);
                }
                else if (fundamentalType == GType.Double)
                {
                    Double = ToFloatingPoint<double>(obj);
                }
                else if (fundamentalType == GType.Float)
                {
                    Float = ToFloatingPoint<float>(obj);
                }
                else if (fundamentalType == GType.Enum)
                {
                    Enum = ToEnum(obj);
                }
                else if (fundamentalType == GType.Flags)
                {
                    Flags = ToFlags(obj);
                }
                else if (fundamentalType == GType.Int)
                {
                    Int = ToInteger<int>(obj);
                }
                else if (fundamentalType == GType.UInt)
                {
                    UInt = ToInteger<uint>(obj);
                }
                else if (fundamentalType == GType.Int64)
                {
                    Int64 = ToInteger<long>(obj);
                }
                else if (fundamentalType == GType.UInt64)
                {
                    UInt64 = ToInteger<ulong>(obj);
                }
                else if (fundamentalType == GType.Long)
                {
                    Long = new CLong(ToInteger<nint>(obj));
                }
                else if (fundamentalType == GType.ULong)
                {
                    ULong = new CULong(ToInteger<nuint>(obj));
                }
                else if (fundamentalType == GType.Object || IsObjectInterface)
                {
                    Object = (Object?)obj;
                }
                else if (fundamentalType == GType.Param)
                {
                    Param = (ParamSpec?)obj;
                }
                else if (ValueGType == GType.Type)
                {
                    // GType has fundamental type of void, so this check must
                    // be before Pointer and not check the fundamental GType
                    GType = Unbox<GType>(obj);
                }
                else if (fundamentalType == GType.Pointer)
                {
                    Pointer = obj is null ? IntPtr.Zero : Unbox<IntPtr>(obj);
                }
                else if (fundamentalType == GType.String)
                {
                    if (obj is null or string)
                    {
                        String = (string?)obj;
                    }
                    else if (obj is Utf8 utf8)
                    {
                        fixed (Value* value_ = &this)
                        {
                            g_value_set_string(value_, (byte*)utf8.UnsafeHandle);
                            GMarshal.PopUnhandledException();
                        }
                        GC.KeepAlive(utf8);
                    }
                    else if (obj is Filename filename)
                    {
                        // (G_TYPE_STRING may hold file names, which are not
                        // necessarily UTF-8)
                        fixed (Value* value_ = &this)
                        {
                            g_value_set_string(value_, (byte*)filename.UnsafeHandle);
                            GMarshal.PopUnhandledException();
                        }
                        GC.KeepAlive(filename);
                    }
                    else if (obj?.GetType() == typeof(UnownedUtf8))
                    {
                        // It is not possible to cast to UnownedUtf8 since it
                        // is a ref struct. Reflection got us into this situation,
                        // so reflection is the only way out.
                        var utf8_ = (byte*)(IntPtr)unownedUtf8HandleProperty.GetValue(obj)!;
                        fixed (Value* value_ = &this)
                        {
                            g_value_set_string(value_, utf8_);
                            GMarshal.PopUnhandledException();
                        }
                    }
                    else if (obj?.GetType() == typeof(NullableUnownedUtf8))
                    {
                        // It is not possible to cast to NullableUnownedUtf8 since it
                        // is a ref struct. Reflection got us into this situation,
                        // so reflection is the only way out.
                        var utf8_ = (byte*)(IntPtr)nullableUnownedUtf8HandleProperty.GetValue(obj)!;
                        fixed (Value* value_ = &this)
                        {
                            g_value_set_string(value_, utf8_);
                            GMarshal.PopUnhandledException();
                        }
                    }
                    else
                    {
                        throw new InvalidCastException();
                    }
                }
                else if (fundamentalType == GType.Variant)
                {
                    Variant = (Variant?)obj;
                }
                else if (obj is TypeInstance instance)
                {
                    SetTypeInstance(instance);
                }
                else if (obj is null && IsInstance)
                {
                    Reset();
                }
                else
                {
                    throw new GTypeException(
                        $"There is no managed representation of GType {gType.Name}: set it from an {nameof(OwnedValue)}."
                    );
                }
            }
            catch (Exception ex) when (ex is InvalidCastException or OverflowException)
            {
                var what = obj is null ? "null" : $"a {obj.GetType()}";
                throw new ArgumentException(
                    $"Can't set {what} to a value of {gType.Name}: {ex.Message}",
                    nameof(obj),
                    ex
                );
            }
        }

        /// <summary>
        /// Unboxes a value of a value type, with an InvalidCastException (not a
        /// NullReferenceException) for null.
        /// </summary>
        static T Unbox<T>(object? obj)
            where T : struct =>
            obj is T t
                ? t
                : throw new InvalidCastException(
                    $"Expecting a {typeof(T)}, not {obj?.GetType().ToString() ?? "null"}."
                );

        /// <summary>
        /// Gets the value of an integer (of any integer type, including
        /// <see cref="CLong"/> and <see cref="CULong"/>) or an enum, or
        /// <c>null</c> if <paramref name="obj"/> is neither.
        /// </summary>
        static Int128? GetInteger(object? obj) =>
            obj switch
            {
                sbyte x => x,
                byte x => x,
                short x => x,
                ushort x => x,
                int x => x,
                uint x => x,
                long x => x,
                ulong x => x,
                nint x => x,
                nuint x => x,
                CLong x => x.Value,
                CULong x => x.Value,
                System.Enum x => System.Enum.GetUnderlyingType(x.GetType()) == typeof(ulong)
                    ? Convert.ToUInt64(x, System.Globalization.CultureInfo.InvariantCulture)
                    : Convert.ToInt64(x, System.Globalization.CultureInfo.InvariantCulture),
                _ => null,
            };

        /// <summary>
        /// Converts an integer of any integer type, or an enum, to
        /// <typeparamref name="T"/> (checked), e.g. an <see cref="int"/>
        /// literal for a guint.
        /// </summary>
        static T ToInteger<T>(object? obj)
            where T : System.Numerics.IBinaryInteger<T>
        {
            if (obj is T t)
            {
                return t;
            }
            if (GetInteger(obj) is { } integer)
            {
                return T.CreateChecked(integer);
            }
            throw new InvalidCastException(
                $"Expecting an integer or an enum, not {obj?.GetType().ToString() ?? "null"}."
            );
        }

        /// <summary>
        /// Converts an integer to the underlying type of an enum (checked).
        /// </summary>
        static object ToEnumValue(Type enumType, Int128 bits) =>
            Type.GetTypeCode(System.Enum.GetUnderlyingType(enumType)) switch
            {
                TypeCode.SByte => sbyte.CreateChecked(bits),
                TypeCode.Byte => byte.CreateChecked(bits),
                TypeCode.Int16 => short.CreateChecked(bits),
                TypeCode.UInt16 => ushort.CreateChecked(bits),
                TypeCode.Int32 => int.CreateChecked(bits),
                TypeCode.UInt32 => uint.CreateChecked(bits),
                TypeCode.Int64 => long.CreateChecked(bits),
                _ => ulong.CreateChecked(bits),
            };

        /// <summary>
        /// Converts a floating point number or an integer to
        /// <typeparamref name="T"/>.
        /// </summary>
        static T NotInfinite<T>(T result, bool isFinite)
            where T : System.Numerics.IFloatingPoint<T> =>
            isFinite && T.IsInfinity(result)
                ? throw new OverflowException($"The number doesn't fit in {typeof(T)}.")
                : result;

        static T ToFloatingPoint<T>(object? obj)
            where T : System.Numerics.IFloatingPoint<T>
        {
            return obj switch
            {
                T t => t,
                double x => NotInfinite(T.CreateChecked(x), double.IsFinite(x)),
                float x => T.CreateChecked(x),
                _ when obj is not System.Enum && GetInteger(obj) is { } integer => T.CreateChecked(
                    integer
                ),
                _ => throw new InvalidCastException(
                    $"Expecting a number, not {obj?.GetType().ToString() ?? "null"}."
                ),
            };
        }

        /// <summary>
        /// Converts flags (an enum of any underlying type) or an integer to
        /// the bits of a GFlags value.
        /// </summary>
        internal static uint ToFlags(object? obj)
        {
            if (
                obj is System.Enum e
                && System.Enum.GetUnderlyingType(e.GetType()) == typeof(int)
                && GetInteger(obj) is { } bits
                && bits < 0
            )
            {
                // (a flag of an int-based enum that has the high bit; of
                // another enum type, it is checked, as an integer)
                return unchecked((uint)(int)bits);
            }
            return ToInteger<uint>(obj);
        }

        /// <summary>
        /// Converts an enum (of any underlying type) or an integer to the
        /// value of a GEnum, a gint.
        /// </summary>
        internal static int ToEnum(object? obj)
        {
            if (
                obj is System.Enum e
                && System.Enum.GetUnderlyingType(e.GetType()) == typeof(uint)
                && GetInteger(obj) is { } bits
                && bits > int.MaxValue
            )
            {
                // (a value of a uint-based enum that has the high bit; of
                // another enum type, it is checked, as an integer)
                return unchecked((int)(uint)bits);
            }
            return ToInteger<int>(obj);
        }

        static readonly PropertyInfo unownedUtf8HandleProperty = typeof(UnownedUtf8).GetProperty(
            nameof(UnownedUtf8.UnsafeHandle)
        )!;

        static readonly PropertyInfo nullableUnownedUtf8HandleProperty =
            typeof(NullableUnownedUtf8).GetProperty(nameof(NullableUnownedUtf8.UnsafeHandle))!;

        /// <summary>
        /// Gets the GType of the stored value.
        /// </summary>
        /// <value>The value's GType.</value>
        public GType ValueGType => gType;

        /// <summary>
        /// Converts a <see cref="Value"/> to a <see cref="bool"/>.
        /// </summary>
        public static explicit operator bool(Value value)
        {
            try
            {
                return value.Boolean;
            }
            catch (Exception ex)
            {
                throw new InvalidCastException("Cannot cast to bool", ex);
            }
        }

        /// <summary>
        /// Converts a <see cref="Value"/> to a <see cref="sbyte"/>.
        /// </summary>
        public static explicit operator sbyte(Value value)
        {
            try
            {
                return value.Char;
            }
            catch (Exception ex)
            {
                throw new InvalidCastException("Cannot cast to sbyte", ex);
            }
        }

        /// <summary>
        /// Converts a <see cref="Value"/> to a <see cref="byte"/>.
        /// </summary>
        public static explicit operator byte(Value value)
        {
            try
            {
                return value.UChar;
            }
            catch (Exception ex)
            {
                throw new InvalidCastException("Cannot cast to byte", ex);
            }
        }

        /// <summary>
        /// Converts a <see cref="Value"/> to a <see cref="int"/>.
        /// </summary>
        public static explicit operator int(Value value)
        {
            try
            {
                return value.Int;
            }
            catch (Exception ex)
            {
                throw new InvalidCastException("Cannot cast to int", ex);
            }
        }

        /// <summary>
        /// Converts a <see cref="Value"/> to a <see cref="uint"/>.
        /// </summary>
        public static explicit operator uint(Value value)
        {
            try
            {
                return value.UInt;
            }
            catch (Exception ex)
            {
                throw new InvalidCastException("Cannot cast to uint", ex);
            }
        }

        /// <summary>
        /// Converts a <see cref="Value"/> to a <see cref="long"/>.
        /// </summary>
        public static explicit operator long(Value value)
        {
            try
            {
                return value.Int64;
            }
            catch (Exception ex)
            {
                throw new InvalidCastException("Cannot cast to long", ex);
            }
        }

        /// <summary>
        /// Converts a <see cref="Value"/> to a <see cref="ulong"/>.
        /// </summary>
        public static explicit operator ulong(Value value)
        {
            try
            {
                return value.UInt64;
            }
            catch (Exception ex)
            {
                throw new InvalidCastException("Cannot cast to ulong", ex);
            }
        }

        /// <summary>
        /// Converts a <see cref="Value"/> to a <see cref="CLong"/>.
        /// </summary>
        public static explicit operator CLong(Value value)
        {
            try
            {
                return value.Long;
            }
            catch (Exception ex)
            {
                throw new InvalidCastException("Cannot cast to CLong", ex);
            }
        }

        /// <summary>
        /// Converts a <see cref="Value"/> to a <see cref="CULong"/>.
        /// </summary>
        public static explicit operator CULong(Value value)
        {
            try
            {
                return value.ULong;
            }
            catch (Exception ex)
            {
                throw new InvalidCastException("Cannot cast to CULong", ex);
            }
        }

        /// <summary>
        /// Converts a <see cref="Value"/> to a <see cref="float"/>.
        /// </summary>
        public static explicit operator float(Value value)
        {
            try
            {
                return value.Float;
            }
            catch (Exception ex)
            {
                throw new InvalidCastException("Cannot cast to float", ex);
            }
        }

        /// <summary>
        /// Converts a <see cref="Value"/> to a <see cref="double"/>.
        /// </summary>
        public static explicit operator double(Value value)
        {
            try
            {
                return value.Double;
            }
            catch (Exception ex)
            {
                throw new InvalidCastException("Cannot cast to double", ex);
            }
        }

        /// <summary>
        /// Converts a <see cref="Value"/> to a <see cref="IntPtr"/>.
        /// </summary>
        public static explicit operator IntPtr(Value value)
        {
            try
            {
                return value.Pointer;
            }
            catch (Exception ex)
            {
                throw new InvalidCastException("Cannot cast to IntPtr", ex);
            }
        }

        /// <summary>
        /// Converts a <see cref="Value"/> to a <see cref="Object"/>.
        /// </summary>
        public static explicit operator Object?(Value value)
        {
            try
            {
                return value.Object;
            }
            catch (Exception ex)
            {
                throw new InvalidCastException("Cannot cast to GObject", ex);
            }
        }

        /// <summary>
        /// Converts a <see cref="Value"/> to a <see cref="string"/>.
        /// </summary>
        public static explicit operator string?(Value value)
        {
            try
            {
                return value.String;
            }
            catch (Exception ex)
            {
                throw new InvalidCastException("Cannot cast to string", ex);
            }
        }

        /// <summary>
        /// Converts a <see cref="Value"/> to a <see cref="ParamSpec"/>.
        /// </summary>
        public static explicit operator ParamSpec?(Value value)
        {
            try
            {
                return value.Param;
            }
            catch (Exception ex)
            {
                throw new InvalidCastException("Cannot cast to ParamSpec", ex);
            }
        }

        /// <summary>
        /// Converts a <see cref="Value"/> to a <see cref="Boxed"/>.
        /// </summary>
        public static explicit operator Boxed?(Value value)
        {
            try
            {
                return value.Boxed;
            }
            catch (Exception ex)
            {
                throw new InvalidCastException("Cannot cast to Boxed", ex);
            }
        }

        /// <summary>
        /// Converts a <see cref="Value"/> to a <see cref="GType"/>.
        /// </summary>
        public static explicit operator GType(Value value)
        {
            try
            {
                return value.GType;
            }
            catch (Exception ex)
            {
                throw new InvalidCastException("Cannot cast to GType", ex);
            }
        }

        /// <summary>
        /// Converts a <see cref="Value"/> to a <see cref="Variant"/>.
        /// </summary>
        public static explicit operator Variant?(Value value)
        {
            try
            {
                return value.Variant;
            }
            catch (Exception ex)
            {
                throw new InvalidCastException("Cannot cast to Variant", ex);
            }
        }

        readonly partial void CheckGetBooleanArgs()
        {
            AssertType(GType.Boolean);
        }

        partial void CheckSetBooleanArgs(bool vBoolean)
        {
            AssertType(GType.Boolean);
        }

        /// <summary>
        /// The contents of a %G_TYPE_BOXED derived #GValue: a
        /// <see cref="Boxed"/>, or a copy of a struct (a boxed type that is a
        /// C# value type, e.g. a GtkTextIter).
        /// </summary>
        object? BoxedObject
        {
            get
            {
                AssertType(GType.Boxed);
                if (
                    !TypeExtensions.TryToType(ValueGType, out var managedType)
                    || IsGenericContainer(managedType)
                )
                {
                    // (no managed type, or that of a generic container, as
                    // PtrArray, of which only the declared type, as
                    // PtrArray<T>, can wrap the value: a copy that keeps the
                    // value, or null)
                    fixed (Value* value_ = &this)
                    {
                        var boxed_ = g_value_get_boxed(value_);
                        GMarshal.PopUnhandledException();
                        return boxed_ == IntPtr.Zero ? null : new OwnedValue(this);
                    }
                }
                if (managedType == typeof(Strv))
                {
                    return GetStrv();
                }
                if (!managedType.IsValueType)
                {
                    return GetBoxed(managedType);
                }
                fixed (Value* value_ = &this)
                {
                    var ret_ = g_value_get_boxed(value_);
                    GMarshal.PopUnhandledException();
                    if (ret_ == IntPtr.Zero)
                    {
                        return null;
                    }
                    if (managedType == typeof(Value))
                    {
                        // (a copy of its contents, which it owns, e.g. a
                        // string, not of its bytes, which would share them)
                        // (an unset one, of no type, is copied as such)
                        var type = ((Value*)ret_)->ValueGType;
                        if (type == GType.Invalid)
                        {
                            return default(Value);
                        }
                        var copy = new Value(type);
                        g_value_copy((Value*)ret_, &copy);
                        GMarshal.PopUnhandledException();
                        return copy;
                    }
                    // (a boxed copy of the (blittable) struct, which owns
                    // nothing, e.g. a GtkTextIter)
                    // (of its generated registration, not by reflection,
                    // which NativeAOT can break)
                    if (!GTypeRegistry.TryNewStruct(managedType, out var ret))
                    {
                        throw new NotSupportedException(
                            $"The struct '{managedType}' has no registration generated by CodeGen (GTypeRegistry.AddStructFactory()), so a boxed value can't be read as it"
                        );
                    }
                    var size = RuntimeHelpers.SizeOf(managedType.TypeHandle);
                    if (managedType == typeof(PollFD))
                    {
                        // (8 bytes in C outside 64-bit Windows: see PollFD)
                        size = OperatingSystem.IsWindows() && IntPtr.Size == 8 ? 16 : 8;
                    }
                    var handle = GCHandle.Alloc(ret, GCHandleType.Pinned);
                    try
                    {
                        Buffer.MemoryCopy(
                            (void*)ret_,
                            (void*)handle.AddrOfPinnedObject(),
                            size,
                            size
                        );
                    }
                    finally
                    {
                        handle.Free();
                    }
                    return ret;
                }
            }
            set
            {
                if (value is string[] strings)
                {
                    SetStrv(strings);
                    return;
                }
                if (value is null || !value.GetType().IsValueType)
                {
                    Boxed = (Boxed?)value;
                    return;
                }
                AssertType(GType.Boxed);
                if (value.GetType() != ValueGType.ToType())
                {
                    throw new InvalidCastException(
                        $"Cannot set {value.GetType()} to a value of {ValueGType.Name}"
                    );
                }
                // (a copy of the struct, with the copy function of the type)
                var handle = GCHandle.Alloc(value, GCHandleType.Pinned);
                try
                {
                    fixed (Value* value_ = &this)
                    {
                        g_value_set_boxed(value_, handle.AddrOfPinnedObject());
                        GMarshal.PopUnhandledException();
                    }
                }
                finally
                {
                    handle.Free();
                }
            }
        }

        /// <summary>
        /// Gets the contents of a GStrv (a NULL-terminated array of strings)
        /// #GValue, as a <see cref="string"/> array (a copy), since
        /// <see cref="Strv"/> is abstract.
        /// </summary>
        string[]? GetStrv()
        {
            fixed (Value* value_ = &this)
            {
                var strv_ = (byte**)g_value_get_boxed(value_);
                GMarshal.PopUnhandledException();
                if (strv_ is null)
                {
                    return null;
                }
                var strings = new System.Collections.Generic.List<string>();
                for (; *strv_ is not null; strv_++)
                {
                    strings.Add(Marshal.PtrToStringUTF8((IntPtr)(*strv_))!);
                }
                return [.. strings];
            }
        }

        /// <summary>
        /// Sets the contents of a GStrv #GValue to a copy of
        /// <paramref name="strings"/>.
        /// </summary>
        void SetStrv(string[] strings)
        {
            AssertType(GType.Boxed);
            if (ValueGType.ToType() != typeof(Strv))
            {
                throw new InvalidCastException(
                    $"Cannot set a string array to a value of {ValueGType.Name}"
                );
            }
            // (a NULL-terminated array, which g_value_set_boxed() copies)
            var strv = new IntPtr[strings.Length + 1];
            try
            {
                for (var i = 0; i < strings.Length; i++)
                {
                    strv[i] = Marshal.StringToCoTaskMemUTF8(
                        strings[i]
                            ?? throw new ArgumentException(
                                "The strings of a GStrv can't be null.",
                                nameof(strings)
                            )
                    );
                }
                fixed (IntPtr* strv_ = strv)
                fixed (Value* value_ = &this)
                {
                    g_value_set_boxed(value_, (IntPtr)strv_);
                    GMarshal.PopUnhandledException();
                }
            }
            finally
            {
                foreach (var s in strv)
                {
                    Marshal.FreeCoTaskMem(s);
                }
            }
        }

        [DllImport("gobject-2.0", CallingConvention = CallingConvention.Cdecl)]
        static extern void g_boxed_free(GType boxedType, IntPtr boxed);

        /// <summary>
        /// Gets the contents of a %G_TYPE_BOXED derived #GValue, wrapped in
        /// <paramref name="managedType"/>.
        /// </summary>
        Boxed? GetBoxed(Type managedType)
        {
            AssertType(GType.Boxed);
            fixed (Value* value_ = &this)
            {
                var ret_ = g_value_dup_boxed(value_);
                GMarshal.PopUnhandledException();
                try
                {
                    return (Boxed?)Opaque.GetInstance(managedType, ret_, Transfer.Full);
                }
                catch
                {
                    // (the copy that nothing took, e.g. if the static
                    // constructor of PtrArray<T> threw)
                    if (ret_ != IntPtr.Zero)
                    {
                        g_boxed_free(ValueGType, ret_);
                        GMarshal.PopUnhandledException();
                    }
                    throw;
                }
            }
        }

        /// <summary>
        /// Get the contents of a %G_TYPE_BOXED derived #GValue.
        /// </summary>
        Boxed? Boxed
        {
            get
            {
                AssertType(GType.Boxed);
                var managedType = ValueGType.ToType();
                if (IsGenericContainer(managedType))
                {
                    fixed (Value* value_ = &this)
                    {
                        // (none: null, as Get() of it)
                        var boxed_ = g_value_get_boxed(value_);
                        GMarshal.PopUnhandledException();
                        if (boxed_ == IntPtr.Zero)
                        {
                            return null;
                        }
                    }
                    throw new InvalidCastException(
                        $"A value of {ValueGType.Name} is read only as a generic {managedType} of the type of its elements (see Get(Type))."
                    );
                }
                return GetBoxed(managedType);
            }
            set
            {
                AssertType(GType.Boxed);
                var boxed_ = value?.UnsafeHandle ?? IntPtr.Zero;
                fixed (Value* value_ = &this)
                {
                    g_value_set_boxed(value_, boxed_);
                    GMarshal.PopUnhandledException();
                }
                GC.KeepAlive(value);
            }
        }

        readonly partial void CheckGetDoubleArgs()
        {
            AssertType(GType.Double);
        }

        partial void CheckSetDoubleArgs(double vDouble)
        {
            AssertType(GType.Double);
        }

        readonly partial void CheckGetEnumArgs()
        {
            AssertType(GType.Enum);
        }

        partial void CheckSetEnumArgs(int vEnum)
        {
            AssertType(GType.Enum);
        }

        readonly partial void CheckGetFlagsArgs()
        {
            AssertType(GType.Flags);
        }

        partial void CheckSetFlagsArgs(uint vFlags)
        {
            AssertType(GType.Flags);
        }

        readonly partial void CheckGetFloatArgs()
        {
            AssertType(GType.Float);
        }

        partial void CheckSetFloatArgs(float vFloat)
        {
            AssertType(GType.Float);
        }

        readonly partial void CheckGetGTypeArgs()
        {
            AssertType(GType.Type);
        }

        partial void CheckSetGTypeArgs(GType vGtype)
        {
            AssertType(GType.Type);
        }

        readonly partial void CheckGetIntArgs()
        {
            AssertType(GType.Int);
        }

        partial void CheckSetIntArgs(int vInt)
        {
            AssertType(GType.Int);
        }

        readonly partial void CheckGetInt64Args()
        {
            AssertType(GType.Int64);
        }

        partial void CheckSetInt64Args(long vInt64)
        {
            AssertType(GType.Int64);
        }

        readonly partial void CheckGetLongArgs()
        {
            AssertType(GType.Long);
        }

        partial void CheckSetLongArgs(CLong vLong)
        {
            AssertType(GType.Long);
        }

        readonly partial void CheckGetObjectArgs()
        {
            AssertType(GType.Object);
        }

        partial void CheckSetObjectArgs(Object? vObject)
        {
            AssertType(GType.Object);
        }

        readonly partial void CheckGetParamArgs()
        {
            AssertType(GType.Param);
        }

        partial void CheckSetParamArgs(ParamSpec? param)
        {
            AssertType(GType.Param);
        }

        readonly partial void CheckGetPointerArgs()
        {
            AssertType(GType.Pointer);
        }

        partial void CheckSetPointerArgs(IntPtr vPointer)
        {
            AssertType(GType.Pointer);
        }

        readonly partial void CheckGetCharArgs()
        {
            AssertType(GType.Char);
        }

        partial void CheckSetCharArgs(sbyte vChar)
        {
            AssertType(GType.Char);
        }

        readonly partial void CheckGetStringArgs()
        {
            AssertType(GType.String);
        }

        partial void CheckSetStringArgs(string? vString)
        {
            AssertType(GType.String);
        }

        readonly partial void CheckGetUCharArgs()
        {
            AssertType(GType.UChar);
        }

        partial void CheckSetUCharArgs(byte vUchar)
        {
            AssertType(GType.UChar);
        }

        readonly partial void CheckGetUIntArgs()
        {
            AssertType(GType.UInt);
        }

        partial void CheckSetUIntArgs(uint vUint)
        {
            AssertType(GType.UInt);
        }

        readonly partial void CheckGetUInt64Args()
        {
            AssertType(GType.UInt64);
        }

        partial void CheckSetUInt64Args(ulong vUint64)
        {
            AssertType(GType.UInt64);
        }

        readonly partial void CheckGetULongArgs()
        {
            AssertType(GType.ULong);
        }

        partial void CheckSetULongArgs(CULong vUlong)
        {
            AssertType(GType.ULong);
        }

        readonly partial void CheckGetVariantArgs()
        {
            AssertType(GType.Variant);
        }

        partial void CheckSetVariantArgs(Variant? variant)
        {
            AssertType(GType.Variant);
        }

#pragma warning disable CA1822 // the generated declaration is an instance method
        partial void CheckInitArgs(GType gType)
#pragma warning restore CA1822
        {
            if (gType == GType.Invalid)
            {
                var message = "Cannot initialize using GType.Invalid.";
                throw new ArgumentException(message, nameof(gType));
            }
            // (an abstract type is fine, e.g. a GtkWidget, which a property
            // can have, but not one that a GValue can't hold, e.g. an
            // interface without a value table)
            if (!gType.IsValueType)
            {
                var message = $"A GValue can't hold GType '{gType.Name}'.";
                throw new ArgumentException(message, nameof(gType));
            }
        }

        readonly partial void CheckCopyArgs(ref Value destValue)
        {
            AssertInitialized();
            if (destValue.gType == GType.Invalid)
            {
                throw new ArgumentException(
                    "The destination value is not initialized.",
                    nameof(destValue)
                );
            }
            if (!TypeCompatible(gType, destValue.gType))
            {
                var message =
                    $"Can't copy a value of {gType.Name} to a value of {destValue.gType.Name}.";
                throw new ArgumentException(message, nameof(destValue));
            }
        }

        partial void CheckResetArgs()
        {
            AssertInitialized();
        }

        partial void CheckSetInstanceArgs(TypeInstance? instance)
        {
            AssertInitialized();
            if (
                instance is not null
                && g_value_type_compatible(instance.GetGType(), gType).IsFalse()
            )
            {
                throw new ArgumentException("instance type is not compatible", nameof(instance));
            }
        }

        readonly partial void CheckTransformArgs(ref Value destValue)
        {
            AssertInitialized();
        }

        partial void CheckUnsetArgs()
        {
            AssertInitialized();
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="Value"/> class.
        /// </summary>
        public Value(GType type)
        {
            gType = GType.Invalid;
            data0 = default;
            data1 = default;

            Init(type);
            if (ValueGType == GType.Invalid)
            {
                var message = $"{type.Name} cannot be used as Value.";
                throw new ArgumentException(message, nameof(type));
            }
        }

        /// <summary>
        /// Creates a new <see cref="Value"/> instance.
        /// </summary>
        /// <remarks>
        /// The caller owns the value, which it must <see cref="Unset"/> (once,
        /// not also a copy of it).
        /// </remarks>
        /// <param name="type">
        /// A GObject type.
        /// </param>
        /// <param name="value">
        /// The value to assign.
        /// </param>
        public Value(GType type, object? value)
            : this(type)
        {
            Set(value);
        }

        /// <summary>
        /// Creates a new <see cref="Value"/> instance.
        /// </summary>
        /// <param name="type">
        /// A managed type.
        /// </param>
        /// <param name="value">
        /// The value to assign.
        /// </param>
        public Value(Type type, object? value)
            : this(type.ToGType())
        {
            Set(value);
        }

        readonly void AssertType(GType type)
        {
            AssertInitialized();
            if (!gType.IsA(type))
            {
                var message = $"Expecting {type.Name} but have {gType.Name}";
                throw new InvalidOperationException(message);
            }
        }

        readonly void AssertInitialized()
        {
            if (gType == GType.Invalid)
            {
                throw new InvalidOperationException("Value type has not been initialized.");
            }
        }

        /// <summary>
        /// Return a string that describes the contents of this value.
        /// </summary>
        /// <value>The contents.</value>
        /// <remarks>
        /// The main purpose of this function is to describe GValue contents for
        /// debugging output, the way in which the contents are described may
        /// change between different GLib versions.
        /// </remarks>
        public override string ToString()
        {
            AssertInitialized();
            fixed (Value* value_ = &this)
            {
                var ret_ = g_strdup_value_contents(value_);
                GMarshal.PopUnhandledException();
                using var ret = new Utf8((IntPtr)ret_, Transfer.Full);
                return $"{ValueGType.Name}: {ret}";
            }
        }
    }
}
