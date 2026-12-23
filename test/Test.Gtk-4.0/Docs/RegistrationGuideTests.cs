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
        ScrollInfo.Register();
        NotifyHandlerCallback.Register();
        Containers.Register();
    }

    [Test]
    public void TestHandWrittenProxy()
    {
        Assert.That(typeof(ScrollInfo).ToGType().Name, Is.EqualTo("GtkScrollInfo"));
        using var info = new ScrollInfo { EnableHorizontal = true };
        // (a GValue of it: wrapped by its factory)
        var value = new Value(typeof(ScrollInfo).ToGType());
        value.Set(info);
        using var got = value.Get<ScrollInfo>();
        Assert.That(got.EnableHorizontal, Is.True);
        value.Unset();
        // (an element of a container, by its element functions)
        using var array = new PtrArray<ScrollInfo>();
        array.Add(info);
        Assert.That(array[0].EnableHorizontal, Is.True);
    }

    [Test]
    public void TestClosedGenericContainer()
    {
        // (a GValue of a GPtrArray, read as a PtrArray<ScrollInfo>, by the
        // registered factory)
        using var array = new PtrArray<ScrollInfo>();
        using var info = new ScrollInfo();
        array.Add(info);
        var value = new Value(typeof(PtrArray).ToGType());
        value.Set(array);
        using var got = value.Get<PtrArray<ScrollInfo>>();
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
