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
        Bitset.Register();
        NotifyHandlerCallback.Register();
        Containers.Register();
    }

    [Test]
    public void TestHandWrittenProxy()
    {
        Assert.That(typeof(Bitset).ToGType().Name, Is.EqualTo("GtkBitset"));
        using var bitset = new Bitset();
        bitset.Add(3);
        bitset.Add(5);
        // (a GValue of it: wrapped by its factory)
        var value = new Value(typeof(Bitset).ToGType());
        value.Set(bitset);
        using var got = value.Get<Bitset>();
        Assert.That(got.Size, Is.EqualTo(2));
        value.Unset();
        // (an element of a container, by its element functions)
        using var array = new PtrArray<Bitset>();
        array.Add(bitset);
        Assert.That(array[0].Size, Is.EqualTo(2));
    }

    [Test]
    public void TestClosedGenericContainer()
    {
        // (a GValue of a GPtrArray, read as a PtrArray<Bitset>, by the
        // registered factory)
        using var array = new PtrArray<Bitset>();
        using var bitset = new Bitset();
        array.Add(bitset);
        var value = new Value(typeof(PtrArray).ToGType());
        value.Set(array);
        using var got = value.Get<PtrArray<Bitset>>();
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
