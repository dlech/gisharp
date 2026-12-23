# Actions, menus and shortcuts

An action is something that the user can do, with a name: a menu item, a
button and a keyboard shortcut refer to it by the name, and are disabled
with it.

## Actions of a window, and a menu

```csharp
using GISharp.Lib.Gdk;
using GISharp.Lib.Gio;
using GISharp.Lib.GLib;
using GISharp.Lib.GObject;
using GISharp.Lib.Gtk;
using GISharp.Runtime;
using Application = GISharp.Lib.Gtk.Application;

[GType("MyAppDocumentWindow")]
public sealed partial class DocumentWindow : ApplicationWindow
{
    readonly Label status = new("");
    SimpleAction? save;

    public string Status => status.Text;

    protected override void DoConstructed()
    {
        base.DoConstructed();
        Title = "Document";
        Child = status;

        // win.save: enabled only when there is something to save
        save = new SimpleAction("save", null) { Enabled = false };
        save.ActivateSignal += (_, _) =>
        {
            status.Text = "saved";
            save.Enabled = false;
        };
        this.AddAction(save);

        // win.wrap: with a state, which a menu shows as a check mark
        var wrap = new SimpleAction("wrap", null, new Variant(false));
        wrap.ChangeStateSignal += (action, value) =>
        {
            action.State = value;
            status.Text = (bool)value! ? "wrapped" : "not wrapped";
        };
        this.AddAction(wrap);

        // win.zoom: with a parameter, which the menu item gives
        var zoom = new SimpleAction("zoom", VariantType.Int32);
        zoom.ActivateSignal += (_, parameter) => status.Text = $"{(int)parameter!} %";
        this.AddAction(zoom);

        var header = new HeaderBar();
        header.PackEnd(
            new MenuButton { IconName = "open-menu-symbolic", MenuModel = CreateMenu() }
        );
        Titlebar = header;
    }

    // the document was changed
    public void MarkChanged() => save!.Enabled = true;

    static Menu CreateMenu()
    {
        var zoom = new Menu();
        zoom.Append("Normal", "win.zoom(100)");
        zoom.Append("Large", "win.zoom(200)");
        var menu = new Menu();
        menu.Append("Save", "win.save");
        menu.Append("Wrap lines", "win.wrap");
        menu.AppendSubmenu("Zoom", zoom);
        menu.AppendSection(null, CreateAppSection());
        return menu;
    }

    static Menu CreateAppSection()
    {
        var section = new Menu();
        section.Append("Quit", "app.quit");
        return section;
    }
}
```

- The prefix says where the action is: `win.` for those of the
  `ApplicationWindow`, `app.` for those of the `Application`. It is part of
  the name where the action is used, not where it is added.
- `AddAction()` is an extension method of `IActionMap`, which the window and
  the application implement, so in the class itself it needs `this.`.
- An action with a state (`win.wrap`) that is activated without a parameter
  is asked to change to the opposite of a `bool`. A handler of
  `ChangeStateSignal` has to set `State`; without a handler it changes by
  itself. Don't add a handler of `ActivateSignal` too: the state isn't asked
  to change then.
- `win.zoom(100)` is the action `win.zoom` with the parameter 100, in the
  [text format of GVariant](https://docs.gtk.org/glib/gvariant-text-format.html).
  A string is in quotes: `win.open('a')`.
- A button does an action with `ActionName = "win.save"`.
- An action whose name nothing has added does nothing, without an error: the
  menu item is just disabled.

## Actions and shortcuts of the application

```csharp
[GType("MyAppActionsApplication")]
public sealed partial class ActionsApplication : Application
{
    protected override void DoStartup()
    {
        base.DoStartup();
        var quit = new SimpleAction("quit", null);
        quit.ActivateSignal += (_, _) => Quit();
        this.AddAction(quit);

        SetAccelsForAction("app.quit", ["<Control>q"]);
        SetAccelsForAction("win.save", ["<Control>s"]);
        SetAccelsForAction("win.zoom(100)", ["<Control>0", "<Control>KP_0"]);
    }
}
```

`SetAccelsForAction()` replaces the shortcuts of an action, and the menus show
the first. A string is one combination of keys: modifiers in angle brackets,
and the name of a key as in `Gdk.Key`. (`ShortcutTrigger.ParseString()` below
also takes alternatives, `<Control>q|<Control>w`; here they are two strings.)

## Keys and shortcuts of a widget

```csharp
public static class Keys
{
    // Escape clears the entry; other keys go on to it
    public static void ClearWithEscape(Entry entry)
    {
        var keys = new EventControllerKey { PropagationPhase = PropagationPhase.Capture };
        keys.KeyPressedSignal += (_, keyval, _, _) =>
        {
            if (keyval != Key.Escape)
            {
                return false;
            }
            entry.Text = "";
            return true;
        };
        entry.AddController(keys);
    }

    // a shortcut of one widget, without an action
    public static void AddShortcut(Widget widget, string trigger, System.Action action)
    {
        var shortcuts = new ShortcutController();
        shortcuts.AddShortcut(
            new Shortcut(
                ShortcutTrigger.ParseString(trigger),
                new CallbackAction(
                    (_, _) =>
                    {
                        action();
                        return true;
                    }
                )
            )
        );
        widget.AddController(shortcuts);
    }
}
```

`Gdk.Key` has the names that GDK gives the keys (`Key.Escape`, `Key.Page_Up`,
`Key.a`, `Key.A`). A handler of `KeyPressedSignal` returns `true` to keep the
key from the widget.
