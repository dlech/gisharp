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

        // (of a type of no constants, as Variant: no [DefaultValue] of its
        // type exists, nor does one of another type initialize it; a string
        // of another type is GI1214's, whose fix first)
        [Test]
        public void TestNotInitializedNoConstant()
        {
            var diagnostics = Run(
                """
                [GType]
                partial class Holder : GISharp.Lib.GObject.Object
                {
                    [GProperty]
                    public partial GISharp.Lib.GLib.Variant V { get; set; }

                    [GProperty, DefaultValue("x")]
                    public partial GISharp.Lib.GLib.Variant W { get; set; }

                    [GProperty, DefaultValue(1)]
                    public partial string S { get; set; }
                }
                """
            );
            Assert.That(
                diagnostics.Where(x => x.StartsWith("GI1006", StringComparison.Ordinal)),
                Is.EquivalentTo(
                    new[]
                    {
                        "GI1006: 'V' of 'Holder' is partial and can't be null, but it is null until it is set (as in an object that GLib creates), and no [DefaultValue] of its type exists: make it nullable",
                        "GI1006: 'W' of 'Holder' is partial and can't be null, but it is null until it is set (as in an object that GLib creates), and no [DefaultValue] of its type exists: make it nullable",
                    }
                ),
                string.Join("\n", diagnostics)
            );
            // (followed: nullable, without [DefaultValue])
            Assert.That(
                Run(
                    """
                    [GType]
                    partial class Holder : GISharp.Lib.GObject.Object
                    {
                        [GProperty]
                        public partial GISharp.Lib.GLib.Variant? V { get; set; }
                    }
                    """
                ),
                Is.Empty
            );
        }

        // (GI1006 once, of the property whose fix it is: not of an override
        // of a generated partial (the parent's has it); not next to GI1214
        // or GI1212, whose fix first; of [DefaultValue(null)], which leaves
        // it null)
        [Test]
        public void TestNotInitializedOnce()
        {
            var diagnostics = Run(
                """
                [GType]
                partial class Par : GISharp.Lib.GObject.Object
                {
                    [GProperty]
                    public virtual partial GISharp.Lib.GLib.Variant PV { get; set; }

                    [GProperty, DefaultValue(1)]
                    public virtual partial string PW { get; set; }
                }

                [GType]
                sealed partial class Kid : Par
                {
                    public override partial GISharp.Lib.GLib.Variant PV { get; set; }

                    public override partial string PW { get; set; }
                }

                [GType]
                partial class GrandP : GISharp.Lib.GObject.Object
                {
                    public virtual string W { get; set; } = "";
                }

                [GType]
                sealed partial class KidP : GrandP
                {
                    [GProperty]
                    public override partial string W { get; set; }
                }

                [GType]
                partial class NulP : GISharp.Lib.GObject.Object
                {
                    [GProperty]
                    public virtual partial string? X { get; }
                }

                // (of an override of a parent that can be null, which has none)
                [GType]
                sealed partial class NulK : NulP
                {
                    public override partial string X { get; }
                }

                // (of an array, GI1214; and the GI1006 of the others of the class)
                [GType]
                sealed partial class Arr : GISharp.Lib.GObject.Object
                {
                    [GProperty, DefaultValue(new[] { "a" })]
                    public partial string A { get; set; }

                    [GProperty]
                    public partial string B { get; set; }
                }

                [GType]
                sealed partial class Nulls : GISharp.Lib.GObject.Object
                {
                    [GProperty, DefaultValue(null)]
                    public partial string S { get; set; }

                    [GProperty, DefaultValue(null)]
                    public partial string? T { get; set; }
                }
                """
            );
            Assert.That(
                diagnostics.Select(x => x[..6] + " " + x.Split('\'')[1] + " " + x.Split('\'')[3]),
                Is.EquivalentTo(
                    new[]
                    {
                        "GI1006 PV Par",
                        "GI1214 PW int",
                        "GI1212 W GrandP.W",
                        "GI1006 S Nulls",
                        "GI1006 X NulK",
                        "GI1214 A string[]",
                        "GI1006 B Arr",
                    }
                ),
                string.Join("\n", diagnostics)
            );
        }

        // (of an implementation of an interface's property, of a
        // [DefaultValue] of another type, which has GI1213, not GI1214)
        [Test]
        public void TestNotInitializedInterface()
        {
            var diagnostics = Run(
                """
                [GType]
                sealed partial class ActA : GISharp.Lib.GObject.Object, GISharp.Lib.Gio.IActionImplementation
                {
                    public bool Enabled => true;
                    public GISharp.Lib.GLib.VariantType? ParameterType => null;
                    public GISharp.Lib.GLib.VariantType? StateType => null;
                    public GISharp.Lib.GLib.Variant? State => null;
                    void GISharp.Lib.Gio.IActionImplementation.DoActivate(GISharp.Lib.GLib.Variant? parameter) { }
                    void GISharp.Lib.Gio.IActionImplementation.DoChangeState(GISharp.Lib.GLib.Variant value) { }
                    bool GISharp.Lib.Gio.IActionImplementation.DoGetEnabled() => true;
                    GISharp.Runtime.UnownedUtf8 GISharp.Lib.Gio.IActionImplementation.DoGetName() => default;
                    GISharp.Lib.GLib.VariantType? GISharp.Lib.Gio.IActionImplementation.DoGetParameterType() => null;
                    GISharp.Lib.GLib.Variant? GISharp.Lib.Gio.IActionImplementation.DoGetState() => null;
                    GISharp.Lib.GLib.Variant? GISharp.Lib.Gio.IActionImplementation.DoGetStateHint() => null;
                    GISharp.Lib.GLib.VariantType? GISharp.Lib.Gio.IActionImplementation.DoGetStateType() => null;

                    [GProperty, DefaultValue(1)]
                    public partial string Name { get; }
                }
                """
            );
            Assert.That(
                diagnostics.Where(x => x.StartsWith("GI1006", StringComparison.Ordinal)),
                Has.Exactly(1).StartsWith("GI1006: 'Name' of 'ActA'"),
                string.Join("\n", diagnostics)
            );
        }

        // GI1006 of a partial property whose ParamSpec isn't its own (of the
        // property that it overrides or implements), whose [DefaultValue]
        // fix is the owner's, not its own:
        //
        // | property (string, can't be null)                     | GI1006 fix |
        // |------------------------------------------------------|------------|
        // | owns its ParamSpec                                   | [DefaultValue], or nullable |
        // | overrides a generated partial of source, not null    | none (the parent's GI1006, or its initializer) |
        // | overrides a generated partial of source, nullable    | nullable, or implement it |
        // | overrides one of a C# implementation, nullable, get  | nullable, or implement it |
        // | overrides one, nullable, of a set accessor           | nullable (implementing it not null is CS8765) |
        // | overrides one, nullable, of a set accessor, by a get | nullable, or implement it (no setter, no CS8765) |
        // | overrides a nullable one, implementing an interface's | implement it (nullable is CS8766 of the interface's) |
        // |   that can't be null (its class's own implementation) |            |
        // | overrides one, not null, of a set accessor (CS8764)  | implement it |
        // | overrides one, not null, of an init accessor         | implement it, no set accessor (CS8853) |
        // | overrides a parent's implementation of an interface's | implement it (of the parent's, not null) |
        // | overrides one of a library, of [DefaultValue] of int | implement it (F4) |
        // | overrides one of a library, of [DefaultValue("a")]   | none ("a") |
        // | implements an interface's, nullable                  | nullable, or implement it |
        // | implements an interface's, not null (CS8766)         | implement it |
        // | implements one, of [DefaultValue("a")] (GI1213)      | implement it, next to GI1213 |
        // | G (string?) <- P (string) <- K (string)              | of P, not K (of P's) |
        [Test]
        public void TestNotInitializedNotOwner()
        {
            var library = TestGTypeClassGenerator.Library(
                Usings
                    + """
                    namespace Lib
                    {
                        [GType("TestNotOwnerLibA")]
                        public partial class LibA : GISharp.Lib.GObject.Object
                        {
                            [GProperty, DefaultValue(1)]
                            public virtual partial string X { get; set; }
                        }

                        [GType("TestNotOwnerLibB")]
                        public partial class LibB : GISharp.Lib.GObject.Object
                        {
                            [GProperty, DefaultValue("a")]
                            public virtual partial string X { get; set; }
                        }
                    }
                    """
            );
            var diagnostics = TestGTypeClassGenerator
                .RunWithRules(
                    Usings
                        + """
                        [GType]
                        partial class GPa : GISharp.Lib.GObject.Object
                        {
                            [GProperty]
                            public virtual partial string? X { get; }
                        }

                        [GType]
                        partial class PPa : GPa
                        {
                            public override partial string X { get; }
                        }

                        [GType]
                        sealed partial class KPa : PPa
                        {
                            public override partial string X { get; }
                        }

                        [GType]
                        partial class CsP : GISharp.Lib.GObject.Object
                        {
                            [GProperty]
                            public virtual string? X { get; set; }

                            [GProperty]
                            public virtual string? V { get; set; }

                            [GProperty]
                            public virtual string? U => null;

                            [GProperty]
                            public virtual string W { get; init; } = "";

                            [GProperty]
                            public virtual string? T { get; set; }

                            [GProperty]
                            public virtual string Y
                            {
                                get => y;
                                set { y = value; Notify("Y"); }
                            }
                            string y = "";
                        }

                        [GType]
                        sealed partial class CsK : CsP
                        {
                            public override partial string? X { get; set; }

                            public override partial string V { get; set; }

                            public override partial string U { get; }

                            public override partial string W { get; init; }

                            public override partial string T { get; }

                            public override partial string Y { get; set; }
                        }

                        [GType]
                        sealed partial class LibAK : Lib.LibA
                        {
                            public override partial string X { get; set; }
                        }

                        [GType]
                        sealed partial class LibBK : Lib.LibB
                        {
                            public override partial string X { get; set; }
                        }

                        [GType]
                        interface INul
                        {
                            [GProperty]
                            string? X { get; }
                        }

                        [GType]
                        interface INon
                        {
                            [GProperty]
                            string Y { get; }

                            [GProperty]
                            string Z { get; }
                        }

                        [GType]
                        sealed partial class Impl : GISharp.Lib.GObject.Object, INul, INon
                        {
                            [GProperty]
                            public partial string X { get; }

                            [GProperty]
                            public partial string Y { get; }

                            [GProperty, DefaultValue("a")]
                            public partial string Z { get; }
                        }

                        [GType]
                        partial class ImplB : GISharp.Lib.GObject.Object, INon
                        {
                            [GProperty]
                            public virtual string Y => "";

                            [GProperty]
                            public virtual string Z => "";
                        }

                        [GType]
                        sealed partial class ImplD : ImplB
                        {
                            public override partial string Y { get; }
                        }

                        [GType]
                        partial class NulY : GISharp.Lib.GObject.Object
                        {
                            public virtual string? Y => null;
                        }

                        [GType]
                        sealed partial class ImplN : NulY, INon
                        {
                            public override partial string Y { get; }

                            public string Z => "";
                        }
                        """,
                    [library]
                )
                .Diagnostics.Where(x => x.Id is "GI1006" or "GI1213" or "GI1214")
                .Select(x => x.GetMessage(CultureInfo.InvariantCulture))
                .ToArray();
            const string nullable = "make it nullable, or implement it yourself";
            const string implement = "implement it yourself";
            const string onlyNullable = "make it nullable";
            Assert.That(
                diagnostics.Select(x =>
                    x.StartsWith("The [DefaultValue]", StringComparison.Ordinal)
                        ? "GI1213 " + x.Split('\'')[1]
                        : x.Split('\'')[1]
                            + " "
                            + x.Split('\'')[3]
                            + " "
                            + x.Split('\'')[6]
                            + ": "
                            + (
                                x.Contains(": " + nullable, StringComparison.Ordinal) ? nullable
                                : x.Contains(": " + implement, StringComparison.Ordinal) ? implement
                                : x.EndsWith(": " + onlyNullable, StringComparison.Ordinal)
                                    ? onlyNullable
                                : "?"
                            )
                ),
                Is.EquivalentTo(
                    new[]
                    {
                        "X PPa GPa.X: " + nullable,
                        "Y CsK CsP.Y: " + implement,
                        "V CsK CsP.V: " + onlyNullable,
                        "U CsK CsP.U: " + nullable,
                        "W CsK CsP.W: " + implement,
                        "Y ImplD INon.Y: " + implement,
                        "T CsK CsP.T: " + nullable,
                        "Y ImplN INon.Y: " + implement,
                        "X LibAK LibA.X: " + implement,
                        "X Impl INul.X: " + nullable,
                        "Y Impl INon.Y: " + implement,
                        "Z Impl INon.Z: " + implement,
                        "GI1213 Z",
                    }
                ),
                string.Join("\n", diagnostics)
            );
            // (of an init accessor, no set accessor, CS8853)
            Assert.That(
                diagnostics.Where(x => x.StartsWith("'W'", StringComparison.Ordinal)),
                Has.None.Contains("set accessor")
            );
            Assert.That(
                diagnostics.Where(x => x.StartsWith("'Y' of 'CsK'", StringComparison.Ordinal)),
                Has.All.Contains("(and a set accessor that calls Notify)")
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
        // (with [DefaultValue], or an initializer of another type, or not a
        // constant: the fix starts as its default value, GI1222)
        [TestCase(
            "[GProperty, DefaultValue(3)] public int Count { get; set; } = 5;",
            "GI1220: 'Count' has an auto set accessor, which doesn't emit notify when the value changes (in C#, or by GLib): declare it 'public partial int Count { get; set; }', which the generator implements, with notify, without '= 5' (it starts as its [DefaultValue], which the generator initializes it to)"
        )]
        [TestCase(
            "[GProperty] public long Count { get; set; } = 5;",
            "GI1220: 'Count' has an auto set accessor, which doesn't emit notify when the value changes (in C#, or by GLib): declare it 'public partial long Count { get; set; }', which the generator implements, with notify, without '= 5', and with [DefaultValue((long)5)], which the generator initializes it to"
        )]
        [TestCase("[GProperty, DefaultValue((long)5)] public partial long Count { get; set; }", "")]
        [TestCase(
            "static readonly int Five = 5; [GProperty] public int Count { get; set; } = Five;",
            "GI1220: 'Count' has an auto set accessor, which doesn't emit notify when the value changes (in C#, or by GLib): give it a backing field _count = Five, 'get => _count;' and 'set { if (!System.Collections.Generic.EqualityComparer<int>.Default.Equals(_count, value)) { _count = value; Notify(\"Count\"); } }'"
        )]
        [TestCase(
            "[GProperty] public string Name { get; set; } = string.Empty;",
            "GI1220: 'Name' has an auto set accessor, which doesn't emit notify when the value changes (in C#, or by GLib): declare it 'public partial string Name { get; set; }', which the generator implements, with notify, without '= string.Empty', and with [DefaultValue(\"\")], which the generator initializes it to"
        )]
        [TestCase("[GProperty, DefaultValue(\"\")] public partial string Name { get; set; }", "")]
        [TestCase(
            "[GProperty, DefaultValue(3)] public partial int Count { get; set; } = 5;",
            "CS8050\nGI1221: 'Count' is partial, which the generator implements, and can't have an initializer (CS8050): remove '= 5' (it starts as its [DefaultValue], which the generator initializes it to)"
        )]
        [TestCase(
            "[GProperty, DefaultValue((string?)null)] public partial string Name { get; set; } = \"abc\";",
            "CS8050\nGI1221: 'Name' is partial, which the generator implements, and can't have an initializer (CS8050): remove '= \"abc\"', and change its [DefaultValue] to [DefaultValue(\"abc\")], which the generator initializes it to"
        )]
        // (the hand-written one, with the accessors' modifiers; none in a
        // generic class, GI1005's, whose code isn't generated)
        [TestCase(
            "static int Compute() => 5; [GProperty] public int Count { get; private set; } = Compute();",
            "GI1220: 'Count' has an auto set accessor, which doesn't emit notify when the value changes (in C#, or by GLib): give it a backing field _count = Compute(), 'get => _count;' and 'private set { if (!System.Collections.Generic.EqualityComparer<int>.Default.Equals(_count, value)) { _count = value; Notify(\"Count\"); } }'"
        )]
        [TestCase(
            "static int Compute() => 5; int _count = Compute(); [GProperty] public int Count { get => _count; private set { if (!System.Collections.Generic.EqualityComparer<int>.Default.Equals(_count, value)) { _count = value; Notify(\"Count\"); } } }",
            ""
        )]
        // (of a [DefaultValue] that GI1214 rejects, its fix first; not a
        // [DefaultValue] that GLib rejects (NaN, not of the enum) or
        // doesn't take (of a pointer); of default, its type's literal; of a
        // null [DefaultValue] of a reference that isn't nullable, the
        // initializer's)
        [TestCase(
            "[GProperty] public double D { get; set; } = double.NaN;",
            "GI1220: 'D' has an auto set accessor, which doesn't emit notify when the value changes (in C#, or by GLib): give it a backing field _d = double.NaN, 'get => _d;' and 'set { if (!System.Collections.Generic.EqualityComparer<double>.Default.Equals(_d, value)) { _d = value; Notify(\"D\"); } }'"
        )]
        [TestCase(
            "[GType] public enum Ez { Zero, One } [GProperty] public Ez E { get; set; } = (Ez)7;",
            "GI1220: 'E' has an auto set accessor, which doesn't emit notify when the value changes (in C#, or by GLib): give it a backing field _e = (Ez)7, 'get => _e;' and 'set { if (!System.Collections.Generic.EqualityComparer<Ez>.Default.Equals(_e, value)) { _e = value; Notify(\"E\"); } }'"
        )]
        [TestCase(
            "[GProperty] public IntPtr P { get; set; } = (IntPtr)5;",
            "GI1220: 'P' has an auto set accessor, which doesn't emit notify when the value changes (in C#, or by GLib): give it a backing field _p = (IntPtr)5, 'get => _p;' and 'set { if (!System.Collections.Generic.EqualityComparer<IntPtr>.Default.Equals(_p, value)) { _p = value; Notify(\"P\"); } }'"
        )]
        [TestCase(
            "[GProperty] public int Count { get; set; } = default;",
            "GI1220: 'Count' has an auto set accessor, which doesn't emit notify when the value changes (in C#, or by GLib): declare it 'public partial int Count { get; set; }', which the generator implements, with notify, without '= default', and with [DefaultValue(0)], which the generator initializes it to"
        )]
        [TestCase(
            "[GProperty] public long Count { get; set; } = default(long);",
            "GI1220: 'Count' has an auto set accessor, which doesn't emit notify when the value changes (in C#, or by GLib): declare it 'public partial long Count { get; set; }', which the generator implements, with notify, without '= default(long)', and with [DefaultValue((long)0)], which the generator initializes it to"
        )]
        [TestCase(
            "[GProperty, DefaultValue(5)] public long Count { get; set; } = 5;",
            "GI1214: The [DefaultValue] of the property 'Count' is a 'int', not a 'long': the runtime takes a default value of the property's type only"
        )]
        [TestCase(
            "[GProperty, DefaultValue(typeof(int), \"5\")] public int Count { get; set; } = 5;",
            "GI1214: The [DefaultValue] of the property 'Count' is a string to convert, not a constant of its type 'int': the runtime takes what the string converts to, or nothing (the type's default) if it doesn't convert; give a constant, as [DefaultValue(value)]"
        )]
        [TestCase(
            "[GProperty, DefaultValue((string?)null)] public string Name { get; set; } = \"abc\";",
            "GI1220: 'Name' has an auto set accessor, which doesn't emit notify when the value changes (in C#, or by GLib): declare it 'public partial string Name { get; set; }', which the generator implements, with notify, without '= \"abc\"', and change its [DefaultValue] to [DefaultValue(\"abc\")], which the generator initializes it to"
        )]
        // (null, which it then is, with no diagnostic before)
        [TestCase(
            "[GProperty, DefaultValue((string?)null)] public partial string Name { get; set; }",
            "GI1006: 'Name' of 'Holder' is partial with no [DefaultValue] of a value, so it is null until it is set (as in an object that GLib creates): give it [DefaultValue(…)] of a value, or make it nullable"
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

        // GI1222 of a property that the generator doesn't implement, that
        // starts as a value (its initializer, or that of the field its
        // getter returns, or the type's default) that isn't its default
        // value ([DefaultValue], or the type's), which GLib takes for a new
        // object's; not of a construct property (GI1204), an override, a
        // partial one, or of a value not known (of a call)
        //
        // | property                                          | result |
        // |---------------------------------------------------|--------|
        // | [DefaultValue(5)] int { get; init; }              | initialize it, '= 5' |
        // | int { get; init; } = 5                            | give it [DefaultValue(5)] |
        // | [DefaultValue(3)] int { get; init; } = 5          | '= 3', or [DefaultValue(5)] |
        // | long { get; init; } = 5                           | [DefaultValue((long)5)] |
        // | field _count = 2, [DefaultValue(5)], get => _count | initialize '_count', or [DefaultValue(2)] |
        // | string { get; } = "abc" / = string.Empty          | [DefaultValue("abc")] / [DefaultValue("")] |
        // | [DefaultValue(null)] string { get; } = "abc"      | [DefaultValue("abc")] only (not '= null') |
        // | enum, [DefaultValue(Ez.One)] { get; init; }       | '= Ez.One' |
        // | enum of no 0, no [DefaultValue]                   | GI1214 only |
        // | the same value; Compute(); construct; GI1220's    | none (GI1220 of an auto set) |
        [TestCase(
            "[GProperty, DefaultValue(5)] public int Count { get; init; }",
            "GI1222: 'Count' starts as the default of its type, not its default value, 5, @@initialize it to the same value, '= 5'"
        )]
        [TestCase("[GProperty, DefaultValue(5)] public int Count { get; init; } = 5;", "")]
        [TestCase(
            "[GProperty] public int Count { get; init; } = 5;",
            "GI1222: 'Count' starts as 5, not its default value, the default of its type, @@give it [DefaultValue(5)]"
        )]
        [TestCase(
            "[GProperty, DefaultValue(3)] public int Count { get; init; } = 5;",
            "GI1222: 'Count' starts as 5, not its default value, 3, @@initialize it to the same value, '= 3', or change its [DefaultValue] to [DefaultValue(5)], of its initializer"
        )]
        [TestCase(
            "[GProperty] public long Count { get; init; } = 5;",
            "GI1222: 'Count' starts as 5, not its default value, the default of its type, @@give it [DefaultValue((long)5)]"
        )]
        [TestCase("[GProperty, DefaultValue((long)5)] public long Count { get; init; } = 5;", "")]
        [TestCase(
            "int _count = 2; [GProperty, DefaultValue(5)] public int Count { get => _count; set { _count = value; Notify(\"Count\"); } }",
            "GI1222: 'Count' starts as 2, not its default value, 5, @@initialize '_count' to the same value, '= 5', or change its [DefaultValue] to [DefaultValue(2)], of '_count''s"
        )]
        [TestCase(
            "int _count = 5; [GProperty, DefaultValue(5)] public int Count { get => _count; set { _count = value; Notify(\"Count\"); } }",
            ""
        )]
        [TestCase(
            "[GProperty] public string Name { get; } = \"abc\";",
            "GI1222: 'Name' starts as \"abc\", not its default value, the default of its type, @@give it [DefaultValue(\"abc\")]"
        )]
        [TestCase(
            "[GProperty] public string Name { get; } = string.Empty;",
            "GI1222: 'Name' starts as string.Empty, not its default value, the default of its type, @@give it [DefaultValue(\"\")]"
        )]
        [TestCase(
            "[GProperty, DefaultValue(\"\")] public string Name { get; } = string.Empty;",
            ""
        )]
        [TestCase(
            "[GProperty, DefaultValue((string?)null)] public string Name { get; } = \"abc\";",
            "GI1222: 'Name' starts as \"abc\", not its default value, (string?)null, @@change its [DefaultValue] to [DefaultValue(\"abc\")], of its initializer"
        )]
        [TestCase(
            "[GType] public enum Ez { One = 1 } [GProperty, DefaultValue(Ez.One)] public Ez E { get; init; }",
            "GI1222: 'E' starts as the default of its type, not its default value, Ez.One, @@initialize it to the same value, '= Ez.One'"
        )]
        [TestCase(
            "[GType] public enum Ez { One = 1 } [GProperty, DefaultValue(Ez.One)] public Ez E { get; init; } = Ez.One;",
            ""
        )]
        [TestCase(
            "static int Compute() => 5; [GProperty, DefaultValue(3)] public int Count { get; init; } = Compute();",
            ""
        )]
        [TestCase(
            "[GProperty(Construct = GPropertyConstruct.Only), DefaultValue(3)] public int Count { get; set; }",
            ""
        )]
        [TestCase("[GProperty] public double D { get; init; } = double.NaN;", "")]
        [TestCase(
            "[GType] public enum Ez { Zero, One } [GProperty] public Ez E { get; init; } = (Ez)7;",
            ""
        )]
        [TestCase("[GProperty] public IntPtr P { get; init; } = (IntPtr)5;", "")]
        [TestCase(
            "[GProperty, DefaultValue(5)] public int Count { get; init; } = default;",
            "GI1222: 'Count' starts as default, not its default value, 5, @@initialize it to the same value, '= 5', or change its [DefaultValue] to [DefaultValue(0)], of its initializer"
        )]
        public void TestStartValue(string members, string expected)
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
            Assert.That(
                string.Join("\n", diagnostics),
                Is.EqualTo(
                    expected.Replace(
                        "@@",
                        "which GLib takes for a new object's (as g_object_new() of no value, a reset and introspection do), but sets of a construct property only: ",
                        StringComparison.Ordinal
                    )
                )
            );
        }

        // (of a backing field in another file of the partial class)
        [Test]
        public void TestStartValueOfFieldInOtherFile()
        {
            var diagnostics = TestGTypeClassGenerator
                .RunWithRules(
                    Usings
                        + """
                        [GType]
                        sealed partial class Holder : GISharp.Lib.GObject.Object
                        {
                            [GProperty, DefaultValue(5)]
                            public int Count { get => _count; set { _count = value; Notify("Count"); } }
                        }
                        """,
                    "sealed partial class Holder { int _count = 2; }"
                )
                .Diagnostics.Where(x =>
                    x.Severity >= Microsoft.CodeAnalysis.DiagnosticSeverity.Warning
                )
                .Select(x => $"{x.Id}: {x.GetMessage(CultureInfo.InvariantCulture)}");
            Assert.That(
                string.Join("\n", diagnostics),
                Is.EqualTo(
                    "GI1222: 'Count' starts as 2, not its default value, 5, which GLib takes for a new object's (as g_object_new() of no value, a reset and introspection do), but sets of a construct property only: initialize '_count' to the same value, '= 5', or change its [DefaultValue] to [DefaultValue(2)], of '_count''s"
                )
            );
        }

        [Test]
        public void TestEnumOfNoZeroStartValue()
        {
            // (GI1214's fix, followed, of a property that isn't partial)
            var diagnostics = Run(
                """
                [GType]
                sealed partial class Holder : GISharp.Lib.GObject.Object
                {
                    [GType] public enum Ez { One = 1 }

                    [GProperty] public Ez E { get; init; }
                }
                """
            );
            Assert.That(
                diagnostics,
                Is.EqualTo(
                    new[]
                    {
                        "GI1214: The default value of the property 'E', 0, is not a value of the enum 'Holder.Ez': GLib makes no property of it; give the property [DefaultValue] of a value of 'Holder.Ez', and initialize it to the same value, which GLib takes for a new object's (of a partial one, which the generator implements, [DefaultValue] alone, which the generator initializes it to)",
                    }
                )
            );
        }

        [Test]
        public void TestAutoSetterOfGeneric()
        {
            Assert.That(
                Run(
                        """
                        [GType]
                        partial class Gen<T> : GISharp.Lib.GObject.Object
                        {
                            [GProperty, DefaultValue(5)] public int Count { get; set; }
                        }
                        """
                    )
                    .Where(x =>
                        x.StartsWith("GI1220", StringComparison.Ordinal)
                        || x.StartsWith("GI1222", StringComparison.Ordinal)
                    ),
                Is.Empty
            );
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
