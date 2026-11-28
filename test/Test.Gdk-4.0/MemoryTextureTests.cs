// SPDX-License-Identifier: MIT

using GISharp.Lib.Gdk;
using GISharp.Lib.GLib;
using GISharp.Lib.GObject;
using NUnit.Framework;

namespace GISharp.Test.Gdk
{
    public class MemoryTextureTests
    {
        [Test]
        public void TestGType()
        {
            Assert.That(typeof(MemoryTexture).ToGType().Name, Is.EqualTo("GdkMemoryTexture"));
            Assert.That(typeof(MemoryFormat).ToGType().Name, Is.EqualTo("GdkMemoryFormat"));
        }

        [Test]
        public void TestNew()
        {
            // 2 x 3 pixels of 4 bytes
            using var bytes = new Bytes(new byte[2 * 3 * 4]);
            using var texture = new MemoryTexture(2, 3, MemoryFormat.R8g8b8a8, bytes, 2 * 4);
            Assert.That(texture.Width, Is.EqualTo(2));
            Assert.That(texture.Height, Is.EqualTo(3));
            Assert.That(texture.Format, Is.EqualTo(MemoryFormat.R8g8b8a8));

            // a texture is a paintable
            IPaintable paintable = texture;
            Assert.That(paintable.IntrinsicWidth, Is.EqualTo(2));
            Assert.That(paintable.IntrinsicHeight, Is.EqualTo(3));
        }

        [Test]
        public void TestSaveAndLoad()
        {
            using var bytes = new Bytes(new byte[2 * 3 * 4]);
            using var texture = new MemoryTexture(2, 3, MemoryFormat.R8g8b8a8, bytes, 2 * 4);
            using var png = texture.SaveToPngBytes();
            using var loaded = Texture.NewFromBytes(png);
            Assert.That(loaded.Width, Is.EqualTo(2));
            Assert.That(loaded.Height, Is.EqualTo(3));
        }
    }
}
