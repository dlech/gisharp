// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using System.Linq;
using GISharp.Lib.Gtk;
using NUnit.Framework;

namespace GISharp.Test.Gtk;

public class ListBoxTests
{
    [SetUp]
    public void SetUp() => GtkDisplay.InitOrIgnore();

    static string Text(ListBoxRow row) => ((Label)row.Child!).Text;

    static ListBox Create(params string[] texts)
    {
        var list = new ListBox();
        foreach (var text in texts)
        {
            list.Append(new Label(text));
        }
        return list;
    }

    static IEnumerable<ListBoxRow> Rows(ListBox list)
    {
        for (var i = 0; list.GetRowAtIndex(i) is { } row; i++)
        {
            yield return row;
        }
    }

    [Test]
    public void TestSetSortFunc()
    {
        var list = Create("b", "c", "a");
        var sign = 1;
        list.SetSortFunc((x, y) => sign * string.CompareOrdinal(Text(x), Text(y)));
        Assert.That(Rows(list).Select(Text), Is.EqualTo(new[] { "a", "b", "c" }));
        // (a row that is added goes to its place)
        list.Append(new Label("aa"));
        Assert.That(Rows(list).Select(Text), Is.EqualTo(new[] { "a", "aa", "b", "c" }));
        sign = -1;
        list.InvalidateSort();
        Assert.That(Rows(list).Select(Text), Is.EqualTo(new[] { "c", "b", "aa", "a" }));
    }

    [Test]
    public void TestSetFilterFunc()
    {
        var list = Create("a", "b");
        list.SetFilterFunc(x => Text(x) == "b");
        Assert.That(Rows(list).Select(x => x.ChildVisible), Is.EqualTo(new[] { false, true }));
        list.SetFilterFunc(null);
        Assert.That(Rows(list).Select(x => x.ChildVisible), Is.EqualTo(new[] { true, true }));
    }

    [Test]
    public void TestSetHeaderFunc()
    {
        var list = Create("a1", "a2", "b1");
        // (GTK updates the headers of a list that is visible in a window)
        var window = new Window { Child = list };
        list.SetHeaderFunc(
            (row, before) =>
                row.Header =
                    before is null || Text(before)[0] != Text(row)[0]
                        ? new Label(Text(row)[..1])
                        : null
        );
        window.Present();
        Assert.That(
            Rows(list).Select(x => (x.Header as Label)?.Text),
            Is.EqualTo(new[] { "a", null, "b" })
        );
        window.Destroy();
    }
}
