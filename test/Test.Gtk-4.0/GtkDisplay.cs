// SPDX-License-Identifier: MIT

using GISharp.Lib.Gtk;
using NUnit.Framework;

namespace GISharp.Test.Gtk
{
    /// <summary>
    /// Initializes GTK for the tests of widgets, which need a display.
    /// </summary>
    static class GtkDisplay
    {
        // (once: gtk_init_check() again after it failed crashes)
        static readonly System.Lazy<bool> isInitialized = new(Initialize.TryInit);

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
