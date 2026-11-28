// SPDX-License-Identifier: MIT

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace GISharp.Runtime
{
    /// <summary>
    /// Maps platform-neutral native library names (e.g. <c>"gtk-4"</c>) used in
    /// <see cref="DllImportAttribute"/> to the actual platform-specific file
    /// names (e.g. <c>libgtk-4.so.1</c>, <c>libgtk-4.1.dylib</c>, <c>libgtk-4-1.dll</c>).
    /// </summary>
    /// <remarks>
    /// Generated binding assemblies call <see cref="Register"/> from a module
    /// initializer with the shared library names taken from the GIR file.
    /// </remarks>
    public static partial class NativeLibraryResolver
    {
        // logical name -> known file names (e.g. sonames from GIR)
        private static readonly ConcurrentDictionary<string, string[]> knownNames = new();
        private static readonly ConcurrentDictionary<string, IntPtr> handles = new();
        private static readonly ConcurrentDictionary<Assembly, bool> registeredAssemblies = new();

#pragma warning disable CA2255 // must run before any P/Invoke in this assembly
        [ModuleInitializer]
#pragma warning restore CA2255
        internal static void RegisterCoreLibraries()
        {
            Register(
                typeof(NativeLibraryResolver).Assembly,
                ("glib-2.0", "libglib-2.0.so.0"),
                ("gobject-2.0", "libgobject-2.0.so.0"),
                ("gio-2.0", "libgio-2.0.so.0"),
                ("gmodule-2.0", "libgmodule-2.0.so.0")
            );
        }

        /// <summary>
        /// Registers library name mappings and installs the resolver for
        /// <paramref name="assembly"/>.
        /// </summary>
        /// <param name="assembly">The assembly containing the P/Invokes.</param>
        /// <param name="libraries">
        /// Pairs of logical name and file name (as found in the GIR
        /// <c>shared-library</c> attribute).
        /// </param>
        public static void Register(
            Assembly assembly,
            params ReadOnlySpan<(string Name, string FileName)> libraries
        )
        {
            foreach (var (name, fileName) in libraries)
            {
                knownNames.AddOrUpdate(
                    name,
                    _ => [fileName],
                    (_, old) => Array.IndexOf(old, fileName) >= 0 ? old : [.. old, fileName]
                );
            }

            if (registeredAssemblies.TryAdd(assembly, true))
            {
                try
                {
                    NativeLibrary.SetDllImportResolver(assembly, Resolve);
                }
                catch (InvalidOperationException)
                {
                    // The application already installed its own resolver for
                    // this assembly. Respect it; that resolver and the default
                    // probing will be used instead.
                }
            }
        }

        /// <summary>
        /// Loads a native library by logical name.
        /// </summary>
        /// <exception cref="DllNotFoundException">The library could not be found.</exception>
        public static IntPtr Load(string name)
        {
            var handle = TryLoad(name, typeof(NativeLibraryResolver).Assembly, null);
            if (handle == IntPtr.Zero)
            {
                throw new DllNotFoundException(
                    $"Unable to load native library '{name}' (tried: {string.Join(", ", GetCandidates(name))})"
                );
            }
            return handle;
        }

        private static IntPtr Resolve(
            string name,
            Assembly assembly,
            DllImportSearchPath? searchPath
        )
        {
            // returning zero falls back to the default runtime probing
            return TryLoad(name, assembly, searchPath);
        }

        private static IntPtr TryLoad(
            string name,
            Assembly assembly,
            DllImportSearchPath? searchPath
        )
        {
            // Successful loads are cached per logical name, so names registered
            // after the first successful load have no effect. Failures are not
            // cached, so a later Register() can still fix a failed lookup.
            if (handles.TryGetValue(name, out var cached))
            {
                return cached;
            }

            foreach (var candidate in GetCandidates(name))
            {
                // the assembly-aware overload also probes the application
                // directory and NuGet runtimes/<rid>/native directories
                if (NativeLibrary.TryLoad(candidate, assembly, searchPath, out var handle))
                {
                    return handles.GetOrAdd(name, handle);
                }
            }

            return IntPtr.Zero;
        }

        /// <summary>
        /// Gets the file names to try for a logical library name, most specific first.
        /// </summary>
        internal static IEnumerable<string> GetCandidates(string name)
        {
            var abiVersions = new List<string>();

            if (knownNames.TryGetValue(name, out var fileNames))
            {
                foreach (var fileName in fileNames)
                {
                    if (IsCurrentPlatformName(fileName))
                    {
                        yield return fileName;
                    }

                    // take the ABI version from any platform's naming convention
                    // so GIR files generated on one platform work on the others
                    if (AbiVersion().Match(fileName) is { Success: true } m)
                    {
                        var abi = m.Groups.Values.Skip(1).First(g => g.Success).Value;
                        if (!abiVersions.Contains(abi))
                        {
                            abiVersions.Add(abi);
                        }
                    }
                }
            }

            if (OperatingSystem.IsWindows())
            {
                foreach (var abi in abiVersions)
                {
                    // MSYS2/gvsbuild naming, e.g. libgtk-4-1.dll, libglib-2.0-0.dll
                    yield return $"lib{name}-{abi}.dll";
                    yield return $"{name}-{abi}.dll";
                }
                yield return $"lib{name}.dll";
                yield return $"{name}.dll";
            }
            else if (OperatingSystem.IsMacOS())
            {
                foreach (var abi in abiVersions)
                {
                    // e.g. libgtk-4.1.dylib, libglib-2.0.0.dylib
                    yield return $"lib{name}.{abi}.dylib";
                }
                yield return $"lib{name}.dylib";
            }
            else
            {
                foreach (var abi in abiVersions)
                {
                    yield return $"lib{name}.so.{abi}";
                }
                yield return $"lib{name}.so";
            }
        }

        private static bool IsCurrentPlatformName(string fileName)
        {
            if (OperatingSystem.IsWindows())
            {
                return fileName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);
            }
            if (OperatingSystem.IsMacOS())
            {
                return fileName.EndsWith(".dylib", StringComparison.Ordinal);
            }
            return SoName().IsMatch(fileName);
        }

        [GeneratedRegex(@"\.so(\.|$)")]
        private static partial Regex SoName();

        // libfoo.so.N, libfoo.N.dylib, libfoo-N.dll (file names are assumed to
        // include the ABI version, as they do in GIR files, otherwise e.g. the
        // "0" of libglib-2.0.dylib would be taken for it)
        [GeneratedRegex(@"\.so\.(\d+)|\.(\d+)\.dylib$|-(\d+)\.dll$")]
        private static partial Regex AbiVersion();
    }
}
