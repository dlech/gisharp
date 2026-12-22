// SPDX-License-Identifier: MIT
// Copyright (c) 2015-2021 David Lechner <david@lechnology.com>

using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using GISharp.Lib.GLib;
using GISharp.Runtime;
using NUnit.Framework;
using NUnit.Framework.Internal;
using static GISharp.Lib.GLib.LogLevelFlags;

namespace GISharp.Test
{
    sealed class LogException : Exception
    {
        public LogException(string message)
            : base(message) { }
    }

    [ExcludeFromCodeCoverage]
    [SetUpFixture]
    public unsafe class Setup
    {
        // a GLogField (which GLib fills in)
#pragma warning disable CS0649
        struct LogField
        {
            public byte* Key;
            public IntPtr Value;
            public nint Length;
        }
#pragma warning restore CS0649

        [DllImport("glib-2.0")]
        static extern void g_log_set_writer_func(
            delegate* unmanaged[Cdecl]<LogLevelFlags, LogField*, nuint, IntPtr, int> func,
            IntPtr userData,
            IntPtr userDataFree
        );

        [DllImport("glib-2.0")]
        static extern int g_log_writer_default(
            LogLevelFlags logLevel,
            LogField* fields,
            nuint nFields,
            IntPtr userData
        );

        [DllImport("glib-2.0")]
        static extern LogLevelFlags g_log_set_always_fatal(LogLevelFlags fatalMask);

        static string? GetField(LogField* fields, nuint nFields, string key)
        {
            for (nuint i = 0; i < nFields; i++)
            {
                if (Marshal.PtrToStringUTF8((IntPtr)fields[i].Key) == key)
                {
                    return fields[i].Length < 0
                        ? Marshal.PtrToStringUTF8(fields[i].Value)
                        : Marshal.PtrToStringUTF8(fields[i].Value, (int)fields[i].Length);
                }
            }
            return null;
        }

        // the structured log messages (e.g. g_warning() of GTK, which uses
        // G_LOG_USE_STRUCTURED), which don't go to the default handler
        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        static int WriteLog(
            LogLevelFlags logLevel,
            LogField* fields,
            nuint nFields,
            IntPtr userData
        )
        {
            try
            {
                // (GLib's own writer for debug and info messages, which it
                // prints with G_MESSAGES_DEBUG, and for fatal ones, e.g.
                // errors, which always are, or warnings with
                // G_DEBUG=fatal-warnings, for which it aborts, e.g. to stop a
                // debugger at it)
                if (
                    (logLevel & (Critical | Warning | Message)) == 0
                    || (logLevel & (alwaysFatal | LogLevelFlags.Fatal)) != 0
                )
                {
                    return g_log_writer_default(logLevel, fields, nFields, userData);
                }
                var domain = GetField(fields, nFields, "GLIB_DOMAIN");
                var message = GetField(fields, nFields, "MESSAGE");
                HandleLog(domain, logLevel, message);
                return 1; // G_LOG_WRITER_HANDLED
            }
            catch (Exception ex)
            {
                // (rethrown after the call to GLib, which fails the test)
                GMarshal.PushUnhandledException(ex);
                return 1;
            }
        }

        static bool isWriterSet;

        // the levels that are always fatal (G_DEBUG), read once, since there
        // is no getter of them (only a setter, which returns the old ones)
        static LogLevelFlags alwaysFatal = LogLevelFlags.Error;

        // (of ExpectLog(): the part of the message, until it came)
        [ThreadStatic]
        static string? expectedLog;

        /// <summary>
        /// Runs <paramref name="body"/>, which must log (on this thread) a
        /// message containing <paramref name="part"/> (e.g. a critical),
        /// which doesn't fail the test then; once (a second one does).
        /// </summary>
        public static void ExpectLog(string part, Action body)
        {
            var previous = expectedLog;
            expectedLog = part;
            bool seen;
            try
            {
                body();
            }
            finally
            {
                seen = expectedLog is null;
                expectedLog = previous;
            }
            Assert.That(seen, $"no log message containing \"{part}\"");
        }

        static void HandleLog(string? logDomain, LogLevelFlags logLevel, string? message)
        {
            // FIXME: messages on the GC finalizer thread are lost
            TestContext.Error.WriteLine(TestContext.CurrentContext?.Test?.FullName);
            TestContext.Error.WriteLine($"({logDomain}) {logLevel}: {message}");
            if (expectedLog is { } expected && message?.Contains(expected) == true)
            {
                expectedLog = null;
                return;
            }
            if (
                logLevel.HasFlag(LogLevelFlags.Error)
                || logLevel.HasFlag(Critical)
                || logLevel.HasFlag(Warning)
            )
            {
                // this will trigger GISharp.Runtime.UnhandledException and should cause test to fail
                throw new LogException(message ?? "");
            }
        }

        [OneTimeSetUp]
        public void SetUpGLibLogging()
        {
            Utility.ApplicationName = "GISharp.Test";
            Utility.ProgramName = "GISharp.Test";
            Log.SetDefaultHandler(HandleLog);
            // (only once per process)
            if (!isWriterSet)
            {
                alwaysFatal = g_log_set_always_fatal(LogLevelFlags.Error);
                g_log_set_always_fatal(alwaysFatal);
                g_log_set_writer_func(&WriteLog, IntPtr.Zero, IntPtr.Zero);
                isWriterSet = true;
            }
        }

        [OneTimeSetUp]
        public void SetUpFormatters()
        {
            // Work around NUnit bug/feature.
            // NUnit tries to enumerate any IEnumerable for informational
            // purposes (NUnit.Framework.Constraints.MsgUtils), but Variant
            // will throw an exception if it is not a container. This causes
            // tests to fail unexpectedly. So, we add a value formatter for
            // Variant so that it does not try to use the built-in IEnumerable.
            TestContext.AddFormatter<Variant>(v => ((Variant)v).Print(true));
        }
    }
}
