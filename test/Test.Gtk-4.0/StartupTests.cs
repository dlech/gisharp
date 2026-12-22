// SPDX-License-Identifier: MIT

using GISharp.Lib.Gio;
using GISharp.Runtime;
using NUnit.Framework;
using Application = GISharp.Lib.Gtk.Application;
using ApplicationWindow = GISharp.Lib.Gtk.ApplicationWindow;

namespace GISharp.Test.Gtk
{
    // an override of Application.DoStartup() that calls the base method
    // runs GtkApplication's startup (which initializes GTK, then adds the
    // application's actions to its windows as "app."), not only
    // GApplication's: as three agents wrote it, which segfaulted when the
    // base method skipped GTK's
    public partial class StartupTests
    {
        [SetUp]
        public void SetUp() => GtkDisplay.InitOrIgnore();

        [GType]
        sealed partial class StartupApp : Application
        {
            public int Started;

            protected override void DoStartup()
            {
                base.DoStartup();
                Started++;
            }
        }

        [Test]
        public void TestBaseOfStartup()
        {
            using var app = new StartupApp { Flags = ApplicationFlags.NonUnique };
            app.Register();
            Assert.That(app.Started, Is.EqualTo(1));

            var activated = 0;
            using var action = new SimpleAction("x", null);
            action.ActivateSignal += (_, _) => activated++;
            app.AddAction(action);
            using var window = new ApplicationWindow(app);
            Assert.That(window.ActivateAction("app.x", null), Is.True);
            Assert.That(activated, Is.EqualTo(1));
            window.Destroy();
        }
    }
}
