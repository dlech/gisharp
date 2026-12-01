// SPDX-License-Identifier: LGPL-2.0-or-later

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using GISharp.Lib.GObject;
using GISharp.Lib.Gtk;
using GISharp.Runtime;
using Error = GISharp.Lib.GLib.Error;
using Object = GISharp.Lib.GObject.Object;

namespace GISharp.Samples.WidgetFactory
{
    /// <summary>
    /// A GtkBuilderScope whose signal handlers (the <c>handler</c> of a
    /// <c>&lt;signal&gt;</c> in a UI definition) are C# delegates, by name,
    /// as GtkBuilderCScope's are C functions.
    /// </summary>
    /// <remarks>
    /// As with GtkBuilderCScope, a handler gets the arguments of the signal,
    /// its instance first, and then the <c>object</c> of the
    /// <c>&lt;signal&gt;</c> (or else the current object of the builder, e.g.
    /// of a template; null for none) only if it takes one more
    /// parameter; with <c>swapped</c>, the object (or null) comes first and
    /// the instance last (g_cclosure_new_swap()). The object is not kept
    /// alive by the handler: as with g_cclosure_new_object(), once it is
    /// disposed (run_dispose), the handler is not called (whether or not its managed proxy
    /// was disposed). A handler of a signal that returns a value must return
    /// one of its type.
    /// </remarks>
    [GType("GISharpSamplesWidgetFactoryBuilderScope")]
    sealed class DelegateBuilderScope : Object, IBuilderScopeImplementation
    {
        readonly Dictionary<string, Delegate> handlers = new();

        public static DelegateBuilderScope New() => CreateInstance<DelegateBuilderScope>();

        [EditorBrowsable(EditorBrowsableState.Never)]
        public DelegateBuilderScope(IntPtr handle, Transfer ownership)
            : base(handle, ownership) { }

        /// <summary>
        /// Adds a handler by the name that UI definitions use.
        /// </summary>
        public void Add(string name, Delegate handler) => handlers.Add(name, handler);

        Closure IBuilderScopeImplementation.DoCreateClosure(
            Builder builder,
            string functionName,
            BuilderClosureFlags flags,
            Object? @object
        )
        {
            if (!handlers.TryGetValue(functionName, out var handler))
            {
                // (as GtkBuilderCScope, a GtkBuilderError)
                throw new Error.Exception(
                    new Error(BuilderError.InvalidFunction, $"No function named `{functionName}`.")
                );
            }
            var swapped = flags.HasFlag(BuilderClosureFlags.Swapped);
            // (of the delegate, not its method, which has one more for a
            // delegate closed over its first argument, e.g. of an extension
            // method)
            var parameterCount = handler.GetType().GetMethod("Invoke")!.GetParameters().Length;
            @object ??= builder.CurrentObject;
            // (the GObject, not its proxy, which could be disposed while the
            // GObject lives)
            var objectHandle = @object?.UnsafeHandle ?? IntPtr.Zero;
            var closure = new Closure(args =>
            {
                // (the object is alive: the closure is invalidated, and not
                // called, once it is disposed)
                var data =
                    objectHandle == IntPtr.Zero
                        ? null
                        : Opaque.GetInstance<Object>(objectHandle, Transfer.None);
                // (the instance of the signal is args[0], the data the user
                // data of a C handler)
                IEnumerable<object?> callArgs = swapped
                    ? args.Skip(1).Prepend(data).Append(args[0])
                    : args.Append(data);
                // (a handler may take fewer arguments than the signal has,
                // as a C function may)
                var list = callArgs.Take(parameterCount).ToArray();
                try
                {
                    return handler.DynamicInvoke(list);
                }
                catch (TargetInvocationException ex) when (ex.InnerException is not null)
                {
                    System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(ex.InnerException);
                    throw;
                }
            });
            // (as g_cclosure_new_object())
            @object?.WatchClosure(closure);
            return closure;
        }

        GType IBuilderScopeImplementation.DoGetTypeFromFunction(
            Builder builder,
            string functionName
        ) => GType.Invalid;

        // (a type that is not registered yet, e.g. GtkLevelBar before its first
        // use, has no GType by its name: GtkBuilderCScope calls its
        // gtk_level_bar_get_type(), which the binding of the type knows)
        GType IBuilderScopeImplementation.DoGetTypeFromName(Builder builder, string typeName)
        {
            var type = GType.FromName(typeName);
            if (type == GType.Invalid && GTypeRegistry.TryGet(typeName, out var entry))
            {
                type = entry.GetGType?.Invoke() ?? GType.Invalid;
            }
            return type;
        }
    }
}
