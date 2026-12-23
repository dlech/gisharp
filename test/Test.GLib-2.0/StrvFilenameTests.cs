// SPDX-License-Identifier: MIT

using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using GISharp.Lib.GLib;
using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.GLib
{
    [NonParallelizable]
    public class StrvFilenameTests
    {
        [DllImport("libc")]
        static extern int setenv(byte[] name, byte[] value, int overwrite);

        [DllImport("libc")]
        static extern int unsetenv(byte[] name);

        static byte[] Bytes(Opaque str)
        {
            var bytes = new System.Collections.Generic.List<byte>();
            for (var i = 0; Marshal.ReadByte(str.UnsafeHandle, i) is not 0 and var x; i++)
            {
                bytes.Add(x);
            }
            return [.. bytes];
        }

        [Test]
        [Platform("Linux")]
        public void TestEncodingOfFileNames()
        {
            Assume.That(Environment.GetEnvironmentVariable("G_FILENAME_ENCODING"), Is.Null);
            var variable = "G_FILENAME_ENCODING\0"u8.ToArray();
            byte[]? name = null,
                element = null,
                text = null;
            string[]? strings = null;
            Exception? exception = null;
            // (GLib reads the variable once in each thread)
            var thread = new System.Threading.Thread(() =>
            {
                try
                {
                    using var filename = new Filename("é");
                    name = Bytes(filename);
                    using var names = new Strv<Filename>("é");
                    element = Bytes(names.Single());
                    strings = names.ToStringArray();
                    using var texts = new Strv<Utf8>("é");
                    text = Bytes(texts.Single());
                    Assert.That(
                        () => new Strv<Filename>("a", "€"),
                        Throws.ArgumentException,
                        "not in ISO-8859-1"
                    );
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
            Assert.That(name, Is.EqualTo(new byte[] { 0xe9 }));
            Assert.That(element, Is.EqualTo(name));
            Assert.That(strings, Is.EqualTo(new[] { "é" }));
            Assert.That(text, Is.EqualTo(new byte[] { 0xc3, 0xa9 }));
        }
    }
}
