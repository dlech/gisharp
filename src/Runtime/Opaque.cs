// SPDX-License-Identifier: MIT
// Copyright (c) 2015-2020 David Lechner <david@lechnology.com>

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;

namespace GISharp.Runtime
{
    /// <summary>
    /// Base type for wrapping unmanged pointers
    /// </summary>
    /// <remarks>
    /// When a wrapper is finalized (not disposed) after GTK is initialized
    /// (with a display, see <c>Initialize.TryInit()</c>), the unmanaged
    /// data is released by the default main context, the next time a thread
    /// iterates it, not by the .NET finalizer thread (GTK is not
    /// thread-safe). Programs and tests that never iterate the default
    /// main context after that keep those objects alive. Disposing releases
    /// it right away on the calling thread, as always.
    /// </remarks>
    public abstract class Opaque : IOpaque, IDisposable
    {
        /// <summary>
        /// Raw pointer value.
        /// </summary>
        /// <remarks>
        /// This should be treated as write-only by overriding. <see cref="UnsafeHandle" />
        /// should be used instead when reading to ensure that the pointer is
        /// still valid.
        /// </remarks>
        protected IntPtr handle;

        /// <summary>
        /// Gets the pointer to the unmanaged GLib data structure.
        /// </summary>
        /// <value>The pointer.</value>
        public virtual IntPtr UnsafeHandle
        {
            get
            {
                ObjectDisposedException.ThrowIf(handle == IntPtr.Zero, this);
                return handle;
            }
        }

        /// <summary>
        /// For internal runtime use only.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        protected Opaque(IntPtr handle)
        {
            this.handle = handle;
        }

        /// <summary>
        /// For internal runtime use only.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        protected Opaque(IntPtr handle, Transfer ownership)
        {
            this.handle = handle;
        }

        /// <inheritdoc />
        ~Opaque()
        {
            // (once GTK is initialized: on the default main context)
            if (!MainContextFinalizer.TryDefer(FinalizeNow))
            {
                FinalizeNow();
            }
        }

        // (on the thread of the finalizer, or of the main context)
        internal virtual void FinalizeNow() => Dispose(false);

        /// <summary>
        /// Take unmanaged handle from this object
        /// </summary>
        /// <remarks>
        /// This object is no longer valid after calling <see cref="Take"/> (it
        /// will throw <see cref="ObjectDisposedException"/>).
        /// </remarks>
        public virtual IntPtr Take()
        {
            var this_ = UnsafeHandle;
            handle = IntPtr.Zero;
            return this_;
        }

        /// <summary>
        /// Releases all resource used by the <see cref="Opaque"/> object.
        /// </summary>
        /// <remarks>
        /// Call <see cref="Dispose()"/> when you are finished using the <see cref="Opaque"/>. The <see cref="Dispose()"/>
        /// method leaves the <see cref="Opaque"/> in an unusable state. After calling <see cref="Dispose()"/>, you must
        /// release all references to the <see cref="Opaque"/> so the garbage collector can reclaim the memory that the
        /// <see cref="Opaque"/> was occupying.
        /// </remarks>
        public void Dispose()
        {
            try
            {
                Dispose(true);
            }
            finally
            {
                // Dispose(bool) clears the handle before it can throw (e.g. for
                // exceptions from callbacks), so there is nothing left to finalize.
                GC.SuppressFinalize(this);
            }
        }

        /// <inheritdoc />
        protected virtual void Dispose(bool disposing)
        {
            handle = IntPtr.Zero;
        }

        /// <summary>
        /// Marshals an unmanged pointer to a managed object.
        /// </summary>
        public static T GetInstance<T>(IntPtr handle, Transfer ownership)
            where T : IOpaque?
        {
            return (T)GetInstance(typeof(T), handle, ownership)!;
        }

        /// <summary>
        /// Marshals an unmanged pointer to a managed object.
        /// </summary>
        public static IOpaque? GetInstance(Type type, IntPtr handle, Transfer ownership)
        {
            // special case for OpaqueInt so 0 doesn't become null
            if (type == typeof(OpaqueInt))
            {
                var ret = new OpaqueInt((int)handle);
                return ret;
            }

            if (handle == IntPtr.Zero)
            {
                return null;
            }

            if (
                type.IsInterface
                && interfaceResolver is not null
                && gtypeInterfaces.GetOrAdd(type, static t =>
                    t.IsDefined(typeof(GTypeAttribute), inherit: false)
                )
            )
            {
                return interfaceResolver(type, handle, ownership);
            }

            if (
                typeResolvers
                    .Keys.Where(x => x.IsAssignableFrom(type))
                    .Select(x => typeResolvers[x])
                    .SingleOrDefault()
                is Func<IntPtr, Transfer, IOpaque?> getInstance
            )
            {
                return getInstance(handle, ownership);
            }

            if (GTypeRegistry.TryGet(type, out var entry) && entry.Factory is not null)
            {
                return entry.Factory(handle, ownership);
            }

            // (not by reflection, which NativeAOT can break)
            if (TryGetFactory(type, out var factory))
            {
                return factory(handle, ownership);
            }
            throw NoFactory(type);
        }

        // the functions that wrap a handle in a new instance of a type, of
        // the types that GTypeRegistry has none of (e.g. a type with no
        // GType, or a closed generic type); weakly of the type, which a
        // collectible AssemblyLoadContext can unload
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<
            Type,
            Func<IntPtr, Transfer, IOpaque>
        > factories = new();

        /// <summary>
        /// Registers the function that wraps a handle in a new instance of
        /// <paramref name="type"/> (by its constructor of
        /// <c>(IntPtr handle, Transfer ownership)</c>), for a type that the
        /// generated code doesn't register: e.g. a hand-written proxy, or a
        /// closed generic container that no binding nor any property or
        /// signal of a class defined in C# names.
        /// </summary>
        /// <example>
        /// <code>Opaque.AddFactory(typeof(MyProxy), static (handle, ownership) => new MyProxy(handle, ownership));</code>
        /// </example>
        public static void AddFactory(Type type, Func<IntPtr, Transfer, IOpaque> factory)
        {
            ArgumentNullException.ThrowIfNull(type);
            ArgumentNullException.ThrowIfNull(factory);
            factories.AddOrUpdate(type, factory);
        }

        /// <summary>
        /// Gets the function that wraps a handle in a new instance of
        /// <paramref name="type"/>, which <see cref="AddFactory"/> registered
        /// (on a miss, it runs the module initializers of the type's
        /// assembly, which register its types, first).
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static bool TryGetFactory(
            Type type,
            [System.Diagnostics.CodeAnalysis.NotNullWhen(true)]
                out Func<IntPtr, Transfer, IOpaque>? factory
        )
        {
            ArgumentNullException.ThrowIfNull(type);
            if (factories.TryGetValue(type, out factory))
            {
                return true;
            }
            // (not its static constructor: NativeAOT can't promise to have
            // one of a type that isn't named statically, IL2059)
            if (!type.ContainsGenericParameters)
            {
                System.Runtime.CompilerServices.RuntimeHelpers.RunModuleConstructor(
                    type.Module.ModuleHandle
                );
            }
            return factories.TryGetValue(type, out factory);
        }

        // the name of a type as C# that compiles without a using directive
        // (e.g. "GISharp.Lib.GLib.WeakList<GISharp.Lib.Gtk.Gesture>", "N.Outer<int>.Inner")
        internal static string CSharpName(Type type) =>
            keywords.TryGetValue(type, out var keyword) ? keyword
            : type.IsArray ? ArrayName(type)
            : CSharpName(type, type.IsGenericType ? type.GetGenericArguments() : []);

        // (C# writes the ranks of an array of arrays outermost first, e.g.
        // int[][,], an array of int[,])
        static string ArrayName(Type type)
        {
            var ranks = "";
            while (type.IsArray && type.GetElementType() is Type element)
            {
                ranks += $"[{new string(',', type.GetArrayRank() - 1)}]";
                type = element;
            }
            return CSharpName(type) + ranks;
        }

        // (of a type nested in a generic type, the closed type's arguments are
        // the outer types' and then its own)
        static string CSharpName(Type type, Type[] arguments)
        {
            var definition = type.IsGenericType ? type.GetGenericTypeDefinition() : type;
            var outer = 0;
            string prefix;
            if (definition.IsNested && definition.DeclaringType is Type declaring)
            {
                outer = declaring.IsGenericTypeDefinition
                    ? declaring.GetGenericArguments().Length
                    : 0;
                prefix = CSharpName(declaring, arguments[..outer]) + ".";
            }
            else
            {
                prefix = definition.Namespace is string ns ? ns + "." : "";
            }
            var own = arguments[outer..];
            return prefix
                + definition.Name.Split('`')[0]
                + (own.Length > 0 ? $"<{string.Join(", ", own.Select(CSharpName))}>" : "");
        }

        static readonly Dictionary<Type, string> keywords = new()
        {
            [typeof(bool)] = "bool",
            [typeof(byte)] = "byte",
            [typeof(sbyte)] = "sbyte",
            [typeof(short)] = "short",
            [typeof(ushort)] = "ushort",
            [typeof(int)] = "int",
            [typeof(uint)] = "uint",
            [typeof(long)] = "long",
            [typeof(ulong)] = "ulong",
            [typeof(nint)] = "nint",
            [typeof(nuint)] = "nuint",
            [typeof(float)] = "float",
            [typeof(double)] = "double",
            [typeof(char)] = "char",
            [typeof(string)] = "string",
            [typeof(object)] = "object",
        };

        /// <summary>
        /// The error of a type that has no factory (see
        /// <see cref="AddFactory"/>).
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public static NotSupportedException NoFactory(Type type)
        {
            var name = CSharpName(type);
            return new NotSupportedException(
                $"GISharp can't wrap a handle in a '{type}': it has no registered factory. The generated code registers those of the bindings' types, of the classes defined in C# with [GType], and of the closed generic containers (e.g. PtrArray<Utf8>) that a binding or such a class's properties and signals name; for another type, call Opaque.AddFactory(typeof({name}), static (handle, ownership) => new {name}(handle, ownership)) once before"
            );
        }

        private static readonly Dictionary<Type, Func<IntPtr, Transfer, IOpaque?>> typeResolvers =
            new();

        private static Func<Type, IntPtr, Transfer, IOpaque?>? interfaceResolver;

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<
            Type,
            bool
        > gtypeInterfaces = new();

        /// <summary>
        /// Registers the resolver for GType interfaces (GInterfaces,
        /// implemented by GObjects), which gets an instance implementing the
        /// given interface.
        /// </summary>
        protected static void RegisterInterfaceResolver(
            Func<Type, IntPtr, Transfer, IOpaque?> getInstance
        )
        {
            interfaceResolver = getInstance;
        }

        /// <summary>
        /// Registers a new fundamental type for getting correct subclass type.
        /// </summary>
        protected static void RegisterTypeResolver<T>(Func<IntPtr, Transfer, IOpaque?> getInstance)
            where T : IOpaque
        {
            typeResolvers.Add(typeof(T), getInstance);
        }

        /// <inheritdoc />
        public override int GetHashCode()
        {
            // Computed once so that it doesn't change when the handle is
            // released (Dispose(), Take()), otherwise the object can't be found
            // in (or removed from) a hash set or dictionary any more. The high
            // bits mark it as computed. Subclasses that change the handle of a
            // live object (e.g. List) must override this and Equals().
            var cached = Volatile.Read(ref hashCode);
            if (cached == 0)
            {
                Interlocked.CompareExchange(
                    ref hashCode,
                    unchecked((1L << 32) | (uint)handle.GetHashCode()),
                    0
                );
                cached = Volatile.Read(ref hashCode);
            }
            return unchecked((int)cached);
        }

        long hashCode;

        /// <inheritdoc />
        public override bool Equals(object? obj)
        {
            if (ReferenceEquals(this, obj))
            {
                return true;
            }
            // objects without a handle (e.g. disposed) are only equal to themselves
            return obj is Opaque opaque && handle != IntPtr.Zero && handle == opaque.handle;
        }
    }
}
