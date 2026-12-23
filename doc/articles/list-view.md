# Showing a list of objects

A `ListView` shows the objects of a list model, and makes widgets only for
the rows on screen and some around them, however many objects there are. It
needs three things: a model, a selection model around it, and a factory
that makes and fills the rows.

## The items

An item is any GObject. A class of your own (see [Defining a GObject class
in C#](define-a-class.md)) can have properties that the rows follow:

```csharp
using System;
using System.ComponentModel;
using GISharp.Lib.Gio;
using GISharp.Lib.GObject;
using GISharp.Lib.Gtk;
using GISharp.Runtime;
using ListStore = GISharp.Lib.Gio.ListStore; // (not the deprecated Gtk.ListStore)
using Object = GISharp.Lib.GObject.Object; // (not System.Object)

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
```

`Gio.ListStore` is a model that holds its items in a list. It is created
with the type of its items, `new ListStore(typeof(Contact).ToGType())`,
and throws an `ArgumentException` for an item of another type. With `using`
directives for both `Gio` and `Gtk`, its name needs the alias above, as Gtk
has a deprecated class of the same name (see [Names that
clash](names.md)).

## A row

A row is a widget that shows one item at a time. GTK uses it again for
another item when it scrolls, so it has to let go of the last one:

```csharp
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
```

## The factory and the view

`SignalListItemFactory` has an event for each step in the life of a row.
Their second argument is a `ListItem`, typed as `Object` because GTK uses
the same factory for list headers too, so the handlers cast it:

```csharp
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
```

- **`SetupSignal`** makes the widgets of a new row, once.
- **`BindSignal`** shows `ListItem.Item` in them, each time that the row
  gets an item.
- **`UnbindSignal`** undoes what `BindSignal` did, before the row gets
  another item or goes away. Without it, the row would still follow its
  last item.
- **`TeardownSignal`** is rarely needed: the widgets of the row go away
  with it.

`SingleSelection` keeps one item selected (`Selected`, `SelectedItem`). To
follow the selected item, e.g. to show its details, connect to
`NotifySignal` and look for the property `selected-item`:
`SelectionChangedSignal` isn't emitted when the selected item is removed
from the store and another one takes its place. `MultiSelection` allows
several selected items, and `NoSelection` none.

`ActivateSignal` is a double click or the Enter key on a row. It gives the
position in the view's model, which here is the same as in the store.

## All together

```csharp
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
```

A change of the store (`Append()`, `Insert()`, `Remove()`, `Sort()`)
changes the view, and a change of an item's property changes its row. To
replace many items at once, use `Splice()`, which tells the view of the
whole change once.
