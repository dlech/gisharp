// SPDX-License-Identifier: MIT
// Copyright (c) 2016-2021 David Lechner <david@lechnology.com>

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using GISharp.Lib.GLib;
using GISharp.Runtime;
using Boolean = GISharp.Runtime.Boolean;

namespace GISharp.Lib.GObject
{
    unsafe partial class Signal
    {
        static readonly Regex signalNameRegex = new(
            "^[a-zA-Z](?:[a-zA-Z0-9_]*|[a-zA-Z0-9-]*)$",
            RegexOptions.CultureInvariant
        );

        ///<summary>
        /// Tests if a signal name is valid.
        /// </summary>
        /// <remarks>
        /// A signal name consists of segments consisting of ASCII letters and
        /// digits, separated by either the '-' or '_' character. The first
        /// character of a signal name must be a letter. Names which violate
        /// these rules lead to undefined behavior of the GSignal system.
        ///
        /// When registering a signal and looking up a signal, either separator
        /// can be used, but they cannot be mixed.
        /// </remarks>
        /// <exception cref="ArgumentException">
        /// Thrown if <paramref name="name"/> does not meet the criteria
        /// specified in the remarks.
        /// </exception>
        public static void ValidateName(string name)
        {
            if (!signalNameRegex.IsMatch(name))
            {
                var msg = "does not meet GSignal name criteria";
                throw new ArgumentException(msg, nameof(name));
            }
        }

        /// <summary>
        /// Adds an emission hook for a signal, which will get called for any emission
        /// of that signal, independent of the instance. This is possible only
        /// for signals which don't have <see cref="SignalFlags.NoHooks"/> flag set.
        /// </summary>
        /// <param name="signalId">
        /// the signal identifier, as returned by <see cref="Lookup{T}"/>.
        /// </param>
        /// <param name="hookFunc">
        /// a <see cref="SignalEmissionHook"/> function.
        /// </param>
        /// <returns>
        /// the hook id, for later use with <see cref="RemoveEmissionHook"/>.
        /// </returns>
        public static CULong AddEmissionHook(uint signalId, SignalEmissionHook hookFunc)
        {
            return AddEmissionHook(signalId, default, hookFunc);
        }

        internal static (CULong id, CClosureData data) ConnectData<T>(
            this Object instance,
            string detailedSignal,
            T handler,
            ConnectFlags connectFlags = default,
            Action<CClosureData>? free = null
        )
            where T : Delegate
        {
            ArgumentNullException.ThrowIfNull(detailedSignal);
            CheckNotifyDetail(instance, detailedSignal);
            var instance_ = (Object.UnmanagedStruct*)instance.UnsafeHandle;
            using var detailedSignalCopy = new TemporaryUtf8(
                detailedSignal,
                stackalloc byte[TemporaryUtf8.BufferSize]
            );
            var detailedSignal_ = detailedSignalCopy.Pointer;
            var handler_ = (delegate* unmanaged[Cdecl]<void>)
                handler.GetCClosureUnmanagedFunctionPointer();
            var handlers = instance.ConnectedHandlers;
            var data = new HandlerData(handler, handlers);
            // must be set before connecting since the handler could be
            // disconnected (and the destroy notify called) at any time after
            if (free is not null)
            {
                data.Free = () => free(data);
            }
            var data_ = handlers.Add(data);
            var notify_ = (delegate* unmanaged[Cdecl]<IntPtr, Closure.UnmanagedStruct*, void>)
                &ConnectDataDestroyNotify;
            var ret = g_signal_connect_data(
                instance_,
                detailedSignal_,
                handler_,
                data_,
                notify_,
                connectFlags
            );
            // the instance must not be finalized while its handle is in use
            GC.KeepAlive(instance);
            GMarshal.PopUnhandledException();

            if (ret.Value == 0)
            {
                handlers.Remove(data_);
            }

            return (ret, data);
        }

        // (with the collection that it is in, for the destroy notify)
        sealed record HandlerData(Delegate Callback, ConnectedHandlers Handlers)
            : CClosureData(Callback);

        // (GLib connects a handler of "notify" for any detail, and never
        // calls it if that isn't exactly the name of a property)
        static void CheckNotifyDetail(Object instance, string detailedSignal)
        {
            const string notify = "notify::";
            if (!detailedSignal.StartsWith(notify, StringComparison.Ordinal))
            {
                return;
            }
            CheckNotifyDetail(instance, detailedSignal[notify.Length..], nameof(detailedSignal));
        }

        static void CheckNotifyDetail(Object instance, string detail, string paramName)
        {
            var class_ = *(ObjectClass.UnmanagedStruct**)instance.UnsafeHandle;
            var pspec_ = ObjectClass.FindProperty(class_, detail);
            // (e.g. "max-value" of "max_value", by which GLib finds it too)
            var name = pspec_ is null ? null : Marshal.PtrToStringUTF8((IntPtr)pspec_->Name);
            var message =
                name == detail ? null
                : name is null ? ObjectClass.NoSuchProperty(class_, detail)
                : $"No such property \"{detail}\": the GObject name of the property is \"{name}\"";
            GC.KeepAlive(instance);
            if (message is not null)
            {
                throw new ArgumentException(message, paramName);
            }
        }

        static partial void CheckConnectArgs(
            Object instance,
            uint signalId,
            Quark detail,
            Closure closure,
            bool after
        )
        {
            if (detail != Quark.Zero && signalId == Lookup("notify", GType.Object))
            {
                CheckNotifyDetail(instance, detail.ToString()!, nameof(detail));
            }
        }

        static partial void CheckConnectArgs(
            Object instance,
            string detailedSignal,
            Closure closure,
            bool after
        ) => CheckNotifyDetail(instance, detailedSignal);

        /// <summary>
        /// Destroy notify for <see cref="ConnectData"/>: runs the
        /// <see cref="CClosureData.Free"/> hook, then frees the data.
        /// </summary>
        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        static void ConnectDataDestroyNotify(IntPtr data_, Closure.UnmanagedStruct* closure_)
        {
            var pending = GMarshal.BeginCallback();
            try
            {
                var data = (HandlerData)GCHandle.FromIntPtr(data_).Target!;
                data.Handlers.Remove(data_);
                data.Free?.Invoke();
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
        /// Connects a #GCallback function to a signal for a particular object. Similar
        /// to g_signal_connect(), but allows to provide a #GClosureNotify for the data
        /// which will be called when the signal handler is disconnected and no longer
        /// used. Specify @connect_flags if you need `..._after()` or
        /// `..._swapped()` variants of this function.
        /// </summary>
        /// <param name="instance">
        /// the instance to connect to.
        /// </param>
        /// <param name="detailedSignal">
        /// a string of the form "signal-name::detail".
        /// </param>
        /// <param name="handler">
        /// the #GCallback to connect.
        /// </param>
        /// <param name="connectFlags">
        /// a combination of #GConnectFlags.
        /// </param>
        /// <returns>
        /// the handler id (always greater than 0 for successful connections)
        /// </returns>
        /// <exception cref="ArgumentException">
        /// The detail of <c>notify</c> isn't the GObject name of a property of
        /// <paramref name="instance"/>, e.g. <c>notify::MaxValue</c> for
        /// <c>notify::max-value</c>.
        /// </exception>
        public static CULong Connect<T>(
            this Object instance,
            string detailedSignal,
            T handler,
            ConnectFlags connectFlags = default
        )
            where T : Delegate
        {
            var (ret, _) = ConnectData(instance, detailedSignal, handler, connectFlags);
            // TODO: raise exception on failure?
            return ret;
        }

        /// <summary>
        /// Emits a signal.
        /// </summary>
        /// <typeparam name="T">
        /// The return type
        /// </typeparam>
        /// <param name="instance">
        /// the object the signal is being emitted on
        /// </param>
        /// <param name="signalId">
        /// the signal id
        /// </param>
        /// <param name="detail">
        /// the detail
        /// </param>
        /// <param name="parameters">
        /// argument list for the signal emission.
        ///  The arguments to be passed to the signal.
        /// </param>
        public static T Emit<T>(
            this Object instance,
            uint signalId,
            Quark detail = default,
            params object[] parameters
        )
        {
            // (NULL, e.g. of a boxed struct with no handler: as Value
            // converts it, default(T) of a proxy struct)
            return Emit(typeof(T), instance, signalId, detail, parameters) is { } value
                ? (T)value
                : Value.ConvertTo<T>(null);
        }

        /// <summary>
        /// Emits a signal.
        /// </summary>
        /// <param name="instance">
        /// the object the signal is being emitted on
        /// </param>
        /// <param name="signalId">
        /// the signal id
        /// </param>
        /// <param name="detail">
        /// the detail
        /// </param>
        /// <param name="parameters">
        /// argument list for the signal emission.
        ///  The arguments to be passed to the signal.
        /// </param>
        public static void Emit(
            this Object instance,
            uint signalId,
            Quark detail = default,
            params object[] parameters
        )
        {
            Emit(typeof(void), instance, signalId, detail, parameters);
        }

        static object? Emit(
            Type type,
            Object instance,
            uint signalId,
            Quark detail,
            object[] parameters
        )
        {
            var query = Query(signalId);
            if (!instance.GetGType().IsA(query.IType))
            {
                throw new ArgumentException("Instance type does not match signal type");
            }
            if (query.ParamTypes.Length != parameters.Length)
            {
                var message =
                    $"Incorrect number of parameters, expecting {query.ParamTypes.Length}, but got {parameters.Length}";
                throw new ArgumentException(message);
            }

            // (zeroed, so the ones not initialized yet are not unset)
            var instanceAndParams = stackalloc Value[parameters.Length + 1];
            var returnValue = default(Value);

            try
            {
                instanceAndParams[0].Init(instance);

                // (of the declared types, not of the arguments, e.g. an int
                // literal for a guint)
                for (var i = 0; i < parameters.Length; i++)
                {
                    instanceAndParams[i + 1].Init(WithoutStaticScope(query.ParamTypes[i]));
                    instanceAndParams[i + 1].Set(parameters[i]);
                }

                if (query.ReturnType == GType.None)
                {
                    g_signal_emitv(instanceAndParams, signalId, detail, null);
                    GMarshal.PopUnhandledException();
                    return null;
                }

                returnValue.Init(WithoutStaticScope(query.ReturnType));
                g_signal_emitv(instanceAndParams, signalId, detail, &returnValue);
                GMarshal.PopUnhandledException();
                return type == typeof(void) ? null : returnValue.Get(type);
            }
            finally
            {
                if (returnValue.ValueGType != GType.Invalid)
                {
                    returnValue.Unset();
                }
                for (int i = 0; i < parameters.Length + 1; i++)
                {
                    if (instanceAndParams[i].ValueGType != GType.Invalid)
                    {
                        instanceAndParams[i].Unset();
                    }
                }
            }
        }

        /// <summary>
        /// Gets a type of a signal parameter (or return value) without the
        /// G_SIGNAL_TYPE_STATIC_SCOPE flag (the lowest bit).
        /// </summary>
        static GType WithoutStaticScope(GType type) =>
            Unsafe.BitCast<nuint, GType>(Unsafe.BitCast<GType, nuint>(type) & ~(nuint)1);

        /// <summary>
        /// Given the name of the signal and the type of object it connects to, gets
        /// the signal's identifying integer. Emitting the signal by number is
        /// somewhat faster than using the name each time.
        /// </summary>
        /// <remarks>
        /// Also tries the ancestors of the given type.
        ///
        /// See <see cref="ValidateName"/> for details on allowed signal names.
        /// </remarks>
        /// <typeparam name="T">
        /// the type that the signal operates on.
        /// </typeparam>
        /// <param name="name">
        /// the signal's name.
        /// </param>
        /// <returns>
        /// the signal's identifying number, or 0 if no signal was found.
        /// </returns>
        public static uint Lookup<T>(string name)
        {
            return Lookup(name, typeof(T).ToGType());
        }

        internal static uint Newv(
            string signalName,
            GType itype,
            SignalFlags signalFlags,
            Closure? classClosure,
            SignalAccumulator? accumulator,
            SignalCMarshaller? cMarshaller,
            GType returnType,
            ReadOnlySpan<GType> paramTypes
        )
        {
            // (copied by g_signal_newv())
            using var signalNameCopy = new TemporaryUtf8(
                signalName,
                stackalloc byte[TemporaryUtf8.BufferSize]
            );
            var signalName_ = signalNameCopy.Pointer;
            var classClosure_ = (Closure.UnmanagedStruct*)(
                classClosure?.UnsafeHandle ?? IntPtr.Zero
            );
            var accumulator_ = accumulator is null
                ? default(delegate* unmanaged[Cdecl]<
                    SignalInvocationHint*,
                    Value*,
                    Value*,
                    IntPtr,
                    Boolean>)
                : throw new NotImplementedException(
                    "need to implement UnmanagedSignalAccumulator factory"
                );
            var accuData_ = IntPtr.Zero;
            var cMarshaller_ = cMarshaller is null
                ? default(delegate* unmanaged[Cdecl]<
                    Closure.UnmanagedStruct*,
                    Value*,
                    uint,
                    Value*,
                    IntPtr,
                    IntPtr,
                    void>)
                : throw new NotImplementedException(
                    "need to implement UnmangagedSignalCMarshaller factory"
                );
            var nParams_ = (uint)paramTypes.Length;
            fixed (GType* paramTypes_ = paramTypes)
            {
                var ret = g_signal_newv(
                    signalName_,
                    itype,
                    signalFlags,
                    classClosure_,
                    accumulator_,
                    accuData_,
                    cMarshaller_,
                    returnType,
                    nParams_,
                    paramTypes_
                );
                GMarshal.PopUnhandledException();
                GC.KeepAlive(classClosure);
                return ret;
            }
        }

        /// <summary>
        /// Internal function to parse a signal name into its signal id
        /// and detail quark.
        /// </summary>
        /// <param name="detailedSignal">
        /// a string of the form "signal-name::detail".
        /// </param>
        /// <param name="itype">
        /// The interface/instance type that introduced "signal-name".
        /// </param>
        /// <param name="forceDetailQuark">
        /// <c>true</c> forces creation of a <see cref="Quark"/> for the detail.
        /// </param>
        /// <returns>
        /// A tuple containing the signal id and detail quark.
        /// </returns>
        public static (uint, Quark) ParseName(
            string detailedSignal,
            GType itype,
            bool forceDetailQuark = false
        )
        {
            if (
                TryParseName(
                    detailedSignal,
                    itype,
                    out var signalId,
                    out var detail,
                    forceDetailQuark
                )
            )
            {
                return (signalId, detail);
            }
            throw new ArgumentException("matching signal could not be found");
        }

        /// <summary>
        /// Queries the signal system for in-depth information about a
        /// specific signal.
        /// </summary>
        /// <param name="signalId">
        /// The signal id of the signal to query information for.
        /// </param>
        /// <returns>
        /// A structure with signal-specific information.
        /// </returns>
        /// <exception cref="ArgumentOutOfRangeException">
        /// Throw if and invalid signal id is passed in.
        /// </exception>
        public static SignalQuery Query(uint signalId)
        {
            Query(signalId, out var query);
            if (query.SignalId == 0)
            {
                throw new ArgumentOutOfRangeException(nameof(signalId));
            }
            return query;
        }

        /// <summary>
        /// Finds the first signal handler that matches certain selection criteria.
        /// The non-null criteria are passed in an OR-ed combination.
        /// If no handler was found, 0 is returned.
        /// </summary>
        /// <param name="instance">
        /// The instance owning the signal handler to be found.
        /// </param>
        /// <param name="signalId">
        /// Signal the handler has to be connected to.
        /// </param>
        /// <param name="detail">
        /// Signal detail the handler has to be connected to.
        /// </param>
        /// <param name="closure">
        /// The closure the handler will invoke.
        /// </param>
        /// <param name="func">
        /// The C closure callback of the handler (useless for non-C closures).
        /// </param>
        /// <param name="data">
        /// The closure data of the handler's closure.
        /// </param>
        /// <param name="unblocked">
        /// Only unblocked signals will be matched.
        /// </param>
        /// <returns>
        /// A valid non-0 signal handler id for a successful match.
        /// </returns>
        public static CULong HandlerFind(
            Object instance,
            uint? signalId = default,
            Quark? detail = default,
            Closure? closure = default,
            IntPtr? func = default,
            IntPtr? data = default,
            bool unblocked = default
        )
        {
            var instance_ = (Object.UnmanagedStruct*)instance.UnsafeHandle;
            var mask_ = default(SignalMatchType);
            var signalId_ = default(uint);
            if (signalId.HasValue)
            {
                signalId_ = signalId.Value;
                mask_ |= SignalMatchType.Id;
            }
            var detail_ = default(Quark);
            if (detail.HasValue)
            {
                detail_ = detail.Value;
                mask_ |= SignalMatchType.Detail;
            }
            var closure_ = default(Closure.UnmanagedStruct*);
            if (closure is not null)
            {
                closure_ = (Closure.UnmanagedStruct*)closure.UnsafeHandle;
                mask_ |= SignalMatchType.Closure;
            }
            var func_ = default(IntPtr);
            if (func.HasValue)
            {
                func_ = func.Value;
                mask_ |= SignalMatchType.Func;
            }
            var data_ = default(IntPtr);
            if (data.HasValue)
            {
                data_ = data.Value;
                mask_ |= SignalMatchType.Data;
            }
            if (unblocked)
            {
                mask_ |= SignalMatchType.Unblocked;
            }
            var ret = g_signal_handler_find(
                instance_,
                mask_,
                signalId_,
                detail_,
                closure_,
                func_,
                data_
            );
            GMarshal.PopUnhandledException();
            GC.KeepAlive(instance);
            GC.KeepAlive(closure);
            return ret;
        }
    }
}
