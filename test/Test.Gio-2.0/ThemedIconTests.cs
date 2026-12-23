// SPDX-License-Identifier: MIT
// Copyright (c) 2018-2021 David Lechner <david@lechnology.com>

using System;
using GISharp.Lib.Gio;
using GISharp.Lib.GLib;
using GISharp.Lib.GObject;
using GISharp.Runtime;
using NUnit.Framework;
using Object = GISharp.Lib.GObject.Object;

// (by GLib's names, which the check of required properties takes)
#pragma warning disable GI1302

namespace GISharp.Test.Gio
{
    public partial class ThemedIconTests
    {
        [Test]
        public void TestNewWithoutName()
        {
            // (one without a name crashes the process when it is used)
            var ex = Assert.Throws<ArgumentException>(() => new ThemedIcon(new() { }));
            Assert.That(
                ex!.Message,
                Does.StartWith(
                    "A 'GThemedIcon' can't be created without 'names' (Names) or 'name' (Name)"
                )
            );
            // (nor one of no names, which replace a name)
            Assert.Throws<ArgumentException>(() => new ThemedIcon(new() { Names = [] }));
            var ex2 = Assert.Throws<ArgumentException>(() =>
                new ThemedIcon(new() { Name = "edit-copy", Names = [] })
            );
            Assert.That(
                ex2!.Message,
                Does.StartWith("A 'GThemedIcon' can't be created with an empty 'names' (Names)")
            );
            Assert.Throws<ArgumentException>(() =>
                Object.CreateInstance<ThemedIcon>(
                    "names",
                    new Strv<Utf8>(System.Array.Empty<string>())
                )
            );
            // (an empty name, which GLib takes)
            using (var empty = new ThemedIcon(new() { Name = "" }))
            {
                Assert.That(empty.ToString(), Is.Not.Null);
            }
            // (by GLib's name, with its type)
            using (
                var prefixed = Object.CreateInstance<ThemedIcon>("GThemedIcon::name", "edit-copy")
            )
            {
                Assert.That(prefixed.ToString(), Does.Contain("edit-copy"));
            }
            using var icon = new ThemedIcon(new() { Name = "edit-copy" });
            Assert.That(icon.ToString(), Does.Contain("edit-copy"));
        }

        [Test]
        public void TestFileIOStreamByProperties()
        {
            // (GLib aborts the process of one without an output stream)
            var ex = Assert.Throws<ArgumentException>(() => new FileIOStream(new() { }));
            Assert.That(
                ex!.Message,
                Does.StartWith("A 'GFileIOStream' can't be created by its properties")
            );
        }

        [Test]
        public void TestNew()
        {
            using var icon = new ThemedIcon("name");
            var names = icon.Names.ToUnownedCPtrArray();
            Assert.That<string>(names[0], Is.EqualTo("name"));
            Assert.That(icon.UseDefaultFallbacks, Is.False);
        }

        [Test]
        public void TestSubclassConstructProperty()
        {
            // "name" is a construct-only property of GThemedIcon
            using var icon = TestThemedIcon.New("test");
            var names = icon.Names.ToUnownedCPtrArray();
            Assert.That<string>(names[0], Is.EqualTo("test"));
        }

        [GType]
        sealed partial class TestThemedIcon : ThemedIcon
        {
            public static TestThemedIcon New(string name) =>
#pragma warning disable GI1302 // (on purpose: a construct-only property by g_object_new())
                CreateInstance<TestThemedIcon>("name", name);
#pragma warning restore GI1302
        }

        [Test]
        public void TestNewFromNames()
        {
            Assert.That(() => new ThemedIcon(), Throws.ArgumentException);
            using var icon = new ThemedIcon("name1", "name2");
            var names = icon.Names.ToUnownedCPtrArray();
            Assert.That<string>(names[0], Is.EqualTo("name1"));
            Assert.That<string>(names[^1], Is.EqualTo("name2").Or.EqualTo("name2-symbolic"));
            Assert.That(icon.UseDefaultFallbacks, Is.False);
        }

        [Test]
        public void TestNewWithDefaultFallbacks()
        {
            using var icon = new ThemedIcon("name-one-two", useDefaultFallbacks: true);
            var names = icon.Names.ToUnownedCPtrArray();
            Assert.That<string>(names[0], Is.EqualTo("name-one-two"));
            Assert.That<string>(names[^1], Is.EqualTo("name").Or.EqualTo("name-symbolic"));
            Assert.That(icon.UseDefaultFallbacks, Is.True);
        }
    }
}
