// SPDX-License-Identifier: MIT

using GISharp.Lib.Adw;
using GISharp.Test.Gtk;

namespace GISharp.Test.Adw;

/// <summary>
/// Initializes libadwaita for the tests, which need a display.
/// </summary>
static class AdwDisplay
{
    /// <summary>
    /// Ignores the test if there is no display.
    /// </summary>
    public static void InitOrIgnore()
    {
        // (first, since adw_init() ends the program if there is no display)
        GtkDisplay.InitOrIgnore();
        Initialize.Init();
    }
}
