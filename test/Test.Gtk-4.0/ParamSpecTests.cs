// SPDX-License-Identifier: MIT

using System;
using System.Runtime.InteropServices;
using GISharp.Lib.GObject;
using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.Gtk
{
    public class ParamSpecTests
    {
        [Test]
        public void TestParamSpecWithoutManagedType()
        {
            // a GtkParamSpecExpression, whose class is private to GTK, wrapped
            // by the proxy of the abstract ParamSpec
            using var name = new Utf8("test");
            var handle = gtk_param_spec_expression(
                name.UnsafeHandle,
                IntPtr.Zero,
                IntPtr.Zero,
                ParamFlags.Readable
            );
            // floating, so ParamSpec sinks it
            using var pspec = ParamSpec.GetInstance(handle, Transfer.None)!;
            Assert.That(pspec.GetType().IsDefined(typeof(GTypeAttribute), false), Is.False);
            Assert.That(pspec.Name.ToString(), Is.EqualTo("test"));
        }

        [DllImport("gtk-4")]
        static extern IntPtr gtk_param_spec_expression(
            IntPtr name,
            IntPtr nick,
            IntPtr blurb,
            ParamFlags flags
        );
    }
}
