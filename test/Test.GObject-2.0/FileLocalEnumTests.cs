// SPDX-License-Identifier: MIT

using GISharp.Lib.GObject;
using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.GObject
{
    // (GI1103's fix of a file-local enum: [GType] of a name, which registers)
    [GType("TestFileLocalEnum")]
    file enum FileLocalEnum
    {
        A,
        B,
    }

    public class FileLocalEnumTests
    {
        [Test]
        public void TestRegisters()
        {
            var gtype = typeof(FileLocalEnum).ToGType();
            Assert.That(gtype.Name, Is.EqualTo("TestFileLocalEnum"));
            Assert.That(gtype.IsA(GType.Enum), Is.True);
        }
    }
}
