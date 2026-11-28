// SPDX-License-Identifier: MIT

using System.Runtime.CompilerServices;
using GISharp.Lib.Gio;
using NUnit.Framework;

namespace GISharp.Test.Gio
{
    public class AsyncInitableTests
    {
        [Test]
        public void TestTypeInitializer()
        {
            Assert.That(
                () => RuntimeHelpers.RunClassConstructor(typeof(IAsyncInitable).TypeHandle),
                Throws.Nothing
            );
        }
    }
}
