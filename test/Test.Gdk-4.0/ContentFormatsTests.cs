// SPDX-License-Identifier: MIT

using GISharp.Lib.Gdk;
using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.Gdk
{
    public class ContentFormatsTests
    {
        [Test]
        public void TestMimeType()
        {
            using var formats = ContentFormats.Parse("text/plain")!;
            Assert.That(formats.IsEmpty, Is.False);
            Assert.That(formats.ContainMimeType("text/plain"), Is.True);
            Assert.That(formats.ContainMimeType("text/html"), Is.False);
            // (NULL, so an empty span)
            Assert.That(formats.Gtypes.Length, Is.Zero);
        }

        [Test]
        public void TestGType()
        {
            using var formats = new ContentFormats(GType.String);
            Assert.That(formats.ContainGtype(GType.String), Is.True);
            // (the array has a length and is zero-terminated too)
            Assert.That(formats.Gtypes.ToArray(), Is.EqualTo(new[] { GType.String }));
        }
    }
}
