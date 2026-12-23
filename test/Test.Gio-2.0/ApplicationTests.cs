// SPDX-License-Identifier: MIT

using System;
using System.Linq;
using GISharp.Lib.Gio;
using GISharp.Lib.GObject;
using GISharp.Runtime;
using NUnit.Framework;
using Object = GISharp.Lib.GObject.Object;
using Transfer = GISharp.Runtime.Transfer;

namespace GISharp.Test.Gio
{
    public partial class ApplicationTests
    {
        [Test]
        public void TestMergedPropertyWithOtherName()
        {
            // "closed" is the GObject property of the getter of IsClosed
            var property = typeof(IOStream).GetProperty(nameof(IOStream.IsClosed))!;
            Assert.That(
                property.GetCustomAttributes(typeof(GPropertyAttribute), false),
                Has.One.Property(nameof(GPropertyAttribute.Name)).EqualTo("closed")
            );
            Assert.That(typeof(IOStream).GetProperty("IsClosed_"), Is.Null);
        }

        // an override of DoShutdown() (or DoStartup()) that doesn't call the
        // base method, as GI1107 says it must: GLib checks it, with a
        // critical
        [GType]
        sealed partial class NoChainUpApplication : Application
        {
#pragma warning disable GI1107
            protected override void DoShutdown() { }
#pragma warning restore GI1107
        }

        [Test]
        public void TestNoChainUpOfShutdown()
        {
            using var app = new NoChainUpApplication { Flags = ApplicationFlags.NonUnique };
            app.ActivateSignal += a => a.Quit();
            Setup.ExpectLog("failed to chain up on ::shutdown", () => app.Run());
        }

        [Test]
        public void TestSetPropertyOfIntegerAndFlags()
        {
            // (an int literal for a guint, and a uint-based flags enum)
            using var app = new Application((string?)null, ApplicationFlags.DefaultFlags);
            app.SetProperty("inactivity-timeout", 5);
            Assert.That(app.InactivityTimeout, Is.EqualTo(5u));
            Assert.That(app.GetProperty<int>("inactivity-timeout"), Is.EqualTo(5));
            app.SetProperty("flags", ApplicationFlags.NonUnique);
            Assert.That(app.Flags, Is.EqualTo(ApplicationFlags.NonUnique));
            Assert.That(() => app.SetProperty("inactivity-timeout", -1), Throws.ArgumentException);
        }

        [Test]
        public void TestRun()
        {
            // (the arguments of Main(), without the name of the program)
            using var app = new Application((string?)null, ApplicationFlags.DefaultFlags);
            var activated = false;
            app.ActivateSignal += a =>
            {
                activated = true;
                a.Quit();
            };
            Assert.That(app.Run(), Is.Zero);
            Assert.That(activated, Is.True);
            // (an unknown option is an error, which g_application_run() prints)
            using var app2 = new Application((string?)null, ApplicationFlags.DefaultFlags);
            Assert.That(app2.Run("--not-an-option"), Is.Not.Zero);
        }

        [Test]
        public void TestRunArguments()
        {
            // (the name of the program, without .dll, then the arguments)
            using var app = new Application((string?)null, ApplicationFlags.HandlesCommandLine);
            string[]? arguments = null;
            app.CommandLineSignal += (_, commandLine) =>
            {
                using var args = commandLine.Arguments;
                arguments = args.Select(x => x.ToString()).ToArray();
                return 0;
            };
            Assert.That(app.Run("a", "b c"), Is.Zero);
            Assert.That(arguments, Has.Length.EqualTo(3));
            Assert.That(arguments![0], Does.Not.EndWith(".dll").And.Not.Empty);
            Assert.That(arguments[1..], Is.EqualTo(new[] { "a", "b c" }));
        }

        [Test]
        public void TestApplicationId()
        {
            // one property for the GObject property and its C accessors
            using var app = new Application("org.gisharp.Test1", ApplicationFlags.DefaultFlags);
            Assert.That(app.ApplicationId, Is.EqualTo("org.gisharp.Test1"));

            var names = new System.Collections.Generic.List<string?>();
            ((System.ComponentModel.INotifyPropertyChanged)app).PropertyChanged += (_, e) =>
                names.Add(e.PropertyName);
            app.ApplicationId = "org.gisharp.Test2";
            Assert.That(app.ApplicationId, Is.EqualTo("org.gisharp.Test2"));
            Assert.That(app.GetProperty("application-id"), Is.EqualTo("org.gisharp.Test2"));
            Assert.That(names, Is.EqualTo(new[] { nameof(Application.ApplicationId) }));
        }

        [Test]
        public void TestSubclass()
        {
            // GApplication implements GActionMap; the subclass uses its
            // implementation
            using var app = TestApplication.New();
            using var action = new SimpleAction("test", null);
            app.AddAction(action);
            Assert.That(app.LookupAction("test"), Is.SameAs(action));
        }

        // guards that a subclass can still implement an inherited interface
        // again (which adds it again)
        [Test]
        public void TestSubclassReimplementsInterface()
        {
            // the subclass's implementation replaces GApplication's
            using var app = TestReimplementingApplication.New();
            Assert.That(app.LookupAction("test"), Is.Null);
            Assert.That(app.LookupCount, Is.EqualTo(1));
        }

        [Test]
        public void TestManagedSubclassReimplementsInterface()
        {
            using var map = TestReimplementingActionMap.New();
            map.LookupAction("test");
            Assert.That(map.Which, Is.EqualTo(2));
        }

        // guards that a subclass that doesn't implement the interface again
        // still uses its parent's implementation
        [Test]
        public void TestManagedSubclassInheritsInterface()
        {
            using var map = TestInheritingActionMap.New();
            map.LookupAction("test");
            Assert.That(map.Which, Is.EqualTo(1));
        }

        [GType]
        sealed partial class TestReimplementingApplication : Application, IActionMapImplementation
        {
            public static TestReimplementingApplication New()
            {
                return CreateInstance<TestReimplementingApplication>();
            }

            public int LookupCount { get; private set; }

            void IActionMapImplementation.DoAddAction(IAction action) { }

            IAction? IActionMapImplementation.DoLookupAction(string actionName)
            {
                LookupCount++;
                return null;
            }

            void IActionMapImplementation.DoRemoveAction(string actionName) { }
        }

        [GType]
        partial class TestBaseActionMap : Object, IActionMapImplementation
        {
            public int Which { get; protected set; }

            void IActionMapImplementation.DoAddAction(IAction action) { }

            IAction? IActionMapImplementation.DoLookupAction(string actionName)
            {
                Which = 1;
                return null;
            }

            void IActionMapImplementation.DoRemoveAction(string actionName) { }
        }

        [GType]
        sealed partial class TestReimplementingActionMap
            : TestBaseActionMap,
                IActionMapImplementation
        {
            public static TestReimplementingActionMap New()
            {
                return CreateInstance<TestReimplementingActionMap>();
            }

            void IActionMapImplementation.DoAddAction(IAction action) { }

            IAction? IActionMapImplementation.DoLookupAction(string actionName)
            {
                Which = 2;
                return null;
            }

            void IActionMapImplementation.DoRemoveAction(string actionName) { }
        }

        [GType]
        sealed partial class TestInheritingActionMap : TestBaseActionMap
        {
            public static TestInheritingActionMap New()
            {
                return CreateInstance<TestInheritingActionMap>();
            }
        }

        [GType]
        sealed partial class TestApplication : Application
        {
            public static TestApplication New()
            {
                return CreateInstance<TestApplication>();
            }
        }
    }
}
