// SPDX-License-Identifier: MIT
// Copyright (c) 2019-2021 David Lechner <david@lechnology.com>

using GISharp.Lib.GLib;
using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.GLib
{
    [TestOf(typeof(VariantParseError))]
    public class VariantParseErrorTests
    {
        [Test]
        public void TestQuark()
        {
            Assert.That(
                default(VariantParseError).GetGErrorDomain(),
                Is.EqualTo(VariantParseErrorDomain.Quark)
            );
        }

        [Test]
        public void TestPrintContext()
        {
            const string badSourceStr = "(1, 2, 3, 'abc";
            using var err = new Error(TestError.Failed, "test");
            Assert.That(
                () => VariantParseErrorDomain.PrintContext(err, badSourceStr),
                Throws.ArgumentException
            );

            var exception = Assert.Throws<Error.Exception>(() =>
                Variant.Parse(null, badSourceStr)
            )!;
            Assert.That(exception.Matches(VariantParseError.UnterminatedStringConstant));
            Assert.That(
                VariantParseErrorDomain.PrintContext(exception.Error, badSourceStr),
                Is.Not.Null
            );
        }
    }
}
