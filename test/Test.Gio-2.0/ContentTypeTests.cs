// SPDX-License-Identifier: MIT

using System.Linq;
using GISharp.Lib.Gio;
using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.Gio;

public class ContentTypeTests
{
    [Test]
    public void TestGuess()
    {
        var type = ContentType.Guess("a.txt", default, out var isUncertain);
        Assert.That(type, Is.EqualTo("text/plain"));
        Assert.That(isUncertain, Is.False);
        // (by what is in it)
        type = ContentType.Guess(null, "#!/bin/sh\n"u8, out _);
        Assert.That(ContentType.CanBeExecutable(type));
        Assert.That(ContentType.IsA(type, "text/plain"));
    }

    [Test]
    public void TestDescriptionAndIcon()
    {
        Assert.That(ContentType.GetDescription("text/plain"), Is.Not.Empty);
        Assert.That(ContentType.GetMimeType("text/plain"), Is.EqualTo("text/plain"));
        Assert.That(ContentType.FromMimeType("text/plain"), Is.EqualTo("text/plain"));
        Assert.That(ContentType.GetGenericIconName("text/plain"), Is.EqualTo("text-x-generic"));
        using var icon = ContentType.GetIcon("text/plain");
        Assert.That(((ThemedIcon)icon).Names.ToStringArray(), Does.Contain("text-plain"));
        Assert.That(ContentType.IsUnknown("application/octet-stream"));
    }

    [Test]
    public void TestRegistered()
    {
        using var types = ContentType.Registered;
        Assert.That(types.Select(x => x.ToString()), Does.Contain("text/plain"));
    }
}
