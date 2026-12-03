// SPDX-License-Identifier: MIT
// Copyright (c) 2019-2021 David Lechner <david@lechnology.com>

using System;
using System.IO.Pipes;
using System.Runtime.CompilerServices;
using GISharp.Lib.GLib;
using GISharp.Lib.GObject;
using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.GLib
{
    public class PollTests
    {
        [Test]
        public void TestGType()
        {
            var gtype = typeof(PollFD).ToGType();
            Assert.That(gtype, Is.Not.EqualTo(GType.Invalid));
            Assert.That(gtype.Name, Is.EqualTo("GPollFD"));
        }

        [Test]
        public void TestSize()
        {
            // (big enough for the C struct of 64-bit Windows, 16 bytes)
            Assert.That(Unsafe.SizeOf<PollFD>(), Is.EqualTo(16));
        }

        [Test]
        public void TestProperties()
        {
            var fd = new PollFD(5, IOCondition.In | IOCondition.Hup);
            Assert.That(fd.Fd, Is.EqualTo(5));
            Assert.That(fd.Events, Is.EqualTo(IOCondition.In | IOCondition.Hup));
            Assert.That(fd.Revents, Is.EqualTo((IOCondition)0));
            fd.Revents = IOCondition.Err;
            Assert.That(fd.Revents, Is.EqualTo(IOCondition.Err));
            Assert.That(fd.Events, Is.EqualTo(IOCondition.In | IOCondition.Hup));
        }

        [Test]
        public void TestFdOutOfRange()
        {
            // (a gint, outside 64-bit Windows)
            Assume.That(!OperatingSystem.IsWindows() || IntPtr.Size != 8);
            Assert.That(
                () => new PollFD(1L << 32, IOCondition.In),
                Throws.TypeOf<OverflowException>()
            );
        }

        [Test]
        public void TestPoll()
        {
            Assume.That(!OperatingSystem.IsWindows());

            // a pipe with nothing to read, then one with something: the
            // result for the second element is where C put it
            using var empty = new AnonymousPipeServerStream(PipeDirection.Out);
            using var full = new AnonymousPipeServerStream(PipeDirection.Out);
            full.WriteByte(1);
            full.Flush();
            var fds = new[]
            {
                new PollFD((long)empty.ClientSafePipeHandle.DangerousGetHandle(), IOCondition.In),
                new PollFD((long)full.ClientSafePipeHandle.DangerousGetHandle(), IOCondition.In),
            };

            var ret = MainContext.Poll(fds, 0);

            Assert.That(ret, Is.EqualTo(1));
            Assert.That(fds[0].Revents, Is.EqualTo((IOCondition)0));
            Assert.That(fds[1].Revents, Is.EqualTo(IOCondition.In));
            Assert.That(fds[1].Events, Is.EqualTo(IOCondition.In));
            Assert.That(
                fds[1].Fd,
                Is.EqualTo((long)full.ClientSafePipeHandle.DangerousGetHandle())
            );
        }

        [Test]
        public void TestValue()
        {
            // (the round trip only: that Value copies no more than the C
            // struct's 8 bytes outside 64-bit Windows can't be seen here)
            var v = new Value(typeof(PollFD).ToGType(), new PollFD(7, IOCondition.Out));
            var fd = (PollFD)v.Get()!;
            Assert.That(fd.Fd, Is.EqualTo(7));
            Assert.That(fd.Events, Is.EqualTo(IOCondition.Out));
        }
    }
}
