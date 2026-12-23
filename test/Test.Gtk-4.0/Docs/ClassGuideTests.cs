// SPDX-License-Identifier: MIT

using System.IO;
using GISharp.Lib.GObject;
using GISharp.Lib.Gtk;
using NUnit.Framework;

namespace GISharp.Test.Gtk.Docs.ClassGuide;

public class ClassGuideTests
{
    [SetUp]
    public void SetUp() => GtkDisplay.InitOrIgnore();

    [Test]
    public void TestNamesInXml()
    {
        using var stream = typeof(ClassGuideTests).Assembly.GetManifestResourceStream(
            "ClassGuide.ui"
        )!;
        using var reader = new StreamReader(stream);
        using var builder = new Builder();
        builder.AddFromString(reader.ReadToEnd());
        var tank = (Tank)builder.GetObject("tank")!;
        Assert.That(tank.WaterLevel, Is.EqualTo(Level.VeryHigh));
        Assert.That(tank.MaxVolume, Is.EqualTo(500));
        // (a value without [GEnumMember]: its nick is the C# name)
        Assert.That(((Tank)builder.GetObject("other")!).WaterLevel, Is.EqualTo(Level.Normal));
        // (by the name given to [GEnumMember])
        Assert.That(((Tank)builder.GetObject("by-name")!).WaterLevel, Is.EqualTo(Level.VeryHigh));
        // (the GObject names)
        var tankClass = (ObjectClass)TypeClass.Get(typeof(Tank).ToGType());
        Assert.That(tankClass.FindProperty("WaterLevel"), Is.Not.Null);
        Assert.That(tankClass.FindProperty("max-volume"), Is.Not.Null);
        Assert.That(typeof(Level).ToGType().Name, Is.EqualTo("MyAppLevel"));
    }
}
