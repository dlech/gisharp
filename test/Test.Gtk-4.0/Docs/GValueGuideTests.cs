// SPDX-License-Identifier: MIT

using GISharp.Lib.Gdk;
using GISharp.Lib.Gio;
using GISharp.Lib.GObject;
using GISharp.Lib.Gtk;
using GISharp.Runtime;
using NUnit.Framework;
using ListStore = GISharp.Lib.Gtk.ListStore;
using Object = GISharp.Lib.GObject.Object;

namespace GISharp.Test.Gtk.Docs.GValueGuide;

// (an object with a guint property "n")
[GType("MyAppCounted")]
sealed partial class Counted : Object
{
    [GProperty("n")]
    public partial uint N { get; set; }
}

public class GValueGuideTests
{
    [SetUp]
    public void SetUp() => GtkDisplay.InitOrIgnore();

    [Test]
    public void TestExamples()
    {
        // (no drop: no value)
        using var target = new DropTarget(typeof(IFile).ToGType(), DragAction.Copy);
        Examples.Get(target);

        using var app = new GISharp.Lib.Gio.Application((string?)null, default);
        using var store = new ListStore([GType.String, GType.UInt]);
        store.Append(out var iter);
        var clipboard = Display.Default!.Clipboard;
        object? returned = null;
        using (
            var task = new GISharp.Lib.Gio.Task(null, (_, result) =>
                returned = ((GISharp.Lib.Gio.Task)result).PropagateValue()
            )
        )
        {
            Examples.Pass(app, store, iter, clipboard, task);
        }
        for (var i = 0; i < 10 && returned is null; i++)
        {
            GISharp.Lib.GLib.MainContext.Default.Iteration(false);
        }
        Assert.That(app.InactivityTimeout, Is.EqualTo(5u));
        Assert.That(store.GetValue(iter, 1), Is.EqualTo(5u));
        Assert.That(returned, Is.EqualTo(5));

        using var counted = new Counted { N = 7 };
        Assert.That(Examples.Convert(counted, store, iter), Is.EqualTo((7, 5)));
    }
}
