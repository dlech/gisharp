// SPDX-License-Identifier: MIT

using System;
using System.Diagnostics;
using System.Linq;
using GISharp.Lib.Gio;
using GISharp.Lib.GLib;
using GISharp.Lib.GObject;
using GISharp.Lib.Gtk;
using NUnit.Framework;
using ListStore = GISharp.Lib.Gio.ListStore;

namespace GISharp.Test.Gtk.Docs.ListViewGuide;

partial class ContactRow
{
    // (for the test: the texts on screen)
    internal string Shown => $"{name.Text} {phone.Text}";
}

public class ListViewGuideTests
{
    [SetUp]
    public void SetUp() => GtkDisplay.InitOrIgnore();

    // the texts of the rows that show an item, in order
    static string[] Shown(Widget widget)
    {
        var shown = new System.Collections.Generic.List<string>();
        for (var c = widget.FirstChild; c is not null; c = c.NextSibling)
        {
            if (c is ContactRow row)
            {
                if (row.Shown.Trim() != "")
                {
                    shown.Add(row.Shown);
                }
            }
            else
            {
                shown.AddRange(Shown(c));
            }
        }
        return [.. shown];
    }

    static void RunUntil(System.Func<bool> done)
    {
        var time = Stopwatch.StartNew();
        while (!done() && time.Elapsed < System.TimeSpan.FromSeconds(10))
        {
            if (!MainContext.Default.Iteration(false))
            {
                System.Threading.Thread.Sleep(1);
            }
        }
    }

    [Test]
    public void TestRows()
    {
        using var contacts = new ListStore(typeof(Contact).ToGType());
        using var window = ContactWindow.Create(contacts);
        window.Present();
        RunUntil(() => Shown(window).Length == 2);
        Assert.That(Shown(window), Is.EqualTo(new[] { "Ada 555-0100", "Grace 555-0101" }));

        // (a row follows its item)
        var ada = (Contact)contacts.GetItem(0)!;
        ada.Phone = "555-0199";
        Assert.That(Shown(window)[0], Is.EqualTo("Ada 555-0199"));

        // (and the view its model)
        contacts.Append(new Contact(new() { Name = "Alan", Phone = "555-0102" }));
        RunUntil(() => Shown(window).Length == 3);
        Assert.That(Shown(window)[2], Is.EqualTo("Alan 555-0102"));
        contacts.Remove(0);
        RunUntil(() => Shown(window).Length == 2);
        Assert.That(Shown(window), Is.EqualTo(new[] { "Grace 555-0101", "Alan 555-0102" }));
        window.Destroy();
    }

    static ListView FindView(Widget widget)
    {
        while (widget is not ListView)
        {
            widget = widget.FirstChild!;
        }
        return (ListView)widget;
    }

    // (a row that shows another item after scrolling doesn't follow its last
    // one; GTK keeps the row of the focus)
    [Test]
    public void TestUnbind()
    {
        using var contacts = new ListStore(typeof(Contact).ToGType());
        using var window = ContactWindow.Create(contacts);
        contacts.RemoveAll();
        for (var i = 0; i < 1000; i++)
        {
            contacts.Append(new Contact(new() { Name = $"n{i}", Phone = "1" }));
        }
        window.Present();
        RunUntil(() => Shown(window).Contains("n0 1"));
        FindView(window).ActivateAction("list.scroll-to-item", new Variant(900u));
        RunUntil(() => Shown(window).Contains("n900 1"));
        for (var i = 0u; i < 60; i++)
        {
            ((Contact)contacts.GetItem(i)!).Phone = "changed";
        }
        Assert.That(Shown(window).Count(x => x.Contains("changed")), Is.LessThanOrEqualTo(1));
        window.Destroy();
    }

    // (what the article says of the signals of a selection)
    [Test]
    public void TestSelectedItemRemoved()
    {
        using var contacts = new ListStore(typeof(Contact).ToGType());
        contacts.Append(new Contact(new() { Name = "a" }));
        contacts.Append(new Contact(new() { Name = "b" }));
        contacts.Append(new Contact(new() { Name = "c" }));
        using var selection = new SingleSelection(contacts) { Selected = 1 };
        var changed = 0;
        var names = new System.Collections.Generic.List<string>();
        selection.SelectionChangedSignal += (_, _, _) => changed++;
        selection.NotifySignal += (_, pspec) => names.Add(pspec.Name);
        contacts.Remove(1);
        Assert.That(((Contact)selection.SelectedItem!).Name, Is.EqualTo("c"));
        Assert.That(changed, Is.Zero);
        Assert.That(names, Does.Contain("selected-item"));
    }

    [Test]
    public void TestActivate()
    {
        using var contacts = new ListStore(typeof(Contact).ToGType());
        contacts.Append(new Contact(new() { Name = "Ada" }));
        contacts.Append(new Contact(new() { Name = "Grace" }));
        Contact? activated = null;
        using var view = ContactList.Create(contacts, contact => activated = contact);
        view.ActivateAction("list.activate-item", new Variant(1u));
        Assert.That(activated?.Name, Is.EqualTo("Grace"));
    }
}
