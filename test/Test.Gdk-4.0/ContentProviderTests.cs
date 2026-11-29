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
