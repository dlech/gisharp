// SPDX-License-Identifier: MIT
// Copyright (c) 2016-2021 David Lechner <david@lechnology.com>

using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace GISharp.Runtime
{
    /// <summary>
    /// A mechanism to wrap opaque C structures registered by the type system
    /// </summary>
    [GType("GBoxed", IsProxyForUnmanagedType = true)]
    public abstract unsafe class Boxed : Opaque
    {
        /// <summary>
        /// Wraps a handle that the new object owns (one reference or copy of
        /// it, which the subclass frees, e.g. in its <c>Dispose()</c>): the
        /// constructor of a hand-written proxy chains to it.
        /// </summary>
        protected Boxed(IntPtr handle)
            : base(handle) { }

        /// <summary>
        /// Provide a copy of a boxed structure @src_boxed which is of type @boxed_type.
        /// </summary>
        /// <param name="boxedType">
        /// The type of @src_boxed.
        /// </param>
        /// <param name="srcBoxed">
        /// The boxed structure to be copied.
        /// </param>
        /// <returns>
        /// The newly created copy of the boxed structure.
        /// </returns>
        [DllImport("gobject-2.0", CallingConvention = CallingConvention.Cdecl)]
        /* <type name="gpointer" type="gpointer" managed-name="Gpointer" /> */
        /* transfer-ownership:full */
        private protected static extern IntPtr g_boxed_copy(
            /* <type name="GType" type="GType" managed-name="GType" /> */
            /* transfer-ownership:none */
            GType boxedType,
            /* <type name="gpointer" type="gconstpointer" managed-name="Gpointer" /> */
            /* transfer-ownership:none */
            IntPtr srcBoxed
        );

        /// <summary>
        /// Free the boxed structure @boxed which is of type @boxed_type.
        /// </summary>
        /// <param name="boxedType">
        /// The type of @boxed.
        /// </param>
        /// <param name="boxed">
        /// The boxed structure to be freed.
        /// </param>
        [DllImport("gobject-2.0", CallingConvention = CallingConvention.Cdecl)]
        /* <type name="none" type="void" managed-name="None" /> */
        /* transfer-ownership:none */
        private protected static extern void g_boxed_free(
            /* <type name="GType" type="GType" managed-name="GType" /> */
            /* transfer-ownership:none */
            GType boxedType,
            /* <type name="gpointer" type="gpointer" managed-name="Gpointer" /> */
            /* transfer-ownership:none */
            IntPtr boxed
        );

        /// <summary>
        /// Copies a boxed value by its GType (g_boxed_copy()), for a boxed
        /// type that has no copy (or ref) function of its own in its GIR,
        /// e.g. GdkEventSequence.
        /// </summary>
        /// <remarks>
        /// A value of a GType that is not boxed, e.g. a pointer type (such as
        /// GdkToplevelSize, which its GIR says is an opaque record), which has
        /// no copy function, is not copied (the wrapper doesn't own it).
        /// </remarks>
        [EditorBrowsable(EditorBrowsableState.Never)]
        protected static IntPtr BoxedCopy(GType type, IntPtr handle) =>
            type.Fundamental == GType.Boxed ? g_boxed_copy(type, handle) : handle;

        /// <summary>
        /// Frees a boxed value by its GType (g_boxed_free()), for a boxed
        /// type that has no free (or unref) function of its own in its GIR
        /// (not of a GType that is not boxed, see <see cref="BoxedCopy"/>).
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        protected static void BoxedFree(GType type, IntPtr handle)
        {
            if (type.Fundamental == GType.Boxed)
            {
                g_boxed_free(type, handle);
            }
        }

        static readonly object managedGTypesLock = new();

        /// <summary>
        /// For internal runtime use only: the GType of
        /// <paramref name="type"/>, a <see cref="Boxed{T}"/>, which it
        /// registers with GLib the first time (not by its static
        /// constructor, which NativeAOT can't promise to run for a type it
        /// isn't given statically).
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static GType GetManagedGType(Type type)
        {
            ArgumentNullException.ThrowIfNull(type);
            if (!type.IsGenericType || type.GetGenericTypeDefinition() != typeof(Boxed<>))
            {
                throw new ArgumentException($"'{type}' is not a Boxed<T>", nameof(type));
            }
            var name = type.GetGTypeName();
            lock (managedGTypesLock)
            {
                var gtype = GType.FromName(name);
                if (gtype != GType.Invalid)
                {
                    return gtype;
                }
                using var nameUtf8 = (Utf8)name;
                var name_ = (byte*)nameUtf8.UnsafeHandle;
                gtype = g_boxed_type_register_static(name_, &CopyManagedType, &FreeManagedType);
                GMarshal.PopUnhandledException();
                return gtype;
            }
        }

        [DllImport("gobject-2.0", CallingConvention = CallingConvention.Cdecl)]
        private protected static extern GType g_boxed_type_register_static(
            byte* name,
            delegate* unmanaged[Cdecl]<IntPtr, IntPtr> boxedCopy,
            delegate* unmanaged[Cdecl]<IntPtr, void> boxedFree
        );

        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        private protected static IntPtr CopyManagedType(IntPtr boxed)
        {
            try
            {
                if (boxed == IntPtr.Zero)
                {
                    return IntPtr.Zero;
                }
                var target = GCHandle.FromIntPtr(boxed).Target;
                return GCHandle.ToIntPtr(GCHandle.Alloc(target));
            }
            catch (Exception ex)
            {
                GMarshal.PushUnhandledException(ex);
                return default;
            }
        }

        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        private protected static void FreeManagedType(IntPtr boxed)
        {
            try
            {
                if (boxed == IntPtr.Zero)
                {
                    return;
                }
                GCHandle.FromIntPtr(boxed).Free();
            }
            catch (Exception ex)
            {
                GMarshal.PushUnhandledException(ex);
            }
        }
    }

    /// <summary>
    /// Type for boxing managed (non-GType) types for passing to unmanaged code.
    /// </summary>
    [GType(IsProxyForUnmanagedType = true)]
    public sealed unsafe class Boxed<T> : Boxed
    {
        static readonly GType _GType = GetManagedGType(typeof(Boxed<T>));

        // (its factory, of each T: a closed generic type can't be
        // registered by the generated code; by its static constructor, which
        // runs before a value of its GType can be made, as only an instance
        // of it makes one)
        static Boxed()
        {
            Opaque.AddFactory(typeof(Boxed<T>), static (handle, ownership) =>
                new Boxed<T>(handle, ownership)
            );
        }

        /// <summary>
        /// For internal runtime use only.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public Boxed(IntPtr handle, Transfer ownership)
            : base(handle)
        {
            if (ownership == Transfer.None)
            {
                this.handle = g_boxed_copy(_GType, handle);
                GMarshal.PopUnhandledException();
            }
        }

        static IntPtr New(T obj)
        {
            return (IntPtr)GCHandle.Alloc(obj);
        }

        /// <summary>
        /// Creates a new boxed wrapper around a managed object.
        /// </summary>
        /// <param name="obj">
        /// The managed object.
        /// </param>
        public Boxed(T obj)
            : base(New(obj)) { }

        /// <inheritdoc/>
        protected override void Dispose(bool disposing)
        {
            if (handle != IntPtr.Zero)
            {
                g_boxed_free(_GType, handle);
            }
            // zero the handle first so that it is not freed again (by the
            // finalizer) if this throws
            base.Dispose(disposing);
            GMarshal.PopUnhandledException(disposing);
        }

        /// <summary>
        /// Gets the managed instance wrapped by this boxed instance.
        /// </summary>
        public T Value
        {
            get
            {
                var ret = (T)GCHandle.FromIntPtr(UnsafeHandle).Target!;
                GC.KeepAlive(this);
                return ret;
            }
        }
    }
}
