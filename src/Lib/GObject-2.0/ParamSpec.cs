// SPDX-License-Identifier: MIT
// Copyright (c) 2015-2021 David Lechner <david@lechnology.com>

using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using GISharp.Lib.GLib;
using GISharp.Runtime;

namespace GISharp.Lib.GObject
{
    unsafe partial class ParamSpec
    {
        private static readonly GType _GType = GType.Param;

        /// <summary>
        /// Throws if <paramref name="flags"/> includes <see cref="ParamFlags.StaticName"/>,
        /// <see cref="ParamFlags.StaticNick"/> or <see cref="ParamFlags.StaticBlurb"/>.
        /// </summary>
        /// <remarks>
        /// With these flags, the parameter spec keeps pointers to the strings
        /// instead of copying them, but managed strings are only copied for
        /// the duration of the call that creates it.
        /// </remarks>
        internal static void ThrowIfStaticStrings(ParamFlags flags)
        {
            const ParamFlags staticStrings =
                ParamFlags.StaticName | ParamFlags.StaticNick | ParamFlags.StaticBlurb;
            if ((flags & staticStrings) != 0)
            {
                throw new ArgumentException(
                    "Static strings are not supported for managed strings",
                    nameof(flags)
                );
            }
        }

        private static readonly Quark managedProxyGCHandleQuark = Quark.FromString(
            "gisharp-gobject-paramspec-managed-proxy-instance-quark"
        );

        /// <summary>
        /// <see cref="ParamFlags"/> flags for this parameter, e.g. whether the
        /// property is readable or writable
        /// </summary>
        public ParamFlags Flags
        {
            get
            {
                var ret = ((UnmanagedStruct*)UnsafeHandle)->Flags;
                GC.KeepAlive(this);
                return ret;
            }
        }

        /// <summary>
        /// The <see cref="Value"/> type for this parameter
        /// </summary>
        public GType ValueType
        {
            get
            {
                var ret = ((UnmanagedStruct*)UnsafeHandle)->ValueType;
                GC.KeepAlive(this);
                return ret;
            }
        }

        /// <summary>
        /// <see cref="GType"/> type that uses (introduces) this parameter
        /// </summary>
        internal GType OwnerType
        {
            get
            {
                var ret = ((UnmanagedStruct*)UnsafeHandle)->OwnerType;
                GC.KeepAlive(this);
                return ret;
            }
        }

        uint RefCount
        {
            get
            {
                var ret = ((UnmanagedStruct*)UnsafeHandle)->RefCount;
                GC.KeepAlive(this);
                return ret;
            }
        }

        [DllImport("gobject-2.0", CallingConvention = CallingConvention.Cdecl)]
        static extern IntPtr g_param_spec_ref(IntPtr pspec);

        [DllImport("gobject-2.0", CallingConvention = CallingConvention.Cdecl)]
        static extern void g_param_spec_unref(IntPtr pspec);

        // called by GLib (e.g. g_list_free_full()) to free container elements
        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        static void FreeElement(IntPtr pspec) => g_param_spec_unref(pspec);

        // (the functions of an element of a container)
#pragma warning disable CA2255 // before a container of the type is used
        [ModuleInitializer]
#pragma warning restore CA2255
        internal static void RegisterParamSpecElementFunctions() =>
            GMarshal.AddElementFunctions(typeof(ParamSpec), &g_param_spec_ref, &FreeElement);

        /// <summary>
        /// For internal runtime use only.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public ParamSpec(IntPtr handle, Transfer ownership)
            : base(handle, ownership)
        {
            if (ownership == Transfer.None)
            {
                this.handle = (IntPtr)g_param_spec_ref((UnmanagedStruct*)handle);
                GMarshal.PopUnhandledException();
            }
            g_param_spec_sink((UnmanagedStruct*)this.handle);
            GMarshal.PopUnhandledException();

            // attach this managed instance to the unmanaged instanace
            var data_ = (IntPtr)GCHandle.Alloc(this, GCHandleType.Weak);
            var destroy_ = (delegate* unmanaged[Cdecl]<IntPtr, void>)&GMarshal.DestroyGCHandle;
            g_param_spec_set_qdata_full(
                (UnmanagedStruct*)this.handle,
                managedProxyGCHandleQuark,
                data_,
                destroy_
            );
            GMarshal.PopUnhandledException();
            GC.KeepAlive(this);
        }

        /// <inheritdoc />
        protected override void Dispose(bool disposing)
        {
            if (handle != IntPtr.Zero)
            {
                g_param_spec_set_qdata(
                    (UnmanagedStruct*)handle,
                    managedProxyGCHandleQuark,
                    IntPtr.Zero
                );
                g_param_spec_unref((UnmanagedStruct*)handle);
            }
            // zero the handle first so that it is not freed again (by the
            // finalizer) if this throws
            base.Dispose(disposing);
            GMarshal.PopUnhandledException(disposing);
        }

        private protected static readonly GType[] paramSpecTypes;

        static ParamSpec()
        {
            // Have to do some marshalling to get ParamSpec GTypes used by child
            // classes. These types don't have the usual *_get_type() functions.
            var ptr = Marshal.ReadIntPtr(CLibrary.GetSymbol("gobject-2.0", "g_param_spec_types"));
            const int paramSpecTypeCount = 23;
            paramSpecTypes = new GType[paramSpecTypeCount];
            for (int i = 0; i < paramSpecTypeCount; i++)
            {
                paramSpecTypes[i] = ((GType*)ptr)[i];
            }
        }

        /// <summary>
        /// Gets and sets arbitrary user data associated with this instance.
        /// </summary>
        /// <param name="quark">
        /// a <see cref="Quark"/>, naming the user data
        /// </param>
        public object? this[Quark quark]
        {
            get
            {
                var pspec_ = (UnmanagedStruct*)UnsafeHandle;
                var ret = g_param_spec_get_qdata(pspec_, quark);
                GMarshal.PopUnhandledException();
                var data = ret == IntPtr.Zero ? null : ((GCHandle)ret).Target;
                GC.KeepAlive(this);
                return data;
            }
            set
            {
                var pspec_ = (UnmanagedStruct*)UnsafeHandle;
                if (value is null)
                {
                    g_param_spec_set_qdata(pspec_, quark, IntPtr.Zero);
                    GMarshal.PopUnhandledException();
                }
                else
                {
                    var data_ = (IntPtr)GCHandle.Alloc(value);
                    var destroy_ = (delegate* unmanaged[Cdecl]<IntPtr, void>)
                        &GMarshal.DestroyGCHandle;
                    g_param_spec_set_qdata_full(pspec_, quark, data_, destroy_);
                    GMarshal.PopUnhandledException();
                }
                GC.KeepAlive(this);
            }
        }

        [ModuleInitializer]
        internal static void RegisterTypeResolver()
        {
            RegisterTypeResolver<ParamSpec>(GetInstance);
        }

        /// <summary>
        /// Gets a managed proxy for a an unmanged GParamSpec.
        /// </summary>
        /// <param name="handle">
        /// The pointer to the unmanaged instance
        /// </param>
        /// <param name="ownership">
        /// Indicates if we already have a reference to the unmanged instance
        /// or not.
        /// </param>
        /// <returns>
        /// A managed proxy instance
        /// </returns>
        /// <remarks>
        /// This method tries to get an existing managed proxy instance by
        /// looking for a GC handle attached to the unmanaged instance (using
        /// QData). If one is found, it returns the existing managed instance,
        /// otherwise a new instance is created.
        /// </remarks>
        public static new T? GetInstance<T>(IntPtr handle, Transfer ownership)
            where T : ParamSpec
        {
            if (handle == IntPtr.Zero)
            {
                return null;
            }

            // see if the unmanaged object has a managed GC handle
            var ptr = g_param_spec_get_qdata((UnmanagedStruct*)handle, managedProxyGCHandleQuark);
            GMarshal.PopUnhandledException();
            if (ptr != IntPtr.Zero)
            {
                var gcHandle = (GCHandle)ptr;
                if (gcHandle.IsAllocated && gcHandle.Target is T pspec)
                {
                    // make sure the managed object has not been disposed
                    if (pspec.handle == handle)
                    {
                        // release the extra reference, if there is one
                        if (ownership != Transfer.None)
                        {
                            g_param_spec_unref((UnmanagedStruct*)handle);
                        }
                        // return the existing managed proxy
                        return pspec;
                    }
                }
            }

            // if we get here, that means that there wasn't a viable existing
            // proxy, so we need to create a new managed instance

            // get the exact type of the object
            ptr = Marshal.ReadIntPtr(handle);
            var gtype = *(GType*)ptr;
            var type = gtype.ToType();

            if (GTypeRegistry.TryGet(type, out var entry) && entry.Factory is not null)
            {
                return (T)entry.Factory(handle, ownership);
            }
            // (not by reflection, which NativeAOT can break)
            if (Opaque.TryGetFactory(type, out var factory))
            {
                return (T)factory(handle, ownership);
            }
            throw Opaque.NoFactory(type);
        }

        /// <summary>
        /// Gets a managed proxy for a an unmanged GParamSpec.
        /// </summary>
        /// <seealso cref="GetInstance{T}"/>
        public static ParamSpec? GetInstance(IntPtr handle, Transfer ownership)
        {
            return GetInstance<ParamSpec>(handle, ownership);
        }
    }
}
