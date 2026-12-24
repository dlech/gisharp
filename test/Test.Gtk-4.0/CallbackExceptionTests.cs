// SPDX-License-Identifier: MIT

using System;
using System.Linq;
using System.Runtime.InteropServices;
using GISharp.Lib.Gio;
using GISharp.Lib.GLib;
using GISharp.Lib.Gtk;
using GISharp.Runtime;
using NUnit.Framework;
using Application = GISharp.Lib.Gtk.Application;

namespace GISharp.Test.Gtk
{
    public partial class CallbackExceptionTests
    {
        [SetUp]
        public void SetUp() => GtkDisplay.InitOrIgnore();

        [Test]
        public void TestSeveralCallbacksOfOneCall()
        {
            // (an exception of one isn't thrown by a member that the next uses)
            var strings = new System.Collections.Generic.List<string>();
            using var filter = new CustomFilter(item =>
            {
                var text = ((StringObject)item).String;
                strings.Add(text);
                throw new InvalidOperationException(text);
            });
            using var list = new StringList(["a", "b", "c"]);
            var ex = Assert.Throws<UnhandledException>(() => new FilterListModel(list, filter))!;
            Assert.That(strings, Is.EqualTo(new[] { "a", "b", "c" }));
            Assert.That(
                ((AggregateException)ex.InnerException!).InnerExceptions.Select(x => x.Message),
                Is.EqualTo(strings)
            );
        }

        [DllImport("gtk-4")]
        static extern int gtk_widget_activate(IntPtr widget);

        // (runs an application with a window of the content, and gives the
        // exceptions that the event got)
        static System.Collections.Generic.List<string> Run(
            bool isHandled,
            Func<Application, Widget> getContent,
            out Exception? thrown
        )
        {
            var reported = new System.Collections.Generic.List<string>();
            void OnUnhandledException(object? sender, MainLoopUnhandledExceptionEventArgs e)
            {
                reported.Add(e.Exception.Message);
                e.Handled = isHandled;
            }
            using var app = new Application(null, ApplicationFlags.NonUnique);
            var isTimeout = false;
            var isEnded = false;
            Timeout.AddSeconds(20, () =>
            {
                if (!isEnded)
                {
                    isTimeout = true;
                    app.Quit();
                }
                return false;
            });
            app.ActivateSignal += _ =>
                new ApplicationWindow(app) { Child = getContent(app) }.Present();
            MainLoop.UnhandledException += OnUnhandledException;
            thrown = null;
            try
            {
                app.Run();
            }
            catch (UnhandledException ex)
            {
                thrown = ex.InnerException;
            }
            finally
            {
                isEnded = true;
                MainLoop.UnhandledException -= OnUnhandledException;
            }
            Assert.That(isTimeout, Is.False);
            return reported;
        }

        [Test]
        public void TestClicks([Values] bool isHandled)
        {
            // (not by a member, which would throw the exception)
            var clicks = 0;
            var label = new Label("");
            var reported = Run(
                isHandled,
                app =>
                {
                    var button = new Button("click");
                    button.ClickedSignal += _ =>
                    {
                        clicks++;
                        if (clicks == 1)
                        {
                            throw new InvalidOperationException("click 1");
                        }
                        label.Text = $"{clicks}";
                        if (clicks == 3)
                        {
                            app.Quit();
                        }
                    };
                    var ticks = 0;
                    Timeout.Add(400, () =>
                    {
                        ticks++;
                        _ = gtk_widget_activate(button.UnsafeHandle);
                        return isHandled && ticks < 3;
                    });
                    var box = new Box(Orientation.Vertical, 0);
                    box.Append(button);
                    box.Append(label);
                    return box;
                },
                out var thrown
            );
            Assert.That(reported, Is.EqualTo(new[] { "click 1" }));
            Assert.That(clicks, Is.EqualTo(isHandled ? 3 : 1));
            Assert.That(label.Text, Is.EqualTo(isHandled ? "3" : ""));
            Assert.That(thrown?.Message, Is.EqualTo(isHandled ? null : "click 1"));
        }

        [Test]
        public void TestDrawFuncs([Values] bool isHandled)
        {
            // (two of one frame: the second uses the bindings after the first
            // threw)
            var width = 0;
            var reported = Run(
                isHandled,
                app =>
                {
                    var first = new DrawingArea { ContentWidth = 10, ContentHeight = 10 };
                    var second = new DrawingArea { ContentWidth = 12, ContentHeight = 10 };
                    var isFirstCall = true;
                    first.SetDrawFunc(
                        (_, _, _, _) =>
                        {
                            if (isFirstCall)
                            {
                                isFirstCall = false;
                                throw new InvalidOperationException("draw");
                            }
                        }
                    );
                    second.SetDrawFunc(
                        (_, _, _, _) =>
                        {
                            width = second.ContentWidth;
                            if (isHandled)
                            {
                                Idle.Add(() =>
                                {
                                    app.Quit();
                                    return false;
                                });
                            }
                        }
                    );
                    var box = new Box(Orientation.Horizontal, 0);
                    box.Append(first);
                    box.Append(second);
                    return box;
                },
                out var thrown
            );
            Assert.That(reported, Is.EqualTo(new[] { "draw" }));
            Assert.That(width, Is.EqualTo(12));
            Assert.That(thrown?.Message, Is.EqualTo(isHandled ? null : "draw"));
        }
    }
}
