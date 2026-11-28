// SPDX-License-Identifier: MIT

using System;
using GISharp.Lib.Gio;
using GISharp.Lib.GObject;
using GISharp.Runtime;
using NUnit.Framework;
using Object = GISharp.Lib.GObject.Object;
using Transfer = GISharp.Runtime.Transfer;

namespace GISharp.Test.Gio
{
    public class ApplicationTests
    {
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
        sealed class TestReimplementingApplication : Application, IActionMapImplementation
        {
            public static TestReimplementingApplication New()
            {
                return CreateInstance<TestReimplementingApplication>();
            }

            public TestReimplementingApplication(IntPtr handle, Transfer ownership)
                : base(handle, ownership) { }

            public int LookupCount { get; private set; }

            void IActionMapImplementation.DoAddAction(IAction action) { }

            IAction? IActionMapImplementation.DoLookupAction(UnownedUtf8 actionName)
            {
                LookupCount++;
                return null;
            }

            void IActionMapImplementation.DoRemoveAction(UnownedUtf8 actionName) { }
        }

        [GType]
        class TestBaseActionMap : Object, IActionMapImplementation
        {
            public TestBaseActionMap(IntPtr handle, Transfer ownership)
                : base(handle, ownership) { }

            public int Which { get; protected set; }

            void IActionMapImplementation.DoAddAction(IAction action) { }

            IAction? IActionMapImplementation.DoLookupAction(UnownedUtf8 actionName)
            {
                Which = 1;
                return null;
            }

            void IActionMapImplementation.DoRemoveAction(UnownedUtf8 actionName) { }
        }

        [GType]
        sealed class TestReimplementingActionMap : TestBaseActionMap, IActionMapImplementation
        {
            public static TestReimplementingActionMap New()
            {
                return CreateInstance<TestReimplementingActionMap>();
            }

            public TestReimplementingActionMap(IntPtr handle, Transfer ownership)
                : base(handle, ownership) { }

            void IActionMapImplementation.DoAddAction(IAction action) { }

            IAction? IActionMapImplementation.DoLookupAction(UnownedUtf8 actionName)
            {
                Which = 2;
                return null;
            }

            void IActionMapImplementation.DoRemoveAction(UnownedUtf8 actionName) { }
        }

        [GType]
        sealed class TestInheritingActionMap : TestBaseActionMap
        {
            public static TestInheritingActionMap New()
            {
                return CreateInstance<TestInheritingActionMap>();
            }

            public TestInheritingActionMap(IntPtr handle, Transfer ownership)
                : base(handle, ownership) { }
        }

        [GType]
        sealed class TestApplication : Application
        {
            public static TestApplication New()
            {
                return CreateInstance<TestApplication>();
            }

            public TestApplication(IntPtr handle, Transfer ownership)
                : base(handle, ownership) { }
        }
    }
}
