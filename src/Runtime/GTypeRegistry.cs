// SPDX-License-Identifier: MIT

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Threading;

namespace GISharp.Runtime
{
    /// <summary>
    /// Maps GType names to the managed types that wrap them.
    /// </summary>
    /// <remarks>
    /// The generated bindings register their types when code in their
    /// assembly first runs, so the runtime doesn't have to search assemblies
    /// with reflection or create instances with <see cref="Activator"/>.
    /// </remarks>
    public static class GTypeRegistry
    {
        /// <summary>
        /// A registered type.
        /// </summary>
        /// <param name="Name">The GType name.</param>
        /// <param name="Type">The managed type.</param>
        /// <param name="GetGType">Gets the GType (registering it with the
        /// type system if needed), or <c>null</c> if unknown.</param>
        /// <param name="Factory">Creates a proxy for an unmanaged instance, or
        /// <c>null</c> if the type can't be instantiated.</param>
        /// <param name="ProxyBase">Of an interface (or abstract class), the
        /// class that the proxy that <paramref name="Factory"/> creates
        /// derives from (e.g. its prerequisite class), or <c>null</c>.</param>
        public sealed record Entry(
            string Name,
            Type Type,
            Func<GType>? GetGType,
            Func<IntPtr, Transfer, IOpaque>? Factory,
            Type? ProxyBase = null
        );

        static readonly ConcurrentDictionary<string, Entry> byName = new(StringComparer.Ordinal);
        static readonly ConcurrentDictionary<Type, Entry> byType = new();

        /// <summary>
        /// Registers a type by its GType name, with its GType and the factory
        /// that wraps its handles. The bindings' generated code calls it for
        /// their types (the runtime registers the classes defined in C# with
        /// <c>[GType]</c>); a hand-written proxy of a C type (<c>[GType(…,
        /// IsProxyForUnmanagedType = true)]</c>) calls it itself, once,
        /// before the type is used. Registering a name or a type again is a
        /// mistake: a release build of the runtime keeps the first
        /// registration, and in a debug build the assertion fails (which ends
        /// the process, unless a debugger or a test host catches it).
        /// </summary>
        /// <param name="name">The GType name.</param>
        /// <param name="type">The managed type.</param>
        /// <param name="getGType">Gets the GType (e.g. by the C type's
        /// <c>_get_type()</c> function), or <c>null</c> if unknown.</param>
        /// <param name="factory">Creates a proxy for an unmanaged instance, or
        /// <c>null</c> if the type can't be instantiated.</param>
        public static void Register(
            string name,
            Type type,
            Func<GType>? getGType,
            Func<IntPtr, Transfer, IOpaque>? factory
        ) => Register(name, type, getGType, factory, null);

        /// <summary>
        /// <see cref="Register(string, Type, Func{GType}?, Func{IntPtr,
        /// Transfer, IOpaque}?)"/> of an interface (or abstract class), with
        /// the class that its proxy derives from (see
        /// <see cref="Entry.ProxyBase"/>).
        /// </summary>
        public static void Register(
            string name,
            Type type,
            Func<GType>? getGType,
            Func<IntPtr, Transfer, IOpaque>? factory,
            Type? proxyBase
        )
        {
            var added = TryRegister(name, type, getGType, factory, proxyBase, out _);
            Debug.Assert(added, $"GType '{name}' or type {type} is registered more than once");
        }

        /// <summary>
        /// For generated code only: registers the type, unless its GType name
        /// or the type is registered already.
        /// </summary>
        /// <param name="name">The GType name.</param>
        /// <param name="type">The managed type.</param>
        /// <param name="getGType">Gets the GType (registering it with the
        /// type system if needed), or <c>null</c> if unknown.</param>
        /// <param name="factory">Creates a proxy for an unmanaged instance, or
        /// <c>null</c> if the type can't be instantiated.</param>
        /// <param name="existing">The entry of the name, or of the type,
        /// that is registered already.</param>
        /// <returns><c>false</c> if the name or the type is registered
        /// already (and nothing is registered).</returns>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static bool TryRegister(
            string name,
            Type type,
            Func<GType>? getGType,
            Func<IntPtr, Transfer, IOpaque>? factory,
            [NotNullWhen(false)] out Entry? existing
        ) => TryRegister(name, type, getGType, factory, null, out existing);

        /// <summary>
        /// <see cref="TryRegister(string, Type,
        /// Func{GType}?, Func{IntPtr, Transfer, IOpaque}?, out Entry?)"/> with
        /// the class that the proxy of an interface (or abstract class)
        /// derives from (see <see cref="Entry.ProxyBase"/>).
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static bool TryRegister(
            string name,
            Type type,
            Func<GType>? getGType,
            Func<IntPtr, Transfer, IOpaque>? factory,
            Type? proxyBase,
            [NotNullWhen(false)] out Entry? existing
        )
        {
            // (one at a time: a name or a type registered is registered with
            // both, and is never removed)
            lock (registerLock)
            {
                if (
                    byName.TryGetValue(name, out existing) || byType.TryGetValue(type, out existing)
                )
                {
                    return false;
                }
                var entry = new Entry(name, type, getGType, factory, proxyBase);
                byName[name] = entry;
                byType[type] = entry;
            }
            // after both, so a lookup that sees the new version finds the entry
            Interlocked.Increment(ref version);
            return true;
        }

        static readonly object registerLock = new();

        static int version;

        /// <summary>
        /// Gets all registered types.
        /// </summary>
        public static IEnumerable<Entry> Entries => byName.Values;

        /// <summary>
        /// Gets a number that changes whenever a type is registered.
        /// </summary>
        public static int Version => Volatile.Read(ref version);

        /// <summary>
        /// Looks up a registered type by GType name.
        /// </summary>
        public static bool TryGet(string name, [NotNullWhen(true)] out Entry? entry) =>
            byName.TryGetValue(name, out entry);

        /// <summary>
        /// Looks up a registered type by managed type.
        /// </summary>
        public static bool TryGet(Type type, [NotNullWhen(true)] out Entry? entry) =>
            byType.TryGetValue(type, out entry);

        // a boxed default value of each struct with a GType (of a boxed
        // type, e.g. GtkTextIter), by its generated code: what a copy of a
        // boxed value is read into (not made by reflection, which NativeAOT
        // can break); weakly of the type, which a collectible
        // AssemblyLoadContext can unload
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<
            Type,
            Func<object>
        > structFactories = new();

        /// <summary>
        /// For generated code only: registers the function that makes a
        /// boxed default value of a struct with a GType.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static void AddStructFactory(Type type, Func<object> create)
        {
            ArgumentNullException.ThrowIfNull(type);
            ArgumentNullException.ThrowIfNull(create);
            if (!type.IsValueType)
            {
                throw new ArgumentException($"'{type}' is not a struct", nameof(type));
            }
            structFactories.AddOrUpdate(type, create);
        }

        /// <summary>
        /// Gets a new boxed default value of a struct with a GType, of its
        /// registration (see <see cref="AddStructFactory"/>; running, on a
        /// miss, the module initializers of its assembly).
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static bool TryNewStruct(Type type, [NotNullWhen(true)] out object? value)
        {
            ArgumentNullException.ThrowIfNull(type);
            if (!structFactories.TryGetValue(type, out var create))
            {
                System.Runtime.CompilerServices.RuntimeHelpers.RunModuleConstructor(
                    type.Module.ModuleHandle
                );
                if (!structFactories.TryGetValue(type, out create))
                {
                    value = null;
                    return false;
                }
            }
            value = create();
            return true;
        }
    }
}
