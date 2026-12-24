// SPDX-License-Identifier: MIT
// Copyright (c) 2015-2021 David Lechner <david@lechnology.com>

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Threading;
using GISharp.Lib.GLib;
using GISharp.Runtime;

namespace GISharp.Lib.GObject
{
    unsafe partial class Object : INotifyPropertyChanged
    {
        static readonly Quark toggleRefGCHandleQuark = Quark.FromString(
            "gisharp-gobject-toggle-ref-gc-handle-quark"
        );
        delegate* unmanaged[Cdecl]<
            IntPtr,
            UnmanagedStruct*,
            Runtime.Boolean,
            void> toggleNotifyDelegate;

        uint RefCount
        {
            get
            {
                var ret = ((UnmanagedStruct*)UnsafeHandle)->RefCount;
                GC.KeepAlive(this);
                return ret;
            }
        }

        // (set by Initialize(), which every constructor calls)
        ObjectClass objectClass = null!;
        ObjectClass? parentObjectClass;

        // Lifetime management (toggle reference):
        //
        // - weakHandle is stored in the unmanaged object's qdata for the whole
        //   lifetime of this proxy so that GetInstance() can find it. It never
        //   changes, so qdata can be published and cleared with an atomic
        //   compare-and-exchange (g_object_replace_qdata), and Dispose() only
        //   clears qdata that still points to this proxy.
        // - strongHandle is allocated while unmanaged code holds references
        //   other than our toggle reference, so the proxy (and any managed
        //   state) stays alive as long as the unmanaged object is in use.
        GCHandle weakHandle;
        GCHandle strongHandle;
        bool hasToggleRef;
        readonly System.Threading.Lock toggleLock = new();

        // For a view (see GetView()): the toggle-ref proxy, which owns the
        // reference to the object and holds the managed state.
        Object? viewOwner;

        // The views of this proxy, by interface type.
        System.Collections.Concurrent.ConcurrentDictionary<Type, Object>? views;

        static readonly System.Collections.Concurrent.ConcurrentDictionary<
            Type,
            Object
        > disposedViews = new();

        [ThreadStatic]
        static (Object Owner, IntPtr Handle)? constructingView;

        // Protects reading a GC handle from qdata and dereferencing it against
        // another thread freeing that handle in Dispose(). Only held around
        // qdata access (GLib does not call back into managed code from there),
        // never across reference count changes or other GLib calls.
        static readonly System.Threading.Lock qdataHandleLock = new();

        [DllImport("gobject-2.0", EntryPoint = "g_object_replace_qdata")]
        static extern Runtime.Boolean ReplaceQdata(
            UnmanagedStruct* @object,
            Quark quark,
            IntPtr oldval,
            IntPtr newval,
            IntPtr destroy,
            IntPtr oldDestroy
        );

        /// <summary>
        /// Thrown by the constructor when the unmanaged object already has a
        /// live proxy (e.g. another thread attached one first). GetInstance()
        /// then returns that proxy instead.
        /// </summary>
        sealed class ProxyExistsException : ArgumentException
        {
            public ProxyExistsException()
                : base(
                    "This object already has a managed instance attached to it, use GetInstance() instead",
                    "handle"
                ) { }
        }

        /// <summary>
        /// For internal runtime use only.
        /// </summary>
        // (its factory: its constructor isn't generated)
#pragma warning disable CA2255 // before an instance is wrapped
        [ModuleInitializer]
#pragma warning restore CA2255
        internal static void RegisterObjectFactory() =>
            Opaque.AddFactory(typeof(Object), static (handle, ownership) =>
                new Object(handle, ownership)
            );

        /// <summary>
        /// For internal runtime use only.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public Object(IntPtr handle, Transfer ownership)
            : base(handle, ownership)
        {
            // (only for the object of the owner, not e.g. another object
            // created on the way)
            var owner = default(Object);
            if (constructingView is var (viewOwner_, viewHandle) && viewHandle == handle)
            {
                owner = viewOwner_;
                constructingView = null;
            }

            // A class defined in C# whose constructor chains to a constructor
            // of a C function of its parent (e.g. base() to gtk_window_new())
            // gets an object of the parent's GType, not its own.
            var type = GetType();
            if (
                owner is null
                && IsDefinedInCSharp(type)
                && handle != IntPtr.Zero
                && !(*(GType*)Marshal.ReadIntPtr(handle)).IsA(type.ToGType())
            )
            {
                // (the new object of that constructor, which nothing keeps)
                ReleaseNew((UnmanagedStruct*)handle, ownership);
                Abandon();
                var message =
                    $"{type} is a class defined in C#, whose constructor must chain to base(PropertyValues) (e.g. base(PropertyValues.Empty)), not to a constructor of its parent that creates an object of the parent's type";
                throw new InvalidOperationException(message);
            }

            Initialize(handle, ownership, owner);
        }

        // attaches this proxy to the object of handle (or makes it a view of
        // owner), for the constructors
        void Initialize(IntPtr handle, Transfer ownership, Object? owner)
        {
            // Finish initializing before this proxy can be found by other threads.
            try
            {
                objectClass = (ObjectClass)GetTypeClass();
                var parentGType = GetGType().Parent;
                if (parentGType.IsClassed)
                {
                    parentObjectClass = TypeClass.GetInstance<ObjectClass>(GetGType().Parent);
                }
            }
            catch
            {
                if (ownership != Transfer.None)
                {
                    g_object_unref((UnmanagedStruct*)handle);
                }
                Abandon();
                throw;
            }

            if (owner is not null)
            {
                // the owner keeps the object alive
                viewOwner = owner;
                GC.SuppressFinalize(this);
                return;
            }

            // have to keep the pointer around for later removal
            toggleNotifyDelegate = &ToggleNotifyCallback;

            // Always start with a strong reference to the managed object. This
            // is allocated before publishing so that a toggle notification
            // that finds this proxy early can't be overwritten.
            weakHandle = GCHandle.Alloc(this, GCHandleType.Weak);
            strongHandle = GCHandle.Alloc(this);

            // Check and publish in one step. All writers of this qdata hold
            // qdataHandleLock. If there is a stale entry from a proxy that has
            // been collected but not finalized yet, it is replaced; the old
            // proxy only clears qdata that still points to itself.
            lock (qdataHandleLock)
            {
                if (TryGetLiveProxy(handle, out _, out var current))
                {
                    weakHandle.Free();
                    strongHandle.Free();
                    // We do not own any reference, toggle reference or qdata,
                    // so the finalizer must not tear anything down.
                    Abandon();
                    throw new ProxyExistsException();
                }
                ReplaceQdata(
                    (UnmanagedStruct*)handle,
                    toggleRefGCHandleQuark,
                    current,
                    GCHandle.ToIntPtr(weakHandle),
                    IntPtr.Zero,
                    IntPtr.Zero
                );
            }

            // Note: toggleLock is held across these GLib calls (and the ones in
            // Dispose). None of them call back into managed code except the
            // toggle notification, which takes qdataHandleLock and releases it
            // before taking toggleLock, so the lock order stays toggleLock ->
            // qdataHandleLock everywhere.
            lock (toggleLock)
            {
                if (ownership == Transfer.None)
                {
                    if (
                        constructingNewType != GType.Invalid
                        && ((TypeInstance.UnmanagedStruct*)handle)->GClass->GType
                            == constructingNewType
                    )
                    {
                        // (of an object that the class constructor of a class
                        // defined in C# is creating: a reference of its own,
                        // so that a floating one stays floating, see
                        // BeginNew())
                        g_object_ref((UnmanagedStruct*)handle);
                    }
                    else
                    {
                        // take ownership of a floating reference or add a reference
                        g_object_ref_sink((UnmanagedStruct*)handle);
                    }
                }

                // If this.handle is zero, another thread got this proxy from
                // GetInstance() and disposed it before construction finished.
                if (this.handle != IntPtr.Zero)
                {
                    g_object_add_toggle_ref(
                        (UnmanagedStruct*)handle,
                        toggleNotifyDelegate,
                        IntPtr.Zero
                    );
                    hasToggleRef = true;
                }
            }

            // handle always owns a reference so release it now that we have a toggle reference instead.
            // If this is the last normal reference, ToggleNotifyCallback will be called immediately
            // to drop the strong reference to the managed object. If the proxy
            // was disposed meanwhile, this releases our reference (possibly the
            // last one, outside of the lock since finalizing can run callbacks).
            g_object_unref((UnmanagedStruct*)handle);
            GMarshal.PopUnhandledException();
        }

        // The ownership of the reference of a new object (of g_object_new()):
        // of a GInitiallyUnowned, either its floating reference or one that
        // the object keeps itself (e.g. a GtkWindow sinks its own in its
        // init, which GTK keeps until it is destroyed: gtk_window_new() is
        // transfer none), so not the caller's, which takes one of its own
        // (g_object_ref_sink()); of a GBinding, the binding's own, which it
        // releases when it is unbound, also because its source or target is
        // gone; of another object, the caller's.
        internal static Transfer GetOwnershipOfNew(UnmanagedStruct* handle)
        {
            var gtype = ((TypeInstance.UnmanagedStruct*)handle)->GClass->GType;
            return
                gtype.IsA(typeof(InitiallyUnowned).ToGType())
                || gtype.IsA(typeof(Binding).ToGType())
                ? Transfer.None
                : Transfer.Full;
        }

        // the GType of the class defined in C# whose class constructor
        // (ObjectClass.ManagedClassConstructor) is creating an object on this
        // thread, see BeginNew()
        [ThreadStatic]
        static GType constructingNewType;

        // For the class constructor of a class defined in C#, while it
        // creates an object (from its parent's constructor, which sets the
        // construct properties, by C#'s setters, until it attaches the C#
        // object): a C# object attached to it meanwhile doesn't sink its
        // floating reference (of a GInitiallyUnowned), which stays floating,
        // as GObject gives it to the caller of g_object_new(), e.g. C, whose
        // container sinks it; Object(PropertyValues) and CreateInstance()
        // sink it, as C# keeps it (as an object of a binding, of a C
        // function). Returns the outer one's GType, for EndNew().
        internal static GType BeginNew(GType type)
        {
            var outer = constructingNewType;
            constructingNewType = type;
            return outer;
        }

        internal static void EndNew(GType outer) => constructingNewType = outer;

        // Sinks the floating reference of a new object, if it still is (of a
        // class defined in C#, see BeginNew()), which its C# object, of a
        // toggle reference, doesn't need.
        static void SinkNew(UnmanagedStruct* handle)
        {
            if (g_object_is_floating(handle).IsTrue())
            {
                g_object_ref_sink(handle);
                g_object_unref(handle);
            }
        }

        // Releases a new object that won't be kept (e.g. of g_object_new()
        // when a callback threw), with the ownership of its reference: the
        // caller's is dropped; a floating one is sunk and dropped. One whose
        // reference is not the caller's, e.g. that a GtkWindow keeps itself
        // until it is destroyed (gtk_window_destroy(), which is GTK's), is
        // left alone.
        internal static void ReleaseNew(UnmanagedStruct* handle, Transfer ownership)
        {
            if (ownership != Transfer.None)
            {
                g_object_unref(handle);
            }
            else
            {
                SinkNew(handle);
            }
        }

        // a class defined in C# ([GType], not a proxy of one of C)
        static bool IsDefinedInCSharp(Type type) =>
            definedInCSharp.GetOrAdd(type, static t =>
                Attribute.GetCustomAttribute(t, typeof(GTypeAttribute), inherit: false)
                    is GTypeAttribute { IsProxyForUnmanagedType: false }
            );

        static readonly ConcurrentDictionary<Type, bool> definedInCSharp = new();

        /// <summary>
        /// Used when construction fails before this proxy owns anything, so
        /// that the finalizer does not tear down another proxy's state.
        /// </summary>
        void Abandon()
        {
            handle = IntPtr.Zero;
            GC.SuppressFinalize(this);
        }

        /// <inheritdoc/>
        protected override void Dispose(bool disposing)
        {
            if (viewOwner is not null)
            {
                // A view shares the lifetime of its owner, which other code
                // may get the view of again, so this does nothing.
                return;
            }

            ReleaseObject(disposing);
            // zero the handle first so that it is not freed again (by the
            // finalizer) if this throws
            base.Dispose(disposing);
            GMarshal.PopUnhandledException(disposing);
        }

        /// <summary>
        /// Disposes this without a call of an override of Dispose(bool): for a C#
        /// object that was only made for a call of DoDispose().
        /// </summary>
        internal void DisposeNew()
        {
            ReleaseObject(true);
            base.Dispose(true);
            GC.SuppressFinalize(this);
            GMarshal.PopUnhandledException();
        }

        // releases what this has of the unmanaged object
        void ReleaseObject(bool disposing)
        {
            if (handle == IntPtr.Zero)
            {
                // Already disposed, or a constructor threw before this one ran
                // (e.g. while evaluating the arguments of this(...)), so the
                // finalizer runs without the field initializers having run:
                // toggleLock is null and there is nothing to free.
                return;
            }

            UnmanagedStruct* object_ = null;
            lock (toggleLock)
            {
                // Checked under the lock since it could have been disposed
                // concurrently on another thread (and the object freed).
                if (handle != IntPtr.Zero && weakHandle.IsAllocated)
                {
                    object_ = (UnmanagedStruct*)handle;
                    // unmanaged code can go on using the object, whose
                    // handlers this doesn't keep any longer
                    connectedHandlers?.Root();
                    // keep the object alive while we remove the toggle reference
                    g_object_ref(object_);
                    TearDown(object_);
                }
            }

            // before the unref below can free the object
            // (GetView() checks for disposedViews after adding a view)
            if (Interlocked.Exchange(ref views, disposedViews) is { } oldViews)
            {
                foreach (var view in oldViews.Values)
                {
                    view.handle = IntPtr.Zero;
                }
            }

            if (object_ is not null)
            {
                // outside of the lock since finalizing can run callbacks
                if (disposing)
                {
                    g_object_unref(object_);
                }
                else
                {
                    // This is probably the last reference. Most objects (e.g.
                    // GTK widgets) must only be finalized on the thread that
                    // runs the main loop, not the .NET finalizer thread. If a
                    // thread owns the default main context (e.g. it is running
                    // a main loop), this queues the unref there, so it happens
                    // the next time that context is iterated. Otherwise this
                    // thread acquires the context and does the unref now.
                    // (Once GTK is initialized, the finalizer already runs
                    // this on the default main context, see Opaque.)
                    var hasHandlers = connectedHandlers is { IsEmpty: false };
                    g_main_context_invoke_full(
                        IntPtr.Zero,
                        Priority.Default,
                        hasHandlers ? &UnrefWithHandlersOnMainContext : &UnrefOnMainContext,
                        hasHandlers
                            ? (IntPtr)GCHandle.Alloc(((IntPtr)object_, connectedHandlers!))
                            : (IntPtr)object_,
                        null
                    );
                }
            }
            GC.KeepAlive(this);
        }

        [DllImport("glib-2.0")]
        static extern void g_main_context_invoke_full(
            IntPtr context,
            int priority,
            delegate* unmanaged[Cdecl]<IntPtr, Runtime.Boolean> function,
            IntPtr data,
            delegate* unmanaged[Cdecl]<IntPtr, void> notify
        );

        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        static Runtime.Boolean UnrefOnMainContext(IntPtr object_)
        {
            // Exceptions from callbacks are left for whoever runs the main
            // context (or Dispose() when called inline), like those of any other
            // source. Popping them here would also take exceptions of other
            // callbacks run by the same iteration.
            g_object_unref((UnmanagedStruct*)object_);
            return Runtime.Boolean.False; // G_SOURCE_REMOVE
        }

        // (as UnrefOnMainContext(), of an object that C# connected handlers to)
        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        static Runtime.Boolean UnrefWithHandlersOnMainContext(IntPtr data_)
        {
            var dataHandle = GCHandle.FromIntPtr(data_);
            var (handle, handlers) = ((IntPtr, ConnectedHandlers))dataHandle.Target!;
            dataHandle.Free();
            var object_ = (UnmanagedStruct*)handle;
            // Finalizing the object can emit signals (e.g. "destroy" of a
            // widget). As nothing referenced it, what its handlers use may be
            // finalized too, so they aren't called. (If unmanaged code has
            // taken a reference meanwhile, they stay.)
            if (System.Threading.Volatile.Read(in object_->RefCount) == 1)
            {
                handlers.Disconnect(object_);
            }
            g_object_unref(object_);
            return Runtime.Boolean.False; // G_SOURCE_REMOVE
        }

        /// <summary>
        /// Removes the toggle reference, clears qdata (if it still points to
        /// this proxy) and frees the GC handles. Must hold toggleLock.
        /// </summary>
        void TearDown(UnmanagedStruct* object_)
        {
            // The constructor adds the toggle reference after this
            // proxy is published, so it may not be there yet.
            if (hasToggleRef)
            {
                g_object_remove_toggle_ref(object_, toggleNotifyDelegate, IntPtr.Zero);
                hasToggleRef = false;
            }

            lock (qdataHandleLock)
            {
                // Only clears qdata if it still points to this proxy. A
                // new proxy may have replaced us if we were collected
                // while unmanaged code still had the object.
                ReplaceQdata(
                    object_,
                    toggleRefGCHandleQuark,
                    GCHandle.ToIntPtr(weakHandle),
                    IntPtr.Zero,
                    IntPtr.Zero,
                    IntPtr.Zero
                );
                weakHandle.Free();
            }
            if (strongHandle.IsAllocated)
            {
                strongHandle.Free();
            }
            // stops in-flight toggle notifications from re-rooting us
            handle = IntPtr.Zero;
        }

        /// <summary>
        /// Roots or un-roots the managed proxy depending on whether unmanaged
        /// code holds references other than our toggle reference.
        /// </summary>
        /// <remarks>
        /// The current reference count is used instead of the isLastRef
        /// argument of the toggle notification because notifications from
        /// different threads can arrive out of order.
        /// </remarks>
        void UpdateRooting()
        {
            lock (toggleLock)
            {
                var object_ = (UnmanagedStruct*)handle;
                if (object_ is null)
                {
                    return;
                }

                var rooted = System.Threading.Volatile.Read(in object_->RefCount) > 1;
                GC.KeepAlive(this);
                if (rooted && !strongHandle.IsAllocated)
                {
                    strongHandle = GCHandle.Alloc(this);
                }
                else if (!rooted && strongHandle.IsAllocated)
                {
                    strongHandle.Free();
                }
            }
        }

        // Note: GLib calls toggle notifications without holding a reference, so
        // if another thread drops the last reference concurrently (e.g. by
        // disposing the proxy), the object may already be gone here. That is a
        // limitation of toggle references in general.
        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        static void ToggleNotifyCallback(
            IntPtr data_,
            UnmanagedStruct* object_,
            Runtime.Boolean isLastRef_
        )
        {
            var pending = GMarshal.BeginCallback();
            try
            {
                Object? obj = null;
                lock (qdataHandleLock)
                {
                    var ptr = g_object_get_qdata(object_, toggleRefGCHandleQuark);
                    if (ptr != IntPtr.Zero)
                    {
                        // Target is null if the proxy has already been collected
                        // (but not finalized). The next GetInstance() creates a
                        // new proxy.
                        obj = GCHandle.FromIntPtr(ptr).Target as Object;
                    }
                }
                obj?.UpdateRooting();
            }
            catch (Exception ex)
            {
                GMarshal.PushUnhandledException(ex);
            }
            finally
            {
                GMarshal.EndCallback(pending);
            }
        }

        /// <summary>
        /// Gets the existing managed proxy for <paramref name="handle"/>, if
        /// there is one that is still alive and not disposed.
        /// </summary>
        /// <param name="handle">The unmanaged object.</param>
        /// <param name="proxy">The live proxy, if any.</param>
        /// <param name="qdata">
        /// The current qdata value (zero, a stale proxy's handle, or the live
        /// proxy's handle) for use with g_object_replace_qdata().
        /// </param>
        static bool TryGetLiveProxy(
            IntPtr handle,
            [NotNullWhen(true)] out Object? proxy,
            out IntPtr qdata
        )
        {
            proxy = null;
            lock (qdataHandleLock)
            {
                qdata = g_object_get_qdata((UnmanagedStruct*)handle, toggleRefGCHandleQuark);
                if (qdata == IntPtr.Zero)
                {
                    return false;
                }
                if (GCHandle.FromIntPtr(qdata).Target is Object target && target.handle == handle)
                {
                    proxy = target;
                    return true;
                }
                // (not if a new proxy has replaced it meanwhile)
                if (
                    finalizing is { } current
                    && current.handle == handle
                    && current.weakHandle.IsAllocated
                    && GCHandle.ToIntPtr(current.weakHandle) == qdata
                )
                {
                    proxy = current;
                    return true;
                }
                return false;
            }
        }

        // the object that this thread is finalizing, which its weakHandle
        // doesn't have any more
        [ThreadStatic]
        static Object? finalizing;

        // (Dispose(false) of a subclass can use the object, e.g. its
        // properties by name, for which GLib calls back)
        internal override void FinalizeNow()
        {
            var outer = finalizing;
            finalizing = this;
            try
            {
                base.FinalizeNow();
            }
            finally
            {
                finalizing = outer;
            }
        }

        // Signal handlers connected via events. Entries are removed by the
        // closure destroy notify, i.e. whenever the handler is disconnected,
        // whether that is from managed or unmanaged code.
        readonly ConcurrentDictionary<
            string,
            System.Collections.Generic.List<(CClosureData Data, CULong Id)>
        > eventSignalHandlers = new();

        /// <summary>
        /// For internal runtime use only: the C# object that the unmanaged object
        /// has, or null.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static Object? GetExistingInstance(IntPtr handle) =>
            handle != IntPtr.Zero && TryGetLiveProxy(handle, out var proxy, out _) ? proxy : null;

        ConnectedHandlers? connectedHandlers;

        // unmanaged code removed handlers, e.g. all of a closed window
        volatile bool hasLostHandlers;

        /// <summary>
        /// The handlers that C# connected to this object.
        /// </summary>
        internal ConnectedHandlers ConnectedHandlers
        {
            get
            {
                var owner = StateOwner;
                lock (owner.toggleLock)
                {
                    return owner.connectedHandlers ??= new();
                }
            }
        }

        /// <summary>
        /// Connects event handler as signal.
        /// </summary>
        /// <remarks>
        /// For generated code (interface signals).
        /// </remarks>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public void AddEventSignalHandler(string signal, Delegate? handler)
        {
            if (handler is null)
            {
                return;
            }
            if (StateOwner is var owner && !ReferenceEquals(owner, this))
            {
                owner.AddEventSignalHandler(signal, handler);
                return;
            }

            var list = eventSignalHandlers.GetOrAdd(signal, (_) => new());

            // Hold the lock while connecting so that a disconnect from another
            // thread can't run the destroy notify before the entry is added.
            lock (list)
            {
                var (ret, data) = this.ConnectData(signal, handler, free: d =>
                {
                    lock (list)
                    {
                        if (list.RemoveAll(x => ReferenceEquals(x.Data, d)) != 0)
                        {
                            hasLostHandlers = true;
                        }
                    }
                });

                if (ret.Value == 0)
                {
                    throw new ArgumentException(
                        $"Failed to connect signal '{signal}'.",
                        nameof(signal)
                    );
                }

                list.Add((data, ret));
            }
        }

        /// <summary>
        /// Disconnects a signal handler that was connected with <see cref="AddEventSignalHandler"/>.
        /// </summary>
        /// <remarks>
        /// For generated code (interface signals).
        /// </remarks>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public void RemoveEventSignalHandler(string signal, Delegate? handler)
        {
            if (handler is null)
            {
                return;
            }
            if (StateOwner is var owner && !ReferenceEquals(owner, this))
            {
                owner.RemoveEventSignalHandler(signal, handler);
                return;
            }

            if (!eventSignalHandlers.TryGetValue(signal, out var list))
            {
                throw new ArgumentException($"signal not found", nameof(signal));
            }

            CULong? id = null;
            lock (list)
            {
                // most recently added first, like event handler removal
                for (var i = list.Count - 1; i >= 0; i--)
                {
                    if (list[i].Data.Callback.Equals(handler))
                    {
                        id = list[i].Id;
                        // the destroy notify would remove it too, but doing it
                        // here prevents disconnecting the same id twice
                        list.RemoveAt(i);
                        break;
                    }
                }
            }

            if (id is null)
            {
                if (hasLostHandlers)
                {
                    // (code that cleans up doesn't know that)
                    return;
                }
                throw new ArgumentException("handler not found", nameof(handler));
            }

            Signal.HandlerDisconnect(this, id.Value);
        }

        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        static void ManagedOnNotify(
            UnmanagedStruct* gobject_,
            ParamSpec.UnmanagedStruct* pspec_,
            IntPtr userData_
        )
        {
            var pending = GMarshal.BeginCallback();
            try
            {
                var obj = GetInstance((IntPtr)gobject_, Transfer.None)!;
                var pspec = ParamSpec.GetInstance((IntPtr)pspec_, Transfer.None)!;
                obj.propertyChangedHandler?.Invoke(
                    obj,
                    new PropertyChangedEventArgs(GetPropertyChangedName(obj, pspec))
                );
            }
            catch (Exception ex)
            {
                GMarshal.PushUnhandledException(ex);
            }
            finally
            {
                GMarshal.EndCallback(pending);
            }
        }

        // the name of the managed property, or of the GObject property if
        // there is none (e.g. a property of a class with no managed type)
        static string GetPropertyChangedName(Object obj, ParamSpec pspec)
        {
            string name = pspec.Name;
            // a property of an interface, by that interface (it may be one the
            // proxy doesn't implement, that a view implements, or one of
            // several with the name)
            var ownerType = pspec.OwnerType;
            // (generated interfaces are in the registry, lock-free; others
            // are left to the lookup by the object's type below)
            if (
                ownerType.Fundamental == GType.Interface
                && ownerType.Name is string ownerTypeName
                && GTypeRegistry.TryGet(ownerTypeName, out var interfaceEntry)
                && ObjectClass.TryGetPropertyName(interfaceEntry.Type, name) is string interfaceName
            )
            {
                return interfaceName;
            }
            // (by the tables of the generated code, not by reflection, which
            // NativeAOT can break)
            return ObjectClass.TryGetPropertyName(obj.GetType(), name) ?? name;
        }

        // for a view: the handlers added through it, with the wrappers added
        // to the owner (which pass the view as the sender)
        Dictionary<
            PropertyChangedEventHandler,
            Stack<PropertyChangedEventHandler>
        >? viewPropertyChangedHandlers;

        /// <summary>
        /// The proxy that holds the managed state (event handlers): for a view,
        /// its owner.
        /// </summary>
        Object StateOwner => viewOwner ?? this;

        PropertyChangedEventHandler? propertyChangedHandler;
        readonly object propertyChangedHandlerLock = new();
        CULong notifySignalHandler;

        #region INotifyPropertyChanged implementation

        event PropertyChangedEventHandler? INotifyPropertyChanged.PropertyChanged
        {
            add
            {
                if (StateOwner is var owner && !ReferenceEquals(owner, this))
                {
                    if (value is null)
                    {
                        return;
                    }
                    PropertyChangedEventHandler wrapper = (_, e) => value(this, e);
                    // connecting under the view's lock, so that adding and
                    // removing the same handler concurrently stay consistent
                    // (locks are always taken view first, then owner)
                    lock (propertyChangedHandlerLock)
                    {
                        ((INotifyPropertyChanged)owner).PropertyChanged += wrapper;
                        viewPropertyChangedHandlers ??= new();
                        if (!viewPropertyChangedHandlers.TryGetValue(value, out var wrappers))
                        {
                            viewPropertyChangedHandlers[value] = wrappers = new();
                        }
                        wrappers.Push(wrapper);
                    }
                    return;
                }
                lock (propertyChangedHandlerLock)
                {
                    if (propertyChangedHandler is null)
                    {
                        var (id, _) = this.ConnectData(
                            "notify",
                            new NotifySignalHandler(
                                (obj, pspec) =>
                                {
                                    obj.propertyChangedHandler?.Invoke(
                                        obj,
                                        new PropertyChangedEventArgs(
                                            GetPropertyChangedName(obj, pspec)
                                        )
                                    );
                                }
                            ),
                            // if all signals are disconnected from unmanaged code
                            // then we need to clear the managed event handers as well
                            free: _ =>
                            {
                                lock (propertyChangedHandlerLock)
                                {
                                    propertyChangedHandler = null;
                                    notifySignalHandler = default;
                                }
                            }
                        );
                        notifySignalHandler = id;
                    }
                    propertyChangedHandler += value;
                }
            }
            remove
            {
                if (StateOwner is var owner && !ReferenceEquals(owner, this))
                {
                    lock (propertyChangedHandlerLock)
                    {
                        if (
                            value is not null
                            && viewPropertyChangedHandlers?.TryGetValue(value, out var wrappers)
                                == true
                            && wrappers.TryPop(out var wrapper)
                        )
                        {
                            if (wrappers.Count == 0)
                            {
                                viewPropertyChangedHandlers.Remove(value);
                            }
                            ((INotifyPropertyChanged)owner).PropertyChanged -= wrapper;
                        }
                    }
                    return;
                }
                lock (propertyChangedHandlerLock)
                {
                    propertyChangedHandler -= value;
                    if (propertyChangedHandler is null)
                    {
                        if (notifySignalHandler.Value != default)
                        {
                            Signal.HandlerDisconnect(this, notifySignalHandler);
                            notifySignalHandler = default;
                        }
                    }
                }
            }
        }

        #endregion

        static partial void CheckNewvArgs(GType objectType, ReadOnlySpan<Parameter> parameters)
        {
            if (!objectType.IsA(GType.Object))
            {
                throw new ArgumentException("Must be a GObject", nameof(objectType));
            }
            if (!objectType.IsInstantiatable)
            {
                throw new ArgumentException("Must be instantiatable", nameof(objectType));
            }
            // (GLib's g_error() of it aborts the process)
            if (objectType.IsAbstract)
            {
                throw new ArgumentException("Must not be abstract", nameof(objectType));
            }
        }

        private static UnmanagedStruct* New<T>(params object[] parameters)
            where T : Object
        {
            if (parameters.Length % 2 != 0)
            {
                throw new ArgumentException("Expecting names and values", nameof(parameters));
            }
            var values = new System.Collections.Generic.List<(string, object?)>(
                parameters.Length / 2
            );
            for (int i = 0; i < parameters.Length; i += 2)
            {
                if (parameters[i] is not string name)
                {
                    var message = $"Expecting string at index {i}";
                    throw new ArgumentException(message, nameof(parameters));
                }
                values.Add((name, parameters[i + 1]));
            }
            return New(typeof(T).ToGType(), values);
        }

        // the properties without which a library aborts or crashes the process
        // when GLib creates an object of a class (or of a subclass of it), or
        // when it is used, by GType name: each item is a set of alternatives,
        // of which one is needed (a value that isn't null or an empty array,
        // nor an empty string of one in emptyStringIsMissing); null: the
        // class can't be created by its properties
        // at all (only by a constructor or a method that returns one), nor
        // can a subclass of it, but for one in subclassesCreatable
        static readonly Dictionary<string, string[][]?> requiredProperties = new()
        {
            // (GLib's g_assert() of them in constructed, and of properties
            // that the objects have, see CheckBinding())
            ["GBinding"] =
            [
                ["source"],
                ["target"],
                ["source-property"],
                ["target-property"],
            ],
            // (none, or none in the array, which replaces the name: a
            // critical, then a crash when it is used)
            ["GThemedIcon"] =
            [
                ["names", "name"],
            ],
            ["GdkClipboard"] =
            [
                ["display"],
            ],
            ["GtkNamedAction"] =
            [
                ["action-name"],
            ],
            ["GtkStackPage"] =
            [
                ["child"],
            ],
            // (not a member of the bindings: by name only)
            ["GdkTexture"] =
            [
                ["color-state"],
            ],
            // (its data isn't a property)
            ["GdkMemoryTexture"] = null,
            // (abstract in effect: it has no output stream, and GLib aborts
            // when it is used or disposed)
            ["GFileIOStream"] = null,
        };

        // (the classes of null in requiredProperties of which a subclass can
        // be created: it overrides what the class itself doesn't have)
        static readonly HashSet<string> subclassesCreatable = ["GFileIOStream"];

        // (the properties whose empty string the library aborts of)
        static readonly HashSet<string> emptyStringIsMissing =
        [
            "action-name",
            "source-property",
            "target-property",
        ];

        // throws if creating an object of gtype with values would abort the
        // process (see requiredProperties)
        static void CheckRequiredProperties(
            GType gtype,
            IReadOnlyList<(string Name, object? Value)> values
        )
        {
            // (of each property, its first value: GLib takes a construct
            // property, as all of these are, once, the first, and logs a
            // critical of another)
            var first = new Dictionary<string, object?>();
            foreach (var (n, v) in values)
            {
                // (what Value.Set() takes from an OwnedValue)
                first.TryAdd(
                    Canonical(n),
                    v is OwnedValue { IsDisposed: false } owned ? owned.Get() : v
                );
            }
            for (var t = gtype; t != GType.Invalid && t != GType.None; t = t.Parent)
            {
                if (
                    t.Name is not string tName
                    || !requiredProperties.TryGetValue(tName, out var required)
                )
                {
                    continue;
                }
                if (required is null)
                {
                    if (t == gtype)
                    {
                        throw new ArgumentException(
                            $"A '{tName}' can't be created by its properties (the library would abort or crash the process): create it by one of its constructors, or a method that returns one",
                            nameof(values)
                        );
                    }
                    if (!subclassesCreatable.Contains(tName))
                    {
                        throw new ArgumentException(
                            $"A '{gtype.Name}' can't be created: it is a subclass of '{tName}', which can't be created by its properties (the library would abort or crash the process)",
                            nameof(values)
                        );
                    }
                    continue;
                }
                var missing = required
                    .Where(alternatives =>
                        !alternatives.Any(p => first.TryGetValue(p, out var v) && IsSet(p, v))
                    )
                    .Select(alternatives =>
                        string.Join(
                            " or ",
                            alternatives.Select(p =>
                                p == "color-state" ? $"'{p}'" : $"'{p}' ({MemberName(p)})"
                            )
                        )
                    )
                    .ToArray();
                if (missing.Length > 0)
                {
                    var of = t == gtype ? "" : $" (a '{tName}')";
                    throw new ArgumentException(
                        $"A '{gtype.Name}'{of} can't be created without {string.Join(", ", missing)} (the library would abort or crash the process): set them in its ConstructProperties (or by name, by CreateInstance()), or create it by one of its constructors",
                        nameof(values)
                    );
                }
                if (tName == "GBinding")
                {
                    CheckBinding(first);
                }
                // (an empty array replaces the name)
                if (
                    tName == "GThemedIcon"
                    && first.TryGetValue("names", out var names)
                    && names is not null
                    && !IsSet("names", names)
                )
                {
                    var of = t == gtype ? "" : $" (a '{tName}')";
                    throw new ArgumentException(
                        $"A '{gtype.Name}'{of} can't be created with an empty 'names' (Names) (the library would crash the process): give a name in it, or set only 'name' (Name)",
                        nameof(values)
                    );
                }
            }
        }

        // (GLib takes '_' for '-' in a property name, and the name of a
        // type before "::")
        static string Canonical(string name)
        {
            var i = name.IndexOf("::", StringComparison.Ordinal);
            return (i < 0 ? name : name[(i + 2)..]).Replace('_', '-');
        }

        // (not null or an empty array, nor an empty string of one in
        // emptyStringIsMissing)
        static bool IsSet(string property, object? value) =>
            value switch
            {
                null => false,
                string s => s.Length > 0 || !emptyStringIsMissing.Contains(property),
                Utf8 or Filename => value.ToString() is { Length: > 0 }
                    || !emptyStringIsMissing.Contains(property),
                System.Array a => a.Length > 0,
                GISharp.Lib.GLib.Strv s => s.Length > 0,
                _ => true,
            };

        // (GLib aborts the process of a binding of a property that its
        // object doesn't have)
        static void CheckBinding(Dictionary<string, object?> values)
        {
            object? Get(string name) => values.GetValueOrDefault(name);
            foreach (
                var (obj, property) in new[]
                {
                    ("source", "source-property"),
                    ("target", "target-property"),
                }
            )
            {
                if (Get(obj) is not Object o || Get(property)?.ToString() is not string name)
                {
                    continue;
                }
                var objClass = TypeClass.GetInstance<ObjectClass>(o.GetGType());
                if (objClass.FindProperty(name) is null)
                {
                    throw new ArgumentException(
                        $"A 'GBinding' can't be created with '{property}' ({MemberName(property)}) '{name}': its {obj} (a '{o.GetGType().Name}') has no such property (GLib would abort the process)",
                        nameof(values)
                    );
                }
            }
        }

        // (the member of ConstructProperties of a property, e.g.
        // SourceProperty of "source-property")
        static string MemberName(string property) =>
            string.Concat(
                property
                    .Split('-', '_')
                    .Where(x => x.Length > 0)
                    .Select(x => char.ToUpperInvariant(x[0]) + x[1..])
            );

        // a new object of gtype with properties, by name
        static UnmanagedStruct* New(GType gtype, IReadOnlyList<(string Name, object? Value)> values)
        {
            CheckRequiredProperties(gtype, values);
            var nParameters = values.Count;
            var paramArray = stackalloc Parameter[nParameters];
            // (the ones initialized so far, which are freed)
            var initialized = 0;
            try
            {
                var objClass = TypeClass.GetInstance<ObjectClass>(gtype);
                foreach (var (name, v) in values)
                {
                    var paramSpec = objClass.FindProperty(name);
                    if (paramSpec is null)
                    {
                        var message =
                            $"A '{gtype.Name}' can't be created with '{name}': {ObjectClass.NoSuchProperty((ObjectClass.UnmanagedStruct*)objClass.UnsafeHandle, name)}";
                        GC.KeepAlive(objClass);
                        throw new ArgumentException(message, nameof(values));
                    }
                    var value = new Value(paramSpec.ValueType);
                    try
                    {
                        value.Set(v);
                    }
                    catch
                    {
                        value.Unset();
                        throw;
                    }
                    paramArray[initialized++] = new Parameter(
                        (byte*)GMarshal.StringToUtf8Ptr(name),
                        value
                    );
                }

                CheckNewvArgs(gtype, new ReadOnlySpan<Parameter>(paramArray, nParameters));
                var ret = g_object_newv(gtype, (uint)nParameters, paramArray);
                try
                {
                    // (of a callback while GLib created it, e.g. a property
                    // setter of a class defined in C#)
                    GMarshal.PopUnhandledException();
                }
                catch
                {
                    // (its C# object, if it got one, keeps only its toggle
                    // reference, which its finalizer releases, but for one
                    // that keeps itself, e.g. a GtkWindow; none if the
                    // constructor of a class defined in C# failed, and
                    // GLib returned NULL)
                    if (ret is not null)
                    {
                        ReleaseNew(ret, GetOwnershipOfNew(ret));
                    }
                    throw;
                }
                return ret;
            }
            finally
            {
                for (int i = 0; i < initialized; i++)
                {
                    paramArray[i].Free();
                }
            }
        }

        /// <summary>
        /// Creates a new instance of type <typeparamref name="T"/> using the specified
        /// property names and values.
        /// </summary>
        /// <returns>The instance.</returns>
        /// <param name="parameters">Property name and value pairs.</param>
        /// <typeparam name="T">The 1st type parameter.</typeparam>
        public static T CreateInstance<T>(params object[] parameters)
            where T : Object
        {
            var handle = New<T>(parameters);
            var ownership = GetOwnershipOfNew(handle);
            var instance = GetInstance<T>((IntPtr)handle, ownership)!;
            if (ownership == Transfer.None)
            {
                SinkNew(handle);
            }
            // (see Object(PropertyValues))
            GC.KeepAlive(parameters);

            return instance;
        }

        /// <summary>
        /// Creates a new object of this class with properties
        /// (g_object_newv()), for the constructor of a
        /// class that takes its <c>ConstructProperties</c>, e.g.
        /// <c>new SimpleAction(new() { Name = "open" })</c>.
        /// </summary>
        /// <param name="properties">
        /// the values of the properties that were set
        /// </param>
        /// <remarks>
        /// <para>
        /// A class defined in C# (with <see cref="GTypeAttribute"/>) doesn't
        /// call it itself: the generator writes its constructors (one
        /// without parameters, one with its <c>ConstructProperties</c>, and,
        /// unless it is sealed, one with <see cref="PropertyValues"/> for
        /// its subclasses), which chain to this one, and a constructor of
        /// its own chains to one of them, as <c>: this()</c> or
        /// <c>: this(new ConstructProperties { … })</c> (GI1102). Such a
        /// class needs C# 9 or later, which the generator writes code for
        /// (GI1007).
        /// </para>
        /// <para>
        /// GLib calls back into the object while creating it (to set its
        /// construct properties, or <see cref="DoConstructed"/>), and gets
        /// this C# object, whose field initializers have run but whose
        /// constructor bodies run after.
        /// </para>
        /// </remarks>
        /// <exception cref="ArgumentException">
        /// A property doesn't exist, or its value is not of its type.
        /// </exception>
        /// <exception cref="NotSupportedException">
        /// This is a class without a <see cref="GTypeAttribute"/>.
        /// </exception>
        [EditorBrowsable(EditorBrowsableState.Never)]
        protected Object(PropertyValues properties)
            : base(IntPtr.Zero, Transfer.None)
        {
            ArgumentNullException.ThrowIfNull(properties);
            var type = GetType();
            var gtypeAttribute = (GTypeAttribute?)
                Attribute.GetCustomAttribute(type, typeof(GTypeAttribute), inherit: false);
            if (gtypeAttribute is null)
            {
                Abandon();
                var message = $"{type} has no [GType]: a class defined in C# needs one";
                throw new NotSupportedException(message);
            }
            UnmanagedStruct* handle_;
            // (of a class defined in C#, which GLib calls back into while
            // creating it; restored for one created on the way, e.g. by a
            // property setter)
            var outer = constructingObject;
            try
            {
                var gtype = type.ToGType();
                constructingObject = gtypeAttribute.IsProxyForUnmanagedType ? null : (this, gtype);
                handle_ = New(gtype, properties.Values);
            }
            catch
            {
                // (attached by a callback, then an exception of one: New()
                // released the new reference, and the finalizer releases the
                // toggle reference of this C# object)
                if (handle == IntPtr.Zero)
                {
                    Abandon();
                }
                throw;
            }
            finally
            {
                constructingObject = outer;
            }
            // (as by CreateInstance(): e.g. not the reference that a GtkWindow
            // keeps itself)
            var ownership = GetOwnershipOfNew(handle_);
            if (handle != IntPtr.Zero)
            {
                // attached while GLib created it (by GetInstance(), with a
                // reference of its own): the new one, if it is ours, is
                // released
                if (ownership == Transfer.Full)
                {
                    g_object_unref(handle_);
                }
                else
                {
                    SinkNew(handle_);
                }
                GC.KeepAlive(properties);
                return;
            }
            handle = (IntPtr)handle_;
            try
            {
                Initialize((IntPtr)handle_, ownership, null);
            }
            catch (ProxyExistsException)
            {
                // (another C# object got the new object while it was being
                // created; Initialize() released nothing)
                if (ownership == Transfer.Full)
                {
                    g_object_unref(handle_);
                }
                throw;
            }
            // (a GBinding keeps itself until its source or target is gone,
            // which must not be before this C# object has a reference)
            GC.KeepAlive(properties);
        }

        // the C# object of a class defined in C# that Object(PropertyValues)
        // is creating, and its GType, which GetInstance() attaches to the
        // object when GLib first calls back with it
        [ThreadStatic]
        static (Object Object, GType GType)? constructingObject;

        /// <summary>
        /// Creates a new instance of a <see cref="Object"/>.
        /// </summary>
        public Object()
            : this((IntPtr)New<Object>(), Transfer.Full)
        {
            if (GetType() != typeof(Object))
            {
                throw new InvalidOperationException("Can't chain to this constructor");
            }
        }

        /// <summary>
        /// Creates a binding between <paramref name="sourceProperty"/> of this
        /// instance and <paramref name="targetProperty"/> of
        /// <paramref name="target"/>: whenever the source property changes, the
        /// target property is set to the same value (GLib converts it if the
        /// types differ).
        /// </summary>
        /// <param name="sourceProperty">
        /// the GObject name of the property of this instance to bind
        /// </param>
        /// <param name="target">the target object</param>
        /// <param name="targetProperty">
        /// the GObject name of the property of <paramref name="target"/> to bind
        /// </param>
        /// <param name="flags">flags to pass to <see cref="Binding"/></param>
        /// <returns>
        /// the binding, which lasts until <see cref="Binding.Unbind"/>, or until
        /// this instance or <paramref name="target"/> is finalized
        /// </returns>
        /// <exception cref="ArgumentException">
        /// An object has no property of the name, or one that can't be bound:
        /// the source property has to be readable, the target property
        /// writable after construction (each both for
        /// <see cref="BindingFlags.Bidirectional"/>), and they can't be the
        /// same property of the same object, nor other than <c>bool</c> for
        /// <see cref="BindingFlags.InvertBoolean"/> without a transformation
        /// function.
        /// </exception>
        /// <exception cref="InvalidOperationException">
        /// A callback, e.g. the set accessor of the target property with
        /// <see cref="BindingFlags.SyncCreate"/>, has ended the binding, e.g.
        /// by disposing <paramref name="target"/>.
        /// </exception>
        /// <remarks>
        /// An exception of a callback, e.g. of the set accessor of the target
        /// property with <see cref="BindingFlags.SyncCreate"/>, is thrown
        /// here, and there is no binding then.
        /// </remarks>
        [Since("2.26")]
        public Binding BindProperty(
            string sourceProperty,
            Object target,
            string targetProperty,
            BindingFlags flags
        ) =>
            BindProperty(
                sourceProperty,
                target,
                targetProperty,
                flags,
                default(BindingTransformFunc),
                null
            );

        /// <summary>
        /// Creates a binding, as
        /// <see cref="BindProperty(string,Object,string,BindingFlags,BindingTransformFunc,BindingTransformFunc)"/>,
        /// with closures as the transformation functions.
        /// </summary>
        /// <param name="sourceProperty">
        /// the GObject name of the property of this instance to bind
        /// </param>
        /// <param name="target">the target object</param>
        /// <param name="targetProperty">
        /// the GObject name of the property of <paramref name="target"/> to bind
        /// </param>
        /// <param name="flags">flags to pass to <see cref="Binding"/></param>
        /// <param name="transformTo">
        /// transforms from this instance to the <paramref name="target"/>
        /// </param>
        /// <param name="transformFrom">
        /// transforms from the <paramref name="target"/> to this instance
        /// </param>
        /// <returns>the binding</returns>
        /// <exception cref="ArgumentException">
        /// An object has no property of the name, or one that can't be bound:
        /// the source property has to be readable, the target property
        /// writable after construction (each both for
        /// <see cref="BindingFlags.Bidirectional"/>), and they can't be the
        /// same property of the same object, nor other than <c>bool</c> for
        /// <see cref="BindingFlags.InvertBoolean"/> without a transformation
        /// function.
        /// </exception>
        /// <exception cref="InvalidOperationException">
        /// A callback, e.g. the set accessor of the target property with
        /// <see cref="BindingFlags.SyncCreate"/>, has ended the binding, e.g.
        /// by disposing <paramref name="target"/>. (Not if a transformation
        /// function got the <see cref="Binding"/> before: that is returned.)
        /// </exception>
        /// <remarks>
        /// An exception of a callback, e.g. of the set accessor of the target
        /// property with <see cref="BindingFlags.SyncCreate"/>, is thrown
        /// here, and there is no binding then.
        /// </remarks>
        [Since("2.26")]
        public Binding BindProperty(
            string sourceProperty,
            Object target,
            string targetProperty,
            BindingFlags flags,
            Closure transformTo,
            Closure transformFrom
        )
        {
            ArgumentNullException.ThrowIfNull(transformTo);
            ArgumentNullException.ThrowIfNull(transformFrom);
            CheckBind(sourceProperty, target, targetProperty, flags, true);
            // (a disposed one throws before RefClosure() of the other)
            _ = transformFrom.UnsafeHandle;
            // (not g_object_bind_property_with_closures(), which doesn't tell
            // that the binding is gone, see Bind())
            return Bind(
                sourceProperty,
                target,
                targetProperty,
                flags,
                new()
                {
                    ClosureTo_ = RefClosure(transformTo),
                    ClosureFrom_ = RefClosure(transformFrom),
                },
                &BindPropertyClosureTo,
                &BindPropertyClosureFrom
            );
        }

        /// <summary>
        /// Creates a binding between <paramref name="sourceProperty"/> on
        /// this instance and <paramref name="targetProperty"/> on <paramref name="target"/>,
        /// allowing you to set the transformation functions to be used by
        /// the binding.
        /// </summary>
        /// <remarks>
        /// If flags contains <see cref="BindingFlags.Bidirectional"/> then the
        /// binding will be mutual: if <paramref name="targetProperty"/> on
        /// <paramref name="target"/> changes then the <paramref name="sourceProperty"/>
        /// on this instance will be updated as well. The <paramref name="transformFrom"/>
        /// function is only used in case of bidirectional bindings, otherwise it will be ignored.
        ///
        /// The binding will automatically be removed when either the this instance
        /// or the <paramref name="target"/> instances are finalized. To remove the binding
        /// without affecting this instance and the <paramref name="target"/> you can
        /// just call <see cref="Binding.Unbind"/> on the returned <see cref="Binding"/> instance.
        ///
        /// An <see cref="Object"/> can have multiple bindings.
        ///
        /// An exception of a callback, e.g. of the set accessor of the target
        /// property with <see cref="BindingFlags.SyncCreate"/>, is thrown
        /// here, and there is no binding then.
        /// </remarks>
        /// <param name="sourceProperty">
        /// the property on this instance to bind
        /// </param>
        /// <param name="target">
        /// the target <see cref="Object"/>
        /// </param>
        /// <param name="targetProperty">
        /// the property on <paramref name="target"/> to bind
        /// </param>
        /// <param name="flags">
        /// flags to pass to <see cref="Binding"/>
        /// </param>
        /// <param name="transformTo">
        /// the transformation function from this instance to the <paramref name="target"/>,
        /// or <c>null</c> to use the default
        /// </param>
        /// <param name="transformFrom">
        /// the transformation function from the <paramref name="target"/> to this
        /// instance, or <c>null</c> to use the default
        /// </param>
        /// <returns>
        /// the <see cref="Binding"/> instance representing the binding between
        /// the two <see cref="Object"/> instances. The binding is released
        /// whenever the <see cref="Binding"/> reference count reaches zero.
        /// </returns>
        /// <exception cref="ArgumentException">
        /// An object has no property of the name, or one that can't be bound:
        /// the source property has to be readable, the target property
        /// writable after construction (each both for
        /// <see cref="BindingFlags.Bidirectional"/>), and they can't be the
        /// same property of the same object, nor other than <c>bool</c> for
        /// <see cref="BindingFlags.InvertBoolean"/> without a transformation
        /// function.
        /// </exception>
        /// <exception cref="InvalidOperationException">
        /// A callback, e.g. the set accessor of the target property with
        /// <see cref="BindingFlags.SyncCreate"/>, has ended the binding, e.g.
        /// by disposing <paramref name="target"/>. (Not if a transformation
        /// function got the <see cref="Binding"/> before: that is returned.)
        /// </exception>
        [Since("2.26")]
        public Binding BindProperty(
            string sourceProperty,
            Object target,
            string targetProperty,
            BindingFlags flags,
            BindingTransformFunc? transformTo,
            BindingTransformFunc? transformFrom
        )
        {
            CheckBind(
                sourceProperty,
                target,
                targetProperty,
                flags,
                transformTo is not null || transformFrom is not null
            );
            return Bind(
                sourceProperty,
                target,
                targetProperty,
                flags,
                new() { TransformTo = transformTo, TransformFrom = transformFrom },
                transformTo is null ? null : &BindPropertyTransformTo,
                transformFrom is null ? null : &BindPropertyTransformFrom
            );
        }

        Binding Bind(
            string sourceProperty,
            Object target,
            string targetProperty,
            BindingFlags flags,
            BindDataUserData userData,
            delegate* unmanaged[Cdecl]<
                Binding.UnmanagedStruct*,
                Value*,
                Value*,
                IntPtr,
                Runtime.Boolean> transformTo_,
            delegate* unmanaged[Cdecl]<
                Binding.UnmanagedStruct*,
                Value*,
                Value*,
                IntPtr,
                Runtime.Boolean> transformFrom_
        )
        {
            using var sourcePropertyCopy = new TemporaryUtf8(
                sourceProperty,
                stackalloc byte[TemporaryUtf8.BufferSize]
            );
            using var targetPropertyCopy = new TemporaryUtf8(
                targetProperty,
                stackalloc byte[TemporaryUtf8.BufferSize]
            );
            var handle = GCHandle.Alloc(userData);
            var binding_ = g_object_bind_property_full(
                (UnmanagedStruct*)UnsafeHandle,
                sourcePropertyCopy.Pointer,
                (UnmanagedStruct*)target.UnsafeHandle,
                targetPropertyCopy.Pointer,
                flags,
                transformTo_,
                transformFrom_,
                (IntPtr)handle,
                &BindPropertyNotify
            );
            // (popped first, as GetInstance() would throw it)
            ExceptionDispatchInfo? exception = null;
            try
            {
                GMarshal.PopUnhandledException();
            }
            catch (Exception ex)
            {
                exception = ExceptionDispatchInfo.Capture(ex);
            }
            // With SyncCreate, GLib has set the target property, and a
            // callback (an accessor, a handler, a transform function) may have
            // ended the binding, e.g. disposed the target: binding_ may be
            // freed then, but not the C# object that a transform function got
            // (which that may have disposed, if the binding hasn't ended).
            var ret = userData.IsNotified
                ? userData.NewBinding
                : GetInstance<Binding>((IntPtr)binding_, Transfer.None);
            // (the user data, which lasts as long as the binding, must not
            // keep the C# object)
            userData.IsCreated = true;
            userData.NewBinding = null;
            if (binding_ is null && !userData.IsNotified)
            {
                userData.UnrefClosures();
                handle.Free();
            }
            GC.KeepAlive(this);
            GC.KeepAlive(target);
            if (exception is not null)
            {
                // (the caller doesn't get the binding, and couldn't unbind it)
                if (!userData.IsNotified)
                {
                    ret?.Unbind();
                }
                exception.Throw();
            }
            return ret
                ?? throw new InvalidOperationException(
                    userData.IsNotified
                        ? "A callback has ended the binding, e.g. by disposing its source or target"
                        // (CheckBind() has the reasons for which GLib refuses)
                        : "GLib refused to bind the properties"
                );
        }

        private sealed class BindDataUserData
        {
            public BindingTransformFunc? TransformTo;
            public BindingTransformFunc? TransformFrom;

            // (with a reference of their own, as the caller may dispose its
            // C# objects while the binding lasts)
            public Closure.UnmanagedStruct* ClosureTo_;
            public Closure.UnmanagedStruct* ClosureFrom_;

            // if Bind() has returned
            public bool IsCreated;

            // the C# object of the binding, if a transform function was
            // called before that
            public Binding? NewBinding;

            // if GLib has released this: the binding is unbound or freed
            public bool IsNotified;

            // (natively, as Dispose() of a C# object throws the exception of a
            // callback that is pending)
            public void UnrefClosures()
            {
                if (ClosureTo_ is not null)
                {
                    g_closure_unref(ClosureTo_);
                }
                if (ClosureFrom_ is not null)
                {
                    g_closure_unref(ClosureFrom_);
                }
            }

            public Binding GetBinding(Binding.UnmanagedStruct* binding_)
            {
                var binding = GetInstance<Binding>((IntPtr)binding_, Transfer.None)!;
                if (!IsCreated)
                {
                    NewBinding = binding;
                }
                return binding;
            }
        }

        [DllImport("gobject-2.0", CallingConvention = CallingConvention.Cdecl)]
        static extern Closure.UnmanagedStruct* g_closure_ref(Closure.UnmanagedStruct* closure);

        [DllImport("gobject-2.0", CallingConvention = CallingConvention.Cdecl)]
        static extern void g_closure_unref(Closure.UnmanagedStruct* closure);

        [DllImport("gobject-2.0", CallingConvention = CallingConvention.Cdecl)]
        static extern void g_closure_set_marshal(Closure.UnmanagedStruct* closure, IntPtr marshal);

        // (as g_object_bind_property_with_closures(), which gives a closure
        // without a marshaller, as g_cclosure_new() makes it, the generic one)
        static Closure.UnmanagedStruct* RefClosure(Closure closure)
        {
            var closure_ = g_closure_ref((Closure.UnmanagedStruct*)closure.UnsafeHandle);
            GC.KeepAlive(closure);
            if (closure_->Marshal is null)
            {
                g_closure_set_marshal(
                    closure_,
                    CLibrary.GetSymbol("gobject-2.0", "g_cclosure_marshal_generic")
                );
            }
            return closure_;
        }

        [DllImport("gobject-2.0", CallingConvention = CallingConvention.Cdecl)]
        static extern void g_closure_invoke(
            Closure.UnmanagedStruct* closure,
            Value* returnValue,
            uint nParamValues,
            Value* paramValues,
            IntPtr invocationHint
        );

        [DllImport("gobject-2.0", CallingConvention = CallingConvention.Cdecl)]
        static extern void g_value_set_boxed(Value* value, IntPtr vBoxed);

        [DllImport("gobject-2.0", CallingConvention = CallingConvention.Cdecl)]
        static extern IntPtr g_value_get_boxed(Value* value);

        [DllImport("gobject-2.0", CallingConvention = CallingConvention.Cdecl)]
        static extern Runtime.Boolean g_value_get_boolean(Value* value);

        [DllImport("gobject-2.0", CallingConvention = CallingConvention.Cdecl)]
        static extern void g_value_copy(Value* srcValue, Value* destValue);

        [DllImport("gobject-2.0", CallingConvention = CallingConvention.Cdecl)]
        static extern void g_value_unset(Value* value);

        // (as g_object_bind_property_with_closures(): the closure's arguments
        // are the binding and the two GValues, boxed, of which it changes the
        // second; its exception is left pending, for the caller of GLib, and
        // the managed methods of Value would throw it here)
        static Runtime.Boolean InvokeTransform(
            Closure.UnmanagedStruct* closure_,
            Binding binding,
            Value* fromValue_,
            Value* toValue_
        )
        {
            var params_ = stackalloc Value[3];
            Value ret = default;
            for (var i = 0; i < 3; i++)
            {
                params_[i] = default;
            }
            try
            {
                params_[0].Init(typeof(Binding).ToGType());
                params_[0].Set(binding);
                params_[1].Init(typeof(Value).ToGType());
                g_value_set_boxed(&params_[1], (IntPtr)fromValue_);
                params_[2].Init(typeof(Value).ToGType());
                g_value_set_boxed(&params_[2], (IntPtr)toValue_);
                ret.Init(GType.Boolean);
                g_closure_invoke(closure_, &ret, 3, params_, IntPtr.Zero);
                var isSet = g_value_get_boolean(&ret);
                if (isSet.IsTrue())
                {
                    g_value_copy((Value*)g_value_get_boxed(&params_[2]), toValue_);
                }
                return isSet;
            }
            finally
            {
                for (var i = 0; i < 3; i++)
                {
                    if (params_[i].ValueGType != GType.Invalid)
                    {
                        g_value_unset(&params_[i]);
                    }
                }
            }
        }

        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        private static Runtime.Boolean BindPropertyClosureTo(
            Binding.UnmanagedStruct* binding_,
            Value* fromValue_,
            Value* toValue_,
            IntPtr userData_
        )
        {
            var pending = GMarshal.BeginCallback();
            try
            {
                var userData = (BindDataUserData)((GCHandle)userData_).Target!;
                var binding = userData.GetBinding(binding_);
                return InvokeTransform(userData.ClosureTo_, binding, fromValue_, toValue_);
            }
            catch (Exception ex)
            {
                GMarshal.PushUnhandledException(ex);
                return default;
            }
            finally
            {
                GMarshal.EndCallback(pending);
            }
        }

        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        private static Runtime.Boolean BindPropertyClosureFrom(
            Binding.UnmanagedStruct* binding_,
            Value* fromValue_,
            Value* toValue_,
            IntPtr userData_
        )
        {
            var pending = GMarshal.BeginCallback();
            try
            {
                var userData = (BindDataUserData)((GCHandle)userData_).Target!;
                var binding = userData.GetBinding(binding_);
                return InvokeTransform(userData.ClosureFrom_, binding, fromValue_, toValue_);
            }
            catch (Exception ex)
            {
                GMarshal.PushUnhandledException(ex);
                return default;
            }
            finally
            {
                GMarshal.EndCallback(pending);
            }
        }

        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        private static Runtime.Boolean BindPropertyTransformTo(
            Binding.UnmanagedStruct* binding_,
            Value* toValue_,
            Value* fromValue_,
            IntPtr userData_
        )
        {
            var pending = GMarshal.BeginCallback();
            try
            {
                ref var toValue = ref Unsafe.AsRef<Value>(toValue_);
                ref var fromValue = ref Unsafe.AsRef<Value>(fromValue_);
                var gcHandle = (GCHandle)userData_;
                var userData = (BindDataUserData)gcHandle.Target!;
                var binding = userData.GetBinding(binding_);
                var ret = userData.TransformTo!(binding, toValue, ref fromValue);
                return ret.ToBoolean();
            }
            catch (Exception ex)
            {
                GMarshal.PushUnhandledException(ex);
                return default;
            }
            finally
            {
                GMarshal.EndCallback(pending);
            }
        }

        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        private static Runtime.Boolean BindPropertyTransformFrom(
            Binding.UnmanagedStruct* binding_,
            Value* toValue_,
            Value* fromValue_,
            IntPtr userData_
        )
        {
            var pending = GMarshal.BeginCallback();
            try
            {
                ref var toValue = ref Unsafe.AsRef<Value>(toValue_);
                ref var fromValue = ref Unsafe.AsRef<Value>(fromValue_);
                var gcHandle = (GCHandle)userData_;
                var userData = (BindDataUserData)gcHandle.Target!;
                var binding = userData.GetBinding(binding_);
                var ret = userData.TransformFrom!(binding, toValue, ref fromValue);
                return ret.ToBoolean();
            }
            catch (Exception ex)
            {
                GMarshal.PushUnhandledException(ex);
                return default;
            }
            finally
            {
                GMarshal.EndCallback(pending);
            }
        }

        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        private static void BindPropertyNotify(IntPtr userData_)
        {
            var pending = GMarshal.BeginCallback();
            try
            {
                var gcHandle = (GCHandle)userData_;
                var userData = (BindDataUserData)gcHandle.Target!;
                userData.IsNotified = true;
                userData.UnrefClosures();
                gcHandle.Free();
            }
            catch (Exception ex)
            {
                GMarshal.PushUnhandledException(ex);
            }
            finally
            {
                GMarshal.EndCallback(pending);
            }
        }

        /// <summary>
        /// Gets a property of an object, converted to
        /// <typeparamref name="T"/> (see <see cref="Value.Get{T}()"/>), e.g.
        /// <c>GetProperty&lt;int&gt;("n")</c> of a property of type guint.
        /// </summary>
        /// <param name="propertyName">
        /// the GType system name of the property to get
        /// </param>
        /// <exception cref="ArgumentException">
        /// Throw when <paramref name="propertyName"/> is not a valid property name
        /// </exception>
        /// <exception cref="InvalidCastException">
        /// The value can't be converted to <typeparamref name="T"/>.
        /// </exception>
        public T GetProperty<T>(string propertyName)
        {
            var value = NewPropertyValue(propertyName);
            try
            {
                GetProperty(propertyName, ref value);
                // (as T: e.g. a GPtrArray as a PtrArray<T>)
                return value.Get<T>();
            }
            finally
            {
                value.Unset();
            }
        }

        /// <summary>
        /// Gets a property of an object.
        /// </summary>
        /// <param name="propertyName">
        /// the GType system name of the property to get
        /// </param>
        /// <returns>
        /// the property value
        /// </returns>
        /// <exception cref="ArgumentException">
        /// Throw when <paramref name="propertyName"/> is not a valid property name
        /// </exception>
        public object? GetProperty(string propertyName)
        {
            var value = NewPropertyValue(propertyName);
            try
            {
                GetProperty(propertyName, ref value);
                var ret = value.Get();
                return ret;
            }
            finally
            {
                value.Unset();
            }
        }

        // the ParamSpec of a property (GLib only logs a critical of a name
        // that is no property's)
        ParamSpec.UnmanagedStruct* FindProperty(string name, string paramName)
        {
            var class_ = *(ObjectClass.UnmanagedStruct**)UnsafeHandle;
            ArgumentNullException.ThrowIfNull(name, paramName);
            var pspec_ = ObjectClass.FindProperty(class_, name);
            var message = pspec_ is null ? ObjectClass.NoSuchProperty(class_, name) : null;
            GC.KeepAlive(this);
            if (message is not null)
            {
                throw new ArgumentException(message, paramName);
            }
            return pspec_;
        }

        partial void CheckNotifyArgs(string propertyName)
        {
            FindProperty(propertyName, nameof(propertyName));
            GC.KeepAlive(this);
        }

        // (GLib only logs a critical, and returns NULL)
        void CheckBind(
            string sourceProperty,
            Object target,
            string targetProperty,
            BindingFlags flags,
            bool hasTransform
        )
        {
            var source_ = FindProperty(sourceProperty, nameof(sourceProperty));
            ArgumentNullException.ThrowIfNull(target);
            var target_ = target.FindProperty(targetProperty, nameof(targetProperty));
            CheckBindName(sourceProperty, nameof(sourceProperty));
            CheckBindName(targetProperty, nameof(targetProperty));
            if (UnsafeHandle == target.UnsafeHandle && source_ == target_)
            {
                throw new ArgumentException(
                    $"The property \"{targetProperty}\" can't be bound to itself",
                    nameof(targetProperty)
                );
            }
            var both = flags.HasFlag(BindingFlags.Bidirectional);
            CheckBindFlags(source_, sourceProperty, true, both, nameof(sourceProperty));
            CheckBindFlags(target_, targetProperty, both, true, nameof(targetProperty));
            if (flags.HasFlag(BindingFlags.InvertBoolean) && !hasTransform)
            {
                CheckBindBoolean(source_, sourceProperty, nameof(sourceProperty));
                CheckBindBoolean(target_, targetProperty, nameof(targetProperty));
            }
            GC.KeepAlive(this);
            GC.KeepAlive(target);
        }

        static void CheckBindBoolean(
            ParamSpec.UnmanagedStruct* pspec_,
            string name,
            string paramName
        )
        {
            if (pspec_->ValueType != GType.Boolean)
            {
                throw new ArgumentException(
                    $"The property \"{name}\" isn't a bool, so InvertBoolean can't invert it",
                    paramName
                );
            }
        }

        static void CheckBindFlags(
            ParamSpec.UnmanagedStruct* pspec_,
            string name,
            bool read,
            bool write,
            string paramName
        )
        {
            var flags = pspec_->Flags;
            var problem =
                read && !flags.HasFlag(ParamFlags.Readable) ? "isn't readable"
                : write && !flags.HasFlag(ParamFlags.Writable) ? "isn't writable"
                : write && flags.HasFlag(ParamFlags.ConstructOnly)
                    ? "can only be set at construction"
                : null;
            if (problem is not null)
            {
                throw new ArgumentException(
                    $"The property \"{name}\" {problem}, so it can't be the {(paramName == "sourceProperty" ? "source" : "target")} of this binding",
                    paramName
                );
            }
        }

        // (GLib finds a property by "Type::name" too, but doesn't bind it)
        static void CheckBindName(string name, string paramName)
        {
            if (name.Contains("::", StringComparison.Ordinal))
            {
                throw new ArgumentException(
                    $"A binding takes the name of a property without its type, not \"{name}\"",
                    paramName
                );
            }
        }

        // a value of the type of a property
        Value NewPropertyValue(string propertyName)
        {
            var ret = new Value(FindProperty(propertyName, nameof(propertyName))->ValueType);
            GC.KeepAlive(this);
            return ret;
        }

        /// <summary>
        /// Sets a property on an object.
        /// </summary>
        /// <param name="propertyName">
        /// the name of the property to set
        /// </param>
        /// <param name="value">
        /// the value
        /// </param>
        /// <exception cref="ArgumentException">
        /// Throw when <paramref name="propertyName"/> is not a valid property name
        /// </exception>
        public void SetProperty(string propertyName, object? value)
        {
            var value_ = NewPropertyValue(propertyName);
            try
            {
                value_.Set(value);
                SetProperty(propertyName, in value_);
            }
            finally
            {
                value_.Unset();
            }
        }

        /// <summary>
        /// Gets and sets a named field from the objects table of associations
        /// </summary>
        /// <param name="key">
        /// name of the key for that association
        /// </param>
        public object? this[string key]
        {
            get
            {
                var object_ = (UnmanagedStruct*)UnsafeHandle;
                var key_ = (byte*)GMarshal.StringToUtf8Ptr(key);
                var data_ = g_object_get_data(object_, key_);
                GMarshal.PopUnhandledException();
                GMarshal.Free((IntPtr)key_);
                var data = data_ == IntPtr.Zero ? null : GCHandle.FromIntPtr(data_).Target;
                GC.KeepAlive(this);
                return data;
            }
            set
            {
                var object_ = (UnmanagedStruct*)UnsafeHandle;
                var key_ = (byte*)GMarshal.StringToUtf8Ptr(key);
                if (value is null)
                {
                    g_object_set_data(object_, key_, IntPtr.Zero);
                    GMarshal.PopUnhandledException();
                }
                else
                {
                    var data_ = GCHandle.ToIntPtr(GCHandle.Alloc(value));
                    var destroy_ = (delegate* unmanaged[Cdecl]<IntPtr, void>)
                        &GMarshal.DestroyGCHandle;
                    g_object_set_data_full(object_, key_, data_, destroy_);
                    GMarshal.PopUnhandledException();
                }
                GMarshal.Free((IntPtr)key_);
                GC.KeepAlive(this);
            }
        }

        /// <summary>
        /// Gets and sets user data.
        /// </summary>
        /// <param name="quark">
        /// A <see cref="Quark"/>, naming the user data
        /// </param>
        public object? this[Quark quark]
        {
            get
            {
                var object_ = (UnmanagedStruct*)UnsafeHandle;
                var ret_ = g_object_get_qdata(object_, quark);
                GMarshal.PopUnhandledException();
                var ret = GCHandle.FromIntPtr(ret_).Target;
                GC.KeepAlive(this);
                return ret;
            }
            set
            {
                var object_ = (UnmanagedStruct*)UnsafeHandle;
                if (value is null)
                {
                    g_object_set_qdata(object_, quark, IntPtr.Zero);
                    GMarshal.PopUnhandledException();
                }
                else
                {
                    var data = (IntPtr)GCHandle.Alloc(value);
                    var destroy_ = (delegate* unmanaged[Cdecl]<IntPtr, void>)
                        &GMarshal.DestroyGCHandle;
                    g_object_set_qdata_full(object_, quark, data, destroy_);
                    GMarshal.PopUnhandledException();
                }
                GC.KeepAlive(this);
            }
        }

        static IntPtr CopyElement(IntPtr @object)
        {
            // (a list can have null)
            if (@object != IntPtr.Zero)
            {
                g_object_ref((UnmanagedStruct*)@object);
            }
            return @object;
        }

        // called by GLib (e.g. g_list_free_full()) to free container elements
        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        static void FreeElement(IntPtr @object)
        {
            if (@object != IntPtr.Zero)
            {
                g_object_unref((UnmanagedStruct*)@object);
            }
        }

        // (the functions of an element of a container, also for the subclasses)
#pragma warning disable CA2255 // before a container of the type is used
        [ModuleInitializer]
#pragma warning restore CA2255
        internal static void RegisterObjectElementFunctions() =>
            GMarshal.AddElementFunctions(typeof(Object), &CopyElement, &FreeElement);

        [ModuleInitializer]
        internal static void RegisterTypeResolver()
        {
            RegisterTypeResolver<Object>(GetInstance<Object>);
            RegisterInterfaceResolver(GetInstanceOfInterface);
        }

        /// <summary>
        /// Gets a managed proxy for a an unmanged GObject.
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
            where T : Object
        {
            if (handle == IntPtr.Zero)
            {
                return null;
            }

            while (true)
            {
                // see if the unmanaged object already has a live managed proxy
                if (TryGetLiveProxy(handle, out var proxy, out _))
                {
                    // release the extra reference, if there is one
                    if (ownership != Transfer.None)
                    {
                        g_object_unref((UnmanagedStruct*)handle);
                        GMarshal.PopUnhandledException();
                    }
                    return (T)proxy;
                }

                // if we get here, that means that there wasn't a viable existing
                // proxy, so we need to create a new managed instance

                // get the exact type of the object
                var ptr = Marshal.ReadIntPtr(handle);
                var gtype = *(GType*)ptr;

                // (the C# object that Object(PropertyValues) is creating it
                // for, not a new one: GLib calls back into a class defined in
                // C# while creating it)
                if (
                    constructingObject is var (constructing, constructingGType)
                    && constructingGType == gtype
                    && constructing.handle == IntPtr.Zero
                )
                {
                    constructingObject = null;
                    constructing.handle = handle;
                    constructing.Initialize(handle, ownership, null);
                    return (T)constructing;
                }

                var type = gtype.ToType();

                try
                {
                    if (GTypeRegistry.TryGet(type, out var entry) && entry.Factory is not null)
                    {
                        return (T)entry.Factory(handle, ownership);
                    }
                    // (of a type that the generated code doesn't register,
                    // e.g. Object itself, a hand-written factory; not by
                    // reflection, which NativeAOT can break)
                    if (Opaque.TryGetFactory(type, out var factory))
                    {
                        return (T)factory(handle, ownership);
                    }
                    throw Opaque.NoFactory(type);
                }
                catch (ProxyExistsException)
                {
                    // another thread attached a proxy first, use that one
                }
                catch (TargetInvocationException ex)
                    when (ex.InnerException is ProxyExistsException)
                {
                    // another thread attached a proxy first, use that one
                }
            }
        }

        /// <summary>
        /// Gets a managed proxy for an unmanaged GObject that implements a
        /// GType interface: its proxy, or a view (see GetView()) if the proxy
        /// doesn't implement the interface.
        /// </summary>
        static IOpaque? GetInstanceOfInterface(
            Type interfaceType,
            IntPtr handle,
            Transfer ownership
        )
        {
            var obj = GetInstance(handle, ownership);
            if (obj is null || interfaceType.IsInstanceOfType(obj))
            {
                return obj;
            }
            return obj.GetView(interfaceType);
        }

        /// <summary>
        /// Gets an additional proxy implementing an interface of the object
        /// that this proxy doesn't implement. An object gets one proxy, e.g. a
        /// GCharsetConverter, whose class has no managed type, the proxy of
        /// IConverter, which can't also implement the unrelated IInitable.
        /// </summary>
        /// <remarks>
        /// A proxy has one view per interface. A view is equal to the proxy (but
        /// not the same instance), keeps it alive, and keeps event handlers
        /// (signals, PropertyChanged) in it. Signal handlers can be removed
        /// through the view or the proxy; PropertyChanged handlers, which get
        /// the view as the sender, only through the view. Disposing a view does
        /// nothing; disposing the proxy invalidates its views. Views are made
        /// when marshaling (Opaque.GetInstance()), e.g. by Value.Get() of a
        /// value of an interface type.
        /// </remarks>
        Object GetView(Type interfaceType)
        {
            var map = System.Threading.LazyInitializer.EnsureInitialized(ref views);
            ObjectDisposedException.ThrowIf(ReferenceEquals(map, disposedViews), this);
            // (a view made by a concurrent call that loses is just dropped)
            var view = map.GetOrAdd(
                interfaceType,
                static (type, owner) => owner.CreateView(type),
                this
            );
            if (ReferenceEquals(Volatile.Read(ref views), disposedViews))
            {
                // disposed meanwhile, maybe without seeing this view
                view.handle = IntPtr.Zero;
                ObjectDisposedException.ThrowIf(true, this);
            }
            return view;
        }

        Object CreateView(Type interfaceType)
        {
            var gtype = GetGType();
            if (
                !GTypeRegistry.TryGet(interfaceType, out var entry)
                || entry.Factory is null
                || entry.GetGType is null
                || !gtype.IsA(entry.GetGType())
            )
            {
                var message =
                    $"{GetType()} ({gtype.Name}) can't be used as {interfaceType}: it doesn't implement it, or the interface has no proxy";
                throw new InvalidCastException(message);
            }
            // a reference of our own while constructing (against a concurrent
            // Dispose releasing the last one)
            IntPtr handle;
            lock (toggleLock)
            {
                handle = UnsafeHandle;
                g_object_ref((UnmanagedStruct*)handle);
                GC.KeepAlive(this);
            }
            constructingView = (this, handle);
            try
            {
                return (Object)entry.Factory(handle, Transfer.None);
            }
            finally
            {
                constructingView = null;
                g_object_unref((UnmanagedStruct*)handle);
            }
        }

        /// <summary>
        /// Gets a managed proxy for a an unmanged GObject.
        /// </summary>
        /// <seealso cref="GetInstance{T}"/>
        public static Object? GetInstance(IntPtr handle, Transfer ownership)
        {
            return GetInstance<Object>(handle, ownership);
        }
    }
}
