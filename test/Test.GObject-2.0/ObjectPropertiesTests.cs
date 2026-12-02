// SPDX-License-Identifier: MIT

using System;
using GISharp.Lib.GObject;
using GISharp.Runtime;
using NUnit.Framework;
using Object = GISharp.Lib.GObject.Object;

namespace GISharp.Test.GObject
{
    public class ObjectPropertiesTests
    {
        [Test]
        public void TestClassDefinedInCSharp()
        {
            // (GLib calls back into it while creating it: not yet)
            Assert.That(
                () => new TestObjectWithProperties(),
                Throws.TypeOf<NotSupportedException>()
            );
        }

        [Test]
        public void TestCreateInstanceOddParameters()
        {
            Assert.That(
                // (a property that exists, without its value)
                () => Object.CreateInstance<Binding>("source"),
                Throws.ArgumentException
            );
        }

        [Test]
        public void TestPropertyValuesWith()
        {
            // (a new instance each time, so copies don't share their values)
            var one = Object.PropertyValues.With(null, "a", 1);
            var two = Object.PropertyValues.With(one, "b", 2);
            Assert.That(two, Is.Not.SameAs(one));
            Assert.That(
                () => Object.PropertyValues.With(one, null!, 3),
                Throws.ArgumentNullException
            );
        }

        [GType]
        sealed class TestObjectWithProperties : Object
        {
            public TestObjectWithProperties()
                : base(PropertyValues.Empty) { }

            public TestObjectWithProperties(IntPtr handle, Transfer ownership)
                : base(handle, ownership) { }
        }
    }
}
