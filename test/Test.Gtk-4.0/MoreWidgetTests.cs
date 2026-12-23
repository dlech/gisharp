// SPDX-License-Identifier: MIT

using System;
using System.Linq;
using GISharp.Lib.Gdk;
using GISharp.Lib.Gio;
using GISharp.Lib.GLib;
using GISharp.Lib.GObject;
using GISharp.Lib.Gtk;
using GISharp.Lib.Pango;
using NUnit.Framework;

namespace GISharp.Test.Gtk
{
    public class MoreWidgetTests
    {
        [SetUp]
        public void SetUp() => GtkDisplay.InitOrIgnore();

        static void AssertCancelled(Func<Cancellable, System.Threading.Tasks.Task> start)
        {
            var cancellable = new Cancellable();
            var task = start(cancellable);
            cancellable.Cancel();
            var end = System.DateTime.UtcNow.AddSeconds(20);
            while (!task.IsCompleted)
            {
                Assert.That(System.DateTime.UtcNow, Is.LessThan(end), "no answer");
                MainContext.Default.Iteration(false);
            }
            Assert.That(task.IsCompletedSuccessfully, Is.False);
            var ex = Assert.Throws<Error.Exception>(() => task.GetAwaiter().GetResult())!;
            Assert.That(ex.Matches(DialogError.Cancelled), Is.True, ex.Message);
        }

        [Test]
        public void TestLayoutWidgets()
        {
            var start = new Label("a");
            var center = new Label("b");
            var box = new CenterBox { StartWidget = start, CenterWidget = center };
            Assert.That(box.StartWidget, Is.SameAs(start));
            Assert.That(box.CenterWidget, Is.SameAs(center));
            Assert.That(box.EndWidget, Is.Null);
            box.Orientation = Orientation.Vertical;
            Assert.That(box.Orientation, Is.EqualTo(Orientation.Vertical));

            var child = new Label("c");
            var frame = new AspectFrame(0.5f, 0.5f, 2, false) { Child = child };
            Assert.That(frame.Child, Is.SameAs(child));
            Assert.That(frame.Ratio, Is.EqualTo(2));

            var handle = new WindowHandle { Child = new Label("d") };
            Assert.That(handle.Child, Is.InstanceOf<Label>());
            var controls = new WindowControls(PackType.End) { DecorationLayout = "menu:close" };
            Assert.That(controls.Side, Is.EqualTo(PackType.End));
            Assert.That(controls.DecorationLayout, Is.EqualTo("menu:close"));

            var viewport = new Viewport(null, null)
            {
                Child = new Label("e"),
                ScrollToFocus = false,
            };
            Assert.That(viewport.ScrollToFocus, Is.False);
            Assert.That(viewport.Hadjustment, Is.Not.Null);

            var adjustment = new Adjustment(1, 0, 10, 1, 2, 3);
            var scrollbar = new Scrollbar(Orientation.Vertical, adjustment);
            Assert.That(scrollbar.Adjustment, Is.SameAs(adjustment));
        }

        [Test]
        public void TestTextWidgets()
        {
            var buffer = new EntryBuffer("ü€");
            Assert.That(buffer.Text, Is.EqualTo("ü€"));
            Assert.That((buffer.Length, buffer.Bytes), Is.EqualTo((2, 5)));
            Assert.That(new EntryBuffer().Text, Is.Empty);
            var inserted = "";
            buffer.InsertedTextSignal += (_, position, chars, _) => inserted += position + chars;
            Assert.That(buffer.InsertText(2, "xy"), Is.EqualTo(2));
            Assert.That(inserted, Is.EqualTo("2xy"));
            Assert.That(buffer.DeleteText(0, 1), Is.EqualTo(1));
            Assert.That(buffer.Text, Is.EqualTo("€xy"));
            // (2 characters of 3 UTF-16 code units, and one that is too many)
            Assert.That(buffer.InsertText(100, "\U0001F600z"), Is.EqualTo(2));
            Assert.That(buffer.Text, Is.EqualTo("€xy\U0001F600z"));
            buffer.MaxLength = 6;
            Assert.That(buffer.InsertText(0, "abc"), Is.EqualTo(1));
            Assert.That(buffer.Text, Is.EqualTo("a€xy\U0001F600z"));
            Assert.That(() => buffer.InsertText(0, null!), Throws.ArgumentNullException);
            buffer.MaxLength = 0;
            buffer.Text = "new";

            var entry = new Entry(buffer);
            Assert.That(entry.Buffer, Is.SameAs(buffer));
            Assert.That(entry.Text, Is.EqualTo("new"));

            var text = new Text { Buffer = buffer, PlaceholderText = "p" };
            Assert.That(((IEditable)text).Text, Is.EqualTo("new"));
            ((IEditable)text).Text = "b";
            Assert.That(entry.Text, Is.EqualTo("b"));
            Assert.That(text.PlaceholderText, Is.EqualTo("p"));

            var label = new EditableLabel("a");
            label.StartEditing();
            Assert.That(label.Editing, Is.True);
            label.Text = "b";
            label.StopEditing(true);
            Assert.That((label.Editing, label.Text), Is.EqualTo((false, "b")));
        }

        [Test]
        public void TestColorDialog()
        {
            var dialog = new ColorDialog
            {
                Title = "Color",
                WithAlpha = false,
                Modal = false,
            };
            Assert.That((dialog.Title, dialog.WithAlpha), Is.EqualTo(("Color", false)));
            var button = new ColorDialogButton(dialog);
            Assert.That(button.Dialog, Is.SameAs(dialog));
            var red = new Rgba(1, 0, 0, 1);
            Assert.That((red.Red, red.Green, red.Blue, red.Alpha), Is.EqualTo((1f, 0f, 0f, 1f)));
            button.Rgba = red;
            Assert.That(button.Rgba, Is.EqualTo(red));
            button.Dialog = null;
            Assert.That(button.Dialog, Is.Null);
            AssertCancelled(x => dialog.ChooseRgbaAsync(null, red, x));
        }

        [Test]
        public void TestFontDialog()
        {
            using var font = FontDescription.FromString("Sans Bold 12");
            Assert.That(font.Family, Is.EqualTo("Sans"));
            Assert.That(font.Weight, Is.EqualTo(Weight.Bold));
            Assert.That(font.Size, Is.EqualTo(12 * FontDescription.Scale));
            font.Family = "Serif";
            font.Style = Style.Italic;
            Assert.That(font.ToString(), Is.EqualTo("Serif Bold Italic 12"));

            var dialog = new FontDialog { Title = "Font" };
            var button = new FontDialogButton(dialog) { FontDesc = font, Level = FontLevel.Family };
            Assert.That(button.FontDesc, Is.EqualTo(font));
            Assert.That(button.Level, Is.EqualTo(FontLevel.Family));
            button.Dialog = null;
            Assert.That(button.Dialog, Is.Null);
            AssertCancelled(x => dialog.ChooseFontAsync(null, font, x));
            AssertCancelled(x => dialog.ChooseFontAsync(null, null, x));
        }

        [Test]
        public void TestLaunchers()
        {
            // (without launching anything)
            var file = IFile.NewForPath("/nonexistent/a");
            var launcher = new FileLauncher(file) { AlwaysAsk = true, Writable = true };
            Assert.That(launcher.File!.Path?.ToString(), Is.EqualTo("/nonexistent/a"));
            Assert.That((launcher.AlwaysAsk, launcher.Writable), Is.EqualTo((true, true)));
            var uri = new UriLauncher("https://example.com/");
            Assert.That(uri.Uri, Is.EqualTo("https://example.com/"));
            uri.Uri = null;
            Assert.That(uri.Uri, Is.Null);
        }

        [Test]
        public void TestRecentManager()
        {
            var path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                $"gisharp-recent-{Guid.NewGuid():N}.xbel"
            );
            try
            {
                // (not the user's list)
                System.IO.File.WriteAllText(
                    path,
                    "<?xml version='1.0' encoding='UTF-8'?>"
                        + "<xbel version='1.0' xmlns:bookmark='http://www.freedesktop.org/standards/desktop-bookmarks'"
                        + " xmlns:mime='http://www.freedesktop.org/standards/shared-mime-info'>"
                        + item(
                            "file:///a",
                            "<bookmark:groups><bookmark:group>g</bookmark:group></bookmark:groups>"
                        )
                        + item("file:///b", "")
                        + "<bookmark href='file:///d' added='2026-01-02T00:00:00Z' modified='2026-01-02T00:00:00Z' visited='2026-01-02T00:00:00Z'>"
                        + "<info><metadata owner='http://freedesktop.org'><mime:mime-type type='text/plain'/></metadata></info></bookmark>"
                        + "</xbel>"
                );
                static string item(string uri, string groups) =>
                    $"<bookmark href='{uri}' added='2026-01-02T00:00:00Z' modified='2026-01-02T00:00:00Z' visited='2026-01-02T00:00:00Z'>"
                    + "<info><metadata owner='http://freedesktop.org'><mime:mime-type type='text/plain'/>"
                    + groups
                    + "<bookmark:applications><bookmark:application name='app' exec='app %u' modified='2026-01-02T00:00:00Z' count='1'/></bookmark:applications>"
                    + "</metadata></info></bookmark>";
                var manager = new RecentManager(new() { Filename = path });
                Assert.That(manager.Filename, Is.EqualTo(path));
                using (var items = manager.Items)
                {
                    Assert.That(
                        items.Select(x => x!.Uri).Order(StringComparer.Ordinal),
                        Is.EqualTo(new[] { "file:///a", "file:///b", "file:///d" })
                    );
                }
                Assert.That(manager.HasItem("file:///c"), Is.False);
                using var a = manager.LookupItem("file:///a")!;
                Assert.That(a.MimeType, Is.EqualTo("text/plain"));
                Assert.That(a.Applications!.ToStringArray(), Is.EqualTo(new[] { "app" }));
                Assert.That(a.Groups!.ToStringArray(), Is.EqualTo(new[] { "g" }));
                using var b = manager.LookupItem("file:///b")!;
                Assert.That(b.Groups, Is.Null);
                Assert.That(b.Description, Is.Null);
                Assert.That(a.LastApplication(), Is.EqualTo("app"));
                using var none = manager.LookupItem("file:///d")!;
                Assert.That(none.Applications, Is.Null);
                Assert.That(none.LastApplication(), Is.Null);
                Assert.That(
                    () => manager.LookupItem("file:///c"),
                    Throws.InstanceOf<Error.Exception>()
                );
            }
            finally
            {
                System.IO.File.Delete(path);
            }
        }
    }
}
