// SPDX-License-Identifier: MIT
// Copyright (c) 2018-2021 David Lechner <david@lechnology.com>

using System;
using System.Runtime.CompilerServices;
using GISharp.Lib.Gio;
using GISharp.Lib.GLib;
using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.Gio
{
    public class TaskTests
    {
        [Test]
        public void TestNew()
        {
            using var task = new Task(null, null);
            Assert.That(task.SourceObject, Is.Null);
            task.ReturnBoolean(true);
        }

        [Test]
        public void TestPriority()
        {
            using var task = new Task(null, null);
            task.Priority = Priority.Low;
            Assert.That(task.Priority, Is.EqualTo(Priority.Low));
            task.ReturnBoolean(true);
        }

        [Test]
        public void TestCheckCancellable()
        {
            using var task = new Task(null, null);
            task.CheckCancellable = false;
            Assert.That(task.CheckCancellable, Is.False);
            task.ReturnBoolean(true);
        }

        [Test]
        public void TestReturnOnCancel()
        {
            using var task = new Task(null, null);
            Assert.That(task.SetReturnOnCancel(true), Is.True);
            Assert.That(task.ReturnOnCancel, Is.True);
            task.ReturnBoolean(true);
        }

        [Test]
        public void TestSourceTag()
        {
            using var task = new Task(null, null);
            var expected = new IntPtr(5);
            task.SourceTag = expected;
            Assert.That(task.SourceTag, Is.EqualTo(expected));
            task.ReturnBoolean(true);
        }

        [Test]
        public void TestReturnValue()
        {
            using var task = new Task(null, null);
            task.ReturnValue(GType.Int, 5);
            Assert.That(task.PropagateValue(), Is.EqualTo(5));
        }

        [Test]
        public void TestReportError()
        {
            Task.ReportError(null, null, IntPtr.Zero, new Error(IOErrorEnum.Failed, "test error"));
        }

        [Test]
        public void TestCancellable()
        {
            using var c = new Cancellable();
            using var task = new Task(null, null, cancellable: c);
            Assert.That(task.Cancellable, Is.SameAs(c));
            Assert.That(task.CheckCancellable, Is.True);
            c.Cancel();
            Assert.That(task.ReturnErrorIfCancelled(), Is.True);
        }

        [Test]
        public void TestAsyncCallbackThatThrowsIsReleased()
        {
            var target = StartTaskWithThrowingCallback();
            Assert.That(
                () => MainContext.Default.Iteration(false),
                Throws.Exception.With.InnerException.With.Message.EqualTo("test")
            );

            // the callback is only called once, so it must not stay rooted
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Assert.That(target.IsAlive, Is.False);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference StartTaskWithThrowingCallback()
        {
            var target = new object();
            using var task = new Task(null, (sourceObject, result) =>
            {
                GC.KeepAlive(target);
                throw new InvalidOperationException("test");
            });
            task.ReturnBoolean(true);
            return new WeakReference(target);
        }

        [Test]
        public void TestCallbackIsReleasedWhenMarshallingThrows()
        {
            var target = ReportErrorWithDisposedError();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Assert.That(target.IsAlive, Is.False);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference ReportErrorWithDisposedError()
        {
            var target = new object();
            var error = new Error(IOErrorEnum.Failed, "test error");
            error.Dispose();
            Assert.That(
                () =>
                    Task.ReportError(
                        null,
                        (sourceObject, result) => GC.KeepAlive(target),
                        IntPtr.Zero,
                        error
                    ),
                Throws.TypeOf<ObjectDisposedException>()
            );
            return new WeakReference(target);
        }
    }
}
