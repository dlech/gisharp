// SPDX-License-Identifier: MIT

using GISharp.Lib.Adw;
using GISharp.Lib.Gio;
using GISharp.Lib.GObject;
using GISharp.Lib.Gtk;
using GISharp.Runtime;
using NUnit.Framework;
using Application = GISharp.Lib.Adw.Application;
using ApplicationWindow = GISharp.Lib.Adw.ApplicationWindow;
using HeaderBar = GISharp.Lib.Adw.HeaderBar;
using Timeout = GISharp.Lib.GLib.Timeout;

namespace GISharp.Test.Adw;

// an application and a window, both defined in C#
public partial class ApplicationTests
{
    [SetUp]
    public void SetUp() => AdwDisplay.InitOrIgnore();

    [GType]
    sealed partial class TaskWindow : ApplicationWindow
    {
        public ToastOverlay Toasts { get; } = new() { Child = new Clamp { Child = CreateGroup() } };

        static PreferencesGroup CreateGroup()
        {
            var filter = new ToggleGroup();
            filter.Add(new Toggle { Label = "All" });
            filter.Add(new Toggle { Label = "Open" });
            var group = new PreferencesGroup { Title = "Today", HeaderSuffix = filter };
            group.Add(new EntryRow { Title = "New task" });
            group.Add(new ActionRow { Title = "Buy milk" });
            return group;
        }

        [GProperty("open-count")]
        public partial int OpenCount { get; set; }

        public TaskWindow(Application app)
            : this(new ConstructProperties { Application = app, Title = "Tasks" })
        {
            var view = new ToolbarView { Content = Toasts };
            view.AddTopBar(new HeaderBar());
            Content = view;
        }
    }

    [GType]
    sealed partial class TaskApplication : Application
    {
        public TaskWindow? Window { get; private set; }

        protected override void DoActivate()
        {
            base.DoActivate();
            Window = new TaskWindow(this) { OpenCount = 3 };
            Window.Present();
            Window.Toasts.AddToast(new Toast("Hello"));
            // (after it was laid out and drawn; the application ends with
            // its last window)
            Timeout.Add(200, () =>
            {
                Window.Close();
                return false;
            });
        }
    }

    [Test]
    public void TestRun()
    {
        using var app = new TaskApplication { Flags = ApplicationFlags.NonUnique };
        Assert.That(app.Run(), Is.Zero);
        Assert.That(app.StyleManager, Is.SameAs(StyleManager.Default));
        var window = app.Window!;
        Assert.That(window.GetGType(), Is.EqualTo(typeof(TaskWindow).ToGType()));
        Assert.That(window.Title, Is.EqualTo("Tasks"));
        Assert.That(window.OpenCount, Is.EqualTo(3));
        window.Dispose();
    }

    [Test]
    public void TestWindow()
    {
        using var app = new Application("org.gisharp.Test", ApplicationFlags.NonUnique);
        Assert.That(app.ApplicationId, Is.EqualTo("org.gisharp.Test"));
        app.Register(null);
        using var content = new Label("x");
        using var window = new ApplicationWindow(app) { Content = content };
        Assert.That(window.Content, Is.SameAs(content));
        Assert.That(window.Application, Is.SameAs(app));
        Assert.That(window.AdaptivePreview, Is.False);
        Assert.That(window.Dialogs.NItems, Is.Zero);
        window.Destroy();
    }
}
