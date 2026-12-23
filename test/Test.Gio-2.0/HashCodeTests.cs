// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using System.Linq;
using GISharp.Lib.Gio;
using NUnit.Framework;

namespace GISharp.Test.Gio
{
    // (the guint of the hash function is any 32 bits: about half of the hash
    // codes are negative)
    public class HashCodeTests
    {
        static readonly string[] names =
        [
            "edit-copy",
            "go-next",
            "folder",
            "document-open",
            "user-home",
            "list-add",
        ];

        [Test]
        public void TestThemedIcon()
        {
            var icons = names.ToDictionary(x => new ThemedIcon(x));
            Assert.That(icons.Keys.Select(x => x.GetHashCode()), Has.Some.Negative);
            foreach (var name in names)
            {
                Assert.That(icons[new ThemedIcon(name)], Is.EqualTo(name));
            }
        }

        [Test]
        public void TestFile()
        {
            int[] hashCodes() =>
                [.. names.Select(x => File.GetHashCode(IFile.NewForPath($"/tmp/{x}")))];
            Assert.That(hashCodes(), Has.Some.Negative);
            Assert.That(hashCodes(), Is.EqualTo(hashCodes()));
        }
    }
}
