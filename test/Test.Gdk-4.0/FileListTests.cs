// SPDX-License-Identifier: MIT

using GISharp.Lib.Gdk;
using GISharp.Lib.Gio;
using GISharp.Lib.GObject;
using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.Gdk
{
    public class FileListTests
    {
        [Test]
        public void TestFiles()
        {
            var a = IFile.NewForPath("/a");
            var b = IFile.NewForPath("/b");
            using var list = new FileList(a, b);
            Assert.That(list.Files, Is.EqualTo(new[] { a, b }));
            // (a new array)
            list.Files[0] = b;
            Assert.That(list.Files[0], Is.SameAs(a));

            Assert.That(() => new FileList(), Throws.ArgumentException);
            Assert.That(() => new FileList((IFile[])null!), Throws.ArgumentNullException);
            Assert.That(() => new FileList(a, null!), Throws.ArgumentException);
        }

        [Test]
        public void TestInValue()
        {
            // (as the value of a drop or of a clipboard)
            using var list = new FileList(IFile.NewForPath("/a"));
            using var provider = new ContentProvider(typeof(FileList).ToGType(), list);
            using var value = provider.GetValue<FileList>();
            Assert.That(value.Files[0].Path?.ToString(), Is.EqualTo("/a"));
        }
    }
}
