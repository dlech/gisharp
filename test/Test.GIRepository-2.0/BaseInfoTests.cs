// SPDX-License-Identifier: MIT
// Copyright (c) 2015-2021 David Lechner <david@lechnology.com>

using System;
using System.Linq;
using GISharp.Lib.GIRepository;
using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.GIRepository
{
    public class BaseInfoTests
    {
        IndexedCollection<BaseInfo> infos = default!;

        [OneTimeSetUp]
        public void TestGetDefault()
        {
            // The default repository is process global, so we must initialize it only once.
            // It will be used all of the tests
            Repository.Default.Require("GLib", "2.0");
            infos = Repository.Default.GetInfos("GLib");
        }

        [Test]
        public void TestEqual()
        {
            var info1 = infos[0];
            var info2 = Repository.Default.FindByName("GLib", info1.Name.ToString());
            // want to make sure that we compare by value and not by reference
            Assume.That(ReferenceEquals(info1, info2), Is.False);
            Assert.That(info1, Is.EqualTo(info2));
            Assert.That(info1 == info2, Is.True);
            Assert.That(info1 != info2, Is.False);

            info2 = infos[1];
            Assert.That(info1, Is.Not.EqualTo(info2));
            Assert.That(info1 == info2, Is.False);
            Assert.That(info1 != info2, Is.True);

            // Assert.That(info1 == null, Is.False);
            // Assert.That(info1 != null, Is.True);
            // Assert.That(null == info1, Is.False);
            // Assert.That(null != info1, Is.True);

            // Assert.That(default == default(BaseInfo?), Is.True);
            // Assert.That(default != default(BaseInfo?), Is.False);
        }

        // A well-known entry; the order of infos depends on the GLib version.
        static BaseInfo FindMajorVersion() =>
            Repository.Default.FindByName("GLib", "MAJOR_VERSION");

        [Test]
        public void TestGetType()
        {
            using var info = FindMajorVersion();
            Assert.That(info.InfoType, Is.EqualTo(InfoType.Constant));
        }

        [Test]
        public void TestGetNameSpace()
        {
            using var info = FindMajorVersion();
            Assert.That<string>(info.Namespace, Is.EqualTo("GLib"));
        }

        [Test]
        public void TestGetName()
        {
            using var info = FindMajorVersion();
            Assert.That<string?>(info.Name, Is.EqualTo("MAJOR_VERSION"));
        }

        [Test]
        public void TestGetAttribute()
        {
            // TODO: Need to figure out how to add attributes.
            //Assert.That (infos.First ().GetAttribute("type"), Is.EqualTo (""));
        }

        [Test]
        public void TestIterateAttributes()
        {
            // TODO: Need to figure out how to add attributes.
            foreach (var info in infos)
            {
                foreach (var pair in info.Attributes)
                {
                    Console.WriteLine(pair.Key, pair.Value);
                }
            }
        }

        [Test]
        public void TestGetContainer()
        {
            var function = infos.OfType<FunctionInfo>().First(x => x.Args.Count > 0);
            var arg = function.Args[0];
            var container = arg.Container;
            Assert.That(container, Is.EqualTo(function));
        }

        [Test]
        public void TestIsDeprecated()
        {
            var count = infos.Count(i => i.IsDeprecated == true);
            Assert.That(count, Is.GreaterThan(0));
        }

        // (a Typelib is wrapped by its generated factory: it has no GType)
        [Test]
        public void TestTypelib()
        {
            using var info = Repository.Default.FindByName("GLib", "Variant");
            Assert.That(info, Is.Not.Null);
            Assert.That(info!.Typelib, Is.Not.Null);
        }
    }
}
