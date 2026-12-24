// SPDX-License-Identifier: MIT

using System;
using System.Linq;
using System.Threading;
using GISharp.Lib.Gio;
using GISharp.Lib.GLib;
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

        [System.Runtime.InteropServices.DllImport("libc")]
        static extern int setenv(byte[] name, byte[] value, int overwrite);

        [System.Runtime.InteropServices.DllImport("libc")]
        static extern int unsetenv(byte[] name);

        [Test]
        [Platform("Linux")]
        public void TestRunWithEncodingOfFileNames()
        {
            // (an argument that isn't a file name can have other characters)
            Assume.That(Environment.GetEnvironmentVariable("G_FILENAME_ENCODING"), Is.Null);
            var variable = "G_FILENAME_ENCODING\0"u8.ToArray();
            Exception? exception = null;
            // (GLib reads the variable once in each thread)
            var thread = new Thread(() =>
            {
                try
                {
                    using var app = new Application(null, ApplicationFlags.NonUnique);
                    app.Run("--name=€");
                }
                catch (Exception ex)
                {
                    exception = ex;
                }
            });
            _ = setenv(variable, "ISO-8859-1\0"u8.ToArray(), 1);
            try
            {
                thread.Start();
                thread.Join();
            }
            finally
            {
                _ = unsetenv(variable);
            }
            Assert.That(exception, Is.Null);
        }

        [Test]
        public void TestRunAwait()
        {
            // (code after an await in a handler continues on the thread of
            // Run(), not on one of the thread pool)
            using var app = new Application((string?)null, ApplicationFlags.DefaultFlags);
            var thread = Environment.CurrentManagedThreadId;
            var resumed = -1;
            app.ActivateSignal += async a =>
            {
                a.Hold();
                await System.Threading.Tasks.Task.Delay(1);
                resumed = Environment.CurrentManagedThreadId;
                Idle.Add(() =>
                {
                    a.Release();
                    return false;
                });
            };
            var before = SynchronizationContext.Current;
            Assert.That(app.Run(), Is.Zero);
            Assert.That(resumed, Is.EqualTo(thread));
            Assert.That(SynchronizationContext.Current, Is.SameAs(before));
        }

        [Test]
        public void TestRunAwaitException()
        {
            // (an exception after an await in an async void handler is
            // kept, and comes out of Run() when the application stops, here
            // by the Release() of an idle callback that runs before the
            // exception is thrown again: the async method posts its throw to
            // the synchronization context as an idle source of the same
            // priority as Idle.Add()'s, which GLib runs after it, in the order
            // they were added)
            using var app = new Application((string?)null, ApplicationFlags.DefaultFlags);
            app.ActivateSignal += async a =>
            {
                a.Hold();
                await System.Threading.Tasks.Task.Delay(1);
                Idle.Add(() =>
                {
                    a.Release();
                    return false;
                });
                throw new InvalidOperationException("after await");
            };
            var before = SynchronizationContext.Current;
            var ex = Assert.Throws<UnhandledException>(() => app.Run());
            Assert.That(ex!.InnerException, Has.Message.EqualTo("after await"));
            Assert.That(SynchronizationContext.Current, Is.SameAs(before));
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

        [Test]
        public void TestExceptionStopsRun([Values] bool isHandled)
        {
            // (held, so that it would run on)
            var reported = new System.Collections.Generic.List<string>();
            void OnUnhandledException(object? sender, MainLoopUnhandledExceptionEventArgs e)
            {
                reported.Add(e.Exception.Message);
                e.Handled = isHandled;
            }
            using var app = new Application((string?)null, ApplicationFlags.NonUnique);
            var shutdowns = 0;
            var isLater = false;
            app.ActivateSignal += a =>
            {
                a.Hold();
                if (isHandled)
                {
                    GISharp.Lib.GLib.Timeout.Add(50, () =>
                    {
                        isLater = true;
                        a.Quit();
                        return false;
                    });
                }
                throw new InvalidOperationException("activate");
            };
            app.ShutdownSignal += _ => shutdowns++;
            MainLoop.UnhandledException += OnUnhandledException;
            try
            {
                if (isHandled)
                {
                    Assert.That(app.Run(), Is.Zero);
                }
                else
                {
                    var ex = Assert.Throws<UnhandledException>(() => app.Run())!;
                    Assert.That(ex.InnerException, Has.Message.EqualTo("activate"));
                }
            }
            finally
            {
                MainLoop.UnhandledException -= OnUnhandledException;
            }
            Assert.That(reported, Is.EqualTo(new[] { "activate" }));
            Assert.That(isLater, Is.EqualTo(isHandled));
            Assert.That(shutdowns, Is.EqualTo(1));
        }

        [Test]
        public void TestHandledWithoutLoop()
        {
            // (Run() ends at once, as nothing holds it)
            static void OnUnhandledException(
                object? sender,
                MainLoopUnhandledExceptionEventArgs e
            ) => e.Handled = true;
            using var app = new Application((string?)null, ApplicationFlags.NonUnique);
            app.ActivateSignal += _ => throw new InvalidOperationException("activate");
            MainLoop.UnhandledException += OnUnhandledException;
            try
            {
                Assert.That(app.Run(), Is.Zero);
            }
            finally
            {
                MainLoop.UnhandledException -= OnUnhandledException;
            }
        }

        [System.Runtime.InteropServices.DllImport("gio-2.0")]
        static extern void g_application_quit(IntPtr application);

        // runs an application that is held, and returns the exception of Run()
        static UnhandledException? RunHeld(Action<Application> connect)
        {
            using var app = new Application((string?)null, ApplicationFlags.NonUnique);
            app.StartupSignal += a => a.Hold();
            connect(app);
            var handle = app.UnsafeHandle;
            var isTimeout = false;
            var isDone = false;
            GISharp.Lib.GLib.Timeout.Add(10000, () =>
            {
                if (!isDone)
                {
                    isTimeout = true;
                    // (not Quit(): it may be disposed)
                    g_application_quit(handle);
                }
                return false;
            });
            try
            {
                app.Run();
                return null;
            }
            catch (UnhandledException ex)
            {
                return ex;
            }
            finally
            {
                isDone = true;
                Assert.That(isTimeout, Is.False);
            }
        }

        [Test]
        public void TestIterationBeforeLoop([Values] bool isLoop)
        {
            // (after a callback before the loop threw, another one iterates the
            // context: the exception still stops the application)
            var ex = RunHeld(app =>
            {
                app.StartupSignal += _ => throw new InvalidOperationException("startup");
                app.ActivateSignal += _ =>
                {
                    if (isLoop)
                    {
                        using var loop = new MainLoop(null);
                        Idle.Add(() =>
                        {
                            loop.Quit();
                            return false;
                        });
                        loop.Run();
                    }
                    else
                    {
                        MainContext.Default.Iteration(false);
                    }
                };
            });
            Assert.That(ex?.InnerException, Has.Message.EqualTo("startup"));
        }

        [System.Runtime.InteropServices.DllImport("glib-2.0")]
        static extern int g_main_context_iteration(IntPtr context, int mayBlock);

        [Test]
        public void TestCallBeforeLoopThatIterates([Values("startup", "activate")] string signal)
        {
            // (a call in a callback before the loop: an unmanaged
            // function calls a callback that throws, and then iterates the
            // context: the exception is of the call)
            Exception? caught = null;
            var reported = 0;
            void OnUnhandledException(object? sender, MainLoopUnhandledExceptionEventArgs e) =>
                reported++;
            void Call()
            {
                // (before: Add() would throw it)
                Idle.Add(() => false);
                GMarshal.PushUnhandledException(new InvalidOperationException("call"));
                _ = g_main_context_iteration(IntPtr.Zero, 0);
                caught = Assert.Throws<UnhandledException>(GMarshal.PopUnhandledException);
            }
            MainLoop.UnhandledException += OnUnhandledException;
            try
            {
                var ex = RunHeld(app =>
                {
                    app.StartupSignal += _ =>
                    {
                        if (signal == "startup")
                        {
                            Call();
                        }
                    };
                    app.ActivateSignal += a =>
                    {
                        if (signal == "activate")
                        {
                            Call();
                        }
                        Idle.Add(() =>
                        {
                            a.Quit();
                            return false;
                        });
                    };
                });
                Assert.That(ex, Is.Null);
            }
            finally
            {
                MainLoop.UnhandledException -= OnUnhandledException;
            }
            Assert.That(caught?.InnerException, Has.Message.EqualTo("call"));
            Assert.That(reported, Is.Zero);
        }

        [Test]
        public void TestExceptionInShutdown()
        {
            var ex = RunHeld(app =>
            {
                app.ActivateSignal += a =>
                    Idle.Add(() =>
                    {
                        a.Quit();
                        return false;
                    });
                app.ShutdownSignal += _ => throw new InvalidOperationException("shutdown");
            });
            Assert.That(ex?.InnerException, Has.Message.EqualTo("shutdown"));
        }

        [System.Runtime.InteropServices.DllImport("glib-2.0")]
        static extern unsafe uint g_idle_add_full(
            int priority,
            delegate* unmanaged[Cdecl]<IntPtr, int> function,
            IntPtr data,
            delegate* unmanaged[Cdecl]<IntPtr, void> notify
        );

        [System.Runtime.InteropServices.UnmanagedCallersOnly(
            CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) }
        )]
        static int DoNothing(IntPtr data) => 0;

        [System.Runtime.InteropServices.UnmanagedCallersOnly(
            CallConvs = new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) }
        )]
        static void ThrowInDestroyNotify(IntPtr data)
        {
            var pending = GMarshal.BeginCallback();
            GMarshal.PushUnhandledException(new InvalidOperationException("notify"));
            GMarshal.EndCallback(pending);
        }

        [Test]
        public unsafe void TestExceptionInDestroyNotify()
        {
            // (which GLib calls between the callbacks of sources, as those of
            // startup and shutdown)
            var ex = RunHeld(app =>
                app.ActivateSignal += a =>
                    Idle.Add(() =>
                    {
                        _ = g_idle_add_full(0, &DoNothing, IntPtr.Zero, &ThrowInDestroyNotify);
                        return false;
                    })
            );
            Assert.That(ex?.InnerException, Has.Message.EqualTo("notify"));
        }

        [Test]
        public void TestAsyncVoidQuits()
        {
            var ex = RunHeld(app =>
                app.ActivateSignal += async a =>
                {
                    try
                    {
                        await System.Threading.Tasks.Task.Delay(1);
                        throw new InvalidOperationException("async");
                    }
                    finally
                    {
                        a.Quit();
                    }
                }
            );
            Assert.That(ex?.InnerException, Has.Message.EqualTo("async"));
        }

        [Test]
        public void TestDisposedApplication()
        {
            var ex = RunHeld(app =>
                app.ActivateSignal += a =>
                    Idle.Add(() =>
                    {
                        a.Dispose();
                        throw new InvalidOperationException("disposed");
                    })
            );
            Assert.That(ex?.InnerException, Has.Message.EqualTo("disposed"));
        }
    }
}
