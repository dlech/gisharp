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
            Assert.That(source, Does.Contain("private set { var changed = !"));
            Assert.That(source, Does.Contain("init => this.__gs_Once = value;"));
            Assert.That(source, Does.Contain("public virtual partial int @Virt"));
        }

        [Test]
        public void TestOverride()
        {
            // (an override of a [GProperty] property, which inherits it)
            var (source, diagnostics) = TestGTypeClassGenerator.RunWithRules(
                Usings
                    + """
                    [GType]
                    partial class Par : GISharp.Lib.GObject.Object
                    {
                        [GProperty]
                        public virtual partial long Number { get; set; }
                    }

                    [GType]
                    sealed partial class Kid : Par
                    {
                        public override partial long Number { get; set; }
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
            Assert.That(source, Does.Contain("public override partial long @Number"));
        }

        [Test]
        public void TestGetOnlyAndOverrideOfDefault()
        {
            // (not CS0649 of a get-only one; not GI1006 of an override of a
            // string whose parent's [DefaultValue] it starts as)
            Assert.That(
                Run(
                    """
                    [GType]
                    partial class Par : GISharp.Lib.GObject.Object
                    {
                        [GProperty] public partial int ReadOnly { get; }

                        [GProperty, DefaultValue("a")] public virtual partial string Name { get; set; }
                    }

                    [GType]
                    sealed partial class Kid : Par
                    {
                        public override partial string Name { get; set; }
                    }
                    """
                ),
                Is.Empty
            );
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

        // GI1220 of a [GProperty] property with an auto set accessor (not
        // init, construct-only, abstract, or of a hand-written set
        // accessor), GI1221 of an initializer of a partial one (with CS8050)
        //
        // | property                                     | result |
        // |----------------------------------------------|--------|
        // | int { get; set; }                            | GI1220: declare it partial |
        // | int { get; private set; } = 5                | GI1220: partial, { get; private set; }, [DefaultValue(5)] |
        // | int { get; set; } = Compute()                | GI1220: a backing field initialized to it, and the accessors |
        // | int { get; init; }; Construct = Only; abstract; set { … } | none |
        // | partial int { get; set; } = 5                | GI1221: [DefaultValue(5)] (and CS8050) |
        [TestCase(
            "[GProperty] public int Count { get; set; }",
            "GI1220: 'Count' has an auto set accessor, which doesn't emit notify when the value changes (in C#, or by GLib): declare it 'public partial int Count { get; set; }', which the generator implements, with notify"
        )]
        [TestCase(
            "[GProperty] public int Count { get; private set; } = 5;",
            "GI1220: 'Count' has an auto set accessor, which doesn't emit notify when the value changes (in C#, or by GLib): declare it 'public partial int Count { get; private set; }', which the generator implements, with notify, without '= 5', and with [DefaultValue(5)], which the generator initializes it to"
        )]
        [TestCase(
            "static int Compute() => 5; [GProperty] public int Count { get; set; } = Compute();",
            "GI1220: 'Count' has an auto set accessor, which doesn't emit notify when the value changes (in C#, or by GLib): give it a backing field _count = Compute(), 'get => _count;' and 'set { if (!System.Collections.Generic.EqualityComparer<int>.Default.Equals(_count, value)) { _count = value; Notify(\"Count\"); } }'"
        )]
        [TestCase(
            "const bool Default = true; [GProperty] public bool On { get; set; } = !Default;",
            "GI1220: 'On' has an auto set accessor, which doesn't emit notify when the value changes (in C#, or by GLib): declare it 'public partial bool On { get; set; }', which the generator implements, with notify, without '= !Default', and with [DefaultValue(!Default)], which the generator initializes it to"
        )]
        [TestCase(
            "const bool Default = true; [GProperty] [DefaultValue(!Default)] public partial bool On { get; set; }",
            ""
        )]
        [TestCase("[GProperty] public int Count { get; init; }", "")]
        [TestCase(
            "[GProperty(Construct = GPropertyConstruct.Only)] public int Count { get; set; }",
            ""
        )]
        [TestCase(
            "int count; [GProperty] public int Count { get => count; set { count = value; Notify(\"Count\"); } }",
            ""
        )]
        [TestCase(
            "[GProperty] public partial int Count { get; set; } = 5;",
            "CS8050\nGI1221: 'Count' is partial, which the generator implements, and can't have an initializer (CS8050): remove '= 5', and give it [DefaultValue(5)], which the generator initializes it to"
        )]
        // (the fixes, followed)
        [TestCase(
            "[GProperty] [DefaultValue(5)] public partial int Count { get; private set; }",
            ""
        )]
        [TestCase(
            "static int Compute() => 5; int _count = Compute(); [GProperty] public int Count { get => _count; set { if (!System.Collections.Generic.EqualityComparer<int>.Default.Equals(_count, value)) { _count = value; Notify(\"Count\"); } } }",
            ""
        )]
        public void TestAutoSetter(string members, string expected)
        {
            var diagnostics = TestGTypeClassGenerator
                .RunWithRules(
                    Usings
                        + $$"""
                        [GType]
                        sealed partial class Holder : GISharp.Lib.GObject.Object
                        {
                            {{members}}
                        }
                        """
                )
                .Diagnostics.Where(x =>
                    x.Severity >= Microsoft.CodeAnalysis.DiagnosticSeverity.Warning
                )
                .Select(x =>
                    x.Id.StartsWith("CS", StringComparison.Ordinal)
                        ? x.Id
                        : $"{x.Id}: {x.GetMessage(CultureInfo.InvariantCulture)}"
                )
                .Order(StringComparer.Ordinal);
            Assert.That(string.Join("\n", diagnostics), Is.EqualTo(expected));
        }

        [Test]
        public void TestAutoSetterOfAbstract()
        {
            Assert.That(
                Run(
                    """
                    [GType]
                    abstract partial class Holder : GISharp.Lib.GObject.Object
                    {
                        [GProperty]
                        public abstract int Count { get; set; }
                    }
                    """
                ),
                Is.Empty
            );
        }
    }
}
