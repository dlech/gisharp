// SPDX-License-Identifier: MIT
// Copyright (c) 2016-2021 David Lechner <david@lechnology.com>

using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using GISharp.Runtime;

namespace GISharp.Lib.GObject
{
    unsafe partial class Closure
    {
        uint BitFields
        {
            get
            {
                var ret = ((UnmanagedStruct*)UnsafeHandle)->Bits0;
                GC.KeepAlive(this);
                return ret;
            }
        }

        uint RefCount => BitFields & 0x7FFF;

        // ref_count:15, meta_marshal_nouse:1, n_guards:1, n_fnotifiers:2,
        // n_inotifiers:8, in_inotify:1, floating:1, derivative_flag:1,
        // in_marshal:1, is_invalid:1
        bool IsFloating
        {
            get
            {
                var ret = ((((UnmanagedStruct*)handle)->Bits0 >> 28) & 1) != 0;
                GC.KeepAlive(this);
                return ret;
            }
        }

        /// <summary>
        /// For internal runtime use only.
        /// </summary>
        // (its factory: its constructor isn't generated)
#pragma warning disable CA2255 // before an instance is wrapped
        [ModuleInitializer]
#pragma warning restore CA2255
        internal static void RegisterClosureFactory() =>
            Opaque.AddFactory(typeof(Closure), static (handle, ownership) =>
                new Closure(handle, ownership)
            );

        /// <summary>
        /// For internal runtime use only.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public Closure(IntPtr handle, Transfer ownership)
            : base(handle)
        {
            var closure_ = (UnmanagedStruct*)handle;

            // We need to end up owning exactly one non-floating reference.
            // g_closure_sink() drops the floating reference, so it must always
            // be paired with a g_closure_ref(). For Transfer.Full of a floating
            // closure (e.g. g_cclosure_new()) sinking without a ref would free it.
            if (ownership == Transfer.None || IsFloating)
            {
                g_closure_ref(closure_);
                g_closure_sink(closure_);
            }
            GMarshal.PopUnhandledException();
        }

        /// <summary>
        /// Indicates whether the closure is currently being invoked with <see cref="Invoke"/>.
        /// </summary>
        public bool InMarshal
        {
            get
            {
                var ret_ = BitFields >> 30;
                var ret = Convert.ToBoolean(ret_ & 0x1);
                return ret;
            }
        }

        /// <summary>
        /// Indicates whether the closure has been invalidated by <see cref="Invalidate"/>.
        /// </summary>
        public bool IsInvalid
        {
            get
            {
                var ret_ = BitFields >> 31;
                var ret = Convert.ToBoolean(ret_ & 0x1);
                return ret;
            }
        }

        static readonly int sizeOfStruct = sizeof(UnmanagedStruct);

        static partial void CheckNewObjectArgs(uint sizeofClosure, Object @object)
        {
            if (sizeofClosure < sizeOfStruct)
            {
                const string message = "size must be at least as big as Closure.Struct";
                throw new ArgumentOutOfRangeException(nameof(sizeofClosure), message);
            }
        }

        /// <summary>
        /// Invokes the closure, i.e. executes the callback represented by this closure.
        /// </summary>
        /// <param name="paramValues">
        /// an array of #GValues holding the arguments on which to
        /// invoke the callback of this closure
        /// </param>
        /// <returns>The return value of the closure invocation</returns>
        /// <exception cref="ArgumentException">
        /// An argument is <c>null</c>, of which the GType is not known.
        /// </exception>
        public T Invoke<T>(params object?[] paramValues)
        {
            ArgumentNullException.ThrowIfNull(paramValues);

            var this_ = (UnmanagedStruct*)UnsafeHandle;
            // (zeroed, so the ones not initialized yet are not unset)
            var returnValue = default(Value);
            var paramValues_ = stackalloc Value[paramValues.Length];
            try
            {
                returnValue.Init(typeof(T).ToGType());
                for (int i = 0; i < paramValues.Length; i++)
                {
                    var p = paramValues[i];
                    // (the GType of an argument is the one of its type)
                    var gtype = p switch
                    {
                        null => throw new ArgumentException(
                            $"Argument {i} is null, of which the GType is not known.",
                            nameof(paramValues)
                        ),
                        string => GType.String,
                        _ => p.GetGType(),
                    };
                    paramValues_[i].Init(gtype);
                    paramValues_[i].Set(p);
                }

                g_closure_invoke(
                    this_,
                    &returnValue,
                    (uint)paramValues.Length,
                    paramValues_,
                    IntPtr.Zero
                );
                GMarshal.PopUnhandledException();
                GC.KeepAlive(this);

                return returnValue.Get<T>();
            }
            finally
            {
                if (returnValue.ValueGType != GType.Invalid)
                {
                    returnValue.Unset();
                }
                for (int i = 0; i < paramValues.Length; i++)
                {
                    if (paramValues_[i].ValueGType != GType.Invalid)
                    {
                        paramValues_[i].Unset();
                    }
                }
            }
        }

        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        internal static void ManagedDestroyNotify(IntPtr userData_, UnmanagedStruct* closure_)
        {
            try
            {
                GCHandle.FromIntPtr(userData_).Free();
            }
            catch (Exception ex)
            {
                GMarshal.PushUnhandledException(ex);
            }
        }

        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        static void ManagedMetaMarshal(
            UnmanagedStruct* closure_,
            Value* returnValue_,
            uint nParamValues_,
            Value* paramValues_,
            IntPtr invocationHint,
            IntPtr marshalData
        )
        {
            var pending = GMarshal.BeginCallback();
            try
            {
                var nParamValues = (int)nParamValues_;
                var managedParams = new object?[nParamValues];
                var data = (ManagedData)GCHandle.FromIntPtr(marshalData).Target!;
                try
                {
                    for (int i = 0; i < nParamValues; i++)
                    {
                        // (as the declared type, if known: e.g. a GStrv as a
                        // Strv<Filename>, which keeps its bytes, not a string
                        // array)
                        managedParams[i] =
                            data.ParameterTypes is { } types
                            && i < types.Length
                            && types[i] is { } type
                                ? paramValues_[i].Get(type)
                                : paramValues_[i].Get();
                    }
                }
                catch
                {
                    // (the copies of the parameters read so far, which
                    // nothing else has: not an object or a ParamSpec, which
                    // is shared)
                    foreach (var param in managedParams)
                    {
                        if (param is Value value)
                        {
                            value.Unset();
                        }
                        else if (param is IDisposable disposable and not (Object or ParamSpec))
                        {
                            disposable.Dispose();
                        }
                    }
                    throw;
                }
                var ret = data.Callback.Invoke(managedParams);
                if (returnValue_ != null && ret != NoReturnValue)
                {
                    returnValue_->Set(ret);
                }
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
        /// What the callback of a managed closure returns to leave the return
        /// value alone: e.g. as a class closure that calls no handler, which
        /// leaves the return value of a handler that ran before it.
        /// </summary>
        internal static readonly object NoReturnValue = new();

        // the callback of a managed closure, and the types of its parameters,
        // if known
        sealed record ManagedData(Func<object?[], object?> Callback, Type?[]? ParameterTypes);

        private static UnmanagedStruct* NewManaged(
            Func<object?[], object?> callback,
            Type?[]? parameterTypes
        )
        {
            ArgumentNullException.ThrowIfNull(callback);
            var sizeofClosure_ = (uint)sizeof(UnmanagedStruct);
            var dataHandle = GCHandle.Alloc(new ManagedData(callback, parameterTypes));
            var data_ = (IntPtr)dataHandle;
            var closure_ = g_closure_new_simple(sizeofClosure_, data_);
            var notifyFunc_ = (delegate* unmanaged[Cdecl]<IntPtr, UnmanagedStruct*, void>)
                &ManagedDestroyNotify;
            g_closure_add_finalize_notifier(closure_, data_, notifyFunc_);
            var metaMarshal_ = (delegate* unmanaged[Cdecl]<
                UnmanagedStruct*,
                Value*,
                uint,
                Value*,
                IntPtr,
                IntPtr,
                void>)
                &ManagedMetaMarshal;
            g_closure_set_meta_marshal(closure_, data_, metaMarshal_);
            GMarshal.PopUnhandledException();
            return closure_;
        }

        /// <summary>
        /// Creates a new closure.
        /// </summary>
        /// <remarks>
        /// As one of g_cclosure_new(), the closure is floating: its first
        /// owner (e.g. g_signal_connect_closure(), or the caller of a virtual
        /// method that returns it, see <see cref="Take"/>) sinks it.
        /// </remarks>
        public Closure(Func<object?[], object?> callback)
            : this(NewManaged(callback, null)) { }

        /// <summary>
        /// Creates a new closure whose parameters are read as
        /// <paramref name="parameterTypes"/> (see <see cref="Value.Get(Type)"/>),
        /// where one is not null.
        /// </summary>
        internal Closure(Func<object?[], object?> callback, Type?[] parameterTypes)
            : this(NewManaged(callback, parameterTypes)) { }

        // (the floating reference, for the first owner, and one of this proxy)
        Closure(UnmanagedStruct* closure_)
            : base((IntPtr)closure_)
        {
            g_closure_ref(closure_);
            ownsFloatingReference = 1;
        }

        // the floating reference of a new closure, which Take() passes on (or
        // Dispose() drops) unless something else sank it
        // (an int, for Interlocked: only one Take() gets it)
        int ownsFloatingReference;

        /// <summary>
        /// Gets a reference to the closure, for unmanaged code that takes
        /// ownership of it.
        /// </summary>
        /// <remarks>
        /// <para>
        /// The first Take() of a new closure, while it is floating, is its
        /// floating reference, as of g_cclosure_new(). A virtual method that
        /// returns a closure (e.g. create_closure of GtkBuilderScope) passes
        /// it on, and the caller sinks it.
        /// </para>
        /// <para>
        /// Any other Take() is a reference of its own: a second one, one of a
        /// closure that was sunk, and one of a closure of unmanaged code. So,
        /// as in C, such a virtual method must return a new closure each time.
        /// </para>
        /// <para>
        /// The managed object can still be used.
        /// </para>
        /// </remarks>
        public override IntPtr Take()
        {
            var closure_ = (UnmanagedStruct*)UnsafeHandle;
            if (Interlocked.Exchange(ref ownsFloatingReference, 0) == 1 && IsFloating)
            {
                return (IntPtr)closure_;
            }
            var ret = (IntPtr)g_closure_ref(closure_);
            GC.KeepAlive(this);
            return ret;
        }

        /// <inheritdoc/>
        protected override void Dispose(bool disposing)
        {
            if (handle != IntPtr.Zero)
            {
                var closure_ = (UnmanagedStruct*)handle;
                // (the floating reference, if nothing took or sank it)
                if (Interlocked.Exchange(ref ownsFloatingReference, 0) == 1 && IsFloating)
                {
                    g_closure_sink(closure_);
                }
                g_closure_unref(closure_);
            }

            base.Dispose(disposing);
            GMarshal.PopUnhandledException(disposing);
        }
    }
}
