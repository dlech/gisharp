// SPDX-License-Identifier: MIT

using System;
using System.Linq;
using System.Runtime.InteropServices;
using GISharp.Lib.Gio;
using GISharp.Lib.GLib;
using GISharp.Lib.Gtk;
using GISharp.Runtime;
using NUnit.Framework;
using Application = GISharp.Lib.Gtk.Application;

namespace GISharp.Test.Gtk
{
    public partial class CallbackExceptionTests
    {
        [SetUp]
        public void SetUp() => GtkDisplay.InitOrIgnore();

        [Test]
        public void TestSeveralCallbacksOfOneCall()
        {
            // (an exception of one isn't thrown by a member that the next uses)
            var strings = new System.Collections.Generic.List<string>();
            using var filter = new CustomFilter(item =>
            {
                var text = ((StringObject)item).String;
                strings.Add(text);
                throw new InvalidOperationException(text);
            });
            using var list = new StringList(["a", "b", "c"]);
            var ex = Assert.Throws<UnhandledException>(() => new FilterListModel(list, filter))!;
            Assert.That(strings, Is.EqualTo(new[] { "a", "b", "c" }));
            Assert.That(
                ((AggregateException)ex.InnerException!).InnerExceptions.Select(x => x.Message),
                Is.EqualTo(strings)
            );
        }
    }
}
