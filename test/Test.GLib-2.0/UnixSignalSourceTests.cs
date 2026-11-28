// SPDX-License-Identifier: MIT
// Copyright (c) 2018-2020 David Lechner <david@lechnology.com>


using System.Threading.Tasks;
using GISharp.Lib.GLib;
using GISharp.Lib.GLibUnix;
using NUnit.Framework;
using GISharp.Test;

namespace GISharp.Test.GLib
{
    public class UnixSignalSourceTests
    {
        [Test]
        public void TestNew()
        {
            Assert.That(() => UnixSignalSource.New(0), Throws.ArgumentException);

            var callbackInvoked = false;

            using var context = new MainContext();
            using var mainLoop = new MainLoop(context);
            using var source = UnixSignalSource.New(Posix.SIGINT);
            source.SetCallback(() =>
            {
                mainLoop.Quit();
                callbackInvoked = true;
                return Source.Remove;
            });
            source.Attach(context);

            Posix.RaiseSigInt();

            Task.Run(() =>
                {
                    context.PushThreadDefault();
                    mainLoop.Run();
                    context.PopThreadDefault();
                })
                .Wait(100);

            Assert.That(callbackInvoked, Is.True);
        }
    }
}
