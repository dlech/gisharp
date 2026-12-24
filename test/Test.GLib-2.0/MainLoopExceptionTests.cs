// SPDX-License-Identifier: MIT

using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using GISharp.Lib.GLib;
using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.GLib
{
    // (each test has its own context, so that sources of other tests don't matter)
    [NonParallelizable]
#pragma warning disable CA1001 // (disposed by TearDown())
    public class MainLoopExceptionTests
#pragma warning restore CA1001
    {
        MainContext context = null!;
        MainLoop loop = null!;
        System.Collections.Generic.List<Exception> reported = null!;
        Action<MainLoopUnhandledExceptionEventArgs>? onReported;
        bool isTimeout;

        [SetUp]
        public void SetUp()
        {
            context = new();
            loop = new(context);
            reported = [];
            onReported = null;
            isTimeout = false;
            MainLoop.UnhandledException += OnUnhandledException;
            After(10000, () =>
            {
                isTimeout = true;
                loop.Quit();
            });
        }

        [TearDown]
        public void TearDown()
        {
            MainLoop.UnhandledException -= OnUnhandledException;
            loop.Dispose();
            context.Dispose();
            Assert.That(isTimeout, Is.False);
        }

        void OnUnhandledException(object? sender, MainLoopUnhandledExceptionEventArgs e)
        {
            reported.Add(e.Exception);
            onReported?.Invoke(e);
        }

        void Every(uint interval, SourceFunc function)
        {
            using var source = TimeoutSource.New(interval);
            source.SetCallback(function);
            source.Attach(context);
        }

        // (once, also if it throws)
        void After(uint interval, Action action)
        {
            var isDone = false;
            Every(interval, () =>
            {
                if (!isDone)
                {
                    isDone = true;
                    action();
                }
                return false;
            });
        }

        static void Throw(string message) => throw new InvalidOperationException(message);

        [Test]
        public void TestRunThrows()
        {
            After(1, () => Throw("a"));
            var ex = Assert.Throws<UnhandledException>(loop.Run)!;
            Assert.That(ex.InnerException, Is.TypeOf<InvalidOperationException>());
            Assert.That(ex.InnerException!.Message, Is.EqualTo("a"));
            // (where it was thrown)
            Assert.That(ex.ToString(), Does.Contain(nameof(Throw)));
            Assert.That(reported, Is.EqualTo(new[] { ex.InnerException }));

            // (the loop can run again)
            var isCalled = false;
            After(1, () =>
            {
                isCalled = true;
                loop.Quit();
            });
            loop.Run();
            Assert.That(isCalled, Is.True);
        }

        [Test]
        public void TestHandled()
        {
            // (the timeout goes on, too)
            onReported = e => e.Handled = true;
            var count = 0;
            Every(1, () =>
            {
                count++;
                if (count is 1 or 3)
                {
                    Throw($"{count}");
                }
                if (count == 5)
                {
                    loop.Quit();
                }
                return true;
            });
            loop.Run();
            Assert.That(count, Is.EqualTo(5));
            Assert.That(reported.ConvertAll(x => x.Message), Is.EqualTo(new[] { "1", "3" }));
        }

        [Test]
        public void TestHandledOfIdleFunction()
        {
            // (it isn't called again at once)
            onReported = e => e.Handled = true;
            var count = 0;
            using (var source = IdleSource.New())
            {
                source.SetCallback(() =>
                {
                    count++;
                    Throw("idle");
                    return true;
                });
                source.Attach(context);
            }
            After(50, loop.Quit);
            loop.Run();
            Assert.That(count, Is.EqualTo(1));
            Assert.That(reported, Has.Count.EqualTo(1));
        }

        [Test]
        public void TestHandledAfterRunEnded()
        {
            // (the loop doesn't iterate again)
            onReported = e => e.Handled = true;
            After(1, () =>
            {
                loop.Quit();
                Throw("a");
            });
            loop.Run();
            Assert.That(reported, Has.Count.EqualTo(1));
        }

        [Test]
        public void TestThrowingHandler()
        {
            onReported = e =>
            {
                e.Handled = true;
                Throw("of the handler");
            };
            After(1, () => Throw("a"));
            var ex = Assert.Throws<UnhandledException>(loop.Run)!;
            Assert.That(ex.InnerException, Is.TypeOf<AggregateException>());
            Assert.That(
                System.Linq.Enumerable.Select(
                    ((AggregateException)ex.InnerException!).InnerExceptions,
                    x => x.Message
                ),
                Is.EqualTo(new[] { "a", "of the handler" })
            );
        }

        [Test]
        public void TestLoopInHandler()
        {
            // (e.g. a dialog, in which another exception comes)
            onReported = e =>
            {
                e.Handled = true;
                if (reported.Count == 1)
                {
                    using var inner = new MainLoop(context);
                    After(1, () => Throw("b"));
                    After(20, inner.Quit);
                    inner.Run();
                    loop.Quit();
                }
            };
            After(1, () => Throw("a"));
            loop.Run();
            Assert.That(reported.ConvertAll(x => x.Message), Is.EqualTo(new[] { "a", "b" }));
        }

        [Test]
        public void TestNestedLoop([Values] bool isCaught)
        {
            using var inner = new MainLoop(context);
            var goesOn = false;
            After(1, () =>
            {
                After(1, () => Throw("inner"));
                try
                {
                    inner.Run();
                }
                catch (UnhandledException) when (isCaught)
                {
                    After(1, () =>
                    {
                        goesOn = true;
                        loop.Quit();
                    });
                }
            });
            if (isCaught)
            {
                loop.Run();
            }
            else
            {
                var ex = Assert.Throws<UnhandledException>(loop.Run)!;
                Assert.That(ex.InnerException, Has.Message.EqualTo("inner"));
            }
            Assert.That(goesOn, Is.EqualTo(isCaught));
            // (not again for the outer loop)
            Assert.That(reported, Has.Count.EqualTo(1));
        }

        [Test]
        public void TestIterationInCallback()
        {
            // (that call throws it, not the loop)
            Exception? caught = null;
            After(1, () =>
            {
                After(0, () => Throw("a"));
                try
                {
                    while (true)
                    {
                        context.Iteration(true);
                    }
                }
                catch (UnhandledException ex)
                {
                    caught = ex.InnerException;
                }
                After(1, loop.Quit);
            });
            loop.Run();
            Assert.That(caught, Has.Message.EqualTo("a"));
            Assert.That(reported, Is.Empty);
        }

        [DllImport("glib-2.0")]
        static extern int g_main_context_iteration(IntPtr context, int mayBlock);

        [Test]
        public void TestIterationInUnmanagedCall()
        {
            // (an unmanaged function calls a callback that throws, and then
            // iterates the context: the exception is of the call)
            Exception? caught = null;
            After(1, () =>
            {
                var count = 0;
                Every(1, () =>
                {
                    count++;
                    return count < 3;
                });
                var context_ = context.UnsafeHandle;
                GMarshal.PushUnhandledException(new InvalidOperationException("a"));
                while (count < 3)
                {
                    _ = g_main_context_iteration(context_, 1);
                }
                caught = Assert.Throws<UnhandledException>(GMarshal.PopUnhandledException);
                After(1, loop.Quit);
            });
            loop.Run();
            Assert.That(caught?.InnerException, Has.Message.EqualTo("a"));
            Assert.That(reported, Is.Empty);
        }

        [Test]
        public void TestIterationInSourceOfSamePriority()
        {
            // (which is dispatched before the exception is given to the event,
            // and in the same iteration)
            var reportedInIteration = -1;
            After(1, () =>
            {
                using (var source = IdleSource.New())
                {
                    source.Priority = int.MinValue;
                    source.SetCallback(() =>
                    {
                        _ = g_main_context_iteration(context.UnsafeHandle, 0);
                        reportedInIteration = reported.Count;
                        return false;
                    });
                    source.Attach(context);
                }
                Throw("a");
            });
            var ex = Assert.Throws<UnhandledException>(loop.Run)!;
            Assert.That(ex.InnerException, Has.Message.EqualTo("a"));
            Assert.That(reportedInIteration, Is.Zero);
        }

        [Test]
        public void TestDisposedLoop()
        {
            using var disposed = new MainLoop(context);
            After(1, () =>
            {
                disposed.Dispose();
                Throw("a");
            });
            onReported = _ =>
            {
                // (it was asked again and again)
                Assert.That(reported, Has.Count.EqualTo(1));
            };
            var ex = Assert.Throws<UnhandledException>(disposed.Run)!;
            Assert.That(ex.InnerException, Has.Message.EqualTo("a"));
            Assert.That(reported, Has.Count.EqualTo(1));
        }

        [Test]
        public void TestLoopInHandlerAfterRunEnded()
        {
            // (the ended loop is freed, and must not stop another one)
            var isInnerDone = false;
            var ended = new MainLoop(context);
            var isFirst = true;
            foreach (var message in new[] { "a", "b" })
            {
                using var source = IdleSource.New();
                source.SetCallback(() =>
                {
                    if (isFirst)
                    {
                        isFirst = false;
                        ended.Quit();
                        ended.Dispose();
                    }
                    Throw(message);
                    return false;
                });
                source.Attach(context);
            }
            onReported = e =>
            {
                if (reported.Count == 2)
                {
                    using var inner = new MainLoop(context);
                    After(20, () =>
                    {
                        isInnerDone = true;
                        inner.Quit();
                    });
                    inner.Run();
                }
            };
            Assert.Throws<UnhandledException>(ended.Run);
            Assert.That(isInnerDone, Is.True);
        }

        [Test]
        public void TestIterationWithoutLoop()
        {
            After(0, () => Throw("a"));
            var ex = Assert.Throws<UnhandledException>(() =>
            {
                while (true)
                {
                    context.Iteration(true);
                }
            });
            Assert.That(ex!.InnerException, Has.Message.EqualTo("a"));
            Assert.That(reported, Is.Empty);
        }

        [Test]
        public void TestSeveralCallbacks()
        {
            // (of one iteration)
            for (var i = 0; i < 2; i++)
            {
                var message = $"{i}";
                using var source = IdleSource.New();
                source.SetCallback(() =>
                {
                    Throw(message);
                    return false;
                });
                source.Attach(context);
            }
            var ex = Assert.Throws<UnhandledException>(loop.Run)!;
            Assert.That(ex.InnerException, Is.TypeOf<AggregateException>());
            Assert.That(reported.ConvertAll(x => x.Message), Is.EqualTo(new[] { "0", "1" }));
        }

        [Test]
        public void TestAwait([Values] bool isHandled)
        {
            onReported = e => e.Handled = isHandled;
            async void ThrowLater()
            {
                await Task.Delay(1);
                Throw("after await");
            }
            After(1, ThrowLater);
            if (isHandled)
            {
                After(100, loop.Quit);
                loop.Run();
            }
            else
            {
                var ex = Assert.Throws<UnhandledException>(loop.Run)!;
                Assert.That(ex.InnerException, Has.Message.EqualTo("after await"));
            }
            Assert.That(reported, Has.Count.EqualTo(1));
        }

        [Test]
        public void TestAwaitQuits([Values] bool isLater)
        {
            // (.NET posts the exception to the context, which the loop doesn't
            // iterate any more)
            async void ThrowAndQuit()
            {
                try
                {
                    if (isLater)
                    {
                        await Task.Delay(1);
                    }
                    Throw("after await");
                }
                finally
                {
                    loop.Quit();
                }
            }
            After(1, ThrowAndQuit);
            var ex = Assert.Throws<UnhandledException>(loop.Run)!;
            Assert.That(ex.InnerException, Has.Message.EqualTo("after await"));
            Assert.That(ex.ToString(), Does.Contain(nameof(Throw)));
            // (once, also not in the next loop)
            After(20, loop.Quit);
            loop.Run();
            Assert.That(reported, Has.Count.EqualTo(1));
        }

        [Test]
        public void TestAwaitInDisposedContext()
        {
            // (nothing throws this exception; it must not disturb other loops)
            var isDone = false;
            async void ThrowLater()
            {
                try
                {
                    await Task.Delay(1);
                    Throw("disposed");
                }
                finally
                {
                    isDone = true;
                }
            }
            var old = SynchronizationContext.Current;
            using (var other = new MainContext())
            {
                SynchronizationContext.SetSynchronizationContext(other.SynchronizationContext);
                try
                {
                    ThrowLater();
                    while (!isDone)
                    {
                        other.Iteration(true);
                    }
                }
                finally
                {
                    SynchronizationContext.SetSynchronizationContext(old);
                }
            }
            After(1, loop.Quit);
            loop.Run();
            Assert.That(reported, Is.Empty);
        }

        [Test]
        public void TestOtherThread()
        {
            // (while a loop runs on this one, which goes on)
            var reportedOn = 0;
            onReported = _ => reportedOn = Environment.CurrentManagedThreadId;
            using var otherContext = new MainContext();
            using var otherLoop = new MainLoop(otherContext);
            using (var source = TimeoutSource.New(1))
            {
                source.SetCallback(() =>
                {
                    Throw("other");
                    return false;
                });
                source.Attach(otherContext);
            }
            Exception? caught = null;
            var thread = new Thread(() =>
            {
                try
                {
                    otherLoop.Run();
                }
                catch (Exception ex)
                {
                    caught = ex;
                }
                context.Invoke(() =>
                {
                    loop.Quit();
                    return false;
                });
            });
            thread.Start();
            loop.Run();
            thread.Join();
            Assert.That(caught, Is.TypeOf<UnhandledException>());
            Assert.That(caught!.InnerException, Has.Message.EqualTo("other"));
            Assert.That(reportedOn, Is.EqualTo(thread.ManagedThreadId));
        }
    }
}
