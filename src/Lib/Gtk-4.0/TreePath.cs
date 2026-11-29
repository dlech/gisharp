// SPDX-License-Identifier: MIT

using System;
using System.Globalization;

namespace GISharp.Lib.Gtk
{
    partial class TreePath
    {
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
