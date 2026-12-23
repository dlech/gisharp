// SPDX-License-Identifier: MIT

using System.Runtime.InteropServices;
using GISharp.Lib.Gtk;
using NUnit.Framework;

namespace GISharp.Test.Gtk
{
    /// <summary>
    /// Initializes GTK for the tests of widgets, which need a display.
    /// </summary>
    static partial class GtkDisplay
    {
        // (once: gtk_init_check() again after it failed crashes)
        static readonly System.Lazy<bool> isInitialized = new(() =>
        {
            // (the Cairo renderer of the windows that a test shows, unless
            // the environment gives another: GTK's GL and Vulkan renderers
            // log warnings where there is no GPU, e.g. in WSL, which fail
            // the test)
            setenv("GSK_RENDERER", "cairo", 0);
            return Initialize.TryInit();
        });

        [LibraryImport("libc", StringMarshalling = StringMarshalling.Utf8)]
        private static partial int setenv(string name, string value, int overwrite);

        /// <summary>
        /// Ignores the test if there is no display.
        /// </summary>
        public static void InitOrIgnore()
        {
            if (!isInitialized.Value)
            {
                Assert.Ignore("no display");
            }
        }
    }
}
