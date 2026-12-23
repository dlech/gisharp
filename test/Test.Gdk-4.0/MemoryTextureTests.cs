// SPDX-License-Identifier: MIT

using System;
using GISharp.Lib.Gdk;
using GISharp.Lib.GLib;
using GISharp.Lib.GObject;
using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.Gdk
{
    [GType]
    sealed partial class TestMemoryTexture : MemoryTexture { }

    [GType]
    sealed partial class TestTexture : Texture
    {
        public static TestTexture New(object? colorState) =>
            CreateInstance<TestTexture>("color-state", colorState!);
    }

    public class MemoryTextureTests
    {
        // (its data can't be set, and without a color state GDK aborts the
        // process)
        [Test]
        public void TestSubclass()
        {
            var ex = Assert.Throws<ArgumentException>(() => new TestMemoryTexture());
            Assert.That(ex!.Message, Does.Contain("it is a subclass of 'GdkMemoryTexture'"));
        }

        // (GDK aborts the process of one without a color state, which has
        // no member, only the name)
        [Test]
        public void TestSubclassOfTexture()
        {
            var ex = Assert.Throws<ArgumentException>(() =>
                new TestTexture(new() { Width = 2, Height = 3 })
            );
            Assert.That(ex!.Message, Does.Contain("without 'color-state' (the library"));

            using var bytes = new Bytes(new byte[2 * 3 * 4]);
            using var other = new MemoryTexture(2, 3, MemoryFormat.R8g8b8a8, bytes, 2 * 4);
            using var texture = TestTexture.New(other.GetProperty("color-state"));
            Assert.That(texture.GetProperty("color-state"), Is.Not.Null);
        }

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
