// SPDX-License-Identifier: MIT

// the aliases of doc/articles/names.md, instead of using GISharp.Lib.GLib

using System.Collections.Generic;
using System.Linq;
using Error = GISharp.Lib.GLib.Error;
using Variant = GISharp.Lib.GLib.Variant;

namespace GISharp.Test.Gtk.Docs.NamesAliases;

static class Example
{
    internal static List<string> Texts(Error error, Variant variant) =>
        new[] { error.Message, (string)variant }.ToList();
}
