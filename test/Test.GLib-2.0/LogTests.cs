// SPDX-License-Identifier: MIT
// Copyright (c) 2026 David Lechner <david@lechnology.com>

using System;
using System.Collections.Generic;
using GISharp.Lib.GLib;
using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.GLib
{
    public class LogTests
    {
        [Test]
        public void TestSetDefaultHandlerNull()
        {
            Assert.That(() => Log.SetDefaultHandler(null!), Throws.ArgumentNullException);
        }

        [Test]
        public void TestMessage()
        {
            Log.Message("test message");
            Log.Info("test info");
            Log.Debug("test debug");
            Assert.That(() => Log.Message(null!), Throws.ArgumentNullException);
        }

        [Test]
        public void TestWarning()
        {
            // the log handler of the tests throws for warnings
            Assert.That(
                () => Log.Warning("test warning"),
                Throws
                    .TypeOf<UnhandledException>()
                    .With.InnerException.Message.EqualTo("test warning")
            );
        }

        [Test]
        public void TestStructured()
        {
            var fields = new Dictionary<string, string>
            {
                { "MESSAGE", "test structured message" },
                { "GISHARP_TEST", "é" },
            };
            Log.Structured(LogLevelFlags.Message, fields);

            var nullValue = new Dictionary<string, string> { { "MESSAGE", null! } };
            Assert.That(
                () => Log.Structured(LogLevelFlags.Message, nullValue),
                Throws.ArgumentException.With.Property("ParamName").EqualTo("fields")
            );
        }
    }
}
