// SPDX-License-Identifier: MIT
// Copyright (c) 2018-2021 David Lechner <david@lechnology.com>

using GISharp.Lib.GLib;
using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.GLib
{
    public class OptionGroupTests
    {
        [Test]
        public void TestAddEntries()
        {
            var arg1 = default(bool);
            var arg2 = default(int);
            var arg3 = default(string);
            var arg4 = default(Strv<Utf8>);
            var arg5 = default(Filename);
            var arg6 = default(Strv<Filename>);
            var arg7 = default(double);
            var arg8 = default(string);

            var callback = new OptionArgFunc(
                (n, v) =>
                {
                    arg8 = v;
                }
            );

            using var og = new OptionGroup("test-group", "group desc", "help desc");
            og.AddFlag("flag", 'f', a => arg1 = a, "test boolean flag");
            og.AddInt("int", 'i', a => arg2 = a, "test integer arg", "VALUE");
            og.AddString("str", 's', a => arg3 = a, "test string arg", "VALUE");
            og.AddStringArray(
                "strv",
                't',
                a => arg4 = a,
                "test string array arg",
                "VALUE [VALUE ...]"
            );
            og.AddFilename("filename", 'f', a => arg5 = a, "test filename arg", "VALUE");
            og.AddFilenameArray(
                "filenamev",
                'g',
                a => arg6 = a,
                "test filename array arg",
                "VALUE [VALUE ...]"
            );
            og.AddDouble("double", 'd', a => arg7 = a, "test double arg", "VALUE");
            og.AddCallback("callback", 'c', callback, "test callback arg", "VALUE");
        }

        [Test]
        public void TestSetTranslateFunc()
        {
            using var og = new OptionGroup("test-group", "group desc", "help desc");
            og.SetTranslateFunc(s => s.ToUpperInvariant());
            og.SetTranslateFunc(null);
        }

        [Test]
        public void TestSetTranslateFuncNull()
        {
            using var oc = new OptionContext();
            var og = new OptionGroup("main", "group desc", "help desc");
            // GLib translates the NULL arg_description of a G_OPTION_REMAINING
            // entry (not an exception)
            og.AddFlag("", '\0', _ => { }, "remaining");
            og.SetTranslateFunc(s => s.ToUpperInvariant());
            oc.MainGroup = og;
            // a string that is not translated is shown as it is
            oc.SetTranslateFunc(s => s == "summary" ? null! : s.ToUpperInvariant());
            oc.Summary = "summary";
            Assert.That(oc.GetHelp(true, null), Does.Contain("summary"));
        }

        [Test]
        public void TestSetTranslateFuncThrows()
        {
            using var oc = new OptionContext();
            oc.Summary = "summary";
            oc.Description = "description";
            // an exception is thrown when GLib returns, and GLib gets the
            // strings as they are (for both)
            var fail = true;
            oc.SetTranslateFunc(s =>
                fail
                    ? throw new System.InvalidOperationException("translate")
                    : s.ToUpperInvariant()
            );
            var ex = Assert.Throws<UnhandledException>(() => oc.GetHelp(true, null))!;
            // (not a GLib critical for a NULL string too)
            var errors = ((System.AggregateException)ex.InnerException!).InnerExceptions;
            Assert.That(errors, Has.Count.EqualTo(2));
            Assert.That(errors, Has.All.Message.EqualTo("translate"));
            // a translation that can't be converted is not one
            oc.SetTranslateFunc(s => "bad\uD800");
            ex = Assert.Throws<UnhandledException>(() => oc.GetHelp(true, null))!;
            errors = ((System.AggregateException)ex.InnerException!).InnerExceptions;
            Assert.That(errors, Has.All.TypeOf<System.ArgumentException>());
            // and the function is called again the next time
            oc.SetTranslateFunc(s =>
                fail
                    ? throw new System.InvalidOperationException("translate")
                    : s.ToUpperInvariant()
            );
            fail = false;
            var help = oc.GetHelp(true, null);
            Assert.That(help, Does.Contain("SUMMARY"));
            Assert.That(help, Does.Contain("DESCRIPTION"));
        }

        [Test]
        public void TestSetTranslationDomain()
        {
            using var og = new OptionGroup("test-group", "group desc", "help desc");
            og.SetTranslationDomain("domain");
        }
    }
}
