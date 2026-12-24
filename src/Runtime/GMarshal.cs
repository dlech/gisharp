// SPDX-License-Identifier: MIT
// Copyright (c) 2015-2021 David Lechner <david@lechnology.com>

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace GISharp.Runtime
{
    /// <summary>
    /// Helper functions for marshaling GLib data structures.
    /// </summary>
    public static unsafe class GMarshal
    {
        [DllImport("glib-2.0")]
        static extern IntPtr g_malloc(UIntPtr nBytes);

        /// <summary>
        /// Allocates <paramref name="size"/> bytes of memory.
        /// If <paramref name="size"/> is 0 it returns <c>IntPtr.Zero</c>.
        /// </summary>
        /// <param name="size">The number of bytes to allocate.</param>
        /// <exception cref="ArgumentException">If size is less than 0.</exception>
        public static IntPtr Alloc(int size)
        {
            if (size < 0)
            {
                throw new ArgumentException("Size must be >= 0", nameof(size));
            }
            return g_malloc((UIntPtr)(uint)size);
        }

        [DllImport("glib-2.0")]
        static extern IntPtr g_malloc0(UIntPtr nBytes);

        /// <summary>
        /// Allocates <paramref name="size"/> bytes of memory, initialized to 0's.
        /// If <paramref name="size"/> is 0 it returns <c>IntPtr.Zero</c>.
        /// </summary>
        /// <param name="size">The number of bytes to allocate.</param>
        /// <exception cref="ArgumentException">If size is less than 0.</exception>
        public static IntPtr Alloc0(int size)
        {
            if (size < 0)
            {
                throw new ArgumentException("Size must be >= 0", nameof(size));
            }
            return g_malloc0((UIntPtr)(uint)size);
        }

        [DllImport("glib-2.0")]
        static extern void g_free(IntPtr ptr);

        /// <summary>
        /// Free the specified pointer with g_free.
        /// </summary>
        /// <param name="ptr">Pointer to an unmanaged data structure.</param>
        /// <remarks>
        /// The pointer being freed must have been allocated using g_malloc.
        /// Also, there is no need to check for IntPtr.Zero.
        /// </remarks>
        public static void Free(IntPtr ptr)
        {
            g_free(ptr);
        }

        /// <summary>
        /// Gets unmanaged function for <c>GDestroyNotify</c> callbacks
        /// that expects the user data to be a <see cref="GCHandle"/> and
        /// frees it.
        /// </summary>
        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        public static void DestroyGCHandle(IntPtr userData)
        {
            try
            {
                var gcHandle = GCHandle.FromIntPtr(userData);
                gcHandle.Free();
            }
            catch (Exception ex)
            {
                PushUnhandledException(ex);
            }
        }

        /// <summary>
        /// Marshals a managed byte array to a C string.
        /// </summary>
        /// <returns>A pointer to the unmanaged string.</returns>
        /// <param name="bytes">The managed byte array.</param>
        /// <remarks>
        /// The returned pointer should be freed by calling <see cref="Free"/>.
        /// The byte array should not include the null terminator. It will be
        /// added automatically.
        /// </remarks>
        public static IntPtr ByteStringToPtr(byte[]? bytes)
        {
            if (bytes is null)
            {
                return IntPtr.Zero;
            }
            var ptr = g_malloc(new UIntPtr((ulong)bytes.Length + 1));
            Marshal.Copy(bytes, 0, ptr, bytes.Length);
            Marshal.WriteByte(ptr, bytes.Length, 0);
            return ptr;
        }

        /// <summary>
        /// Marshals a managed string to a GLib UTF8 char*.
        /// </summary>
        /// <returns>The to pointer to the GLib string.</returns>
        /// <param name="str">The managed string.</param>
        /// <remarks>
        /// The returned pointer should be freed by calling <see cref="Free"/>.
        /// </remarks>
        public static IntPtr StringToUtf8Ptr(string? str)
        {
            if (str is null)
            {
                return IntPtr.Zero;
            }
            var length = Encoding.UTF8.GetByteCount(str);
            var ptr = g_malloc(new UIntPtr((ulong)length + 1));
            var bytes = new Span<byte>((void*)ptr, length + 1);
            Encoding.UTF8.GetBytes(str, bytes);
            bytes[length] = 0;
            return ptr;
        }

        /// <summary>
        /// Copies a GLib UTF-8 string to a managed string and frees it.
        /// </summary>
        /// <param name="ptr">
        /// The unmanaged string (or <see cref="IntPtr.Zero"/>), which is
        /// freed with <see cref="Free"/>.
        /// </param>
        /// <returns>The managed string, or <c>null</c>.</returns>
        public static string? PtrToStringUTF8AndFree(IntPtr ptr)
        {
            try
            {
                return Marshal.PtrToStringUTF8(ptr);
            }
            finally
            {
                Free(ptr);
            }
        }

        // the managed callbacks of the signal handler delegate types, by
        // their generated code (weakly of the type, which a collectible
        // AssemblyLoadContext can unload)
        static readonly ConditionalWeakTable<Type, StrongBox<IntPtr>> signalCallbacks = new();

        /// <summary>
        /// Registers the unmanaged callback (a static method with
        /// <see cref="UnmanagedCallersOnlyAttribute"/>, of
        /// <see cref="CallConvCdecl"/>) of the signal handler delegate type
        /// <paramref name="delegateType"/>, which
        /// <see cref="GetCClosureUnmanagedFunctionPointer"/> gives (e.g. to
        /// <c>GISharp.Lib.GObject.CClosure</c>, or a typed event).
        /// </summary>
        /// <remarks>
        /// The delegate types of the bindings are registered by their
        /// generated code. Of a delegate type of your own, call it once before
        /// using it, e.g.:
        /// <code>
        /// GMarshal.AddSignalCallback(
        ///     typeof(MyHandler),
        ///     (IntPtr)(delegate* unmanaged[Cdecl]&lt;int, IntPtr, int&gt;)&amp;ManagedMyHandler
        /// );
        /// </code>
        /// </remarks>
        public static void AddSignalCallback(Type delegateType, IntPtr callback)
        {
            ArgumentNullException.ThrowIfNull(delegateType);
            if (!typeof(Delegate).IsAssignableFrom(delegateType))
            {
                throw new ArgumentException("expecting a delegate type", nameof(delegateType));
            }
            if (callback == IntPtr.Zero)
            {
                throw new ArgumentNullException(nameof(callback));
            }
            // (once: another callback of a type, as of a binding's, would
            // be called with arguments that it doesn't take)
            var registered = signalCallbacks.GetValue(delegateType, _ => new(callback));
            if (registered.Value != callback)
            {
                throw new ArgumentException(
                    $"The signal handler delegate type '{delegateType}' already has another registered callback",
                    nameof(callback)
                );
            }
        }

        /// <summary>
        /// Get the unmanaged function pointer for the managed callback associated
        /// with <paramref name="handler"/>.
        /// </summary>
        /// <param name="handler">
        /// A delegate whose type is a c-closure callback/signal handler.
        /// </param>
        /// <returns>
        /// Pointer to the unmanaged function.
        /// </returns>
        /// <exception cref="ArgumentException">
        /// The delegate's type has no registered callback (see
        /// <see cref="AddSignalCallback"/>).
        /// </exception>
        public static IntPtr GetCClosureUnmanagedFunctionPointer(this Delegate? handler)
        {
            if (handler is null)
            {
                return IntPtr.Zero;
            }

            var type = handler.GetType();
            if (signalCallbacks.TryGetValue(type, out var callback))
            {
                return callback.Value;
            }
            // (not found by reflection, which NativeAOT can break)
            throw new ArgumentException(
                $"The signal handler delegate type '{type}' has no registered callback: call GMarshal.AddSignalCallback(typeof({type.Name}), (System.IntPtr)(delegate* unmanaged[Cdecl]<...>)&Managed{type.Name}) once before using it, of the parameter types and return type of its [UnmanagedCallersOnly] callback (the bindings' delegate types are registered by their generated code)",
                nameof(handler)
            );
        }

        /// <summary>
        /// Gets a pointer to <paramref name="method"/> that can be called from
        /// unmanaged code (e.g. passed to GLib as a GDestroyNotify).
        /// </summary>
        /// <remarks>
        /// The method must have <see cref="UnmanagedCallersOnlyAttribute"/>.
        /// <see cref="RuntimeMethodHandle.GetFunctionPointer"/> of any other
        /// method, including a P/Invoke, is a managed entry point that native
        /// code must not call. To use a native function, call the P/Invoke from
        /// an <see cref="UnmanagedCallersOnlyAttribute"/> method. Callers cast
        /// the pointer to an <c>unmanaged[Cdecl]</c> function pointer, so the
        /// method should use <see cref="CallConvCdecl"/>.
        /// </remarks>
        /// <exception cref="ArgumentException">
        /// The method doesn't have <see cref="UnmanagedCallersOnlyAttribute"/>.
        /// </exception>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static IntPtr GetUnmanagedFunctionPointer(MethodInfo method)
        {
            if (!method.IsDefined(typeof(UnmanagedCallersOnlyAttribute), false))
            {
                throw new ArgumentException(
                    $"{method.DeclaringType}.{method.Name} must have [UnmanagedCallersOnly]",
                    nameof(method)
                );
            }
            return method.MethodHandle.GetFunctionPointer();
        }

        // the functions that copy and free an element of a container (e.g.
        // PtrArray<T>, List<T>), by the type of the element, which the
        // type registers (not found by reflection, which NativeAOT can
        // break); weakly of the type, which a collectible
        // AssemblyLoadContext can unload
        static readonly ConditionalWeakTable<
            Type,
            StrongBox<(IntPtr Copy, IntPtr Free)>
        > elementFunctions = new();

        /// <summary>
        /// Registers the functions that copy (e.g. ref) and free (e.g. unref)
        /// an element of <paramref name="type"/> (or of a subclass, which
        /// doesn't register its own) in a container, e.g.
        /// <c>PtrArray&lt;T&gt;</c> or <c>List&lt;T&gt;</c>.
        /// </summary>
        /// <param name="type">The type of the elements.</param>
        /// <param name="copy">Copies an element, or <c>null</c> if the
        /// containers can't copy one (they then can't add one).</param>
        /// <param name="free">Frees an element, which GLib calls (e.g.
        /// <c>g_list_free_full()</c>), or <c>null</c> if an element needs
        /// none.</param>
        public static void AddElementFunctions(
            Type type,
            delegate* <IntPtr, IntPtr> copy,
            delegate* unmanaged[Cdecl]<IntPtr, void> free
        )
        {
            ArgumentNullException.ThrowIfNull(type);
            elementFunctions.AddOrUpdate(type, new(((IntPtr)copy, (IntPtr)free)));
        }

        /// <summary>
        /// Gets the functions that copy and free an element of
        /// <paramref name="type"/> in a container, of it or of its nearest
        /// parent that has them (see <see cref="AddElementFunctions"/>).
        /// </summary>
        /// <returns><c>false</c> if neither has them.</returns>
        public static bool TryGetElementFunctions(
            Type type,
            out delegate* <IntPtr, IntPtr> copy,
            out delegate* unmanaged[Cdecl]<IntPtr, void> free
        )
        {
            ArgumentNullException.ThrowIfNull(type);
            for (var pass = 0; pass < 2; pass++)
            {
                for (var t = type; t is not null; t = t.BaseType)
                {
                    if (elementFunctions.TryGetValue(t, out var functions))
                    {
                        copy = (delegate* <IntPtr, IntPtr>)functions.Value.Copy;
                        free = (delegate* unmanaged[Cdecl]<IntPtr, void>)functions.Value.Free;
                        return true;
                    }
                }
                // (registered by a module initializer of the type's
                // assembly, which CoreCLR runs only when code of the assembly
                // first runs)
                RuntimeHelpers.RunModuleConstructor(type.Module.ModuleHandle);
            }
            copy = null;
            free = null;
            return false;
        }

        // Exceptions that have not been raised yet. More than one if several
        // callbacks threw during one unmanaged call. Capped so that threads
        // that never pop (e.g. GLib worker threads) don't grow it forever.
        [ThreadStatic]
        private static List<Exception>? unhandledExceptions;

        // The number of threads that have such exceptions, and of loops that need
        // the callbacks to be counted (CountCallbacks()), so that callbacks
        // don't have to look at the thread's own (which costs more than the
        // rest of a small callback) in the usual case of none. A thread that
        // ends with some stays counted, which only costs that speed. In a
        // class without initializers, which would be checked for at each
        // access.
        private static class Pending
        {
            public static int Count;
        }

        private static void SetUnhandledExceptions(List<Exception>? exceptions)
        {
            var hadAny = unhandledExceptions is not null;
            unhandledExceptions = exceptions;
            if (hadAny != exceptions is not null)
            {
                Interlocked.Add(ref Pending.Count, hadAny ? -1 : 1);
            }
        }

        private const int maxUnhandledExceptions = 100;

        /// <summary>
        /// Push an exception the the thread-local storage. This is used to
        /// persist exceptions across the managed/unmanaged code boundary.
        /// </summary>
        /// <param name="ex">
        /// the exception
        /// </param>
        public static void PushUnhandledException(Exception ex)
        {
            if (unhandledExceptions is not { } list)
            {
                SetUnhandledExceptions(list = []);
            }
            if (list.Count < maxUnhandledExceptions)
            {
                list.Add(ex);
            }
            else
            {
                Trace.TraceError("Too many unhandled exceptions, dropping: {0}", ex);
            }
            ExceptionPushed?.Invoke();
        }

        /// <summary>
        /// Called on this thread when a callback left an exception: that of
        /// the innermost loop that a managed method runs on it.
        /// </summary>
        internal static Action? ExceptionPushed
        {
            get => exceptionPushed;
            set => exceptionPushed = value;
        }

        [ThreadStatic]
        private static Action? exceptionPushed;

        /// <summary>
        /// For the marshaller of a callback: sets the pending exceptions of
        /// this thread aside, those of earlier callbacks of the same
        /// unmanaged call, so that no member that the callback uses throws
        /// them. To be passed to <see cref="EndCallback"/>.
        /// </summary>
        /// <returns>
        /// the exceptions, or <c>null</c> for none
        /// </returns>
        [EditorBrowsable(EditorBrowsableState.Never)]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static object? BeginCallback() =>
            // (this thread always sees its own changes of the number)
            Pending.Count == 0
                ? null
                : BeginCountedCallback();

        // what BeginCallback() returns for a callback that is counted, when it
        // has no exceptions to set aside
        private static readonly object noExceptions = new();

        [ThreadStatic]
        private static int callbackDepth;

        private static object BeginCountedCallback()
        {
            callbackDepth++;
            return SwapUnhandledExceptions(null) ?? noExceptions;
        }

        private static void EndCountedCallback(object pending)
        {
            callbackDepth--;
            if (pending is List<Exception> exceptions)
            {
                RestoreUnhandledExceptions(exceptions);
            }
        }

        /// <summary>
        /// The number of callbacks that are running on this thread, of those
        /// that began while any thread had pending exceptions or while
        /// <see cref="CountCallbacks"/> was on.
        /// </summary>
        internal static int CallbackDepth => callbackDepth;

        /// <summary>
        /// Counts all callbacks in <see cref="CallbackDepth"/>, until it is
        /// called with <c>false</c> as often as with <c>true</c>.
        /// </summary>
        internal static void CountCallbacks(bool isOn) =>
            Interlocked.Add(ref Pending.Count, isOn ? 1 : -1);

        /// <summary>
        /// For the marshaller of a callback, in a finally block: puts the
        /// exceptions back that <see cref="BeginCallback"/> set aside, before
        /// those of the callback itself.
        /// </summary>
        /// <param name="pending">
        /// what <see cref="BeginCallback"/> returned
        /// </param>
        [EditorBrowsable(EditorBrowsableState.Never)]
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void EndCallback(object? pending)
        {
            if (pending is not null)
            {
                EndCountedCallback(pending);
            }
        }

        private static void RestoreUnhandledExceptions(List<Exception> pending)
        {
            var own = SwapUnhandledExceptions(pending);
            foreach (var ex in own ?? [])
            {
                PushUnhandledException(ex);
            }
        }

        /// <summary>
        /// Replaces the pending exceptions of this thread (e.g. to set them
        /// aside while running something else) and returns the old ones.
        /// </summary>
        internal static List<Exception>? SwapUnhandledExceptions(List<Exception>? exceptions)
        {
            var old = unhandledExceptions;
            SetUnhandledExceptions(exceptions);
            return old;
        }

        /// <summary>
        /// Takes the pending exception(s), if any. Several exceptions are
        /// combined into an <see cref="AggregateException"/>.
        /// </summary>
        private static Exception? TakeUnhandledException()
        {
            var list = unhandledExceptions;
            if (list is null || list.Count == 0)
            {
                return null;
            }
            SetUnhandledExceptions(null);
            return UnhandledException.Combine(list);
        }

        /// <summary>
        /// Raises the exception set with <see cref="PushUnhandledException"/>
        /// and clears the thread-local storage.
        /// </summary>
        public static void PopUnhandledException()
        {
            if (TakeUnhandledException() is Exception ex)
            {
                if (ex is UnhandledException)
                {
                    // (thrown by a call in the callback, which didn't catch
                    // it: not wrapped again, so that the inner exception is
                    // the original one; keeps the stack trace)
                    ExceptionDispatchInfo.Throw(ex);
                }
                throw new UnhandledException(ex);
            }
        }

        /// <summary>
        /// Like <see cref="PopUnhandledException()"/>, but for use in
        /// <c>Dispose(bool disposing)</c>: when called from a finalizer
        /// (<paramref name="disposing"/> is <c>false</c>), the exception is
        /// reported via <see cref="UnhandledFinalizerException"/> instead of
        /// being thrown, since throwing on the finalizer thread would terminate
        /// the process.
        /// </summary>
        public static void PopUnhandledException(bool disposing)
        {
            if (disposing)
            {
                PopUnhandledException();
                return;
            }

            if (TakeUnhandledException() is not Exception ex)
            {
                return;
            }

            var handlers = UnhandledFinalizerException?.GetInvocationList();
            if (handlers is null)
            {
                Trace.TraceError("Unhandled exception in finalizer: {0}", ex);
                return;
            }
            foreach (Action<Exception> handler in handlers)
            {
                try
                {
                    handler(ex);
                }
                catch (Exception handlerException)
                {
                    Trace.TraceError(
                        "Exception in UnhandledFinalizerException handler: {0}",
                        handlerException
                    );
                }
            }
        }

        /// <summary>
        /// Raised for exceptions from managed callbacks that happened while a
        /// finalizer released an unmanaged object. It is raised on the
        /// finalizer thread or, once GTK is initialized, on the thread that
        /// iterates the default main context (see <see cref="Opaque"/>),
        /// where exceptions thrown by the finalizer itself are reported too.
        /// </summary>
        /// <remarks>
        /// If there are no handlers, the exception is written to
        /// <see cref="Trace"/>, which by default only goes to an attached
        /// debugger, so applications that want to know about these exceptions
        /// should handle this event.
        /// </remarks>
        public static event Action<Exception>? UnhandledFinalizerException;
    }
}
