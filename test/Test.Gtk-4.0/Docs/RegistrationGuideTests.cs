// SPDX-License-Identifier: MIT

using GISharp.Lib.GLib;
using GISharp.Lib.GObject;
using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.Gtk.Docs.RegistrationGuide;

public class RegistrationGuideTests
{
    [SetUp]
    public void SetUp() => GtkDisplay.InitOrIgnore();

    [OneTimeSetUp]
    public void Register()
    {
        Stroke.Register();
        NotifyHandlerCallback.Register();
        Containers.Register();
    }

    [Test]
    public void TestHandWrittenProxy()
    {
        Assert.That(typeof(Stroke).ToGType().Name, Is.EqualTo("GskStroke"));
        using var stroke = new Stroke(2);
        // (a GValue of it: wrapped by its factory)
        var value = new Value(typeof(Stroke).ToGType());
        value.Set(stroke);
        using var got = value.Get<Stroke>();
        Assert.That(got.LineWidth, Is.EqualTo(2));
        value.Unset();
        // (an element of a container, by its element functions)
        using var array = new PtrArray<Stroke>();
        array.Add(stroke);
        Assert.That(array[0].LineWidth, Is.EqualTo(2));
    }

    [Test]
    public void TestClosedGenericContainer()
    {
        // (a GValue of a GPtrArray, read as a PtrArray<Stroke>, by the
        // registered factory)
        using var array = new PtrArray<Stroke>();
        using var stroke = new Stroke(1);
        array.Add(stroke);
        var value = new Value(typeof(PtrArray).ToGType());
        value.Set(array);
        using var got = value.Get<PtrArray<Stroke>>();
        Assert.That(got, Has.Count.EqualTo(1));
        value.Unset();
    }

    [Test]
    public void TestSignalCallback()
    {
        // (Signal.Connect<T>() of the delegate type with its callback)
        using var label = new GISharp.Lib.Gtk.Label("");
        string? changed = null;
        Signal.Connect<NotifyHandler>(label, "notify::label", (sender, pspec) =>
            changed = pspec.Name
        );
        label.SetProperty("label", "new");
        Assert.That(changed, Is.EqualTo("label"));
    }
}
