// SPDX-License-Identifier: MIT
// Copyright (c) 2018-2021 David Lechner <david@lechnology.com>

using System;
using GISharp.Lib.Gio;
using NUnit.Framework;

namespace GISharp.Test.Gio
{
    public class FileAttributeInfoListTests
    {
        [Test]
        public void TestNew()
        {
            using var list = new FileAttributeInfoList();
            Assert.That(list.Count, Is.Zero);
        }

        [Test]
        public void TestDup()
        {
            using var list = new FileAttributeInfoList();
            using var list2 = list.Dup();
            Assert.That(list.UnsafeHandle, Is.Not.EqualTo(list2.UnsafeHandle));
        }

        [Test]
        public void TestLookup()
        {
            using var list = new FileAttributeInfoList();
            // (false, not a reference to NULL)
            Assert.That(list.TryLookup("test", out _), Is.False);
            list.Add("test", FileAttributeType.Boolean, FileAttributeInfoFlags.None);
            Assert.That(list.TryLookup("test", out var info), Is.True);
            Assert.That(info.Name, Is.EqualTo("test"));
        }

        [Test]
        public unsafe void TestInfoOutlivesList()
        {
            FileAttributeInfo info1,
                info2;
            using (var list = new FileAttributeInfoList())
            {
                list.Add("test", FileAttributeType.Boolean, FileAttributeInfoFlags.None);
                info1 = list[0];
                Assert.That(list.TryLookup("test", out info2), Is.True);
                // (the name, the first field, is not the one of the list)
                var listName = *(IntPtr*)
                    ((FileAttributeInfoList.UnmanagedStruct*)list.UnsafeHandle)->Infos;
                Assert.That(*(IntPtr*)&info1, Is.Not.EqualTo(listName));
                Assert.That(*(IntPtr*)&info2, Is.Not.EqualTo(listName));
            }
            // (the names are not the ones of the list, which is freed)
            Assert.That(info1.Name, Is.EqualTo("test"));
            Assert.That(info2.Name, Is.EqualTo("test"));
        }

        [Test]
        public void TestAdd()
        {
            using var list = new FileAttributeInfoList
            {
                { "test", FileAttributeType.Boolean, FileAttributeInfoFlags.None },
            };
            Assert.That(list.Count, Is.EqualTo(1));
        }
    }
}
