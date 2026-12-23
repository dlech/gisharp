// SPDX-License-Identifier: MIT

// the examples of doc/articles/list-view.md, as they are there (but in a
// namespace); ListViewGuideTests runs them

using System;
using System.ComponentModel;
using GISharp.Lib.Gio;
using GISharp.Lib.GObject;
using GISharp.Lib.Gtk;
using GISharp.Runtime;
using ListStore = GISharp.Lib.Gio.ListStore; // (not the deprecated Gtk.ListStore)
using Object = GISharp.Lib.GObject.Object; // (not System.Object)

namespace GISharp.Test.Gtk.Docs.ListViewGuide;

[GType("MyAppContact")]
public sealed partial class Contact : Object
{
    [GProperty("name")]
    [DefaultValue("")]
    public partial string Name { get; set; }

    [GProperty("phone")]
    [DefaultValue("")]
    public partial string Phone { get; set; }
}

[GType("MyAppContactRow")]
public sealed partial class ContactRow : Box
{
    readonly Label name = new("") { Hexpand = true, Xalign = 0 };
    readonly Label phone = new("");
    Binding[] bindings = [];

    protected override void DoConstructed()
    {
        base.DoConstructed();
        Append(name);
        Append(phone);
    }

    // shows contact, and follows its changes
    public void Bind(Contact contact)
    {
        bindings =
        [
            contact.BindProperty("name", name, "label", BindingFlags.SyncCreate),
            contact.BindProperty("phone", phone, "label", BindingFlags.SyncCreate),
        ];
    }

    public void Unbind()
    {
        foreach (var binding in bindings)
        {
            binding.Unbind();
        }
        bindings = [];
    }
}

public static class ContactList
{
    public static ListView Create(ListStore contacts, Action<Contact> onActivate)
    {
        var factory = new SignalListItemFactory();
        factory.SetupSignal += (_, item) => ((ListItem)item).Child = new ContactRow();
        factory.BindSignal += (_, item) =>
        {
            var listItem = (ListItem)item;
            ((ContactRow)listItem.Child!).Bind((Contact)listItem.Item!);
        };
        factory.UnbindSignal += (_, item) => ((ContactRow)((ListItem)item).Child!).Unbind();

        var view = new ListView(new SingleSelection(contacts), factory);
        view.ActivateSignal += (_, position) => onActivate((Contact)contacts.GetItem(position)!);
        return view;
    }
}

public static class ContactWindow
{
    public static Window Create(ListStore contacts)
    {
        contacts.Append(new Contact(new() { Name = "Ada", Phone = "555-0100" }));
        contacts.Append(new Contact(new() { Name = "Grace", Phone = "555-0101" }));
        contacts.Sort<Contact>((a, b) => string.Compare(a.Name, b.Name, StringComparison.Ordinal));

        var view = ContactList.Create(contacts, contact => Console.WriteLine(contact.Phone));
        return new Window(
            new()
            {
                Title = "Contacts",
                DefaultWidth = 300,
                DefaultHeight = 400,
                Child = new ScrolledWindow(new() { Child = view }),
            }
        );
    }
}
