// SPDX-License-Identifier: MIT

using System;
using System.Runtime.CompilerServices;
using GISharp.Lib.Gio;
using GISharp.Lib.GLib;
using GISharp.Lib.GObject;
using GISharp.Lib.Gtk;
using GISharp.Runtime;
using NUnit.Framework;
using Action = System.Action;

namespace GISharp.Test.Gtk
{
    // what is collected although handlers of its children reference it
    [NonParallelizable]
    public partial class HandlerLifetimeTests
    {
        [SetUp]
        public void SetUp() => GtkDisplay.InitOrIgnore();

        static void RunMainContext()
        {
            while (MainContext.Default.Iteration(false)) { }
        }

        static bool IsCollected(WeakReference reference)
        {
            for (var i = 0; i < 10 && reference.IsAlive; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                RunMainContext();
            }
            return !reference.IsAlive;
        }

        // (as most windows are written)
        [GType]
        sealed partial class ButtonWindow : Window
        {
            readonly Button? button;

            public int Clicks { get; private set; }
            public int Destroyed { get; private set; }

            public ButtonWindow(bool hasField, bool isInTitlebar)
                : this()
            {
                var button = new Button("a");
                button.ClickedSignal += OnClicked;
                DestroySignal += OnDestroy;
                if (hasField)
                {
                    this.button = button;
                }
                if (isInTitlebar)
                {
                    var bar = new HeaderBar();
                    bar.PackStart(button);
                    Titlebar = bar;
                }
                else
                {
                    Child = button;
                }
            }

            void OnClicked(Button sender) => Clicks++;

            void OnDestroy(Widget sender) => Destroyed++;
        }

        public enum Way
        {
            Destroy,
            Close,
            CloseButton,
            DestroyUnshown,
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference OpenAndClose(Way way, bool hasField, bool isInTitlebar)
        {
            var window = new ButtonWindow(hasField, isInTitlebar);
            if (way != Way.DestroyUnshown)
            {
                window.Present();
                RunMainContext();
            }
            switch (way)
            {
                case Way.Close:
                    window.Close();
                    break;
                case Way.CloseButton:
                    Assert.That(window.ActivateAction("window.close", null), Is.True);
                    break;
                default:
                    window.Destroy();
                    break;
            }
            RunMainContext();
            Assert.That(window.Destroyed, Is.EqualTo(1));
            return new(window);
        }

        [Test]
        public void TestWindow(
            [Values] Way way,
            [Values] bool hasField,
            [Values] bool isInTitlebar
        ) => Assert.That(IsCollected(OpenAndClose(way, hasField, isInTitlebar)), Is.True);

        public enum Contents
        {
            ButtonInBox,
            ButtonInNestedBox,
            ButtonInListBox,
            ButtonInStack,
            ButtonInScrolledWindow,
            ButtonInNotebook,
            KeyController,
            KeyControllerOfWindow,
            ShortcutsOfWindow,
            DropDownNotify,
            Popover,
            PopoverOfMenuButton,
            CustomWidget,
        }

        // (a widget whose child's handler is its own method)
        [GType]
        sealed partial class Card : Box
        {
            readonly Button button = new("a");

            public event Action? Removed;

            protected override void DoConstructed()
            {
                base.DoConstructed();
                Append(button);
            }

            protected override void DoRoot()
            {
                base.DoRoot();
                button.ClickedSignal += OnClicked;
            }

            protected override void DoUnroot()
            {
                button.ClickedSignal -= OnClicked;
                base.DoUnroot();
            }

            void OnClicked(Button sender) => Removed?.Invoke();
        }

        [GType]
        sealed partial class ContentsWindow : Window
        {
            // (keeps the outermost widget, until it is destroyed)
            Widget? content;

            public int Count { get; private set; }

            Button CreateButton()
            {
                var button = new Button("a");
                button.ClickedSignal += _ => Count++;
                return button;
            }

            EventControllerKey CreateKeyController()
            {
                var controller = new EventControllerKey();
                controller.KeyReleasedSignal += (_, _, _, _) => Count++;
                return controller;
            }

            public void Fill(Contents contents, bool keepContent)
            {
                content = Create(contents);
                Child = content;
                if (!keepContent)
                {
                    DestroySignal += _ => content = null;
                }
            }

            Widget Create(Contents contents)
            {
                var box = new Box(Orientation.Vertical, 0);
                switch (contents)
                {
                    case Contents.ButtonInBox:
                        box.Append(CreateButton());
                        return box;
                    case Contents.ButtonInNestedBox:
                        var inner = new Box(Orientation.Vertical, 0);
                        inner.Append(CreateButton());
                        box.Append(inner);
                        return box;
                    case Contents.ButtonInListBox:
                        var list = new ListBox();
                        list.Append(CreateButton());
                        return list;
                    case Contents.ButtonInStack:
                        var stack = new Stack();
                        stack.AddNamed(CreateButton(), "a");
                        return stack;
                    case Contents.ButtonInScrolledWindow:
                        return new ScrolledWindow { Child = CreateButton() };
                    case Contents.ButtonInNotebook:
                        var notebook = new Notebook();
                        notebook.AppendPage(CreateButton(), new Label("a"));
                        return notebook;
                    case Contents.KeyController:
                        var entry = new Entry();
                        entry.AddController(CreateKeyController());
                        return entry;
                    case Contents.KeyControllerOfWindow:
                        AddController(CreateKeyController());
                        return box;
                    case Contents.ShortcutsOfWindow:
                        // (GTK has the function)
                        var shortcuts = new ShortcutController();
                        shortcuts.AddShortcut(
                            new Shortcut(
                                ShortcutTrigger.ParseString("Escape"),
                                new CallbackAction((_, _) => Count++ == 0)
                            )
                        );
                        AddController(shortcuts);
                        return box;
                    case Contents.DropDownNotify:
                        var dropDown = new DropDown(new StringList(["a", "b"]), null);
                        dropDown.NotifySignal += (_, _) => Count++;
                        box.Append(dropDown);
                        return box;
                    case Contents.Popover:
                        new Popover { Child = CreateButton() }.Parent = this;
                        return box;
                    case Contents.PopoverOfMenuButton:
                        return new MenuButton { Popover = new Popover { Child = CreateButton() } };
                    default:
                        var card = new Card();
                        card.Removed += () => Count++;
                        return card;
                }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference OpenAndDestroy(
            Contents contents,
            bool keepContent,
            bool show,
            bool dispose
        )
        {
            var window = new ContentsWindow();
            window.Fill(contents, keepContent);
            if (show)
            {
                window.Present();
                RunMainContext();
            }
            window.Destroy();
            if (dispose)
            {
                window.Dispose();
            }
            RunMainContext();
            return new(window);
        }

        [Test]
        public void TestContents(
            [Values] Contents contents,
            [Values] bool show,
            [Values] bool dispose
        ) => Assert.That(IsCollected(OpenAndDestroy(contents, false, show, dispose)), Is.True);

        [Test]
        public void TestContentsInField([Values] bool show)
        {
            // (a limit: the box could be used elsewhere. But the window itself is
            // released, also what it has of GTK, e.g. its controllers.)
            Assert.That(
                IsCollected(OpenAndDestroy(Contents.ButtonInBox, true, show, false)),
                Is.False
            );
            foreach (
                var contents in new[]
                {
                    Contents.KeyControllerOfWindow,
                    Contents.ShortcutsOfWindow,
                    Contents.Popover,
                }
            )
            {
                Assert.That(IsCollected(OpenAndDestroy(contents, true, show, false)), Is.True);
            }
        }

        [GType]
        sealed partial class ActionsWindow : ApplicationWindow
        {
            readonly Button button = new("a");

            public int Count { get; private set; }

            protected override void DoConstructed()
            {
                base.DoConstructed();
                Child = button;
                button.ClickedSignal += _ => Count++;
                var save = new SimpleAction("save", VariantType.String) { Enabled = false };
                save.ActivateSignal += (_, _) => Count++;
                this.AddAction(save);
                var wrap = new SimpleAction("wrap", null, new Variant(true));
                wrap.ChangeStateSignal += (_, _) => Count++;
                this.AddAction(wrap);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference DestroyWithActions(bool show)
        {
            var window = new ActionsWindow();
            if (show)
            {
                window.Present();
                RunMainContext();
            }
            window.Destroy();
            RunMainContext();
            Assert.That(window.Child, Is.Null);
            // (code that goes on after an await can still use them)
            var save = (SimpleAction)window.LookupAction("save")!;
            Assert.That(save.Enabled, Is.False);
            Assert.That(save.ParameterType, Is.EqualTo(VariantType.String));
            save.Enabled = true;
            Assert.That((bool)window.LookupAction("wrap")!.State!, Is.True);
            window.AddAction(new SimpleAction("other", null));
            Assert.That(window.HasAction("other"));
            // (GTK would crash, if it had disposed the window)
            window.ShowMenubar = false;
            window.ShowMenubar = true;
            Assert.That(window.Count, Is.Zero);
            return new(window);
        }

        [Test]
        public void TestActionsOfWindow([Values] bool show) =>
            Assert.That(IsCollected(DestroyWithActions(show)), Is.True);

        // (has a child of its own, as in GTK's documentation)
        [GType]
        sealed partial class DisposeWindow : ApplicationWindow
        {
            public static int Disposed;
            public int Count { get; private set; }

            protected override void DoConstructed()
            {
                base.DoConstructed();
                var button = new Button("a") { Parent = this };
                button.ClickedSignal += _ => Count++;
            }

            protected override void DoDispose()
            {
                Disposed++;
                FirstChild?.Unparent();
                base.DoDispose();
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference DestroyWithDispose()
        {
            var window = new DisposeWindow();
            window.Destroy();
            RunMainContext();
            Assert.That(DisposeWindow.Disposed, Is.EqualTo(1));
            return new(window);
        }

        [Test]
        public void TestApplicationWindowWithDispose()
        {
            DisposeWindow.Disposed = 0;
            Assert.That(IsCollected(DestroyWithDispose()), Is.True);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference DestroyWithMenubar(GISharp.Lib.Gtk.Application app, bool changeLater)
        {
            var window = new ActionsWindow { Application = app, ShowMenubar = true };
            var notified = 0;
            window.NotifySignal += (_, pspec) => notified += pspec.Name == "show-menubar" ? 1 : 0;
            window.Present();
            RunMainContext();
            window.Destroy();
            RunMainContext();
            Assert.That(notified, Is.Zero);
            if (changeLater)
            {
                window.ShowMenubar = false;
                window.ShowMenubar = true;
            }
            return new(window);
        }

        [Test]
        public void TestWindowWithMenubar([Values] bool changeLater)
        {
            // (GTK logs a critical if the menu bar loses its handlers first)
            using var app = new GISharp.Lib.Gtk.Application(null, ApplicationFlags.NonUnique);
            Exception? exception = null;
            var isCollected = false;
            app.ActivateSignal += _ =>
            {
                try
                {
                    var submenu = new Menu();
                    submenu.Append("Save", "win.wrap");
                    var menu = new Menu();
                    menu.AppendSubmenu("File", submenu);
                    app.Menubar = menu;
                    app.Hold();
                    isCollected = IsCollected(DestroyWithMenubar(app, changeLater));
                }
                catch (Exception ex)
                {
                    exception = ex;
                }
                app.Release();
            };
            app.Run([]);
            Assert.That(exception, Is.Null);
            Assert.That(isCollected);
        }

        [Test]
        public void TestRemoveHandlerOfClosedWindow([Values] bool isApplicationWindow)
        {
            var window = isApplicationWindow ? new ActionsWindow() : new Window();
            Window.CloseRequestSignalHandler close = _ => false;
            void OnNotify(GISharp.Lib.GObject.Object sender, GISharp.Lib.GObject.ParamSpec pspec)
            { }
            window.CloseRequestSignal += close;
            window.NotifySignal += OnNotify;
            window.Close();
            window.Destroy();
            RunMainContext();
            // (GLib has removed them)
            Assert.That(() => window.CloseRequestSignal -= close, Throws.Nothing);
            Assert.That(() => window.NotifySignal -= OnNotify, Throws.Nothing);
        }

        [GType]
        sealed partial class NumberButton : Button
        {
            public int Number { get; set; }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static Box DestroyAround(int[] clicks)
        {
            var box = new Box(Orientation.Vertical, 0);
            var button = new NumberButton { Number = 5 };
            button.ClickedSignal += _ => clicks[0]++;
            box.Append(button);
            box.Append(new Entry { Text = "b" });
            var window = new Window { Child = box };
            window.Destroy();
            RunMainContext();
            return box;
        }

        static void Collect()
        {
            for (var i = 0; i < 3; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                RunMainContext();
            }
        }

        [Test]
        public void TestContentsUsedInOtherWindow([Values] bool disposeBox)
        {
            // (they stay complete, with their C# objects and handlers)
            var clicks = new int[1];
            var box = DestroyAround(clicks);
            Collect();
            var button = (NumberButton)box.FirstChild!;
            Assert.That(button.Number, Is.EqualTo(5));
            Assert.That(((Entry)button.NextSibling!).Text, Is.EqualTo("b"));
            button = null;
            using var window = new Window { Child = box };
            if (disposeBox)
            {
                box.Dispose();
            }
            box = null;
            Collect();
            button = (NumberButton)window.Child!.FirstChild!;
            Assert.That(button.Number, Is.EqualTo(5));
            button.Emit(Signal.Lookup<Button>("clicked"));
            Assert.That(clicks[0], Is.EqualTo(1));
            window.Destroy();
        }

        // (has a reference to its objects)
        static Builder? builder;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void ShowOfBuilder()
        {
            builder = new Builder();
            builder.AddFromString("<interface><object class='GtkBox' id='box'/></interface>");
            var box = (Box)builder.GetObject("box")!;
            box.Append(new NumberButton { Number = 5 });
            var window = new Window { Child = box };
            window.Destroy();
            RunMainContext();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static Window ShowOfBuilderAgain() => new() { Child = (Box)builder!.GetObject("box")! };

        [Test]
        public void TestContentsOfBuilderUsedAgain()
        {
            ShowOfBuilder();
            Collect();
            var window = ShowOfBuilderAgain();
            Collect();
            Assert.That(((NumberButton)window.Child!.FirstChild!).Number, Is.EqualTo(5));
            window.Destroy();
            builder = null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static Window MoveWhileEmitting()
        {
            var one = new Box(Orientation.Vertical, 0);
            var two = new Box(Orientation.Vertical, 0);
            var box = new Box(Orientation.Vertical, 0);
            box.Append(one);
            box.Append(two);
            var button = new NumberButton { Number = 5 };
            one.Append(button);
            button.ClickedSignal += _ =>
            {
                one.Remove(button);
                two.Append(button);
                box.Remove(one);
            };
            var window = new Window { Child = box };
            window.Destroy();
            RunMainContext();
            var other = new Window { Child = box };
            // (the emission has a reference to the button)
            button.Emit(Signal.Lookup<Button>("clicked"));
            return other;
        }

        [Test]
        public void TestContentsMovedInOtherWindow()
        {
            var window = MoveWhileEmitting();
            Collect();
            var button = (NumberButton)window.Child!.FirstChild!.FirstChild!;
            Assert.That(button.Number, Is.EqualTo(5));
            window.Destroy();
        }

        [GType]
        sealed partial class Document : GISharp.Lib.GObject.Object
        {
            public TextBuffer Buffer { get; } = new(null);

            public int Changes { get; private set; }

            [GProperty]
            public partial int Number { get; set; }

            public void Connect() => Buffer.ChangedSignal += _ => Number = ++Changes;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static Window ShowDocumentTwice()
        {
            var document = new Document();
            document.Connect();
            var one = new Window { Child = new TextView { Buffer = document.Buffer } };
            var two = new Window { Child = new TextView { Buffer = document.Buffer } };
            one.Destroy();
            RunMainContext();
            return two;
        }

        [Test]
        public void TestBufferSharedWithOpenWindow()
        {
            var window = ShowDocumentTwice();
            Collect();
            Assert.That(() => ((TextView)window.Child!).Buffer.Text = "a", Throws.Nothing);
            window.Destroy();
        }

        [Test]
        public void TestPopoverMenuOfWindow()
        {
            var messages = new System.Collections.Generic.List<string>();
            var id = Log.SetHandler(
                "GLib-GObject",
                LogLevelFlags.Critical | LogLevelFlags.Warning,
                (_, _, message) => messages.Add(message ?? "")
            );
            try
            {
                var window = new Window();
                var popover = new PopoverMenu(null) { Parent = window };
                window.Destroy();
                RunMainContext();
                Assert.That(popover.Parent, Is.Null);
            }
            finally
            {
                Log.RemoveHandler("GLib-GObject", id);
            }
            Assert.That(messages, Is.Empty);
        }

        [Test]
        public void TestDestroyedWindowThenUsed()
        {
            // (the contents stay until the main loop runs again, and a widget
            // that is still referenced can be used after that)
            var entry = new Entry { Text = "a" };
            var window = new Window { Title = "b", Child = entry };
            window.Present();
            window.Destroy();
            Assert.That(window.Child, Is.SameAs(entry));
            RunMainContext();
            Assert.That(window.Child, Is.Null);
            Assert.That(entry.Text, Is.EqualTo("a"));
            Assert.That(entry.Parent, Is.Null);
            Assert.That(window.Title, Is.EqualTo("b"));
            window.Destroy();
            window.Dispose();
            // (can be used elsewhere)
            using var other = new Window { Child = entry };
            Assert.That(other.Child, Is.SameAs(entry));
            other.Destroy();
        }

        [Test]
        public void TestDisposedAfterDestroy()
        {
            var window = new Window { Child = new Label("a") };
            window.Destroy();
            window.Dispose();
            Assert.That(RunMainContext, Throws.Nothing);
        }

        [Test]
        public void TestOtherWindowsStay()
        {
            var windows = new Window[3];
            for (var i = 0; i < windows.Length; i++)
            {
                windows[i] = new() { Child = new Label($"{i}") };
            }
            windows[1].Destroy();
            RunMainContext();
            Assert.That(windows[0].Child, Is.Not.Null);
            Assert.That(windows[1].Child, Is.Null);
            Assert.That(windows[2].Child, Is.Not.Null);
            windows[0].Destroy();
            RunMainContext();
            Assert.That(windows[2].Child, Is.Not.Null);
            windows[2].Destroy();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static Window CreateWithDisposedButton(Action onClicked)
        {
            using var button = new Button("a");
            button.ClickedSignal += _ => onClicked();
            return new() { Child = button };
        }

        [Test]
        public void TestDisposedChildKeepsHandlers()
        {
            var clicks = 0;
            var window = CreateWithDisposedButton(() => clicks++);
            GC.Collect();
            GC.WaitForPendingFinalizers();
            RunMainContext();
            window.Child!.Emit(Signal.Lookup<Button>("clicked"));
            Assert.That(clicks, Is.EqualTo(1));
            window.Destroy();
        }

        [GType]
        sealed partial class ButtonRow : ListBoxRow
        {
            public Button Button { get; } = new();

            public int Clicks { get; private set; }

            public void OnClicked(Button sender) => Clicks++;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference RemoveRow(ListBox list, bool disconnect)
        {
            var row = new ButtonRow();
            row.Child = row.Button;
            row.Button.ClickedSignal += row.OnClicked;
            list.Append(row);
            list.Remove(row);
            if (disconnect)
            {
                row.Button.ClickedSignal -= row.OnClicked;
            }
            return new(row);
        }

        [Test]
        public void TestRemovedRow([Values] bool disconnect)
        {
            // (a row that is removed can be added again, so it keeps its child,
            // whose handler has to be removed)
            using var list = new ListBox();
            Assert.That(IsCollected(RemoveRow(list, disconnect)), Is.EqualTo(disconnect));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference CreateLabel(int[] destroyed, bool dispose)
        {
            var label = new Label("a");
            var other = new Label("b");
            label.DestroySignal += sender =>
            {
                destroyed[0]++;
                _ = other.Text;
            };
            if (dispose)
            {
                label.Dispose();
            }
            return new(label);
        }

        [Test]
        public void TestDestroyOfCollected([Values] bool dispose)
        {
            // (a handler isn't called for an object that was collected: what it
            // uses, here another label, may be finalized before)
            var destroyed = new int[1];
            var label = CreateLabel(destroyed, dispose);
            Assert.That(IsCollected(label), Is.True);
            RunMainContext();
            Assert.That(destroyed[0], Is.EqualTo(dispose ? 1 : 0));
        }
    }
}
