// SPDX-License-Identifier: MIT

using System.Linq;
using GISharp.Lib.Adw;
using GISharp.Lib.Gio;
using GISharp.Lib.GObject;
using GISharp.Lib.Gtk;
using GISharp.Runtime;
using NUnit.Framework;
using ApplicationWindow = GISharp.Lib.Adw.ApplicationWindow;
using HeaderBar = GISharp.Lib.Adw.HeaderBar;
using Initialize = GISharp.Lib.Adw.Initialize;

namespace GISharp.Test.Adw;

// the widgets, their properties and children
public partial class WidgetTests
{
    [SetUp]
    public void SetUp() => AdwDisplay.InitOrIgnore();

    [Test]
    public void TestInitialize() => Assert.That(Initialize.IsInitialized, Is.True);

    [Test]
    public void TestBin()
    {
        using var child = new Label("x");
        using var bin = new Bin { Child = child };
        Assert.That(bin.Child, Is.SameAs(child));
        Assert.That(child.Parent, Is.SameAs(bin));
        bin.Child = null;
        Assert.That(bin.Child, Is.Null);
    }

    [Test]
    public void TestHeaderBar()
    {
        using var title = new WindowTitle("Tasks", "2 open");
        using var start = new Button();
        using var end = new Button();
        using var bar = new HeaderBar
        {
            TitleWidget = title,
            CenteringPolicy = CenteringPolicy.Strict,
            ShowEndTitleButtons = false,
        };
        bar.PackStart(start);
        bar.PackEnd(end);
        Assert.That(bar.TitleWidget, Is.SameAs(title));
        Assert.That(bar.CenteringPolicy, Is.EqualTo(CenteringPolicy.Strict));
        Assert.That(bar.ShowEndTitleButtons, Is.False);
        Assert.That(bar.ShowStartTitleButtons, Is.True);
        Assert.That(start.IsAncestor(bar), Is.True);
        bar.Remove(start);
        Assert.That(start.Parent, Is.Null);
    }

    [Test]
    public void TestWindowTitle()
    {
        using var title = new WindowTitle("Tasks", "2 open");
        Assert.That((title.Title, title.Subtitle), Is.EqualTo(("Tasks", "2 open")));
        title.Subtitle = "";
        Assert.That(title.Subtitle, Is.Empty);
    }

    [Test]
    public void TestToolbarView()
    {
        using var top = new HeaderBar();
        using var bottom = new Label("x");
        using var content = new Label("y");
        using var view = new ToolbarView
        {
            Content = content,
            TopBarStyle = ToolbarStyle.Raised,
            RevealBottomBars = false,
        };
        view.AddTopBar(top);
        view.AddBottomBar(bottom);
        Assert.That(view.Content, Is.SameAs(content));
        Assert.That(view.TopBarStyle, Is.EqualTo(ToolbarStyle.Raised));
        Assert.That(view.RevealBottomBars, Is.False);
        Assert.That(top.IsAncestor(view), Is.True);
        view.Remove(top);
        Assert.That(top.Parent, Is.Null);
    }

    [Test]
    public void TestClamp()
    {
        using var child = new Label("x");
        using var clamp = new Clamp
        {
            Child = child,
            MaximumSize = 500,
            TighteningThreshold = 300,
            Unit = LengthUnit.Px,
            Orientation = Orientation.Vertical,
        };
        Assert.That(clamp.Child, Is.SameAs(child));
        Assert.That((clamp.MaximumSize, clamp.TighteningThreshold), Is.EqualTo((500, 300)));
        Assert.That(clamp.Unit, Is.EqualTo(LengthUnit.Px));
        Assert.That(clamp.Orientation, Is.EqualTo(Orientation.Vertical));
    }

    [Test]
    public void TestStatusPage()
    {
        using var child = new Button();
        using var page = new StatusPage
        {
            Title = "No tasks",
            Description = "Add one above",
            IconName = "object-select-symbolic",
            Child = child,
        };
        Assert.That(page.Title, Is.EqualTo("No tasks"));
        Assert.That(page.Description, Is.EqualTo("Add one above"));
        Assert.That(page.IconName, Is.EqualTo("object-select-symbolic"));
        Assert.That(page.Child, Is.SameAs(child));
        Assert.That(page.Paintable, Is.Null);
    }

    [Test]
    public void TestPreferencesGroup()
    {
        using var suffix = new Button();
        using var row = new PreferencesRow
        {
            Title = "_a",
            UseUnderline = true,
            UseMarkup = false,
        };
        using var group = new PreferencesGroup
        {
            Title = "Today",
            Description = "due",
            HeaderSuffix = suffix,
            SeparateRows = true,
        };
        group.Add(row);
        Assert.That((group.Title, group.Description), Is.EqualTo(("Today", "due")));
        Assert.That(group.HeaderSuffix, Is.SameAs(suffix));
        Assert.That(group.SeparateRows, Is.True);
        Assert.That(group.GetRow(0), Is.SameAs(row));
        Assert.That(group.GetRow(1), Is.Null);
        Assert.That((row.Title, row.UseUnderline, row.UseMarkup), Is.EqualTo(("_a", true, false)));
        group.Remove(row);
        Assert.That(group.GetRow(0), Is.Null);
    }

    [Test]
    public void TestActionRow()
    {
        using var check = new CheckButton();
        using var delete = new Button();
        using var row = new ActionRow
        {
            Title = "Buy milk",
            Subtitle = "2 l",
            SubtitleLines = 1,
            ActivatableWidget = check,
        };
        row.AddPrefix(check);
        row.AddSuffix(delete);
        Assert.That((row.Title, row.Subtitle), Is.EqualTo(("Buy milk", "2 l")));
        Assert.That(row.SubtitleLines, Is.EqualTo(1));
        Assert.That(row.ActivatableWidget, Is.SameAs(check));

        // (which activates its widget too)
        row.Activate();
        Assert.That(check.Active, Is.True);

        row.Remove(delete);
        Assert.That(delete.Parent, Is.Null);
    }

    // its own activate, not the one of its parent, GtkListBoxRow, which
    // DoActivate() of ActionRow hides
    [Test]
    public void TestActionRowVirtualMethod()
    {
        using var row = new CountingRow();
        row.Activate();
        Assert.That(row.Count, Is.EqualTo(1));
        ((ListBoxRow)row).Activate();
        Assert.That(row.Count, Is.EqualTo(1));
    }

    [GType]
    sealed partial class CountingRow : ActionRow
    {
        public int Count { get; private set; }

        protected override void DoActivate()
        {
            base.DoActivate();
            Count++;
        }
    }

    [Test]
    public void TestEntryRow()
    {
        using var suffix = new Button();
        using var row = new EntryRow
        {
            Title = "New task",
            MaxLength = 20,
            ShowApplyButton = true,
            InputPurpose = InputPurpose.FreeForm,
        };
        row.AddSuffix(suffix);
        Assert.That((row.Title, row.MaxLength), Is.EqualTo(("New task", 20)));
        Assert.That(row.ShowApplyButton, Is.True);

        var changes = 0;
        var activated = 0;
        row.ChangedSignal += _ => changes++;
        row.EntryActivatedSignal += x =>
        {
            Assert.That(x, Is.SameAs(row));
            Assert.That(x.Text, Is.EqualTo("Buy milk"));
            activated++;
        };
        row.Text = "Buy milk";
        Assert.That(changes, Is.GreaterThan(0));
        Assert.That(row.TextLength, Is.EqualTo(8));
        Assert.That(activated, Is.Zero);

        // (as with Enter; not with an apply button that shows)
        row.ShowApplyButton = false;
        var text = (Text)row.Delegate!;
        Signal.Emit(text, Signal.Lookup<Text>("activate"));
        Assert.That(activated, Is.EqualTo(1));
    }

    [Test]
    public void TestToggleGroup()
    {
        using var all = new Toggle { Name = "all", Label = "All" };
        using var open = new Toggle
        {
            Name = "open",
            IconName = "a",
            Tooltip = "Open tasks",
        };
        using var group = new ToggleGroup { Homogeneous = true };
        group.Add(all);
        group.Add(open);
        Assert.That((all.Name, all.Label), Is.EqualTo(("all", "All")));
        Assert.That((open.IconName, open.Tooltip), Is.EqualTo(("a", "Open tasks")));
        Assert.That(open.Index, Is.EqualTo(1));
        Assert.That(group.Homogeneous, Is.True);
        Assert.That(group.NToggles, Is.EqualTo(2));
        Assert.That(group.GetToggle(1), Is.SameAs(open));
        Assert.That(group.GetToggleByName("all"), Is.SameAs(all));
        Assert.That(group.GetToggleByName("x"), Is.Null);
        Assert.That(((IListModel)group.Toggles).NItems, Is.EqualTo(2));
        Assert.That(group.ActiveName, Is.EqualTo("all"));

        // (it has no signal of its own, only the one of its properties)
        var names = new System.Collections.Generic.List<string>();
        group.NotifySignal += (_, pspec) =>
        {
            if (pspec.Name == "active-name")
            {
                names.Add(group.ActiveName!);
            }
        };
        group.ActiveName = "open";
        group.Active = 0;
        Assert.That(names, Is.EqualTo(new[] { "open", "all" }));

        group.Remove(open);
        Assert.That(group.NToggles, Is.EqualTo(1));
        group.RemoveAll();
        Assert.That(group.NToggles, Is.Zero);
    }

    [Test]
    public void TestToast()
    {
        using var child = new Label("x");
        using var overlay = new ToastOverlay { Child = child };
        Assert.That(overlay.Child, Is.SameAs(child));

        using var toast = new Toast("Task deleted")
        {
            ButtonLabel = "Undo",
            ActionName = "win.undo",
            Timeout = 0,
            Priority = ToastPriority.High,
        };
        Assert.That((toast.Title, toast.ButtonLabel), Is.EqualTo(("Task deleted", "Undo")));
        Assert.That(toast.ActionName, Is.EqualTo("win.undo"));
        Assert.That((toast.Timeout, toast.Priority), Is.EqualTo((0u, ToastPriority.High)));

        var dismissed = 0;
        toast.DismissedSignal += x =>
        {
            Assert.That(x, Is.SameAs(toast));
            dismissed++;
        };
        overlay.AddToast(toast);
        // (the overlay took a reference of its own, so it can be used later)
        Assert.That(dismissed, Is.Zero);
        toast.Dismiss();
        Assert.That(dismissed, Is.EqualTo(1));

        using var other = new Toast("x");
        overlay.AddToast(other);
        overlay.DismissAll();
    }

    [Test]
    public void TestStyleManager()
    {
        var manager = StyleManager.Default;
        // (not the one of a display)
        Assert.That(manager.Display, Is.Null);
        var display = GISharp.Lib.Gdk.Display.Default!;
        Assert.That(StyleManager.GetForDisplay(display).Display, Is.SameAs(display));
        Assert.That(manager.ColorScheme, Is.EqualTo(ColorScheme.Default));
        try
        {
            manager.ColorScheme = ColorScheme.ForceDark;
            Assert.That(manager.Dark, Is.True);
        }
        finally
        {
            manager.ColorScheme = ColorScheme.Default;
        }
        Assert.That(System.Enum.IsDefined(manager.AccentColor), Is.True);
        Assert.That(manager.AccentColorRgba.Alpha, Is.EqualTo(1));
        Assert.That(manager.DocumentFontName, Is.Not.Empty);
    }
}
