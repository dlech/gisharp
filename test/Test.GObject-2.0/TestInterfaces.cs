// SPDX-License-Identifier: MIT
// Copyright (c) 2016-2021 David Lechner <david@lechnology.com>

using System;
using System.ComponentModel;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using GISharp.Lib.GLib;
using GISharp.Lib.GObject;
using GISharp.Runtime;
using Boolean = GISharp.Runtime.Boolean;
using Object = GISharp.Lib.GObject.Object;

// using GNetworkMonitor for testing since it is in gio, which is likely to
// be installed and it has methods, properties and a signal as well as having
// GInitable as a prerequisite.

namespace GISharp.Test
{
    [GType("GInitable", IsProxyForUnmanagedType = true)]
    [GTypeStruct(typeof(InitableIface))]
    public interface IInitable : GInterface<Object>
    {
        [DllImport("gio-2.0", CallingConvention = CallingConvention.Cdecl)]
        private static extern GType g_initable_get_type();

        internal static readonly GType _GType = g_initable_get_type();

        [GVirtualMethod(
            typeof(InitableIface.UnmanagedInit),
            Marshal = typeof(InitableIface.InitMarshal)
        )]
        void DoInit(IntPtr cancellable);
    }

    sealed unsafe class InitableIface : TypeInterface
    {
        static InitableIface()
        {
            var initOffset = (int)Marshal.OffsetOf<UnmanagedStruct>(nameof(UnmanagedStruct.Init));
            RegisterVirtualMethod<UnmanagedInit>(initOffset);
        }

        [EditorBrowsable(EditorBrowsableState.Never)]
        public new struct UnmanagedStruct
        {
#pragma warning disable CS0649
            public TypeInterface.UnmanagedStruct GIface;
            public IntPtr Init;
#pragma warning restore CS0649
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate bool UnmanagedInit(
            IntPtr initable,
            IntPtr cancellable,
            Error.UnmanagedStruct** error
        );

        public delegate void Init(IntPtr cancellable);

        // (as the generated bindings' marshal classes: the callback, which
        // calls the method of the instance, and Override(), which the
        // generated class init calls)
        public static class InitMarshal
        {
            [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
            static Boolean Callback(
                IntPtr initable_,
                IntPtr cancellable_,
                Error.UnmanagedStruct** error_
            )
            {
                try
                {
                    var initable = (IInitable)Object.GetInstance(initable_, Transfer.None)!;
                    initable.DoInit(cancellable_);
                    return Boolean.True;
                }
                catch (Error.Exception ex)
                {
                    Error.Propagate(error_, ex.Error);
                }
                catch (Exception ex)
                {
                    GMarshal.PushUnhandledException(ex);
                }
                return Boolean.False;
            }

            public static void Override(IntPtr iface) =>
                ((UnmanagedStruct*)iface)->Init = (IntPtr)
                    (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, Error.UnmanagedStruct**, Boolean>)
                        &Callback;
        }

        [EditorBrowsable(EditorBrowsableState.Never)]
        public InitableIface(IntPtr handle, Transfer ownership)
            : base(handle, ownership) { }
    }

    public static unsafe class Initable
    {
        [DllImport("gio-2.0", CallingConvention = CallingConvention.Cdecl)]
        static extern IntPtr g_initable_newv(
            GType objectType,
            uint nParameters,
            IntPtr parameters,
            IntPtr cancellable,
            Error.UnmanagedStruct** error
        );

        public static Object New(GType objectType, params object[] parameters)
        {
            var error_ = default(Error.UnmanagedStruct*);
            var ret_ = g_initable_newv(objectType, 0, IntPtr.Zero, IntPtr.Zero, &error_);
            if (error_ is not null)
            {
                var error = Opaque.GetInstance<Error>((IntPtr)error_, Transfer.Full);
                throw new Error.Exception(error);
            }
            var ret = Object.GetInstance(ret_, Transfer.Full)!;

            return ret;
        }

        [DllImport("gio-2.0", CallingConvention = CallingConvention.Cdecl)]
        static extern Boolean g_initable_init(
            IntPtr initable,
            IntPtr cancellable,
            Error.UnmanagedStruct** error
        );

        public static bool Init(this IInitable initable)
        {
            var instance = (Object)initable;
            var error_ = default(Error.UnmanagedStruct*);
            var ret_ = g_initable_init(instance.UnsafeHandle, IntPtr.Zero, &error_);
            if (error_ is not null)
            {
                var error = Opaque.GetInstance<Error>((IntPtr)error_, Transfer.Full);
                throw new Error.Exception(error);
            }
            var ret = ret_.IsTrue();
            return ret;
        }
    }

    [GType("GNetworkMonitor", IsProxyForUnmanagedType = true)]
    [GTypeStruct(typeof(NetworkMonitorInterface))]
    public interface INetworkMonitor : IInitable, GInterface<Object>
    {
        [DllImport("gio-2.0", CallingConvention = CallingConvention.Cdecl)]
        private static extern GType g_network_monitor_get_type();

        internal static new readonly GType _GType = g_network_monitor_get_type();

        [GProperty("connectivity")]
        NetworkConnectivity Connectivity { get; }

        [GProperty("network-available")]
        bool NetworkAvailable { get; }

        [GProperty("network-metered")]
        bool NetworkMetered { get; }

        [GSignal("network-changed", When = EmissionStage.Last)]
        [Since("2.32")]
        event Action<bool> NetworkChanged;

        [GVirtualMethod(
            typeof(NetworkMonitorInterface.UnmanagedCanReach),
            Marshal = typeof(NetworkMonitorInterface.CanReachMarshal)
        )]
        bool DoCanReach(IntPtr connectable, IntPtr cancellable);

        [GVirtualMethod(
            typeof(NetworkMonitorInterface.UnmanagedCanReachAsync),
            Marshal = typeof(NetworkMonitorInterface.CanReachAsyncMarshal)
        )]
        Task<bool> DoCanReachAsync(IntPtr connectable, IntPtr cancellable);

        [GVirtualMethod(
            typeof(NetworkMonitorInterface.UnmanagedNetworkChanged),
            Marshal = typeof(NetworkMonitorInterface.NetworkChangedMarshal)
        )]
        void DoNetworkChanged(bool available);
    }

    [GType("GNetworkConnectivity", IsProxyForUnmanagedType = true)]
    public enum NetworkConnectivity
    {
        Local = 1,
        Limited = 2,
        Portal = 3,
        Full = 4,
    }

    public static class NetworkConnectivityExtensions
    {
        [DllImport("gio-2.0", CallingConvention = CallingConvention.Cdecl)]
        static extern GType g_network_connectivity_get_type();

        internal static readonly GType _GType = g_network_connectivity_get_type();
    }

    sealed unsafe class NetworkMonitorInterface : TypeInterface
    {
        static NetworkMonitorInterface()
        {
            var networkChangedOffset = (int)
                Marshal.OffsetOf<UnmanagedStruct>(nameof(UnmanagedStruct.NetworkChanged));
            RegisterVirtualMethod<UnmanagedNetworkChanged>(networkChangedOffset);
            var canReachOffset = (int)
                Marshal.OffsetOf<UnmanagedStruct>(nameof(UnmanagedStruct.CanReach));
            RegisterVirtualMethod<UnmanagedCanReach>(canReachOffset);
            var canReachAsyncOffset = (int)
                Marshal.OffsetOf<UnmanagedStruct>(nameof(UnmanagedStruct.CanReachAsync));
            RegisterVirtualMethod<UnmanagedCanReachAsync>(canReachAsyncOffset);
            var canReachAsyncFinishOffset = (int)
                Marshal.OffsetOf<UnmanagedStruct>(nameof(UnmanagedStruct.CanReachAsyncFinish));
            RegisterVirtualMethod<UnmanagedCanReachAsyncFinish>(canReachAsyncFinishOffset);
        }

        [EditorBrowsable(EditorBrowsableState.Never)]
        public new struct UnmanagedStruct
        {
#pragma warning disable CS0649
            public TypeInterface.UnmanagedStruct GIface;
            public IntPtr NetworkChanged;
            public IntPtr CanReach;
            public IntPtr CanReachAsync;
            public IntPtr CanReachAsyncFinish;
#pragma warning restore CS0649
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void UnmanagedNetworkChanged(IntPtr monitorPtr, bool available);

        public delegate void NetworkChanged(bool available);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate bool UnmanagedCanReach(
            IntPtr monitor,
            IntPtr connectable,
            IntPtr cancellable,
            Error.UnmanagedStruct** error
        );

        public delegate bool CanReach(IntPtr connectable, IntPtr cancellable);

        public delegate Task<bool> CanReachAsync(IntPtr connectable, IntPtr cancellable);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void UnmanagedCanReachAsync(
            IntPtr monitor,
            IntPtr connectable,
            IntPtr cancellable,
            UnmanagedAsyncReadyCallback callback,
            IntPtr userData
        );

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate bool UnmanagedCanReachAsyncFinish(
            IntPtr monitor,
            IntPtr result,
            Error.UnmanagedStruct** error
        );

        public static class NetworkChangedMarshal
        {
            [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
            static void Callback(IntPtr monitor_, Boolean available_)
            {
                try
                {
                    var monitor = (INetworkMonitor)Object.GetInstance(monitor_, Transfer.None)!;
                    monitor.DoNetworkChanged(available_.IsTrue());
                }
                catch (Exception ex)
                {
                    GMarshal.PushUnhandledException(ex);
                }
            }

            public static void Override(IntPtr iface) =>
                ((UnmanagedStruct*)iface)->NetworkChanged = (IntPtr)
                    (delegate* unmanaged[Cdecl]<IntPtr, Boolean, void>)&Callback;
        }

        public static class CanReachMarshal
        {
            [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
            static Boolean Callback(
                IntPtr monitor_,
                IntPtr connectable_,
                IntPtr cancellable_,
                Error.UnmanagedStruct** error_
            )
            {
                try
                {
                    var monitor = (INetworkMonitor)Object.GetInstance(monitor_, Transfer.None)!;
                    return monitor.DoCanReach(connectable_, cancellable_).ToBoolean();
                }
                catch (Error.Exception ex)
                {
                    Error.Propagate(error_, ex.Error);
                }
                catch (Exception ex)
                {
                    GMarshal.PushUnhandledException(ex);
                }
                return Boolean.False;
            }

            public static void Override(IntPtr iface) =>
                ((UnmanagedStruct*)iface)->CanReach = (IntPtr)
                    (delegate* unmanaged[Cdecl]<
                        IntPtr,
                        IntPtr,
                        IntPtr,
                        Error.UnmanagedStruct**,
                        Boolean>)
                        &Callback;
        }

        // (GLib's default can_reach_finish propagates the GTask's result)
        public static class CanReachAsyncMarshal
        {
            [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
            static void Callback(
                IntPtr monitor_,
                IntPtr connectable_,
                IntPtr cancellable_,
                IntPtr callback_,
                IntPtr userData_
            )
            {
                // (the GTask, until the continuation takes it)
                var task_ = IntPtr.Zero;
                try
                {
                    task_ = GTask.g_task_new(monitor_, cancellable_, callback_, userData_);
                    var monitor = (INetworkMonitor)Object.GetInstance(monitor_, Transfer.None)!;
                    var task = monitor.DoCanReachAsync(connectable_, cancellable_);
                    var gtask_ = task_;
                    task.ContinueWith(
                        x =>
                        {
                            // (the GTask's result, or a GError, which completes
                            // the call; then the reference of g_task_new())
                            try
                            {
                                if (x.IsCompletedSuccessfully)
                                {
                                    GTask.g_task_return_boolean(gtask_, x.Result.ToBoolean());
                                }
                                else
                                {
                                    GTask.ReturnError(gtask_, x.Exception?.InnerException);
                                }
                            }
                            finally
                            {
                                GTask.g_object_unref(gtask_);
                            }
                        },
                        TaskScheduler.Default
                    );
                    task_ = IntPtr.Zero;
                }
                catch (Exception ex)
                {
                    if (task_ == IntPtr.Zero)
                    {
                        GMarshal.PushUnhandledException(ex);
                    }
                    else
                    {
                        // (the call completes with its GError, as a task that
                        // faults)
                        GTask.ReturnError(task_, ex);
                        GTask.g_object_unref(task_);
                    }
                }
            }

            public static void Override(IntPtr iface) =>
                ((UnmanagedStruct*)iface)->CanReachAsync = (IntPtr)
                    (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, IntPtr, IntPtr, void>)
                        &Callback;
        }

        [EditorBrowsable(EditorBrowsableState.Never)]
        public NetworkMonitorInterface(IntPtr handle, Transfer ownership)
            : base(handle, ownership) { }
    }

    public static unsafe class NetworkMonitor
    {
        [DllImport("gio-2.0", CallingConvention = CallingConvention.Cdecl)]
        static extern Boolean g_network_monitor_get_network_available(IntPtr monitor);

        public static bool GetNetworkAvailable(this INetworkMonitor monitor)
        {
            var instance = (Object)monitor;
            var ret_ = g_network_monitor_get_network_available(instance.UnsafeHandle);
            var ret = ret_.IsTrue();
            return ret;
        }

        [DllImport("gio-2.0", CallingConvention = CallingConvention.Cdecl)]
        static extern Boolean g_network_monitor_get_network_metered(IntPtr monitor);

        public static bool GetNetworkMetered(this INetworkMonitor monitor)
        {
            var instance = (Object)monitor;
            var ret_ = g_network_monitor_get_network_metered(instance.UnsafeHandle);
            var ret = ret_.IsTrue();
            return ret;
        }

        [DllImport("gio-2.0", CallingConvention = CallingConvention.Cdecl)]
        static extern Boolean g_network_monitor_can_reach(
            IntPtr monitor,
            IntPtr connectable,
            IntPtr cancellable,
            Error.UnmanagedStruct** error
        );

        public static bool CanReach(
            this INetworkMonitor monitor,
            IntPtr connectable,
            IntPtr cancellable = default
        )
        {
            var instance = (Object)monitor;
            var error_ = default(Error.UnmanagedStruct*);
            var ret_ = g_network_monitor_can_reach(
                instance.UnsafeHandle,
                connectable,
                cancellable,
                &error_
            );
            if (error_ is not null)
            {
                var error = Opaque.GetInstance<Error>((IntPtr)error_, Transfer.Full);
                throw new Error.Exception(error);
            }

            var ret = ret_.IsTrue();
            return ret;
        }

        [DllImport("gio-2.0", CallingConvention = CallingConvention.Cdecl)]
        static extern void g_network_monitor_can_reach_async(
            IntPtr monitor,
            IntPtr connectable,
            IntPtr cancellable,
            delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, void> callback,
            IntPtr userData
        );

        public static Task<bool> CanReachAsync(
            this INetworkMonitor monitor,
            IntPtr connectable,
            IntPtr cancellable = default
        )
        {
            var completion = new TaskCompletionSource<bool>();
            var this_ = monitor.AsObject().UnsafeHandle;
            var callback_ = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, void>)
                &CanReachAsyncFinish;
            var userData_ = (IntPtr)GCHandle.Alloc(completion);
            g_network_monitor_can_reach_async(
                this_,
                connectable,
                cancellable,
                callback_,
                userData_
            );

            return completion.Task;
        }

        [DllImport("gio-2.0", CallingConvention = CallingConvention.Cdecl)]
        static extern Boolean g_network_monitor_can_reach_finish(
            IntPtr monitor,
            IntPtr result,
            Error.UnmanagedStruct** error
        );

        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        static void CanReachAsyncFinish(IntPtr sourceObject_, IntPtr result_, IntPtr userData_)
        {
            try
            {
                var userData = (GCHandle)userData_;
                var completion = (TaskCompletionSource<bool>)userData.Target!;
                userData.Free();

                var error_ = default(Error.UnmanagedStruct*);
                var ret_ = g_network_monitor_can_reach_finish(sourceObject_, result_, &error_);
                if (error_ is not null)
                {
                    var error = Opaque.GetInstance<Error>((IntPtr)error_, Transfer.Full);
                    completion.SetException(new Error.Exception(error));
                }
                else
                {
                    var ret = ret_.IsTrue();
                    completion.SetResult(ret);
                }
            }
            catch (Exception ex)
            {
                GMarshal.PushUnhandledException(ex);
            }
        }
    }

    [GType("GAsyncResult", IsProxyForUnmanagedType = true)]
    [GTypeStruct(typeof(AsyncResultIface))]
    interface IAsyncResult : GInterface<Object>
    {
        [DllImport("gio-2.0", CallingConvention = CallingConvention.Cdecl)]
        private static extern GType g_async_result_get_type();

        internal static readonly GType _GType = g_async_result_get_type();

        [GVirtualMethod(
            typeof(AsyncResultIface.UnmanagedGetUserData),
            Marshal = typeof(AsyncResultIface.GetUserDataMarshal)
        )]
        IntPtr GetUserData();

        [GVirtualMethod(
            typeof(AsyncResultIface.UnmanagedGetSourceObject),
            Marshal = typeof(AsyncResultIface.GetSourceObjectMarshal)
        )]
        Object GetSourceObject();

        [GVirtualMethod(
            typeof(AsyncResultIface.UnmanagedIsTagged),
            Marshal = typeof(AsyncResultIface.IsTaggedMarshal)
        )]
        bool IsTagged(IntPtr sourceTag);
    }

    delegate void AsyncReadyCallback(Object sourceObject, IAsyncResult res);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    delegate void UnmanagedAsyncReadyCallback(IntPtr sourceObject, IntPtr res, IntPtr userData);

    static class AsyncReadyCallbackFactory
    {
        public static (UnmanagedAsyncReadyCallback callback, IntPtr userData) Create(
            AsyncReadyCallback callback
        )
        {
            void unmanagedCallback(IntPtr sourceObject_, IntPtr res_, IntPtr userData_)
            {
                try
                {
                    GCHandle.FromIntPtr(userData_).Free();
                    var sourceObject = Object.GetInstance(sourceObject_, Transfer.None)!;
                    var res = (IAsyncResult)Object.GetInstance(res_, Transfer.None)!;
                    callback(sourceObject, res);
                }
                catch (Exception ex)
                {
                    GMarshal.PushUnhandledException(ex);
                }
            }

            var unmanagedCallback_ = (UnmanagedAsyncReadyCallback)unmanagedCallback;

            var userData = GCHandle.Alloc(unmanagedCallback_);

            return (unmanagedCallback, (IntPtr)userData);
        }
    }

    sealed unsafe class AsyncResultIface : TypeInterface
    {
        [EditorBrowsable(EditorBrowsableState.Never)]
        public new struct UnmanagedStruct
        {
#pragma warning disable CS0649
            public TypeInterface.UnmanagedStruct GIface;
            public IntPtr GetUserData;
            public IntPtr GetSourceObject;
            public IntPtr IsTagged;
#pragma warning restore CS0649
        }

        static AsyncResultIface()
        {
            var getUserDataOffset = (int)
                Marshal.OffsetOf<UnmanagedStruct>(nameof(UnmanagedStruct.GetUserData));
            RegisterVirtualMethod<UnmanagedGetUserData>(getUserDataOffset);
            var getSourceObjectOffset = (int)
                Marshal.OffsetOf<UnmanagedStruct>(nameof(UnmanagedStruct.GetSourceObject));
            RegisterVirtualMethod<UnmanagedGetSourceObject>(getSourceObjectOffset);
            var isTaggedOffset = (int)
                Marshal.OffsetOf<UnmanagedStruct>(nameof(UnmanagedStruct.IsTagged));
            RegisterVirtualMethod<UnmanagedIsTagged>(isTaggedOffset);
        }

        [EditorBrowsable(EditorBrowsableState.Never)]
        public AsyncResultIface(IntPtr handle, Transfer ownership)
            : base(handle, ownership) { }

        public static class GetUserDataMarshal
        {
            [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
            static IntPtr Callback(IntPtr res_)
            {
                try
                {
                    var res = (IAsyncResult)Object.GetInstance(res_, Transfer.None)!;
                    return res.GetUserData();
                }
                catch (Exception ex)
                {
                    GMarshal.PushUnhandledException(ex);
                }
                return default;
            }

            public static void Override(IntPtr iface) =>
                ((UnmanagedStruct*)iface)->GetUserData = (IntPtr)
                    (delegate* unmanaged[Cdecl]<IntPtr, IntPtr>)&Callback;
        }

        public static class GetSourceObjectMarshal
        {
            [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
            static IntPtr Callback(IntPtr res_)
            {
                try
                {
                    var res = (IAsyncResult)Object.GetInstance(res_, Transfer.None)!;
                    return res.GetSourceObject()?.Take() ?? IntPtr.Zero;
                }
                catch (Exception ex)
                {
                    GMarshal.PushUnhandledException(ex);
                }
                return default;
            }

            public static void Override(IntPtr iface) =>
                ((UnmanagedStruct*)iface)->GetSourceObject = (IntPtr)
                    (delegate* unmanaged[Cdecl]<IntPtr, IntPtr>)&Callback;
        }

        public static class IsTaggedMarshal
        {
            [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
            static Boolean Callback(IntPtr res_, IntPtr sourceTag_)
            {
                try
                {
                    var res = (IAsyncResult)Object.GetInstance(res_, Transfer.None)!;
                    return res.IsTagged(sourceTag_).ToBoolean();
                }
                catch (Exception ex)
                {
                    GMarshal.PushUnhandledException(ex);
                }
                return Boolean.False;
            }

            // (is_tagged returns a gboolean)
            public static void Override(IntPtr iface) =>
                ((UnmanagedStruct*)iface)->IsTagged = (IntPtr)
                    (delegate* unmanaged[Cdecl]<IntPtr, IntPtr, Boolean>)&Callback;
        }

        public delegate IntPtr GetUserData();

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate IntPtr UnmanagedGetUserData(IntPtr res);

        public delegate Object GetSourceObject();

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate IntPtr UnmanagedGetSourceObject(IntPtr res);

        public delegate bool IsTagged(IntPtr sourceTag);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate bool UnmanagedIsTagged(IntPtr res, IntPtr sourceTag);
    }

    [GType("GTask", IsProxyForUnmanagedType = true)]
    sealed unsafe class GTask : Object
    {
        [DllImport("gio-2.0", CallingConvention = CallingConvention.Cdecl)]
        static extern GType g_task_get_type();

        internal static readonly GType _GType = g_task_get_type();

        [DllImport("gio-2.0", CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr g_task_new(
            IntPtr sourceObject,
            IntPtr cancellable,
            UnmanagedAsyncReadyCallback callback,
            IntPtr callbackData
        );

        [DllImport("gio-2.0", CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr g_task_new(
            IntPtr sourceObject,
            IntPtr cancellable,
            IntPtr callback,
            IntPtr callbackData
        );

        [EditorBrowsable(EditorBrowsableState.Never)]
        public GTask(IntPtr handle, Transfer ownership)
            : base(handle, ownership) { }

        [DllImport("gio-2.0", CallingConvention = CallingConvention.Cdecl)]
        internal static extern void g_task_return_boolean(IntPtr task, Boolean result);

        [DllImport("gio-2.0", CallingConvention = CallingConvention.Cdecl)]
        static extern void g_task_return_error(IntPtr task, Error.UnmanagedStruct* error);

        [DllImport("glib-2.0", CallingConvention = CallingConvention.Cdecl)]
        static extern Error.UnmanagedStruct* g_error_copy(Error.UnmanagedStruct* error);

        [DllImport("glib-2.0", CallingConvention = CallingConvention.Cdecl)]
        static extern Error.UnmanagedStruct* g_error_new_literal(
            uint domain,
            int code,
            IntPtr message
        );

        [DllImport("gio-2.0", CallingConvention = CallingConvention.Cdecl)]
        static extern uint g_io_error_quark();

        [DllImport("gobject-2.0", CallingConvention = CallingConvention.Cdecl)]
        internal static extern void g_object_unref(IntPtr @object);

        // (G_IO_ERROR_FAILED, G_IO_ERROR_CANCELLED)
        const int IOErrorFailed = 0;
        const int IOErrorCancelled = 19;

        // returns the GError of an exception (a copy of that of an
        // Error.Exception; a G_IO_ERROR of another, or of cancellation)
        internal static void ReturnError(IntPtr task, Exception? exception)
        {
            Error.UnmanagedStruct* error_;
            if (exception is Error.Exception { Error: var error })
            {
                error_ = g_error_copy((Error.UnmanagedStruct*)error.UnsafeHandle);
            }
            else
            {
                var message_ = Marshal.StringToCoTaskMemUTF8(exception?.Message ?? "cancelled");
                try
                {
                    error_ = g_error_new_literal(
                        g_io_error_quark(),
                        exception is null or OperationCanceledException
                            ? IOErrorCancelled
                            : IOErrorFailed,
                        message_
                    );
                }
                finally
                {
                    Marshal.FreeCoTaskMem(message_);
                }
            }
            // (takes the GError)
            g_task_return_error(task, error_);
        }

        [DllImport("gio-2.0", CallingConvention = CallingConvention.Cdecl)]
        static extern Boolean g_task_propagate_boolean(IntPtr task, Error.UnmanagedStruct** error);

        public bool PropagateBoolean()
        {
            var error_ = default(Error.UnmanagedStruct*);
            var ret_ = g_task_propagate_boolean(UnsafeHandle, &error_);
            if (error_ is not null)
            {
                var error = Opaque.GetInstance<Error>((IntPtr)error_, Transfer.Full);
                throw new Error.Exception(error);
            }
            var ret = ret_.IsTrue();
            return ret;
        }
    }

    // (the hand-written proxies register themselves, as the generated
    // bindings do: GISharp doesn't search the assemblies for them; not if
    // the binding of Gio is loaded too)
    static class TestProxyRegistrations
    {
#pragma warning disable CA2255 // before any of them is used
        [ModuleInitializer]
#pragma warning restore CA2255
        internal static void Register()
        {
            GTypeRegistry.TryRegister(
                "GInitable",
                typeof(IInitable),
                static () => IInitable._GType,
                null,
                out _
            );
            GTypeRegistry.TryRegister(
                "GNetworkMonitor",
                typeof(INetworkMonitor),
                static () => INetworkMonitor._GType,
                null,
                out _
            );
            GTypeRegistry.TryRegister(
                "GNetworkConnectivity",
                typeof(NetworkConnectivity),
                static () => NetworkConnectivityExtensions._GType,
                null,
                out _
            );
            GTypeRegistry.TryRegister(
                "GAsyncResult",
                typeof(IAsyncResult),
                static () => IAsyncResult._GType,
                null,
                out _
            );
            GTypeRegistry.TryRegister(
                "GTask",
                typeof(GTask),
                static () => GTask._GType,
                null,
                out _
            );
        }
    }
}
