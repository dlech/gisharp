// SPDX-License-Identifier: MIT

// the example of doc/articles/names.md, as it is there (but in a
// namespace); NamesGuideTests runs it

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using GISharp.Lib.Gio;
using GISharp.Lib.GLib;
using GISharp.Lib.GObject;
using GISharp.Lib.Gtk;
using Application = GISharp.Lib.Gtk.Application;
using List = System.Collections.Generic.List<string>;
using Object = GISharp.Lib.GObject.Object;
using Task = System.Threading.Tasks.Task;
using Timeout = GISharp.Lib.GLib.Timeout;

namespace GISharp.Test.Gtk.Docs.NamesGuide;

public static class Example
{
    public static async Task<List> WaitAndNameAsync(Application app)
    {
        var done = new TaskCompletionSource();
        Timeout.Add(10, () =>
        {
            done.SetResult();
            return false;
        });
        await done.Task;
        Object obj = app;
        return [obj.GetType().Name, typeof(GISharp.Lib.Gio.File).Name];
    }
}
