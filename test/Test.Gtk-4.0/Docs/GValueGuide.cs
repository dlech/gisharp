// SPDX-License-Identifier: MIT

// the examples of doc/articles/gvalue.md, as they are there (but in
// methods); GValueGuideTests runs them

using System;
using GISharp.Lib.Gdk;
using GISharp.Lib.Gio;
using GISharp.Lib.GObject;
using GISharp.Lib.Gtk;
using GISharp.Runtime;
using ListStore = GISharp.Lib.Gtk.ListStore;
using Object = GISharp.Lib.GObject.Object;

namespace GISharp.Test.Gtk.Docs.GValueGuide;

public static class Examples
{
    public static void Get(DropTarget target)
    {
        if (target.Value is IFile file)
        {
            Console.WriteLine(file.Uri);
        }
    }

    public static void Pass(
        Object obj,
        ListStore store,
        TreeIter iter,
        Clipboard clipboard,
        GISharp.Lib.Gio.Task task
    )
    {
        obj.SetProperty("inactivity-timeout", 5); // an int for a guint
        store.SetValue(iter, 1, 5); // the column's type
        var provider = new ContentProvider(GType.String, "text");
        clipboard.Set(GType.String, "text");
        task.ReturnValue(GType.Int, 5);
        provider.Dispose();
    }

    public static void Emit(DropTarget target, IFile file)
    {
        target.Emit<bool>(Signal.Lookup<DropTarget>("drop"), default, file, 10.0, 10.0);
    }

    public static (int, int) Convert(Object obj, ListStore store, TreeIter iter)
    {
        int n = obj.GetProperty<int>("n"); // works for a guint
        int count = store.GetValue<int>(iter, 1);
        return (n, count);
    }
}
