// SPDX-License-Identifier: MIT
// Copyright (c) 2019-2021 David Lechner <david@lechnology.com>

using System;
using System.IO;
using GISharp.Lib.GLib;
using GISharp.Runtime;
using NUnit.Framework;
using static GISharp.TestHelpers;

namespace GISharp.Test.GLib
{
    public class FilenameTests
    {
        [Test]
        public void TestDisplayBasename()
        {
            var fullPath = Path.GetFullPath("test");
            using var f = (Filename)fullPath;
            var baseName = f.DisplayBasename();
            Assert.That<string>(baseName, Is.EqualTo(Path.GetFileName(fullPath)));
        }

        [Test]
        public void TestDisplayName()
        {
            var fullPath = Path.GetFullPath("test");
            using var f = (Filename)fullPath;
            var displayName = f.DisplayName();
            Assert.That<string>(displayName, Is.EqualTo(fullPath));
        }

        [Test]
        public void TestFromUri()
        {
            Assert.That(
                () => FilenameExtensions.FromUri("test"),
                ThrowsGErrorException(ConvertError.BadUri)
            );

            var uri = new Uri(Path.GetFullPath("test"));
            using (var f = FilenameExtensions.FromUri(uri.ToString()))
            {
                Assert.That(f.ToString(), Is.EqualTo(uri.LocalPath));
            }

            using (var f = FilenameExtensions.FromUri(uri.ToString(), out var hostname))
            {
                Assert.That(f.ToString(), Is.EqualTo(uri.LocalPath));
                Assert.That(hostname, Is.Null);
            }
        }

        [Test]
        public void TestToUri()
        {
            using (var f = (Filename)"test")
            {
                Assert.That(() => f.ToUri(), ThrowsGErrorException(ConvertError.NotAbsolutePath));
            }

            var fullPath = Path.GetFullPath("test");
            using (var f = (Filename)fullPath)
            {
                var uri = f.ToUri();
                Assert.That<string>(uri, Is.EqualTo(new Uri(fullPath)));
            }
        }

        [Test]
        public void TestFromUtf8()
        {
            // UTF-8 bytes, a slice
            var filename = FilenameExtensions.FromUtf8(
                "héllo/x"u8[..6],
                out var bytesRead,
                out var bytesWritten
            );
            Assert.That(filename.ToString(), Is.EqualTo("héllo"));
            Assert.That((bytesRead, bytesWritten), Is.EqualTo((6, 6)));
            Assert.That(FilenameExtensions.FromUtf8("", out _, out _).ToString(), Is.Empty);
        }
    }
}
