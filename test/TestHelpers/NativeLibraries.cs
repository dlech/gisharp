// SPDX-License-Identifier: MIT

using System.Runtime.CompilerServices;

namespace GISharp.Test
{
    /// <summary>
    /// Installs the GISharp native library resolver for the test assembly, so
    /// DllImports in tests (e.g. "gobject-2.0") resolve to the versioned
    /// library names.
    /// </summary>
    /// <remarks>
    /// This file is compiled into each test project (see test.props).
    /// </remarks>
    static class TestNativeLibraries
    {
#pragma warning disable CA2255 // must run before any P/Invoke in the test assembly
        [ModuleInitializer]
#pragma warning restore CA2255
        internal static void Register() =>
            GISharp.Runtime.NativeLibraryResolver.Register(typeof(TestNativeLibraries).Assembly);
    }
}
