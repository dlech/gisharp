// SPDX-License-Identifier: MIT

using System.Runtime.CompilerServices;
using GISharp.Lib.GObject;

namespace GISharp.Lib.Adw
{
    partial class EntryRow
    {
        // The template of AdwEntryRow names GSignalGroup. If nothing has
        // registered that type yet, GtkBuilder looks for its get_type function
        // among the symbols of the program, where a C program that links to
        // GObject has it, but .NET doesn't: the row is then left without its
        // children, and crashes. (Not in a constructor: GtkBuilder can create
        // rows without one. It is the only type of another library than GTK in
        // the templates of libadwaita 1.9.)
        [ModuleInitializer]
        internal static void RegisterTypesOfTemplate() => _ = typeof(SignalGroup).ToGType();
    }
}
