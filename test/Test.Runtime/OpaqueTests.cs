// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.Runtime
{
    public class OpaqueTests
    {
        // doesn't own anything, so it can wrap any pointer
        sealed class TestOpaque : Opaque
        {
            public TestOpaque(IntPtr handle)
                : base(handle) { }
        }

        [Test]
        public void TestEqualsAndHashCode()
        {
            var a = new TestOpaque(0x10);
            var b = new TestOpaque(0x10);
            Assert.That(a, Is.EqualTo(b));
            Assert.That(a.GetHashCode(), Is.EqualTo(b.GetHashCode()));
            Assert.That(a, Is.Not.EqualTo(new TestOpaque(0x20)));
        }

        [Test]
        public void TestHashCodeDoesNotChangeOnDispose()
        {
            var a = new TestOpaque(0x10);
            var set = new HashSet<Opaque> { a };
            var hashCode = a.GetHashCode();

            a.Dispose();
            Assert.That(a.GetHashCode(), Is.EqualTo(hashCode));
            Assert.That(set.Remove(a), Is.True);
        }

        [Test]
        public void TestHashCodeDoesNotChangeOnTake()
        {
            var a = new TestOpaque(0x10);
            var hashCode = a.GetHashCode();
            Assert.That(a.Take(), Is.EqualTo((IntPtr)0x10));
            Assert.That(a.GetHashCode(), Is.EqualTo(hashCode));
        }

        [Test]
        public void TestDisposedObjectsAreOnlyEqualToThemselves()
        {
            var a = new TestOpaque(0x10);
            var b = new TestOpaque(0x20);
            a.Dispose();
            b.Dispose();
            Assert.That(a, Is.EqualTo(a));
            Assert.That(a, Is.Not.EqualTo(b));
        }

        // (wrapped by its factory, not by reflection: of one with none, an
        // error that names the registration)
        sealed class Unregistered : Opaque
        {
            public Unregistered(IntPtr handle, Transfer ownership)
                : base(handle) { }
        }

        sealed class Registered : Opaque
        {
            public Registered(IntPtr handle, Transfer ownership)
                : base(handle) { }
        }

        [Test]
        public void TestFactory()
        {
            Assert.That(
                () => Opaque.GetInstance<Unregistered>(0x10, Transfer.None),
                Throws
                    .TypeOf<NotSupportedException>()
                    .With.Message.Contains(
                        "Call Opaque.AddFactory(typeof(Unregistered), static (handle, ownership) => new Unregistered(handle, ownership))"
                    )
            );
            Assert.That(Opaque.TryGetFactory(typeof(Registered), out _), Is.False);
            Opaque.AddFactory(typeof(Registered), static (handle, ownership) =>
                new Registered(handle, ownership)
            );
            var obj = Opaque.GetInstance<Registered>(0x10, Transfer.None);
            Assert.That(obj.UnsafeHandle, Is.EqualTo((IntPtr)0x10));
            // (of the hand-written types, by their module initializers)
            Assert.That(Opaque.TryGetFactory(typeof(Utf8), out _), Is.True);
            Assert.That(Opaque.TryGetFactory(typeof(Filename), out _), Is.True);
            // (of a closed generic type, by its static constructor)
            Assert.That(Opaque.TryGetFactory(typeof(Boxed<int>), out _), Is.True);
        }
    }
}
