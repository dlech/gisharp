// SPDX-License-Identifier: MIT

using System;
using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.Runtime
{
    public class GTypeRegistryTests
    {
        struct Unregistered { }

        struct Registered { }

        // (a boxed default value of a struct with a GType, of its generated
        // registration, not made by reflection)
        [Test]
        public void TestStructFactory()
        {
            Assert.That(GTypeRegistry.TryNewStruct(typeof(Unregistered), out var none), Is.False);
            Assert.That(none, Is.Null);
            Assert.That(
                () => GTypeRegistry.AddStructFactory(typeof(string), static () => "x"),
                Throws.ArgumentException
            );
            GTypeRegistry.AddStructFactory(typeof(Registered), static () => default(Registered));
            Assert.That(GTypeRegistry.TryNewStruct(typeof(Registered), out var value), Is.True);
            Assert.That(value, Is.EqualTo(default(Registered)));
            // (a new box each time, which a copy is read into)
            GTypeRegistry.TryNewStruct(typeof(Registered), out var other);
            Assert.That(other, Is.Not.SameAs(value));
        }
    }
}
