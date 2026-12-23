// SPDX-License-Identifier: MIT

using System.Linq;
using GISharp.Lib.Gtk;
using NUnit.Framework;

namespace GISharp.Test.Gtk
{
    public class RgbaTests
    {
        [SetUp]
        public void SetUp() => GtkDisplay.InitOrIgnore();

        // (GDK's hash is a guint: as an int, negative for many)
        [Test]
        public void TestGetHashCode()
        {
            using var label = new Label("x");
            label.GetColor(out var color);
            using (color)
            {
                var hashes = Enumerable
                    .Range(0, 256)
                    .Select(i =>
                    {
                        Assert.That(color.Parse($"rgb({i}, {255 - i}, {i / 2})"));
                        return color.GetHashCode();
                    })
                    .ToArray();
                Assert.That(hashes, Has.Some.Negative);
                Assert.That(color.GetHashCode(), Is.EqualTo(hashes[^1]));
            }
        }
    }
}
