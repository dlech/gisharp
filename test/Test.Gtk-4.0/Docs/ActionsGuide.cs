// SPDX-License-Identifier: MIT

// the examples of doc/articles/actions.md, as they are there (but in a
// namespace); ActionsGuideTests runs them

using GISharp.Lib.Gdk;
using GISharp.Lib.Gio;
using GISharp.Lib.GLib;
using GISharp.Lib.GObject;
using GISharp.Lib.Gtk;
using GISharp.Runtime;
using Application = GISharp.Lib.Gtk.Application;

namespace GISharp.Test.Gtk.Docs.ActionsGuide;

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
