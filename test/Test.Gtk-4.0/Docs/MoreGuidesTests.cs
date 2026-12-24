// SPDX-License-Identifier: MIT

using System;
using System.IO;
using System.Linq;
using GISharp.Lib.Gdk;
using GISharp.Lib.Gio;
using GISharp.Lib.GLib;
using GISharp.Lib.GObject;
using GISharp.Lib.Gtk;
using NUnit.Framework;

namespace GISharp.Test.Gtk.Docs;

public class MoreGuidesTests
{
    [SetUp]
    public void SetUp() => GtkDisplay.InitOrIgnore();

    static T Wait<T>(System.Threading.Tasks.Task<T> task)
    {
        WaitFor(() => task.IsCompleted);
        return task.GetAwaiter().GetResult();
    }

    static void WaitFor(System.Func<bool> done)
    {
        var end = System.DateTime.UtcNow.AddSeconds(20);
        while (!done())
        {
            Assert.That(System.DateTime.UtcNow, Is.LessThan(end), "no answer");
            MainContext.Default.Iteration(false);
        }
    }

    [Test]
    public void TestActions()
    {
        using var window = new ActionsGuide.DocumentWindow();
        Assert.That(window.GetActionEnabled("save"), Is.False);
        window.MarkChanged();
        Assert.That(window.ActivateAction("win.save", null), Is.True);
        Assert.That(window.Status, Is.EqualTo("saved"));
        Assert.That(window.GetActionEnabled("save"), Is.False);
        window.ActivateAction("win.wrap", null);
        Assert.That(window.Status, Is.EqualTo("wrapped"));
        window.ActivateAction("win.wrap", null);
        Assert.That(window.Status, Is.EqualTo("not wrapped"));
        window.ActivateAction("win.zoom", new Variant(200));
        Assert.That(window.Status, Is.EqualTo("200 %"));
        window.Destroy();
    }

    [Test]
    public void TestShortcutsOfApplication()
    {
        using var app = new ActionsGuide.ActionsApplication
        {
            ApplicationId = "org.gisharp.test.ActionsGuide",
            Flags = ApplicationFlags.NonUnique,
        };
        app.Register();
        Assert.That(
            app.GetAccelsForAction("win.zoom(100)").ToStringArray(),
            Is.EqualTo(new[] { "<Control>0", "<Control>KP_0" })
        );
        Assert.That(app.HasAction("quit"), Is.True);
    }

    [Test]
    public void TestKeys()
    {
        var entry = new Entry { Text = "a" };
        ActionsGuide.Keys.ClearWithEscape(entry);
        var keys = Controllers(entry).OfType<EventControllerKey>().First();
        var pressed = Signal.Lookup<EventControllerKey>("key-pressed");
        bool press(uint key) => keys.Emit<bool>(pressed, default, key, 0u, default(ModifierType));
        Assert.That(press(Key.a), Is.False);
        Assert.That(entry.Text, Is.EqualTo("a"));
        Assert.That(press(Key.Escape), Is.True);
        Assert.That(entry.Text, Is.Empty);

        var label = new Image();
        var called = 0;
        ActionsGuide.Keys.AddShortcut(label, "<Control>k", () => called++);
        var controller = Controllers(label).OfType<ShortcutController>().Single();
        var shortcut = (Shortcut)controller.GetItem(0)!;
        Assert.That(shortcut.Action!.Activate(default, label, null), Is.True);
        Assert.That(called, Is.EqualTo(1));
    }

    static EventController[] Controllers(Widget widget)
    {
        var controllers = widget.ObserveControllers();
        return Enumerable
            .Range(0, (int)controllers.NItems)
            .Select(i => (EventController)controllers.GetItem((uint)i)!)
            .ToArray();
    }

    [Test]
    public void TestFiles()
    {
        var path = Path.GetTempFileName();
        try
        {
            var file = IFile.NewForPath(path);
            var write = DialogsGuide.Files.WriteAsync(file, "ä");
            WaitFor(() => write.IsCompleted);
            Assert.That(Wait(DialogsGuide.Files.ReadAsync(file)), Is.EqualTo("ä"));
            Assert.That(System.IO.File.ReadAllText(path), Is.EqualTo("ä"));
            Assert.That(Wait(ErrorsGuide.Settings.DeleteIfExistsAsync(file)), Is.True);
            Assert.That(Wait(ErrorsGuide.Settings.DeleteIfExistsAsync(file)), Is.False);
        }
        finally
        {
            System.IO.File.Delete(path);
        }
    }

#pragma warning disable CS0612, CS0618 // (the window of an AlertDialog is a GtkDialog)
    [Test]
    public void TestQuestion()
    {
        var parent = new Lib.Gtk.Window();
        foreach (var (response, expected) in new[] { (0, (bool?)null), (1, false), (2, true) })
        {
            var task = DialogsGuide.Questions.AskToSaveAsync(parent, "a");
            var windows = Lib.Gtk.Window.Toplevels;
            Enumerable
                .Range(0, (int)windows.NItems)
                .Select(i => windows.GetItem((uint)i))
                .OfType<Dialog>()
                .Single()
                .Response(response);
            Assert.That(Wait(task), Is.EqualTo(expected));
        }
        parent.Destroy();
    }
#pragma warning restore CS0612, CS0618

    [Test, Platform(Exclude = "MacOsX", Reason = "variable arguments")]
    public void TestAccessibleNames()
    {
        var row = AccessibilityGuide.TaskRow.Create("Water plants");
        AccessibleTests.AssertLabel(row.FirstChild!, "Done: Water plants");
        AccessibleTests.AssertLabel(row.LastChild!, "Delete Water plants");
    }

    [Test]
    public void TestStyles()
    {
        var display = Display.Default!;
        var provider = StylingGuide.Styles.Load(display);
        try
        {
            var hot = StylingGuide.Styles.CreateLabel(31);
            hot.GetColor(out var color);
            Assert.That(color.ToString(), Is.EqualTo("rgb(255,0,0)"));
            Assert.That(StylingGuide.Styles.CreateLabel(30).HasCssClass("hot"), Is.False);
        }
        finally
        {
            StyleContext.RemoveProviderForDisplay(display, provider);
        }
    }

    [Test]
    public void TestSettings()
    {
        var path = Path.GetTempFileName();
        try
        {
            Assert.That(ErrorsGuide.Settings.GetLanguage(path), Is.EqualTo("en"));
            System.IO.File.WriteAllText(path, "[General]\nColor=red\n");
            Assert.That(ErrorsGuide.Settings.GetLanguage(path), Is.EqualTo("en"));
            System.IO.File.WriteAllText(path, "[General]\nLanguage=de\n");
            Assert.That(ErrorsGuide.Settings.GetLanguage(path), Is.EqualTo("de"));
            // (another error goes on)
            System.IO.File.WriteAllText(path, "x");
            Assert.That(
                () => ErrorsGuide.Settings.GetLanguage(path),
                Throws.InstanceOf<Error.Exception>()
            );
        }
        finally
        {
            System.IO.File.Delete(path);
        }
        Assert.That(ErrorsGuide.Settings.GetLanguage(path), Is.EqualTo("en"));
    }
}
