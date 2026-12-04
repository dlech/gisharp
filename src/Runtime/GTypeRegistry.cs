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
        public sealed record Entry(
            string Name,
            Type Type,
            Func<GType>? GetGType,
            Func<IntPtr, Transfer, IOpaque>? Factory
        );

        static readonly ConcurrentDictionary<string, Entry> byName = new(StringComparer.Ordinal);
        static readonly ConcurrentDictionary<Type, Entry> byType = new();

        /// <summary>
        /// For generated code only.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static void Register(
            string name,
            Type type,
            Func<GType>? getGType,
            Func<IntPtr, Transfer, IOpaque>? factory
        )
        {
            var added = TryRegister(name, type, getGType, factory, out _);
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
                var entry = new Entry(name, type, getGType, factory);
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
    }
}
