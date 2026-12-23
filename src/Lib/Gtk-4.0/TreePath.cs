// SPDX-License-Identifier: MIT

using System;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using GISharp.Runtime;

namespace GISharp.Lib.Gtk
{
    unsafe partial class TreePath
    {
        static IntPtr CopyElement(IntPtr path) =>
            (IntPtr)gtk_tree_path_copy((UnmanagedStruct*)path);

        // called by GLib (e.g. g_list_free_full()) to free container elements
        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvCdecl) })]
        static void FreeElement(IntPtr path) => gtk_tree_path_free((UnmanagedStruct*)path);

        // (the functions of an element of a container)
#pragma warning disable CA2255 // before a container of the type is used
        [ModuleInitializer]
#pragma warning restore CA2255
        internal static void RegisterTreePathElementFunctions() =>
            GMarshal.AddElementFunctions(typeof(TreePath), &CopyElement, &FreeElement);

        static partial void CheckNewFromStringArgs(string path)
        {
            // gtk_tree_path_new_from_string() logs a critical for an empty
            // string and a warning for some other strings that are not paths,
            // and accepts some others (e.g. "1:" and " +2"), so the string is
            // checked here: numbers that fit an int, separated by colons (no
            // sign, white space or empty number)
            foreach (var index in path.Split(':'))
            {
                if (!int.TryParse(index, NumberStyles.None, CultureInfo.InvariantCulture, out _))
                {
                    throw new FormatException($"'{path}' is not a tree path.");
                }
            }
        }

        static partial void CheckNewFromStringReturn(IntPtr ret_)
        {
            // (NULL for a string that is not a path, which a constructor
            // can't return)
            if (ret_ == IntPtr.Zero)
            {
                throw new FormatException("The string is not a tree path.");
            }
        }
    }
}
