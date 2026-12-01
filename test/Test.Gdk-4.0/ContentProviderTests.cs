// SPDX-License-Identifier: MIT

using GISharp.Lib.Gdk;
using GISharp.Lib.GObject;
using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.Gdk
{
    public class ContentProviderTests
    {
        [Test]
        public void TestObjectValue()
        {
            using var provider = new ContentProvider(GType.String, "text");
            Assert.That(provider.GetValue(GType.String), Is.EqualTo("text"));
            Assert.That(provider.GetValue<string>(), Is.EqualTo("text"));
            Assert.That(provider.GetValue<string?>(), Is.EqualTo("text"));
            Assert.That(() => provider.GetValue<object>(), Throws.ArgumentException);
            // (the low level one needs a value of the type to get)
            var value = default(Value);
            Assert.That(() => provider.GetValue(ref value), Throws.ArgumentException);
        }

        [Test]
        public void TestGetValue()
        {
            var text = new Value(GType.String);
            text.Set("text");
            using var provider = new ContentProvider(text);
            text.Unset();

            // (ref: the value has the type that the caller wants)
            var value = new Value(GType.String);
            provider.GetValue(ref value);
            Assert.That(value.Get(), Is.EqualTo("text"));
            value.Unset();
        }
    }
}
