// SPDX-License-Identifier: MIT

using System;
using System.Globalization;
using System.Linq;
using NUnit.Framework;

namespace GISharp.Test.Analyzers
{
    // [Range] (of DataAnnotations) of a [GProperty] property: its
    // ParamSpec's minimum and maximum, with LaxValidation (GLib clamps a
    // value outside it), and a generated partial property's set accessor
    // clamps to it; GI1223 of one that GLib doesn't take, which has no
    // effect; GI1224 of one that it rejects (its minimum greater than its
    // maximum, or outside it, its default value)
    //
    // | [Range] of the property                              | result |
    // |------------------------------------------------------|--------|
    // | double Range(0.0, 40.0), [DefaultValue(20.0)]        | the ParamSpec's range, Math.Clamp in its set |
    // | int Range(1, 10), no [DefaultValue] (0)              | GI1224: give it [DefaultValue(1)] |
    // | int Range(1, 10), [DefaultValue(20)]                 | GI1224: [DefaultValue(10)] |
    // | the same, not partial                                | GI1224: and initialize it to '= 10' |
    // | the same, construct                                  | GI1224: [DefaultValue(1)] alone |
    // | int Range(10, 1)                                     | GI1224: Range(1, 10) |
    // | int Range(0.5, 10)                                   | GI1223: whole numbers, Range(1, 10) |
    // | int Range(0, 10), exclusive                          | GI1223: Range(1, 9) |
    // | double Range(0.0, 10.0), exclusive                   | GI1223: the bounds that it includes |
    // | byte Range(0, 300)                                   | GI1223: Range(0, 255) |
    // | int Range(typeof(int), "1", "10")                    | GI1223: Range(1, 10) |
    // | string? Range(1, 10)                                 | GI1223: no range of a string |
    // | an override                                          | GI1223: the parent's ParamSpec |
    // | a hand-written set accessor                          | none (the ParamSpec's range only) |
    public class TestRange
    {
        const string Usings = """
            using System;
            using System.ComponentModel;
            using System.ComponentModel.DataAnnotations;
            using GISharp.Runtime;

            """;

        const string Gi1223 = "GI1223: The [Range] of 'Level' has no effect: ";

        [TestCase(
            "[GProperty, DefaultValue(20.0), Range(0.0, 40.0)] public partial double Level { get; set; }",
            ""
        )]
        [TestCase(
            "[GProperty, Range(1, 10)] public partial int Level { get; set; }",
            "GI1224: The default value of 'Level', the default of its type, is outside its [Range], 1 to 10, so GLib makes no property of it: give it [DefaultValue(1)]"
        )]
        [TestCase(
            "[GProperty, DefaultValue(1), Range(1, 10)] public partial int Level { get; set; }",
            ""
        )]
        [TestCase(
            "[GProperty, DefaultValue(20), Range(1, 10)] public partial int Level { get; set; }",
            "GI1224: The default value of 'Level', 20, is outside its [Range], 1 to 10, so GLib makes no property of it: change its [DefaultValue] to [DefaultValue(10)]"
        )]
        [TestCase(
            "[GProperty, DefaultValue(20), Range(1, 10)] public int Level { get; init; } = 20;",
            "GI1224: The default value of 'Level', 20, is outside its [Range], 1 to 10, so GLib makes no property of it: change its [DefaultValue] to [DefaultValue(10)], and initialize it (or the field that its getter returns) to the same value, '= 10'"
        )]
        [TestCase(
            "[GProperty, DefaultValue(10), Range(1, 10)] public int Level { get; init; } = 10;",
            ""
        )]
        [TestCase(
            "[GProperty(Construct = GPropertyConstruct.Yes), Range(1, 10)] public partial int Level { get; set; }",
            "GI1224: The default value of 'Level', the default of its type, is outside its [Range], 1 to 10, so GLib makes no property of it: give it [DefaultValue(1)]"
        )]
        [TestCase(
            "[GProperty, DefaultValue(5), Range(10, 1)] public partial int Level { get; set; }",
            "GI1224: The [Range] of 'Level' has a minimum, 10, greater than its maximum, 1, which GLib rejects (the generator gives the property no range): give it [Range(1, 10)]"
        )]
        [TestCase(
            "[GProperty, DefaultValue(1), Range(0.5, 10)] public partial int Level { get; set; }",
            Gi1223 + "the range of an integer property has whole numbers: give it [Range(1, 10)]"
        )]
        [TestCase(
            "[GProperty, DefaultValue(1), Range(0, 10, MinimumIsExclusive = true, MaximumIsExclusive = true)] public partial int Level { get; set; }",
            Gi1223
                + "GLib's range includes its bounds, which MinimumIsExclusive or MaximumIsExclusive exclude: give it [Range(1, 9)]"
        )]
        [TestCase(
            "[GProperty, DefaultValue(1), Range(1, 9)] public partial int Level { get; set; }",
            ""
        )]
        [TestCase(
            "[GProperty, DefaultValue(1.0), Range(0.0, 10.0, MinimumIsExclusive = true)] public partial double Level { get; set; }",
            Gi1223
                + "GLib's range includes its bounds, which MinimumIsExclusive or MaximumIsExclusive exclude: give it the bounds that it includes, without MinimumIsExclusive and MaximumIsExclusive"
        )]
        [TestCase(
            "[GProperty, DefaultValue((byte)1), Range(0, 300)] public partial byte Level { get; set; }",
            Gi1223 + "its bounds are outside the values of 'byte': give it [Range(0, 255)]"
        )]
        [TestCase(
            "[GProperty, DefaultValue((byte)1), Range(0, 255)] public partial byte Level { get; set; }",
            ""
        )]
        [TestCase(
            "[GProperty, DefaultValue(1), Range(typeof(int), \"1\", \"10\")] public partial int Level { get; set; }",
            Gi1223
                + "Range(Type, string, string) converts its bounds when it validates, and the generator doesn't: give them as numbers, [Range(1, 10)]"
        )]
        [TestCase(
            "[GProperty, Range(1, 10)] public partial string? Level { get; set; }",
            Gi1223
                + "GLib has no range of a property of 'string?', only of sbyte, byte, int, uint, long, ulong, float and double: remove it"
        )]
        [TestCase(
            "int _level = 1; [GProperty, DefaultValue(1), Range(1, 10)] public int Level { get => _level; set { if (_level != value) { _level = value; Notify(\"Level\"); } } }",
            ""
        )]
        // (as GLib compares: of a float in float, of a long in long; of an
        // initializer of a value in the range, that value, and GI1222 not
        // with it; GI1222's, GI1220's and GI1221's [DefaultValue] not
        // outside it; of no value of the type, no range to give; by the
        // parameters' names)
        [TestCase(
            "[GProperty, DefaultValue(0.1f), Range(0.0, 0.1)] public partial float Level { get; set; }",
            ""
        )]
        [TestCase(
            "[GProperty, DefaultValue(100000000000000001L), Range(0, 1e17)] public partial long Level { get; set; }",
            "GI1224: The default value of 'Level', 100000000000000001L, is outside its [Range], (long)0 to (long)100000000000000000, so GLib makes no property of it: change its [DefaultValue] to [DefaultValue((long)100000000000000000)]"
        )]
        [TestCase(
            "[GProperty, Range(1, 10)] public int Level { get; init; } = 5;",
            "GI1224: The default value of 'Level', the default of its type, is outside its [Range], 1 to 10, so GLib makes no property of it: give it [DefaultValue(5)], of its initializer"
        )]
        [TestCase(
            "[GProperty, Range(1, 10)] public int Level { get; init; } = 20;",
            "GI1224: The default value of 'Level', the default of its type, is outside its [Range], 1 to 10, so GLib makes no property of it: give it [DefaultValue(1)], and initialize it (or the field that its getter returns) to the same value, '= 1'"
        )]
        [TestCase(
            "[GProperty, Range(1, 10)] public partial int Level { get; set; } = 5;",
            "CS8050\nGI1221: 'Level' is partial, which the generator implements, and can't have an initializer (CS8050): remove '= 5', and give it [DefaultValue(5)], which the generator initializes it to\nGI1224: The default value of 'Level', the default of its type, is outside its [Range], 1 to 10, so GLib makes no property of it: give it [DefaultValue(5)], of its initializer"
        )]
        [TestCase(
            "[GProperty, Range(1, 10)] public int Level { get; set; } = 20;",
            "GI1220: 'Level' has an auto set accessor, which doesn't emit notify when the value changes (in C#, or by GLib): declare it 'public partial int Level { get; set; }', which the generator implements, with notify, without '= 20', which is outside its [Range] (it starts as its default value, which the generator initializes it to)\nGI1224: The default value of 'Level', the default of its type, is outside its [Range], 1 to 10, so GLib makes no property of it: give it [DefaultValue(1)]"
        )]
        [TestCase(
            "[GProperty, DefaultValue(5), Range(1, 10)] public int Level { get; init; } = 20;",
            "GI1222: 'Level' starts as 20, not its default value, 5, which GLib takes for a new object's (as g_object_new() of no value, a reset and introspection do), but sets of a construct property only: initialize it to the same value, '= 5'"
        )]
        [TestCase(
            "[GProperty, DefaultValue(1), Range(0, 1, MinimumIsExclusive = true, MaximumIsExclusive = true)] public partial int Level { get; set; }",
            "GI1223: The [Range] of 'Level' has no effect: GLib's range includes its bounds, which MinimumIsExclusive or MaximumIsExclusive exclude: it includes no value of 'int': remove it, or give it bounds that include some"
        )]
        [TestCase(
            "[GProperty, DefaultValue(5), Range(maximum: 1, minimum: 10)] public partial int Level { get; set; }",
            "GI1224: The [Range] of 'Level' has a minimum, 10, greater than its maximum, 1, which GLib rejects (the generator gives the property no range): give it [Range(1, 10)]"
        )]
        [TestCase(
            "[GProperty, Range(1, 10)] public partial int Level { get; set; } = 20;",
            "CS8050\nGI1221: 'Level' is partial, which the generator implements, and can't have an initializer (CS8050): remove '= 20', which is outside its [Range] (it starts as its default value, which the generator initializes it to)\nGI1224: The default value of 'Level', the default of its type, is outside its [Range], 1 to 10, so GLib makes no property of it: give it [DefaultValue(1)]"
        )]
        [TestCase(
            "[GProperty, Range(0, 10)] public int Level { get; init; } = 20;",
            "GI1222: 'Level' starts as 20, not its default value, the default of its type, which GLib takes for a new object's (as g_object_new() of no value, a reset and introspection do), but sets of a construct property only: remove '= 20', which is outside its [Range]"
        )]
        [TestCase(
            "int _level = 20; [GProperty, Range(0, 10)] public int Level { get => _level; set { _level = value; Notify(\"Level\"); } }",
            "GI1222: 'Level' starts as 20, not its default value, the default of its type, which GLib takes for a new object's (as g_object_new() of no value, a reset and introspection do), but sets of a construct property only: remove the initializer of '_level', which is outside its [Range]"
        )]
        [TestCase(
            "[GProperty, DefaultValue(20), Range(1, 10)] public int Level { get; set; }",
            "GI1220: 'Level' has an auto set accessor, which doesn't emit notify when the value changes (in C#, or by GLib): declare it 'public partial int Level { get; set; }', which the generator implements, with notify\nGI1224: The default value of 'Level', 20, is outside its [Range], 1 to 10, so GLib makes no property of it: change its [DefaultValue] to [DefaultValue(10)]"
        )]
        // (of an initializer whose value isn't known: the value that GI1224
        // gives)
        [TestCase(
            "static int Compute() => 5; [GProperty, DefaultValue(20), Range(1, 10)] public int Level { get; set; } = Compute();",
            "GI1220: 'Level' has an auto set accessor, which doesn't emit notify when the value changes (in C#, or by GLib): declare it 'public partial int Level { get; set; }', which the generator implements, with notify, without '= Compute()' (it starts as its [DefaultValue], which the generator initializes it to)\nGI1224: The default value of 'Level', 20, is outside its [Range], 1 to 10, so GLib makes no property of it: change its [DefaultValue] to [DefaultValue(10)]"
        )]
        [TestCase(
            "static int Compute() => 5; [GProperty, DefaultValue(20), Range(1, 10)] public partial int Level { get; set; } = Compute();",
            "CS8050\nGI1221: 'Level' is partial, which the generator implements, and can't have an initializer (CS8050): remove '= Compute()' (it starts as its [DefaultValue], which the generator initializes it to)\nGI1224: The default value of 'Level', 20, is outside its [Range], 1 to 10, so GLib makes no property of it: change its [DefaultValue] to [DefaultValue(10)]"
        )]
        [TestCase(
            "static int Compute() => 5; [GProperty, Range(1, 10)] public int Level { get; set; } = Compute();",
            "GI1220: 'Level' has an auto set accessor, which doesn't emit notify when the value changes (in C#, or by GLib): give it a backing field _level, 'get => _level;' and 'set { if (!System.Collections.Generic.EqualityComparer<int>.Default.Equals(_level, value)) { _level = value; Notify(\"Level\"); } }'\nGI1224: The default value of 'Level', the default of its type, is outside its [Range], 1 to 10, so GLib makes no property of it: give it [DefaultValue(1)], and initialize it (or the field that its getter returns) to the same value, '= 1'"
        )]
        public void TestDiagnostics(string members, string expected)
        {
            var (_, diagnostics) = TestGTypeClassGenerator.RunWithRules(
                Usings
                    + $$"""
                    [GType]
                    sealed partial class Holder : GISharp.Lib.GObject.Object
                    {
                        {{members}}
                    }
                    """
            );
            var actual = diagnostics
                .Where(x => x.Severity >= Microsoft.CodeAnalysis.DiagnosticSeverity.Warning)
                .Select(x =>
                    x.Id.StartsWith("CS", StringComparison.Ordinal)
                        ? x.Id
                        : $"{x.Id}: {x.GetMessage(CultureInfo.InvariantCulture)}"
                )
                .Order(StringComparer.Ordinal);
            Assert.That(string.Join("\n", actual), Is.EqualTo(expected));
        }

        // (below C# 13, of GI1220's hand-written fix, which GI1224's
        // completes: it starts as the [DefaultValue] that GI1224 gives;
        // following both, none)
        [TestCase(
            "[GProperty, DefaultValue(20), Range(1, 10)] public int Level { get; set; }",
            "GI1220: 'Level' has an auto set accessor, which doesn't emit notify when the value changes (in C#, or by GLib): give it a backing field _level, 'get => _level;' and 'set { if (!System.Collections.Generic.EqualityComparer<int>.Default.Equals(_level, value)) { _level = value; Notify(\"Level\"); } }'\nGI1224: The default value of 'Level', 20, is outside its [Range], 1 to 10, so GLib makes no property of it: change its [DefaultValue] to [DefaultValue(10)], and initialize it (or the field that its getter returns) to the same value, '= 10'"
        )]
        [TestCase(
            "[GProperty, Range(1, 10)] public int Level { get; set; } = 20;",
            "GI1220: 'Level' has an auto set accessor, which doesn't emit notify when the value changes (in C#, or by GLib): give it a backing field _level, 'get => _level;' and 'set { if (!System.Collections.Generic.EqualityComparer<int>.Default.Equals(_level, value)) { _level = value; Notify(\"Level\"); } }'\nGI1224: The default value of 'Level', the default of its type, is outside its [Range], 1 to 10, so GLib makes no property of it: give it [DefaultValue(1)], and initialize it (or the field that its getter returns) to the same value, '= 1'"
        )]
        [TestCase(
            "int _level = 10; [GProperty, DefaultValue(10), Range(1, 10)] public int Level { get => _level; set { if (!System.Collections.Generic.EqualityComparer<int>.Default.Equals(_level, value)) { _level = value; Notify(\"Level\"); } } }",
            ""
        )]
        [TestCase(
            "static int Compute() => 5; [GProperty, DefaultValue(20), Range(1, 10)] public int Level { get; set; } = Compute();",
            "GI1220: 'Level' has an auto set accessor, which doesn't emit notify when the value changes (in C#, or by GLib): give it a backing field _level, 'get => _level;' and 'set { if (!System.Collections.Generic.EqualityComparer<int>.Default.Equals(_level, value)) { _level = value; Notify(\"Level\"); } }'\nGI1224: The default value of 'Level', 20, is outside its [Range], 1 to 10, so GLib makes no property of it: change its [DefaultValue] to [DefaultValue(10)], and initialize it (or the field that its getter returns) to the same value, '= 10'"
        )]
        [TestCase(
            "static int Compute() => 5; [GProperty, Range(1, 10)] public int Level { get; set; } = Compute();",
            "GI1220: 'Level' has an auto set accessor, which doesn't emit notify when the value changes (in C#, or by GLib): give it a backing field _level, 'get => _level;' and 'set { if (!System.Collections.Generic.EqualityComparer<int>.Default.Equals(_level, value)) { _level = value; Notify(\"Level\"); } }'\nGI1224: The default value of 'Level', the default of its type, is outside its [Range], 1 to 10, so GLib makes no property of it: give it [DefaultValue(1)], and initialize it (or the field that its getter returns) to the same value, '= 1'"
        )]
        public void TestBelowCSharp13(string members, string expected)
        {
            var (_, diagnostics) = TestGTypeClassGenerator.RunWithRules(
                Usings
                    + $$"""
                    [GType]
                    sealed partial class Holder : GISharp.Lib.GObject.Object
                    {
                        {{members}}
                    }
                    """,
                Microsoft.CodeAnalysis.CSharp.LanguageVersion.CSharp12
            );
            var actual = diagnostics
                .Where(x => x.Severity >= Microsoft.CodeAnalysis.DiagnosticSeverity.Warning)
                .Select(x =>
                    x.Id.StartsWith("CS", StringComparison.Ordinal)
                        ? x.Id
                        : $"{x.Id}: {x.GetMessage(CultureInfo.InvariantCulture)}"
                )
                .Order(StringComparer.Ordinal);
            Assert.That(string.Join("\n", actual), Is.EqualTo(expected));
        }

        [Test]
        public void TestGenerated()
        {
            var (source, diagnostics) = TestGTypeClassGenerator.RunWithRules(
                Usings
                    + """
                    [GType]
                    partial class Par : GISharp.Lib.GObject.Object
                    {
                        [GProperty, DefaultValue(20.0), Range(0.0, 40.0)] public virtual partial double Temp { get; set; }

                        [GProperty, DefaultValue((long)1), Range(1, 10)] public partial long Big { get; init; }
                    }

                    [GType]
                    sealed partial class Kid : Par
                    {
                        public override partial double Temp { get; set; }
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
            Assert.That(
                source,
                Does.Contain("ParamSpecDouble(\"Temp\", \"Temp\", \"Temp\", 0.0, 40.0,")
            );
            Assert.That(
                source,
                Does.Contain("ParamSpecInt64(\"Big\", \"Big\", \"Big\", (long)1, (long)10,")
            );
            Assert.That(source, Does.Contain("ParamFlags.LaxValidation"));
            // (Par's and Kid's set accessors, of the ParamSpec's range)
            Assert.That(
                source.Split("set { value = global::System.Math.Clamp(value, 0.0, 40.0);").Length
                    - 1,
                Is.EqualTo(2),
                source
            );
            Assert.That(
                source,
                Does.Contain(
                    "init => this.__gs_Big = global::System.Math.Clamp(value, (long)1, (long)10);"
                )
            );
        }

        [Test]
        public void TestOverride()
        {
            var (_, diagnostics) = TestGTypeClassGenerator.RunWithRules(
                Usings
                    + """
                    [GType]
                    partial class Par : GISharp.Lib.GObject.Object
                    {
                        [GProperty, DefaultValue(5)] public virtual partial int Level { get; set; }
                    }

                    [GType]
                    sealed partial class Kid : Par
                    {
                        [Range(1, 10)] public override partial int Level { get; set; }
                    }
                    """
            );
            Assert.That(
                diagnostics
                    .Where(x => x.Severity >= Microsoft.CodeAnalysis.DiagnosticSeverity.Warning)
                    .Select(x => $"{x.Id}: {x.GetMessage(CultureInfo.InvariantCulture)}"),
                Is.EqualTo(
                    new[]
                    {
                        Gi1223
                            + "GLib overrides the property with the ParamSpec of 'Par.Level', of its range: remove it",
                    }
                )
            );
        }
    }
}
