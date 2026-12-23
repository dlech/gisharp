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
        // (of no name in [GType], private, in a class that isn't partial,
        // which the generated code can't name: by its runtime name)
        sealed class Outer
        {
            [GType]
            [System.Flags]
            enum Inner
            {
                None = 0,

                [GEnumMember("inner-x", "x")]
                X = 1,
            }

            public static GType GType => typeof(Inner).ToGType();
        }

        [Test]
        public void TestPrivateNested()
        {
            var gtype = Outer.GType;
            Assert.That(
                gtype.Name,
                Is.EqualTo("GISharp-Test-GObject-FileLocalEnumTests+Outer+Inner")
            );
            Assert.That(gtype.IsA(GType.Flags), Is.True);
            using var flagsClass = (FlagsClass)TypeClass.Get(gtype);
            Assert.That(Flags.TryGetFirstValue(flagsClass, 1, out var value), Is.True);
            Assert.That(value.Value, Is.EqualTo(1));
            Assert.That<string>(value.Name, Is.EqualTo("inner-x"));
            Assert.That<string>(value.Nick, Is.EqualTo("x"));
        }

        [Test]
        public void TestRegisters()
        {
            var gtype = typeof(FileLocalEnum).ToGType();
            Assert.That(gtype.Name, Is.EqualTo("TestFileLocalEnum"));
            Assert.That(gtype.IsA(GType.Enum), Is.True);
        }
    }
}
