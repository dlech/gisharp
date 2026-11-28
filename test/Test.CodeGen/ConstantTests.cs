// SPDX-License-Identifier: MIT

using System.Globalization;
using GISharp.CodeGen.Syntax;
using NUnit.Framework;

namespace GISharp.Test.CodeGen
{
    public class ConstantTests
    {
        [Test]
        [SetCulture("de-DE")]
        public void TestFloatingPointValuesDoNotDependOnLocale()
        {
            // "," is the decimal separator in German
            Assert.That(
                ConstantExtensions.GetValueAsLiteralExpression("double", "2.5").Token.Value,
                Is.EqualTo(2.5)
            );
            Assert.That(
                ConstantExtensions.GetValueAsLiteralExpression("float", "0.25").Token.Value,
                Is.EqualTo(0.25f)
            );
            Assert.That(CultureInfo.CurrentCulture.Name, Is.EqualTo("de-DE"));
        }
    }
}
