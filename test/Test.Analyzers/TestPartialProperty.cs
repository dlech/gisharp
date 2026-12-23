// SPDX-License-Identifier: MIT

using System;
using System.Globalization;
using System.Linq;
using NUnit.Framework;

namespace GISharp.Test.Analyzers
{
    // a partial [GProperty] property, which the generator implements (its
    // field, of its [DefaultValue], and its accessors, whose set accessor
    // calls Notify() of its GObject name when the value changes)
    public class TestPartialProperty
    {
        const string Usings = """
            using System;
            using System.ComponentModel;
            using GISharp.Runtime;

            """;

        static string[] Run(string source) =>
            TestGTypeClassGenerator
                .RunWithRules(Usings + source)
                .Diagnostics.Where(x =>
                    x.Severity >= Microsoft.CodeAnalysis.DiagnosticSeverity.Warning
                )
                .Select(x => $"{x.Id}: {x.GetMessage(CultureInfo.InvariantCulture)}")
                .ToArray();

        // | partial property                                         | result |
        // |----------------------------------------------------------|--------|
        // | [DefaultValue(21.0)] double { get; set; }                | field = 21, set notifies "Number" |
        // | [DefaultValue("abc")] string { get; set; }               | the same, "abc" |
        // | int { get; private set; }                                | private set, notifies |
        // | int { get; init; }                                       | init, no notify |
        // | virtual int { get; set; }                                | virtual |
        // | [GProperty("my-name")] int { get; set; }                 | notifies "my-name" |
        // | string { get; set; }, no [DefaultValue]                  | GI1006 (partial) |
        // | string? { get; set; }, no [DefaultValue]                 | none |
        // | int { get; set; } with the user's implementing part      | none generated (no CS0102 / CS9250) |
        [Test]
        public void TestGenerated()
        {
            var (source, diagnostics) = TestGTypeClassGenerator.RunWithRules(
                Usings
                    + """
                    [GType]
                    partial class Holder : GISharp.Lib.GObject.Object
                    {
                        [GProperty]
                        [DefaultValue(21.0)]
                        public partial double Number { get; set; }

                        [GProperty]
                        [DefaultValue("abc")]
                        public partial string Label { get; set; }

                        [GProperty]
                        public partial int Count { get; private set; }

                        [GProperty]
                        public partial int Once { get; init; }

                        [GProperty]
                        public virtual partial int Virt { get; set; }

                        [GProperty("my-name")]
                        public partial int Named { get; set; }

                        [GProperty]
                        public partial string? Maybe { get; set; }
                    }
                    """
            );
            Assert.That(
                diagnostics.Where(x =>
                    x.Severity >= Microsoft.CodeAnalysis.DiagnosticSeverity.Warning
                ),
                Is.Empty,
                source
            );
            Assert.That(source, Does.Contain("private double __gs_Number = (double)(21D);"));
            Assert.That(source, Does.Contain("private string __gs_Label = \"abc\";"));
            Assert.That(source, Does.Contain("this.Notify(\"Number\");"));
            Assert.That(source, Does.Contain("this.Notify(\"my-name\");"));
            Assert.That(source, Does.Contain("private set { if (!"));
            Assert.That(source, Does.Contain("init => this.__gs_Once = value;"));
            Assert.That(source, Does.Contain("public virtual partial int @Virt"));
        }

        [Test]
        public void TestNotInitialized()
        {
            Assert.That(
                Run(
                    """
                    [GType]
                    partial class Holder : GISharp.Lib.GObject.Object
                    {
                        [GProperty]
                        public partial string Label { get; set; }
                    }
                    """
                ),
                Is.EqualTo(
                    new[]
                    {
                        "GI1006: 'Label' of 'Holder' is partial with no [DefaultValue] of a value, so it is null until it is set (as in an object that GLib creates): give it [DefaultValue(…)] of a value, or make it nullable",
                    }
                )
            );
        }

        [Test]
        public void TestOwnImplementation()
        {
            Assert.That(
                Run(
                    """
                    [GType]
                    partial class Holder : GISharp.Lib.GObject.Object
                    {
                        int count;

                        [GProperty]
                        public partial int Count { get; set; }

                        public partial int Count { get => count; set => count = value; }
                    }
                    """
                ),
                Is.Empty
            );
        }
    }
}
