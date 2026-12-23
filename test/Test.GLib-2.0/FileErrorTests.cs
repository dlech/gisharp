// SPDX-License-Identifier: MIT

using GISharp.Lib.GLib;
using NUnit.Framework;

namespace GISharp.Test.GLib
{
    public class FileErrorTests
    {
        [Test]
        public void TestMatches()
        {
            using var keyFile = new KeyFile();
            var ex = Assert.Throws<Error.Exception>(() =>
                keyFile.LoadFromFile("/does/not/exist", KeyFileFlags.None)
            );
            Assert.That(ex!.Matches(FileError.Noent), Is.True);
            Assert.That(ex.Matches(FileError.Acces), Is.False);
            Assert.That(FileErrorDomain.Quark.ToString(), Is.EqualTo("g-file-error-quark"));
        }
    }
}
