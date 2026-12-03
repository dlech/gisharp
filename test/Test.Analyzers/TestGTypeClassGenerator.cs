// SPDX-License-Identifier: MIT

using System;
using System.Globalization;
using System.IO;
using System.Linq;
using GISharp.Analyzers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using NUnit.Framework;

namespace GISharp.Test.Analyzers
{
    public class TestGTypeClassGenerator
    {
        // the generated source, and the diagnostics of the generator and of
        // the compilation with the generated source (errors and warnings)
        static (string Source, Diagnostic[] Diagnostics) Run(
            string source,
            params MetadataReference[] more
        ) => Run(source, false, more);

        // (with documentation: its diagnostics too, e.g. of crefs)
        static (string Source, Diagnostic[] Diagnostics) Run(
            string source,
            bool documentation,
            params MetadataReference[] more
        ) => Run(source, documentation, LanguageVersion.Latest, more, rules: false);

        // (and the diagnostics of GTypeRulesAnalyzer, which these tests leave
        // out: e.g. their classes have names too short for a GType name)
        internal static (string Source, Diagnostic[] Diagnostics) RunWithRules(
            string source,
            params string[] files
        ) => Run(source, false, LanguageVersion.Latest, [], rules: true, files);

        // (with more references, as a library of Library())
        internal static (string Source, Diagnostic[] Diagnostics) RunWithRules(
            string source,
            MetadataReference[] more,
            params string[] files
        ) => Run(source, false, LanguageVersion.Latest, more, rules: true, files);

        // a library of the source with the generated code (as a project
        // that uses GISharp builds it), to reference
        internal static MetadataReference Library(
            string source,
            string name = "Library",
            params MetadataReference[] more
        )
        {
            var compilation = CSharpCompilation.Create(
                name,
                [
                    CSharpSyntaxTree.ParseText(
                        source,
                        new CSharpParseOptions(LanguageVersion.Latest)
                    ),
                ],
                ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
                    .Split(Path.PathSeparator)
                    .Select(x => MetadataReference.CreateFromFile(x))
                    .Concat(more),
                new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary,
                    nullableContextOptions: NullableContextOptions.Enable
                )
            );
            CSharpGeneratorDriver
                .Create(
                    [new GTypeClassGenerator().AsSourceGenerator()],
                    parseOptions: (CSharpParseOptions)compilation.SyntaxTrees[0].Options
                )
                .RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);
            using var image = new MemoryStream();
            var emitted = output.Emit(image);
            Assert.That(emitted.Success, string.Join("\n", emitted.Diagnostics));
            return MetadataReference.CreateFromImage(image.ToArray());
        }

        // (of a language version)
        static (string Source, Diagnostic[] Diagnostics) Run(
            string source,
            bool documentation,
            LanguageVersion version,
            MetadataReference[] more,
            bool rules = false,
            string[]? files = null
        )
        {
            files ??= [];
            var options = new CSharpParseOptions(
                version,
                documentation ? DocumentationMode.Diagnose : DocumentationMode.Parse
            );
            // (the framework and GISharp, which this project references)
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
                .Split(Path.PathSeparator)
                .Select(x => MetadataReference.CreateFromFile(x));
            var compilation = CSharpCompilation.Create(
                "Test",
                // (and more files, each a tree of its own)
                [
                    CSharpSyntaxTree.ParseText(source, options),
                    .. files.Select(
                        (x, i) => CSharpSyntaxTree.ParseText(x, options, path: $"File{i}.cs")
                    ),
                ],
                references.Concat(more),
                new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary,
                    nullableContextOptions: NullableContextOptions.Enable
                )
            );
            // (the generated code parsed as the source, e.g. its docs)
            CSharpGeneratorDriver
                .Create(
                    [new GTypeClassGenerator().AsSourceGenerator()],
                    parseOptions: (CSharpParseOptions)compilation.SyntaxTrees[0].Options
                )
                .RunGeneratorsAndUpdateCompilation(
                    compilation,
                    out var output,
                    out var diagnostics
                );
            var generated = string.Join(
                "\n",
                output.SyntaxTrees.Skip(1 + files.Length).Select(x => x.ToString())
            );
            // (and of GTypeClassAnalyzer, which reports the generator's)
            DiagnosticAnalyzer[] analyzers = rules
                ? [new GTypeClassAnalyzer(), new GTypeRulesAnalyzer(), new ObjectUsageAnalyzer()]
                : [new GTypeClassAnalyzer()];
            var all = diagnostics
                .Concat(
                    output
                        .WithAnalyzers([.. analyzers])
                        .GetAllDiagnosticsAsync()
                        .GetAwaiter()
                        .GetResult()
                )
                .Where(x => x.Severity >= DiagnosticSeverity.Warning)
                .ToArray();
            return (generated, all);
        }

        static string Strip(string s) => string.Concat(s.Where(x => !char.IsWhiteSpace(x)));

        [Test]
        public void TestSealed()
        {
            var (source, diagnostics) = Run(
                """
                using GISharp.Lib.GObject;
                using GISharp.Runtime;

                namespace Test
                {
                    [GType]
                    sealed partial class Counter : Object
                    {
                        [GProperty("start", Construct = GPropertyConstruct.Only)]
                        public int Start { get; set; }

                        [GProperty]
                        public string? Label { get; set; }

                        // (not registered: not public)
                        [GProperty("hidden")]
                        internal int Hidden { get; set; }

                        public Counter(int start) : this(new ConstructProperties { Start = start }) { }
                    }
                }
                """
            );
            Assert.That(diagnostics, Is.Empty);
            var s = Strip(source);
            Assert.That(
                s,
                Does.Contain(
                    Strip(
                        "public Counter(global::System.IntPtr handle, global::GISharp.Runtime.Transfer ownership) : base(handle, ownership)"
                    )
                )
            );
            // (sealed: the constructor takes the values to the parent's;
            // private, for the constructor that it declares, which calls it)
            Assert.That(
                s,
                Does.Contain(
                    Strip(
                        "private Counter(ConstructProperties properties) : base(properties.GetValues())"
                    )
                )
            );
            Assert.That(s, Does.Not.Contain(Strip("protected Counter(")));
            // (it declares a constructor: none without parameters)
            Assert.That(s, Does.Not.Contain(Strip("Counter() :")));
            Assert.That(
                s,
                Does.Contain(
                    Strip(
                        "public int @Start { init => __values = global::GISharp.Lib.GObject.Object.PropertyValues.With(__values, \"start\", value); }"
                    )
                )
            );
            // (the name of the C# property, as the runtime registers it)
            Assert.That(s, Does.Contain(Strip("With(__values, \"Label\", value)")));
            // (it has no member, but its name is the runtime's by reflection)
            Assert.That(s, Does.Not.Contain(Strip("With(__values, \"hidden\"")));
            Assert.That(s, Does.Contain(Strip("case \"hidden\": return false;")));
            Assert.That(
                s,
                Does.Contain(Strip("case \"start\": this.@Start = value.Get<int>(); return true;"))
            );
            Assert.That(
                s,
                Does.Contain(Strip("case \"Label\": value.Set(this.@Label); return true;"))
            );
            // (Object has none, so it hides none)
            Assert.That(s, Does.Contain(Strip("public struct ConstructProperties")));
        }

        [Test]
        public void TestNoConstructors()
        {
            // (one without parameters, as C# declares for a class without any,
            // protected for an abstract one)
            var (source, diagnostics) = Run(
                """
                using GISharp.Lib.GObject;
                using GISharp.Runtime;

                [GType]
                partial class Plain : Object
                {
                }

                [GType]
                abstract partial class Shape : Object
                {
                }

                // (it initializes something there, which a constructor without
                // parameters would not: none, and a warning)
                [GType]
                sealed partial class WithHandle : Object
                {
                    public int Field { get; }

                    public WithHandle(System.IntPtr handle, Transfer ownership)
                        : base(handle, ownership) => Field = 1;
                }

                static class Use
                {
                    static Plain New() => new Plain();
                }
                """
            );
            Assert.That(
                diagnostics.Select(x => (x.Id, x.Location.GetLineSpan().StartLinePosition.Line)),
                Is.EquivalentTo(new[] { ("GI1002", 20) })
            );
            var s = Strip(source);
            Assert.That(
                s,
                Does.Contain(
                    Strip(
                        "public Plain() : this(global::GISharp.Lib.GObject.Object.PropertyValues.Empty)"
                    )
                )
            );
            Assert.That(
                s,
                Does.Contain(
                    Strip(
                        "protected Plain(global::GISharp.Lib.GObject.Object.PropertyValues properties) : base(properties)"
                    )
                )
            );
            Assert.That(
                s,
                Does.Contain(
                    Strip(
                        "public Plain(ConstructProperties properties) : this(properties.GetValues())"
                    )
                )
            );
            Assert.That(s, Does.Contain(Strip("protected Shape() : this(")));
            // (for its own constructors, and for those of its subclasses)
            Assert.That(s, Does.Contain(Strip("protected Shape(ConstructProperties properties)")));
            Assert.That(s, Does.Not.Contain(Strip("WithHandle() :")));
            // (no properties: no field, no dispatch)
            Assert.That(s, Does.Not.Contain("values;"));
            Assert.That(s, Does.Not.Contain("TrySetGProperty"));
        }

        [Test]
        public void TestSubclasses()
        {
            // (of a class from C, whose members it copies, and of a class
            // defined in C#, whose own properties it has, through it)
            var (source, diagnostics) = Run(
                """
                using GISharp.Lib.Gio;
                using GISharp.Runtime;

                [GType]
                partial class MyApp : Application
                {
                    [GProperty("level")]
                    public int Level { get; set; }
                }

                [GType]
                sealed partial class MyOtherApp : MyApp
                {
                    [GProperty("mode")]
                    public string? Mode { get; set; }

                    // (by the name of the parent's member)
                    public MyOtherApp(string id) : this(new ConstructProperties { ApplicationId = id, Level = 1, Mode = "m" }) { }
                }
                """
            );
            Assert.That(diagnostics, Is.Empty);
            var s = Strip(source);
            Assert.That(s, Does.Contain(Strip("public new struct ConstructProperties")));
            Assert.That(
                s,
                Does.Contain(
                    Strip(
                        "public string? @ApplicationId { init => __values = global::GISharp.Lib.GObject.Object.PropertyValues.With(__values, new global::GISharp.Lib.Gio.Application.ConstructProperties { @ApplicationId = value }.GetValues()); }"
                    )
                )
            );
            // (an obsolete one stays obsolete, without a warning for its code)
            Assert.That(s, Does.Contain(Strip("[global::System.ObsoleteAttribute(")));
            Assert.That(
                s,
                Does.Contain(Strip(")] public GISharp.Lib.Gio.IActionGroup? @ActionGroup"))
                    .Or.Contain(
                        Strip(")] public global::GISharp.Lib.Gio.IActionGroup? @ActionGroup")
                    )
            );
            // (the subclass sets the property of its parent through the
            // parent's code)
            Assert.That(s.Split(Strip("case \"level\"")).Length - 1, Is.EqualTo(2));
            Assert.That(s, Does.Contain(Strip("return base.TrySetGProperty(name, ref value);")));
        }

        [Test]
        public void TestNotPartial()
        {
            var (_, diagnostics) = Run(
                """
                using System;
                using GISharp.Lib.GObject;
                using GISharp.Runtime;
                using Object = GISharp.Lib.GObject.Object;

                [GType]
                sealed class NoHandle : Object
                {
                    public NoHandle() : base(PropertyValues.Empty) { }
                }

                // (it works without the generated members, but by reflection)
                [GType]
                sealed class WithHandle : Object
                {
                    public WithHandle() : base(PropertyValues.Empty) { }
                    public WithHandle(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }

                class Outer
                {
                    [GType]
                    sealed partial class Nested : Object
                    {
                    }
                }

                // (the generated code is in another file)
                [GType]
                file sealed partial class Local : Object
                {
                }
                """
            );
            Assert.That(
                diagnostics.Select(x =>
                    (x.Id, x.GetMessage(CultureInfo.InvariantCulture).Split('\'')[1])
                ),
                Is.EquivalentTo(
                    new[]
                    {
                        ("GI1001", "NoHandle"),
                        ("GI1001", "WithHandle"),
                        ("GI1001", "Nested"),
                        ("GI1001", "Local"),
                    }
                )
            );
            Assert.That(
                diagnostics.Select(x => x.Severity),
                Is.All.EqualTo(DiagnosticSeverity.Error)
            );
        }

        [Test]
        public void TestHidesInitOnly()
        {
            // (a property that hides one of its parent, which the code can't
            // set: by reflection, not by the parent's code)
            var (source, diagnostics) = Run(
                """
                using GISharp.Lib.GObject;
                using GISharp.Runtime;

                [GType]
                partial class A : Object
                {
                    [GProperty("count")]
                    public int Count { get; set; }
                }

                [GType]
                sealed partial class B : A
                {
                    [GProperty("count")]
                    public new int Count { get; init; }
                }
                """
            );
            Assert.That(diagnostics, Is.Empty);
            var b = Strip(source[source.IndexOf("partial class B", StringComparison.Ordinal)..]);
            var set = b[..b.IndexOf("TryGetGProperty", StringComparison.Ordinal)];
            Assert.That(set, Does.Contain(Strip("case \"count\": return false;")));
            Assert.That(b, Does.Contain(Strip("case \"count\": value.Set(this.@Count);")));
        }

        [Test]
        public void TestObsoleteAndExperimental()
        {
            // (the code doesn't use one that it can't: by reflection; its
            // member of ConstructProperties has the same attributes)
            var (source, diagnostics) = Run(
                """
                using System;
                using System.Diagnostics.CodeAnalysis;
                using GISharp.Lib.GObject;
                using GISharp.Runtime;

                [GType]
                sealed partial class C : GISharp.Lib.GObject.Object
                {
                    [GProperty("error"), Obsolete("e", true)]
                    public int Error { get; set; }

                    [GProperty("id"), Obsolete("i", DiagnosticId = "TEST01")]
                    public int Id { get; set; }

                    [GProperty("exp"), Experimental("TEST02")]
                    public int Exp { get; set; }

                    [GProperty("old"), Obsolete("o")]
                    public int Old { get; set; }
                }
                """
            );
            Assert.That(diagnostics, Is.Empty);
            var s = Strip(source);
            Assert.That(s, Does.Contain(Strip("[global::System.ObsoleteAttribute(\"e\", true)]")));
            Assert.That(
                s,
                Does.Contain(
                    Strip("[global::System.ObsoleteAttribute(\"i\", DiagnosticId = \"TEST01\")]")
                )
            );
            Assert.That(
                s,
                Does.Contain(
                    Strip(
                        "[global::System.Diagnostics.CodeAnalysis.ExperimentalAttribute(\"TEST02\")]"
                    )
                )
            );
            foreach (var name in new[] { "error", "id", "exp" })
            {
                Assert.That(
                    s.Split(Strip($"case \"{name}\": return false;")).Length - 1,
                    Is.EqualTo(2),
                    name
                );
            }
            Assert.That(s, Does.Contain(Strip("case \"old\": this.@Old = value.Get<int>();")));
        }

        [Test]
        public void TestPrimaryConstructorAbstract()
        {
            // (an error too: a subclass gets no constructor for a handle,
            // so GLib can't create an object of it)
            var (source, diagnostics) = Run(
                """
                using GISharp.Lib.GObject;
                using GISharp.Runtime;

                [GType]
                abstract partial class P(int x) : GISharp.Lib.GObject.Object(PropertyValues.Empty)
                {
                    public int X { get; } = x;
                }

                [GType]
                sealed partial class C : P
                {
                    public C() : base(1) { }
                }
                """
            );
            Assert.That(
                diagnostics.Select(x => (x.Id, x.Severity)),
                Is.EquivalentTo(
                    new[]
                    {
                        ("GI1004", DiagnosticSeverity.Error),
                        ("GI1003", DiagnosticSeverity.Warning),
                    }
                )
            );
            Assert.That(Strip(source), Does.Not.Contain(Strip("C(global::System.IntPtr handle")));
        }

        [Test]
        public void TestPrimaryConstructor()
        {
            // (every other constructor must call it: none, and a warning)
            var (source, diagnostics) = Run(
                """
                using GISharp.Lib.GObject;
                using GISharp.Runtime;

                [GType]
                sealed partial class P(int x) : GISharp.Lib.GObject.Object(PropertyValues.Empty)
                {
                    [GProperty("x")]
                    public int X { get; set; } = x;
                }
                """
            );
            Assert.That(diagnostics.Select(x => x.Id), Is.EquivalentTo(new[] { "GI1004" }));
            Assert.That(diagnostics[0].Severity, Is.EqualTo(DiagnosticSeverity.Error));
            var s = Strip(source);
            Assert.That(s, Does.Not.Contain(Strip("public P(")));
            Assert.That(s, Does.Contain(Strip("public struct ConstructProperties")));
            Assert.That(s, Does.Contain(Strip("case \"x\": this.@X = value.Get<int>();")));
        }

        [Test]
        public void TestNoParentConstructor()
        {
            // (a parent that is not partial, without a constructor with
            // PropertyValues: the constructors that would call it are not
            // generated, and a warning)
            var (source, diagnostics) = Run(
                """
                using System;
                using GISharp.Lib.GObject;
                using GISharp.Runtime;
                using Object = GISharp.Lib.GObject.Object;

                [GType]
                class Base : Object
                {
                    public Base() : base(PropertyValues.Empty) { }
                    public Base(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }

                [GType]
                sealed partial class Child : Base
                {
                }
                """
            );
            Assert.That(
                diagnostics.Select(x =>
                    (x.Id, x.GetMessage(CultureInfo.InvariantCulture).Split('\'')[1])
                ),
                Is.EquivalentTo(new[] { ("GI1001", "Base"), ("GI1003", "Child") })
            );
            Assert.That(
                diagnostics.Single(x => x.Id == "GI1003").GetMessage(CultureInfo.InvariantCulture),
                Is.EqualTo(
                    "Not all constructors of 'Child' are generated, as its parent 'Base' lacks an accessible constructor for PropertyValues, which the one with ConstructProperties calls"
                )
            );
            var s = Strip(source);
            Assert.That(s, Does.Contain(Strip("public Child(global::System.IntPtr handle")));
            Assert.That(s, Does.Not.Contain(Strip("Child(ConstructProperties")));
            // (but the one that C# would declare, which the one for a handle replaces)
            Assert.That(s, Does.Contain(Strip("public Child() : base()")));
        }

        [Test]
        public void TestNoParentConstructorMessages()
        {
            // (the constructor for a handle missing, both, and one for
            // PropertyValues missing where nothing would call it)
            var (_, diagnostics) = Run(
                """
                using System;
                using GISharp.Lib.GObject;
                using GISharp.Runtime;
                using Object = GISharp.Lib.GObject.Object;

                [GType]
                partial class NoHandle : Object
                {
                    protected NoHandle(PropertyValues values) : base(values) { }

                    private NoHandle(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }

                [GType]
                partial class HandleChild : NoHandle
                {
                }

                [GType]
                partial class Neither : Object
                {
                    private Neither(PropertyValues values) : base(values) { }

                    private Neither(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }

                [GType]
                partial class BothChild : Neither
                {
                }

                #pragma warning disable GI1001
                [GType]
                class Base : Object
                {
                    public Base() : base(PropertyValues.Empty) { }

                    public Base(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }
                #pragma warning restore GI1001

                [GType]
                sealed partial class OwnStruct : Base
                {
                    public struct ConstructProperties { }
                }

                // (C# declares the one without parameters, as no other is
                // generated)
                [GType]
                partial class NoHandleChild : Base2
                {
                }

                #pragma warning disable GI1001
                [GType]
                class HandleOnly : Object
                {
                    public HandleOnly(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }
                #pragma warning restore GI1001

                [GType]
                partial class Middle : HandleOnly
                {
                }

                [GType]
                partial class Grandchild : Middle
                {
                }

                #pragma warning disable GI1001
                [GType]
                class Base2 : Object
                {
                    public Base2() : base(PropertyValues.Empty) { }
                }
                #pragma warning restore GI1001
                """
            );
            Assert.That(
                diagnostics
                    .Where(x => x.Id == "GI1003")
                    .Select(x => x.GetMessage(CultureInfo.InvariantCulture)),
                Is.EquivalentTo(
                    new[]
                    {
                        "Not all constructors of 'HandleChild' are generated, as its parent 'NoHandle' lacks an accessible constructor for a handle, which the one for an object that GLib creates calls",
                        "Not all constructors of 'NoHandleChild' are generated, as its parent 'Base2' lacks an accessible constructor for a handle, which the one for an object that GLib creates calls, and one for PropertyValues, which the ones with PropertyValues and with ConstructProperties call",
                        "Not all constructors of 'Middle' are generated, as its parent 'HandleOnly' lacks an accessible constructor for PropertyValues, which the ones with PropertyValues, with ConstructProperties and without parameters call",
                        "Not all constructors of 'Grandchild' are generated, as its parent 'Middle' lacks an accessible constructor for PropertyValues, which the ones with PropertyValues, with ConstructProperties and without parameters call",
                        "Not all constructors of 'BothChild' are generated, as its parent 'Neither' lacks an accessible constructor for a handle, which the one for an object that GLib creates calls, and one for PropertyValues, which the ones with PropertyValues, with ConstructProperties and without parameters call",
                    }
                ),
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestNoParentConstructorGrandparent()
        {
            // (the generated constructor for a handle of the parent removes
            // the one without parameters that C# would declare: none is
            // generated that calls base())
            var (source, diagnostics) = Run(
                """
                using System;
                using GISharp.Lib.GObject;
                using GISharp.Runtime;
                using Object = GISharp.Lib.GObject.Object;

                #pragma warning disable GI1001
                [GType]
                class HandleOnly : Object
                {
                    public HandleOnly(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }
                #pragma warning restore GI1001

                [GType]
                partial class Middle : HandleOnly
                {
                }

                [GType]
                sealed partial class Grandchild : Middle
                {
                }
                """
            );
            Assert.That(
                diagnostics.Where(x => x.Severity == DiagnosticSeverity.Error),
                Is.Empty,
                string.Join("\n", diagnostics)
            );
            Assert.That(Strip(source), Does.Not.Contain(Strip("Grandchild() : base()")));
        }

        [Test]
        public void TestOwnConstructProperties()
        {
            // (a member of its own by the name: none generated)
            var (source, diagnostics) = Run(
                """
                using GISharp.Lib.GObject;
                using GISharp.Runtime;

                [GType]
                sealed partial class D : GISharp.Lib.GObject.Object
                {
                    public struct ConstructProperties { }

                    public D(ConstructProperties properties) : base(PropertyValues.Empty) { }
                }
                """
            );
            Assert.That(diagnostics, Is.Empty);
            Assert.That(source, Does.Not.Contain("struct ConstructProperties"));
        }

        [Test]
        public void TestNotGenerated()
        {
            // (a class from C, and a class that is not a GObject)
            var (source, diagnostics) = Run(
                """
                using GISharp.Runtime;

                [GType("Foo", IsProxyForUnmanagedType = true)]
                partial class Proxy : GISharp.Lib.GObject.Object
                {
                    public Proxy(System.IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }

                [GType]
                partial class NotObject
                {
                }
                """
            );
            Assert.That(diagnostics, Is.Empty);
            Assert.That(source, Is.Empty);
        }

        [Test]
        public void TestExplicitImplementation()
        {
            // (the property of a GObject interface, by its name)
            var (source, diagnostics) = Run(
                """
                using GISharp.Lib.Gio;
                using GISharp.Lib.GLib;
                using GISharp.Runtime;

                [GType]
                sealed partial class MyAction : GISharp.Lib.GObject.Object, IAction, IActionImplementation
                {
                    bool IAction.Enabled => true;
                    string? IAction.Name => "a";
                    VariantType? IAction.ParameterType => null;
                    Variant? IAction.State => null;
                    VariantType? IAction.StateType => null;
                    void IActionImplementation.DoActivate(Variant? parameter) { }
                    void IActionImplementation.DoChangeState(Variant value) { }
                    bool IActionImplementation.DoGetEnabled() => true;
                    UnownedUtf8 IActionImplementation.DoGetName() => default;
                    VariantType? IActionImplementation.DoGetParameterType() => null;
                    Variant? IActionImplementation.DoGetState() => null;
                    Variant? IActionImplementation.DoGetStateHint() => null;
                    VariantType? IActionImplementation.DoGetStateType() => null;
                }
                """
            );
            Assert.That(
                diagnostics.Where(x => x.Severity == DiagnosticSeverity.Error),
                Is.Empty,
                string.Join("\n", diagnostics.Select(x => x.ToString()))
            );
            var s = Strip(source);
            Assert.That(
                s,
                Does.Contain(
                    Strip(
                        "case \"enabled\": value.Set(((global::GISharp.Lib.Gio.IAction)this).@Enabled); return true;"
                    )
                )
            );
        }

        [Test]
        public void TestInaccessibleParentConstructors()
        {
            // (its own, which are not generated: private)
            var (source, diagnostics) = Run(
                """
                using System;
                using GISharp.Lib.GObject;
                using GISharp.Runtime;
                using Object = GISharp.Lib.GObject.Object;

                [GType]
                partial class PBase : Object
                {
                    private PBase(IntPtr h, Transfer o) : base(h, o) { }
                    private PBase(PropertyValues p) : base(p) { }
                    public PBase() : this(PropertyValues.Empty) { }
                }

                [GType]
                sealed partial class PChild : PBase
                {
                }
                """
            );
            Assert.That(
                diagnostics.Select(x =>
                    (x.Id, x.GetMessage(CultureInfo.InvariantCulture).Split('\'')[1])
                ),
                Is.EquivalentTo(new[] { ("GI1003", "PChild") })
            );
            Assert.That(Strip(source), Does.Not.Contain(Strip("public PChild(")));
        }

        [Test]
        public void TestExperimentalType()
        {
            // (the generated code uses the type: not a use of it)
            var (_, diagnostics) = Run(
                """
                using System;
                using System.Diagnostics.CodeAnalysis;
                using GISharp.Runtime;

                #pragma warning disable EXP1, OBS1

                [Experimental("EXP1")]
                public enum Mode { A }

                [Obsolete("o", DiagnosticId = "OBS1")]
                public enum Old { A }

                [GType]
                sealed partial class C : GISharp.Lib.GObject.Object
                {
                    [GProperty("mode")]
                    public Mode M { get; set; }

                    [GProperty("old")]
                    public Old O { get; set; }
                }
                """
            );
            Assert.That(
                diagnostics,
                Is.Empty,
                string.Join("\n", diagnostics.Select(x => x.ToString()))
            );
        }

        [Test]
        public void TestParentOwnConstructProperties()
        {
            // (a parent's own, without GetValues(): by the parent's
            // properties instead)
            var (source, diagnostics) = Run(
                """
                using GISharp.Lib.GObject;
                using GISharp.Runtime;

                [GType]
                partial class D : GISharp.Lib.GObject.Object
                {
                    [GProperty("x")]
                    public int X { get; set; }

                    public struct ConstructProperties { public int X { init { } } }

                    public D(ConstructProperties p) : base(PropertyValues.Empty) { }

                    protected D(PropertyValues p) : base(p) { }
                }

                [GType]
                sealed partial class E : D
                {
                }
                """
            );
            Assert.That(
                diagnostics,
                Is.Empty,
                string.Join("\n", diagnostics.Select(x => x.ToString()))
            );
            var s = Strip(source);
            Assert.That(s, Does.Contain(Strip("public new struct ConstructProperties")));
            Assert.That(
                s,
                Does.Contain(
                    Strip(
                        "@X { init => __values = global::GISharp.Lib.GObject.Object.PropertyValues.With(__values, \"x\", value); }"
                    )
                )
            );
        }

        [Test]
        public void TestGeneric()
        {
            var (source, diagnostics) = Run(
                """
                using GISharp.Runtime;

                partial class Outer<T>
                {
                    [GType]
                    sealed partial class Inner : GISharp.Lib.GObject.Object
                    {
                    }
                }
                """
            );
            Assert.That(
                diagnostics.Select(x =>
                    (x.Id, x.GetMessage(CultureInfo.InvariantCulture).Split('\'')[1])
                ),
                Is.EquivalentTo(new[] { ("GI1005", "Inner") })
            );
            Assert.That(source, Is.Empty);
        }

        [Test]
        public void TestOverrides()
        {
            // (an override with only a getter: the setter of the property
            // that it overrides; a property that hides one of its parent,
            // read-only: no member for the parent's, by C# name or by GObject
            // name; one that is not public, not registered: by reflection)
            var (source, diagnostics) = Run(
                """
                using GISharp.Lib.GObject;
                using GISharp.Runtime;

                [GType]
                partial class B1 : GISharp.Lib.GObject.Object
                {
                    [GProperty("n")]
                    public virtual int N { get; set; }

                    [GProperty("count")]
                    public int Count { get; set; }

                    [GProperty("title")]
                    public string? Title { get; set; }

                    [GProperty("x")]
                    public int X { get; set; }
                }

                [GType]
                sealed partial class B2 : B1
                {
                    public override int N { get => 1; }

                    [GProperty("count")]
                    public new int Count => 5;

                    [GProperty("title")]
                    public string? MyTitle => "t";

                    [GProperty("x")]
                    internal new int X { get; set; }

                    [GProperty("y")]
                    public int Y { get; set; }
                }
                """
            );
            Assert.That(
                diagnostics,
                Is.Empty,
                string.Join("\n", diagnostics.Select(x => x.ToString()))
            );
            var b2 = Strip(source[source.IndexOf("partial class B2", StringComparison.Ordinal)..]);
            Assert.That(b2, Does.Contain(Strip("case \"n\": this.@N = value.Get<int>();")));
            Assert.That(b2, Does.Contain(Strip("public int @N {")));
            Assert.That(b2, Does.Not.Contain(Strip("@Count {")));
            Assert.That(b2, Does.Not.Contain(Strip("@Title {")));
            Assert.That(b2, Does.Not.Contain(Strip("@MyTitle {")));
            Assert.That(b2, Does.Contain(Strip("case \"x\": return false;")));
        }

        [Test]
        public void TestCached()
        {
            // (a change elsewhere: the same output, cached)
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
                .Split(Path.PathSeparator)
                .Select(x => MetadataReference.CreateFromFile(x));
            var options = new CSharpParseOptions(LanguageVersion.Latest);
            var compilation = CSharpCompilation.Create(
                "Test",
                [
                    CSharpSyntaxTree.ParseText(
                        """
                        using GISharp.Runtime;

                        [GType]
                        sealed class NotPartial : GISharp.Lib.GObject.Object
                        {
                        }

                        [GType]
                        sealed partial class C : GISharp.Lib.GObject.Object
                        {
                            [GProperty("x")]
                            public int X { get; set; }
                        }
                        """,
                        options
                    ),
                ],
                references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)
            );
            GeneratorDriver driver = CSharpGeneratorDriver.Create(
                [new GTypeClassGenerator().AsSourceGenerator()],
                parseOptions: options,
                driverOptions: new GeneratorDriverOptions(
                    IncrementalGeneratorOutputKind.None,
                    trackIncrementalGeneratorSteps: true
                )
            );
            driver = driver.RunGenerators(compilation);
            driver = driver.RunGenerators(
                compilation.AddSyntaxTrees(CSharpSyntaxTree.ParseText("class Other { }", options))
            );
            var result = driver.GetRunResult().Results.Single();
            Assert.That(result.Diagnostics, Is.Empty);
            var reasons = result
                .TrackedOutputSteps.SelectMany(x => x.Value)
                .SelectMany(x => x.Outputs)
                .Select(x => x.Reason)
                .ToList();
            Assert.That(reasons, Is.Not.Empty);
            Assert.That(
                reasons,
                Is.All.EqualTo(IncrementalStepRunReason.Cached)
                    .Or.EqualTo(IncrementalStepRunReason.Unchanged)
            );
        }

        [Test]
        public void TestOwnConstructorWithConstructProperties()
        {
            // (the struct that it names is its own, generated, not the
            // parent's, which it binds to here)
            var (source, diagnostics) = Run(
                """
                using GISharp.Lib.Gio;
                using GISharp.Runtime;

                [GType]
                partial class A : Application
                {
                    [GProperty("level")]
                    public int Level { get; set; }

                    public A(ConstructProperties properties) : this(properties.GetValues()) { }
                }

                [GType]
                sealed partial class B : A
                {
                    public B(B.ConstructProperties properties) : base(properties.GetValues()) { }
                }

                // (the parent's, by its name: its own is generated)
                [GType]
                sealed partial class C : Application
                {
                    public C(Application.ConstructProperties properties) : base(properties.GetValues()) { }

                    static C New() => new C(new ConstructProperties { ApplicationId = "c" });
                }
                """
            );
            Assert.That(
                diagnostics,
                Is.Empty,
                string.Join("\n", diagnostics.Select(x => x.ToString()))
            );
            Assert.That(
                Strip(source),
                Does.Not.Contain(Strip("A(ConstructProperties properties) :"))
            );
            Assert.That(
                Strip(source),
                Does.Contain(Strip("private C(ConstructProperties properties) :"))
            );
        }

        [Test]
        public void TestNoParentConstructorParameterless()
        {
            // (the one without parameters that C# would declare, which the
            // one for a handle replaces)
            var (_, diagnostics) = Run(
                """
                using System;
                using GISharp.Lib.GObject;
                using GISharp.Runtime;
                using Object = GISharp.Lib.GObject.Object;

                [GType]
                class Base : Object
                {
                    public Base() : base(PropertyValues.Empty) { }
                    public Base(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }

                [GType]
                sealed partial class Child : Base
                {
                    static Child New() => new Child();
                }
                """
            );
            Assert.That(
                diagnostics.Select(x => x.Id),
                Is.EquivalentTo(new[] { "GI1001", "GI1003" })
            );
        }

        [Test]
        public void TestUsedTypesAndOverrides()
        {
            // (a type argument, an element type, an overridden property)
            var (_, diagnostics) = Run(
                """
                using System;
                using System.Collections.Generic;
                using System.Diagnostics.CodeAnalysis;
                using GISharp.Runtime;

                #pragma warning disable EXP1, CS0672

                [Experimental("EXP1")]
                public enum Mode { A }

                [GType]
                partial class B : GISharp.Lib.GObject.Object
                {
                    [GProperty("n"), Obsolete("x", true)]
                    public virtual int N { get; set; }
                }

                [GType]
                sealed partial class C : B
                {
                    [GProperty("mode")]
                    public Mode? M { get; set; }

                    [GProperty("modes")]
                    public Mode[]? Ms { get; set; }

                    [GProperty("list")]
                    public List<Mode>? L { get; set; }

                    public override int N { get; set; }
                }
                """
            );
            Assert.That(
                diagnostics,
                Is.Empty,
                string.Join("\n", diagnostics.Select(x => x.ToString()))
            );
        }

        [Test]
        public void TestSuppressed()
        {
            // (at its location in the source)
            var (_, diagnostics) = Run(
                """
                using GISharp.Runtime;

                #pragma warning disable GI1001
                [GType]
                sealed class NotPartial : GISharp.Lib.GObject.Object
                {
                    public NotPartial() : base(PropertyValues.Empty) { }
                }
                #pragma warning restore GI1001
                """
            );
            Assert.That(
                diagnostics,
                Is.Empty,
                string.Join("\n", diagnostics.Select(x => x.ToString()))
            );
        }

        [Test]
        public void TestHandleConstructorCallsAnother()
        {
            var (_, diagnostics) = Run(
                """
                using System;
                using GISharp.Lib.GObject;
                using GISharp.Runtime;
                using Object = GISharp.Lib.GObject.Object;

                [GType]
                sealed partial class H : Object
                {
                    public H(IntPtr handle, Transfer ownership) : this(handle, ownership, 5) { }

                    H(IntPtr handle, Transfer ownership, int x) : base(handle, ownership) => X = x;

                    public int X { get; }
                }
                """
            );
            Assert.That(diagnostics.Select(x => x.Id), Is.EquivalentTo(new[] { "GI1002" }));
        }

        [Test]
        public void TestFieldOfOwnConstructor()
        {
            // (initialized by its own constructor, which calls the one with
            // ConstructProperties: no warning there)
            var (_, diagnostics) = Run(
                """
                using GISharp.Runtime;

                [GType]
                sealed partial class F : GISharp.Lib.GObject.Object
                {
                    [GProperty("x")]
                    public int X { get; set; }

                    readonly string label;

                    public F(string label) : this(new ConstructProperties { X = 1 }) => this.label = label;

                    // (one that GLib creates has none, as the warning says)
                    #pragma warning disable CS8618
                    public F(System.IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    #pragma warning restore CS8618
                }
                """
            );
            Assert.That(
                diagnostics,
                Is.Empty,
                string.Join("\n", diagnostics.Select(x => x.ToString()))
            );
        }

        [Test]
        public void TestStructMemberNames()
        {
            // (names of the struct's own: not members)
            var (source, diagnostics) = Run(
                """
                using GISharp.Runtime;

                [GType]
                sealed partial class N : GISharp.Lib.GObject.Object
                {
                    [GProperty("values")]
                    public int values { get; set; }

                    [GProperty("get-values")]
                    public int GetValues { get; set; }
                }
                """
            );
            Assert.That(
                diagnostics,
                Is.Empty,
                string.Join("\n", diagnostics.Select(x => x.ToString()))
            );
            Assert.That(Strip(source), Does.Contain(Strip("public int @values {")));
            Assert.That(Strip(source), Does.Not.Contain(Strip("public int @GetValues {")));
        }

        [Test]
        public void TestInaccessibleAccessors()
        {
            // (the accessor of the property that it overrides, private: by
            // reflection, and no member)
            var (source, diagnostics) = Run(
                """
                using GISharp.Runtime;

                [GType]
                partial class B1 : GISharp.Lib.GObject.Object
                {
                    [GProperty("n")]
                    public virtual int N { get; private set; }

                    [GProperty("m")]
                    public virtual int M { private get; set; }
                }

                [GType]
                sealed partial class B2 : B1
                {
                    public override int N => 1;

                    public override int M { set { } }
                }
                """
            );
            Assert.That(
                diagnostics,
                Is.Empty,
                string.Join("\n", diagnostics.Select(x => x.ToString()))
            );
            var b2 = Strip(source[source.IndexOf("partial class B2", StringComparison.Ordinal)..]);
            var set = b2[..b2.IndexOf("TryGetGProperty", StringComparison.Ordinal)];
            Assert.That(set, Does.Contain(Strip("case \"n\": return false;")));
            Assert.That(b2, Does.Contain(Strip("case \"m\": return false;")));
            Assert.That(b2, Does.Not.Contain(Strip("int @N {")));
        }

        [Test]
        public void TestMemberAccessibility()
        {
            // (a type less accessible than the struct: an internal member;
            // a member named as one of object: new)
            var (source, diagnostics) = Run(
                """
                using GISharp.Runtime;

                internal enum Mode { A }

                internal interface IFoo
                {
                    [GProperty("mode")]
                    Mode M { get; set; }
                }

                [GType]
                public sealed partial class C : GISharp.Lib.GObject.Object, IFoo
                {
                    Mode IFoo.M { get; set; }

                    [GProperty("equals")]
                    public new int Equals { get; set; }
                }
                """
            );
            Assert.That(
                diagnostics,
                Is.Empty,
                string.Join("\n", diagnostics.Select(x => x.ToString()))
            );
            Assert.That(Strip(source), Does.Contain(Strip("internal global::Mode @M {")));
            Assert.That(Strip(source), Does.Contain(Strip("public new int @Equals {")));
        }

        [Test]
        public void TestParentParameterless()
        {
            // (the parent's own, as C# calls it; with only optional
            // parameters too)
            var (source, diagnostics) = Run(
                """
                using System;
                using GISharp.Lib.GObject;
                using GISharp.Runtime;
                using Object = GISharp.Lib.GObject.Object;

                [GType]
                partial class P : Object
                {
                    public P() : base(PropertyValues.Empty) { }
                    protected P(PropertyValues values) : base(values) { }
                }

                [GType]
                sealed partial class C : P
                {
                }

                [GType]
                class Q : Object
                {
                    public Q(int x = 0) : base(PropertyValues.Empty) { }
                    public Q(IntPtr h, Transfer t) : base(h, t) { }
                }

                [GType]
                sealed partial class D : Q
                {
                    static D New() => new D();
                }
                """
            );
            Assert.That(
                diagnostics.Select(x => x.Id),
                Is.EquivalentTo(new[] { "GI1001", "GI1003" })
            );
            var s = Strip(source);
            Assert.That(s, Does.Contain(Strip("public C() : base()")));
            Assert.That(s, Does.Contain(Strip("public D() : base()")));
        }

        [Test]
        public void TestProtectedNested()
        {
            // (protected and internal: an internal member)
            var (source, diagnostics) = Run(
                """
                using GISharp.Runtime;

                internal class InternalT { }

                internal interface IFoo
                {
                    [GProperty("v")]
                    InternalT? V { get; set; }
                }

                public partial class Outer
                {
                    [GType]
                    protected sealed partial class C : GISharp.Lib.GObject.Object, IFoo
                    {
                        InternalT? IFoo.V { get; set; }
                    }
                }
                """
            );
            Assert.That(
                diagnostics,
                Is.Empty,
                string.Join("\n", diagnostics.Select(x => x.ToString()))
            );
            Assert.That(Strip(source), Does.Contain(Strip("internal global::InternalT? @V {")));
        }

        [Test]
        public void TestHidesByGObjectName()
        {
            // (a property of its own by the GObject name of a member of the
            // parent's struct: not that member)
            var (source, diagnostics) = Run(
                """
                using GISharp.Lib.Gio;
                using GISharp.Runtime;

                [GType]
                sealed partial class C : Application
                {
                    [GProperty("application-id")]
                    public string? MyId => "x";
                }
                """
            );
            Assert.That(
                diagnostics,
                Is.Empty,
                string.Join("\n", diagnostics.Select(x => x.ToString()))
            );
            Assert.That(Strip(source), Does.Not.Contain(Strip("@ApplicationId {")));
            Assert.That(Strip(source), Does.Contain(Strip("@Flags {")));
        }

        [Test]
        public void TestNames()
        {
            // (keywords, and the struct by global::)
            var (source, diagnostics) = Run(
                """
                using GISharp.Lib.Gio;
                using GISharp.Runtime;

                namespace @class
                {
                    [GType]
                    sealed partial class @event : GISharp.Lib.GObject.Object
                    {
                        [GProperty("x")]
                        public int X { get; set; }
                    }
                }

                [GType]
                sealed partial class G : Application
                {
                    public G(global::G.ConstructProperties p) : base(p.GetValues()) { }
                }
                """
            );
            Assert.That(
                diagnostics,
                Is.Empty,
                string.Join("\n", diagnostics.Select(x => x.ToString()))
            );
            Assert.That(Strip(source), Does.Contain(Strip("partial class @event")));
        }

        [Test]
        public void TestOtherConstructorsOfParent()
        {
            // (one of the parent with an argument that PropertyValues
            // converts to: not the one that the generated ones call)
            var (source, diagnostics) = Run(
                """
                using GISharp.Lib.GObject;
                using GISharp.Runtime;
                using Object = GISharp.Lib.GObject.Object;

                [GType]
                partial class P : Object
                {
                    [GProperty("x")]
                    public int X { get; set; }

                    public object? Tag { get; }

                    public P(object tag) : base(PropertyValues.Empty) { Tag = tag; }

                    public P(params object[] tags) : this(new ConstructProperties()) { }
                }

                [GType]
                sealed partial class C : P
                {
                }
                """
            );
            Assert.That(
                diagnostics,
                Is.Empty,
                string.Join("\n", diagnostics.Select(x => x.ToString()))
            );
            Assert.That(source, Does.Not.Contain("OverloadResolutionPriority(-1)"));
        }

        [Test]
        public void TestNamesByCase()
        {
            var (source, diagnostics) = Run(
                """
                using GISharp.Runtime;

                namespace N
                {
                    [GType]
                    sealed partial class Foo : GISharp.Lib.GObject.Object { }

                    [GType]
                    sealed partial class foo : GISharp.Lib.GObject.Object { }
                }
                """
            );
            Assert.That(
                diagnostics,
                Is.Empty,
                string.Join("\n", diagnostics.Select(x => x.ToString()))
            );
            Assert.That(Strip(source), Does.Contain(Strip("partial class Foo")));
            Assert.That(Strip(source), Does.Contain(Strip("partial class foo")));
        }

        [Test]
        public void TestAmbiguousParentParameterless()
        {
            // (base() would be ambiguous: by PropertyValues)
            var (source, diagnostics) = Run(
                """
                using GISharp.Lib.GObject;
                using GISharp.Runtime;
                using Object = GISharp.Lib.GObject.Object;

                [GType]
                partial class P : Object
                {
                    public P(int a = 0) : base(PropertyValues.Empty) { }
                    public P(string s = "") : base(PropertyValues.Empty) { }
                    protected P(PropertyValues values) : base(values) { }
                }

                [GType]
                sealed partial class C : P
                {
                }
                """
            );
            Assert.That(
                diagnostics,
                Is.Empty,
                string.Join("\n", diagnostics.Select(x => x.ToString()))
            );
            Assert.That(Strip(source), Does.Not.Contain(Strip("C() : base()")));
        }

        [Test]
        public void TestNotInitialized()
        {
            // (where it is declared, for an object that GLib creates: not in
            // the generated code)
            var (_, diagnostics) = Run(
                """
                using GISharp.Lib.GObject;
                using GISharp.Runtime;

                [GType]
                sealed partial class C : GISharp.Lib.GObject.Object
                {
                    readonly string name;
                    readonly string initialized = "";
                    string? nullable;

                    public string Auto { get; set; }
                    public string Initialized { get; set; } = "";
                    public required string Required { get; set; }
                    public string Computed => name;

                    public C(string n) : this(new ConstructProperties()) { name = n; Auto = n; }

                    void Use() => nullable = initialized;
                }

                [GType]
                sealed partial class D : GISharp.Lib.GObject.Object
                {
                    #pragma warning disable GI1006
                    readonly string name;
                    #pragma warning restore GI1006

                    public D(string n) : this(new ConstructProperties()) { name = n; }

                    public string Name => name;
                }
                """
            );
            Assert.That(
                diagnostics.Select(x =>
                    (x.Id, x.GetMessage(CultureInfo.InvariantCulture).Split('\'')[1])
                ),
                // (a required one too: GLib's object has none)
                Is.EquivalentTo(
                    new[] { ("GI1006", "name"), ("GI1006", "Auto"), ("GI1006", "Required") }
                )
            );
        }

        [Test]
        public void TestInternalTypeOfOtherAssembly()
        {
            // (a property of the parent, in another assembly, with a type that
            // is internal there: no member)
            var library = CSharpCompilation.Create(
                "L",
                [
                    CSharpSyntaxTree.ParseText(
                        """
                        using System;
                        using GISharp.Lib.GObject;
                        using GISharp.Runtime;
                        using Object = GISharp.Lib.GObject.Object;

                        namespace L
                        {
                            internal class InternalT { }

                            internal interface IFoo
                            {
                                [GProperty("v")]
                                InternalT? V { get; set; }
                            }

                            [GType]
                            public class P : Object, IFoo
                            {
                                InternalT? IFoo.V { get; set; }

                                public P(IntPtr handle, Transfer ownership) : base(handle, ownership) { }

                                protected P(PropertyValues values) : base(values) { }
                            }
                        }
                        """,
                        new CSharpParseOptions(LanguageVersion.Latest)
                    ),
                ],
                ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
                    .Split(Path.PathSeparator)
                    .Select(x => MetadataReference.CreateFromFile(x)),
                new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary,
                    nullableContextOptions: NullableContextOptions.Enable
                )
            );
            using var image = new MemoryStream();
            var emitted = library.Emit(image);
            Assert.That(emitted.Success, string.Join("\n", emitted.Diagnostics));
            var (source, diagnostics) = Run(
                """
                using GISharp.Runtime;

                [GType]
                sealed partial class C : L.P { }
                """,
                MetadataReference.CreateFromImage(image.ToArray())
            );
            Assert.That(
                diagnostics,
                Is.Empty,
                string.Join("\n", diagnostics.Select(x => x.ToString()))
            );
            Assert.That(Strip(source), Does.Not.Contain(Strip("@V {")));
        }

        [Test]
        public void TestCrefs()
        {
            // (in a namespace whose name is one of GISharp's: by global::)
            var (_, diagnostics) = Run(
                """
                using GISharp.Runtime;

                namespace App.GISharp
                {
                    /// <summary>An app.</summary>
                    [GType]
                    public sealed partial class MyApp : global::GISharp.Lib.Gio.Application
                    {
                        /// <summary>A level.</summary>
                        [GProperty("level")]
                        public int Level { get; set; }
                    }
                }
                """,
                documentation: true
            );
            Assert.That(
                diagnostics,
                Is.Empty,
                string.Join("\n", diagnostics.Select(x => x.ToString()))
            );
        }

        [Test]
        public void TestConstructorsOfAbstractAndWithValues()
        {
            // (an abstract class's own calls it; one with PropertyValues is not
            // one to make it with: public)
            var (source, diagnostics) = Run(
                """
                using GISharp.Lib.GObject;
                using GISharp.Runtime;

                [GType]
                abstract partial class Shape : GISharp.Lib.GObject.Object
                {
                    [GProperty("mode", Construct = GPropertyConstruct.Only)]
                    public int Mode { get; set; }

                    protected Shape(int m) : this(new ConstructProperties { Mode = m }) { }
                }

                [GType]
                partial class V : GISharp.Lib.GObject.Object
                {
                    [GProperty("a")]
                    public int A { get; set; }

                    protected V(PropertyValues p) : base(p) { }

                    static V New() => new V(new V.ConstructProperties { A = 2 });
                }
                """
            );
            Assert.That(
                diagnostics,
                Is.Empty,
                string.Join("\n", diagnostics.Select(x => x.ToString()))
            );
            Assert.That(
                Strip(source),
                Does.Contain(Strip("private Shape(ConstructProperties properties)"))
            );
        }

        [Test]
        public void TestNotInitializedEvent()
        {
            var (_, diagnostics) = Run(
                """
                using System;
                using GISharp.Runtime;

                [GType]
                sealed partial class E : GISharp.Lib.GObject.Object
                {
                    public event EventHandler Changed;
                    public event EventHandler? Nullable;
                    public event EventHandler Initialized = delegate { };

                    void Use() { Changed(this, EventArgs.Empty); Nullable?.Invoke(this, EventArgs.Empty); Initialized(this, EventArgs.Empty); }
                }
                """
            );
            Assert.That(
                diagnostics.Select(x =>
                    (x.Id, x.GetMessage(CultureInfo.InvariantCulture).Split('\'')[1])
                ),
                Is.EquivalentTo(new[] { ("GI1006", "Changed") })
            );
        }

        [Test]
        public void TestNotInitializedFieldKeyword()
        {
            var (_, diagnostics) = Run(
                """
                using GISharp.Runtime;

                [GType]
                sealed partial class R : GISharp.Lib.GObject.Object
                {
                    public string Name { get => field; set => field = value; }

                    public R(string n) : this(new ConstructProperties()) { Name = n; }
                }
                """
            );
            Assert.That(
                diagnostics.Select(x =>
                    (x.Id, x.GetMessage(CultureInfo.InvariantCulture).Split('\'')[1])
                ),
                Is.EquivalentTo(new[] { ("GI1006", "Name") })
            );
        }

        [Test]
        public void TestNotInitializedWithoutHandleConstructor()
        {
            // (the parent has none for a handle: the others leave it null)
            var (_, diagnostics) = Run(
                """
                using GISharp.Lib.GObject;
                using GISharp.Runtime;

                [GType]
                public class P : GISharp.Lib.GObject.Object
                {
                    protected P(PropertyValues v) : base(v) { }
                }

                [GType]
                public sealed partial class C : P
                {
                    readonly string name;

                    public string Name => name;
                }
                """
            );
            Assert.That(
                diagnostics.Select(x =>
                    (x.Id, x.GetMessage(CultureInfo.InvariantCulture).Split('\'')[1])
                ),
                Is.SupersetOf(new[] { ("GI1001", "P"), ("GI1003", "C"), ("GI1006", "name") })
            );
        }

        [Test]
        public void TestExperimentalParentOfOtherAssembly()
        {
            // (the parent's struct, which the generated code names: not a use
            // of it)
            var library = CSharpCompilation.Create(
                "L",
                [
                    CSharpSyntaxTree.ParseText(
                        """
                        using System;
                        using System.Diagnostics.CodeAnalysis;
                        using GISharp.Runtime;

                        namespace L
                        {
                            [Experimental("EXP1")]
                            [GType]
                            public partial class P : GISharp.Lib.GObject.Object
                            {
                                [GProperty("a")]
                                public int A { get; set; }
                            }

                            [Obsolete("old", DiagnosticId = "OBS9")]
                            [GType]
                            public partial class Q : GISharp.Lib.GObject.Object
                            {
                                [GProperty("b")]
                                public int B { get; set; }
                            }
                        }
                        """,
                        new CSharpParseOptions(LanguageVersion.Latest)
                    ),
                ],
                ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
                    .Split(Path.PathSeparator)
                    .Select(x => MetadataReference.CreateFromFile(x)),
                new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary,
                    nullableContextOptions: NullableContextOptions.Enable
                )
            );
            CSharpGeneratorDriver
                .Create(new GTypeClassGenerator())
                .RunGeneratorsAndUpdateCompilation(library, out var withGenerated, out _);
            using var image = new MemoryStream();
            var emitted = withGenerated.Emit(image);
            Assert.That(emitted.Success, string.Join("\n", emitted.Diagnostics));
            var (source, diagnostics) = Run(
                """
                using GISharp.Runtime;

                #pragma warning disable EXP1, OBS9
                [GType]
                public sealed partial class C : L.P { }

                [GType]
                public sealed partial class D : L.Q { }
                #pragma warning restore EXP1, OBS9
                """,
                MetadataReference.CreateFromImage(image.ToArray())
            );
            Assert.That(
                diagnostics,
                Is.Empty,
                string.Join("\n", diagnostics.Select(x => x.ToString()))
            );
            Assert.That(Strip(source), Does.Contain(Strip("new global::L.P.ConstructProperties")));
        }

        [Test]
        public void TestClassNamedConstructProperties()
        {
            var (_, diagnostics) = Run(
                """
                using GISharp.Runtime;

                namespace N
                {
                    [GType]
                    public sealed partial class ConstructProperties : GISharp.Lib.GObject.Object { }
                }
                """
            );
            Assert.That(
                diagnostics,
                Is.Empty,
                string.Join("\n", diagnostics.Select(x => x.ToString()))
            );
        }

        [TestCase(LanguageVersion.CSharp10)]
        [TestCase(LanguageVersion.CSharp12)]
        public void TestLanguageVersion(LanguageVersion version)
        {
            // (without C# 13's OverloadResolutionPriority)
            var (source, diagnostics) = Run(
                """
                using GISharp.Runtime;

                [GType]
                public partial class A : GISharp.Lib.GObject.Object
                {
                    [GProperty("x")]
                    public int X { get; set; }
                }

                [GType]
                public sealed partial class B : A { }
                """,
                false,
                version,
                []
            );
            Assert.That(
                diagnostics,
                Is.Empty,
                string.Join("\n", diagnostics.Select(x => x.ToString()))
            );
            Assert.That(source, Does.Not.Contain("OverloadResolutionPriority"));
        }

        [Test]
        public void TestPartialEventAndNullResilientField()
        {
            // (a partial event has accessors, no field; a getter that handles
            // null has a field that may be null)
            var (_, diagnostics) = Run(
                """
                using System;
                using GISharp.Runtime;

                [GType]
                public sealed partial class A : GISharp.Lib.GObject.Object
                {
                    public partial event EventHandler E;
                    public partial event EventHandler E { add { } remove { } }

                    public string Name { get => field ??= ""; set; }

                    public string Lazy
                    {
                        get
                        {
                            if (field is null)
                            {
                                field = "";
                            }
                            return field;
                        }
                        set;
                    }

                    public string Other { get => field; set; }

                    public string Trimmed { get => field.Trim(); set; }

                    public string S1 { get => string.IsNullOrEmpty(field) ? "" : field; set; }

                    public string S2 { get => field switch { null => "", var f => f }; set; }

                    public string S3 { get => field!; set; }
                }
                """
            );
            Assert.That(
                diagnostics.Select(x =>
                    (x.Id, x.GetMessage(CultureInfo.InvariantCulture).Split('\'')[1])
                ),
                Is.EquivalentTo(new[] { ("GI1006", "Other"), ("GI1006", "Trimmed") })
            );
        }

        [Test]
        public void TestExperimentalAssembly()
        {
            // (its types and members: by the ID of the assembly's)
            var library = CSharpCompilation.Create(
                "L",
                [
                    CSharpSyntaxTree.ParseText(
                        """
                        using System.Diagnostics.CodeAnalysis;
                        using GISharp.Runtime;

                        [assembly: Experimental("XA1")]

                        namespace L
                        {
                            public enum Mode { A }

                            [GType]
                            public partial class A : GISharp.Lib.GObject.Object
                            {
                                [GProperty("x")]
                                public int X { get; set; }
                            }
                        }
                        """,
                        new CSharpParseOptions(LanguageVersion.Latest)
                    ),
                ],
                ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
                    .Split(Path.PathSeparator)
                    .Select(x => MetadataReference.CreateFromFile(x)),
                new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary,
                    nullableContextOptions: NullableContextOptions.Enable
                )
            );
            CSharpGeneratorDriver
                .Create(new GTypeClassGenerator())
                .RunGeneratorsAndUpdateCompilation(library, out var withGenerated, out _);
            using var image = new MemoryStream();
            var emitted = withGenerated.Emit(image);
            Assert.That(emitted.Success, string.Join("\n", emitted.Diagnostics));
            var (_, diagnostics) = Run(
                """
                using GISharp.Runtime;

                #pragma warning disable XA1
                [GType]
                public sealed partial class B : L.A
                {
                    [GProperty("m")]
                    public L.Mode M { get; set; }
                }
                #pragma warning restore XA1
                """,
                MetadataReference.CreateFromImage(image.ToArray())
            );
            Assert.That(
                diagnostics,
                Is.Empty,
                string.Join("\n", diagnostics.Select(x => x.ToString()))
            );
        }

        [Test]
        public void TestHidesInherited()
        {
            // (a parent's member by the name, not a struct; one of object's)
            var (_, diagnostics) = Run(
                """
                using System;
                using GISharp.Lib.GObject;
                using GISharp.Runtime;

                #pragma warning disable GI1001
                [GType]
                public class A : GISharp.Lib.GObject.Object
                #pragma warning restore GI1001
                {
                    public class ConstructProperties { }

                    public A(IntPtr handle, Transfer ownership) : base(handle, ownership) { }

                    protected A(PropertyValues values) : base(values) { }
                }

                [GType]
                public sealed partial class B : A { }

                [GType]
                public sealed partial class C : GISharp.Lib.GObject.Object
                {
                    [GProperty("mc")]
                    public new int MemberwiseClone { get; set; }
                }
                """
            );
            Assert.That(
                diagnostics,
                Is.Empty,
                string.Join("\n", diagnostics.Select(x => x.ToString()))
            );
        }

        [Test]
        public void TestOldLanguageVersion()
        {
            var (source, diagnostics) = Run(
                """
                using GISharp.Runtime;

                [GType]
                public partial class A : GISharp.Lib.GObject.Object
                {
                    [GProperty("x")]
                    public int X { get; set; }
                }
                """,
                false,
                LanguageVersion.CSharp8,
                []
            );
            Assert.That(diagnostics.Select(x => x.Id), Is.EquivalentTo(new[] { "GI1007" }));
            Assert.That(source, Is.Empty);
        }

        [Test]
        public void TestObsoleteParentConstructors()
        {
            // (which the generated ones call: not a use of them)
            var library = CSharpCompilation.Create(
                "L",
                [
                    CSharpSyntaxTree.ParseText(
                        """
                        using System;
                        using System.Diagnostics.CodeAnalysis;
                        using GISharp.Lib.GObject;
                        using GISharp.Runtime;

                        namespace L
                        {
                            [GType]
                            public class P : GISharp.Lib.GObject.Object
                            {
                                [Experimental("EXPCTOR")]
                                public P(IntPtr handle, Transfer ownership) : base(handle, ownership) { }

                                [Obsolete("x", DiagnosticId = "OBSCTOR")]
                                protected P(PropertyValues values) : base(values) { }
                            }
                        }
                        """,
                        new CSharpParseOptions(LanguageVersion.Latest)
                    ),
                ],
                ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
                    .Split(Path.PathSeparator)
                    .Select(x => MetadataReference.CreateFromFile(x)),
                new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary,
                    nullableContextOptions: NullableContextOptions.Enable
                )
            );
            using var image = new MemoryStream();
            var emitted = library.Emit(image);
            Assert.That(emitted.Success, string.Join("\n", emitted.Diagnostics));
            var (_, diagnostics) = Run(
                """
                using System;
                using GISharp.Runtime;

                [GType]
                public partial class C : L.P
                {
                    [GProperty("x")]
                    public int X { get; set; }
                }

                [GType]
                partial class Q : GISharp.Lib.GObject.Object
                {
                    [Obsolete("x", DiagnosticId = "OBSPARAMLESS")]
                    public Q() : this(new ConstructProperties()) { }
                }

                [GType]
                sealed partial class R : Q { }
                """,
                MetadataReference.CreateFromImage(image.ToArray())
            );
            Assert.That(
                diagnostics,
                Is.Empty,
                string.Join("\n", diagnostics.Select(x => x.ToString()))
            );
        }

        [Test]
        public void TestContextualKeywordNames()
        {
            var (_, diagnostics) = Run(
                """
                using GISharp.Runtime;

                namespace @record
                {
                    /// <summary>A class.</summary>
                    [GType]
                    public sealed partial class @extension : GISharp.Lib.GObject.Object { }

                    /// <summary>A class.</summary>
                    public partial class @scoped
                    {
                        /// <summary>A class.</summary>
                        [GType]
                        public sealed partial class @record : GISharp.Lib.GObject.Object
                        {
                            /// <summary>A property.</summary>
                            [GProperty("re")]
                            public new int ReferenceEquals { get; set; }
                        }
                    }
                }
                """,
                documentation: true
            );
            Assert.That(
                diagnostics,
                Is.Empty,
                string.Join("\n", diagnostics.Select(x => x.ToString()))
            );
        }

        [Test]
        public void TestPrivateTypeOfNestedClass()
        {
            // (a member of a type that is private where the class is)
            var (_, diagnostics) = Run(
                """
                using GISharp.Lib.GObject;
                using GISharp.Runtime;

                public partial class Outer
                {
                    private enum E { A }

                    protected enum F { A }

                    [GType]
                    private sealed partial class C : GISharp.Lib.GObject.Object
                    {
                        [GProperty("e", Construct = GPropertyConstruct.Only)]
                        public E Mode { get; set; }

                        [GProperty("f", Construct = GPropertyConstruct.Only)]
                        public F Other { get; set; }
                    }

                    static object M() => new C.ConstructProperties { Mode = E.A, Other = F.A };
                }
                """
            );
            Assert.That(
                diagnostics,
                Is.Empty,
                string.Join("\n", diagnostics.Select(x => x.ToString()))
            );
        }

        [Test]
        public void TestRequired()
        {
            // (the constructor for a handle, which GLib calls, doesn't set
            // it; one with ConstructProperties is called with it)
            var (_, diagnostics) = Run(
                """
                using GISharp.Runtime;

                [GType]
                public sealed partial class R : GISharp.Lib.GObject.Object
                {
                    public required string Req { get; set; }

                    public required string? Nullable { get; set; }

                    public required int Value { get; set; }

                    public required string Initialized { get; set; } = "";

                    static R M() => new R(new ConstructProperties()) { Req = "", Nullable = null, Value = 1, Initialized = "" };
                }

                [GType]
                public sealed partial class S : GISharp.Lib.GObject.Object
                {
                    public required string Req { get; set; }

                    public S(System.IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }
                """
            );
            Assert.That(
                diagnostics.Select(x =>
                    (x.Id, x.GetMessage(CultureInfo.InvariantCulture).Split('\'')[1])
                ),
                Is.EquivalentTo(new[] { ("GI1006", "Req") })
            );
        }

        [Test]
        public void TestCrefOfGenericInterface()
        {
            var (_, diagnostics) = Run(
                """
                using GISharp.Runtime;

                /// <summary>An interface.</summary>
                public interface IGen<T>
                {
                    /// <summary>A property.</summary>
                    [GProperty("baz")]
                    T Baz { get; set; }
                }

                /// <summary>A class.</summary>
                [GType]
                public sealed partial class E : GISharp.Lib.GObject.Object, IGen<string>
                {
                    string IGen<string>.Baz { get; set; } = "";
                }
                """,
                documentation: true
            );
            Assert.That(
                diagnostics,
                Is.Empty,
                string.Join("\n", diagnostics.Select(x => x.ToString()))
            );
        }

        [Test]
        public void TestObsoleteErrorParentConstructor()
        {
            // (one that the generated ones can't call: GI1003; a parent
            // without a struct, and a member by its name, private: no new)
            var (_, diagnostics) = Run(
                """
                using System;
                using GISharp.Lib.GObject;
                using GISharp.Runtime;

                [GType]
                public partial class B2 : GISharp.Lib.GObject.Object
                {
                    [Obsolete("no", true)]
                    public B2(IntPtr h, Transfer o) : base(h, o) { }

                    protected B2(PropertyValues v) : base(v) { }
                }

                [GType]
                public sealed partial class D2 : B2 { }

                [GType]
                public partial class B1 : GISharp.Lib.GObject.Object
                {
                    private static int ConstructProperties() => 0;
                }

                [GType]
                public sealed partial class D1 : B1 { }
                """
            );
            Assert.That(
                diagnostics.Select(x =>
                    x.Id + " " + x.GetMessage(CultureInfo.InvariantCulture).Split('\'')[1]
                ),
                Is.EquivalentTo(new[] { "GI1003 D2" }),
                string.Join("\n", diagnostics.Select(x => x.ToString()))
            );
        }

        [Test]
        public void TestDisallowNullOwnConstructorAndPrivateParentStruct()
        {
            // ([DisallowNull], which GLib may set to null; its own experimental
            // constructor with PropertyValues, which the generated ones call;
            // a parent's struct that it can't access, as none)
            var (_, diagnostics) = Run(
                """
                using System;
                using System.Diagnostics.CodeAnalysis;
                using GISharp.Lib.GObject;
                using GISharp.Runtime;

                [GType]
                sealed partial class A : GISharp.Lib.GObject.Object
                {
                    [GProperty("name")]
                    [DisallowNull]
                    public string? Name { get; set; }
                }

                #pragma warning disable E1
                [GType]
                partial class B : GISharp.Lib.GObject.Object
                {
                    [Experimental("E1")]
                    protected B(PropertyValues properties) : base(properties) { }
                }
                #pragma warning restore E1

                [GType]
                partial class P : GISharp.Lib.GObject.Object
                {
                    [GProperty("x")]
                    public int X { get; set; }

                    private struct ConstructProperties
                    {
                        PropertyValues? v;
                        public int X { init => v = PropertyValues.With(v, "x", value); }
                        public PropertyValues GetValues() => v ?? PropertyValues.Empty;
                    }
                }

                [GType]
                sealed partial class C : P
                {
                    static C M() => new C(new ConstructProperties { X = 1 });
                }
                """
            );
            Assert.That(
                diagnostics,
                Is.Empty,
                string.Join("\n", diagnostics.Select(x => x.ToString()))
            );
        }

        [Test]
        public void TestPartialHandleConstructor()
        {
            var (_, diagnostics) = Run(
                """
                using System;
                using GISharp.Runtime;

                [GType]
                sealed partial class C : GISharp.Lib.GObject.Object
                {
                    public int F;

                    public partial C(IntPtr handle, Transfer ownership);

                    public partial C(IntPtr handle, Transfer ownership) : base(handle, ownership) { F = 1; }
                }
                """
            );
            Assert.That(diagnostics.Select(x => x.Id), Is.EquivalentTo(new[] { "GI1002" }));
        }

        [Test]
        public void TestUnderscoreName()
        {
            // (canonical, as GLib has it)
            var (source, diagnostics) = Run(
                """
                using GISharp.Runtime;

                [GType]
                sealed partial class C : GISharp.Lib.GObject.Object
                {
                    [GProperty("my_prop")]
                    public int MyProp { get; set; }
                }
                """
            );
            Assert.That(
                diagnostics,
                Is.Empty,
                string.Join("\n", diagnostics.Select(x => x.ToString()))
            );
            Assert.That(source, Does.Contain("\"my-prop\""));
            Assert.That(source, Does.Not.Contain("my_prop"));
        }

        // The GObject properties of a class defined in C# that implement a
        // property of an interface with [GProperty], by the cases of D's
        // generated TrySetGProperty(): by the interface property that
        // ObjectClass registers D's by (TryGetMatchingInterfacePropertyInfo():
        // the first with [GProperty], by Type.GetInterfaceMap(), which has a
        // class's override of its parent's implementation, in the order of
        // the interfaces). IBar is a GType interface (a proxy) and IFoo a
        // plain interface, each with P with [GProperty]; IQux a plain one
        // with P without. (GLib has no property "foo-p" to override: a class
        // that implements IFoo.P by it fails to register.)
        //
        // | class                                            | cases of D | why |
        // |--------------------------------------------------|------------|-----|
        // | D : IBar, P                                      | bar-p      | implements IBar.P |
        // | D : IBar, explicit IBar.P                        | bar-p      | the same, explicitly |
        // | D : B, B : IBar, D overrides P                   | bar-p      | the map's P is D's override |
        // | D : C : B, B : IBar, C and D override P          | bar-p      | the same, two levels down |
        // | D : B, B : IBar, D without P                     | none       | inherited: B's case |
        // | D : B, B : IBar, D hides P (new P)               | none       | the map's P is B's, and D's P has no [GProperty] |
        // | D : B, B's P with [GProperty("b-p")], D overrides | b-p       | of the property that it overrides (no interface) |
        // | D : IQux, IBar, P                                | bar-p      | the first with [GProperty] |
        // | D : IBar, IFoo, P                                | bar-p      | the first with [GProperty], by the order of the interfaces |
        // | D : IFoo, IBar, P                                | foo-p      | the same (which GTypeRulesAnalyzer, taking IBar.P, doesn't report) |
        // | D : IFoo, P                                      | foo-p      | implements IFoo.P (GI1212) |
        static readonly object[][] interfacePropertyCases =
        [
            [
                "Implicit",
                "[GType] sealed partial class D : Object, IBar { public int P { get; set; } }",
                new[] { "bar-p" },
            ],
            [
                "Explicit",
                "[GType] sealed partial class D : Object, IBar { int IBar.P { get; set; } }",
                new[] { "bar-p" },
            ],
            [
                "Override",
                "[GType] partial class B : Object, IBar { public virtual int P { get; set; } } [GType] sealed partial class D : B { public override int P { get; set; } }",
                new[] { "bar-p" },
            ],
            [
                "OverrideTwoLevels",
                "[GType] partial class B : Object, IBar { public virtual int P { get; set; } } [GType] partial class C : B { public override int P { get; set; } } [GType] sealed partial class D : C { public override int P { get; set; } }",
                new[] { "bar-p" },
            ],
            [
                "Inherited",
                "[GType] partial class B : Object, IBar { public virtual int P { get; set; } } [GType] sealed partial class D : B { }",
                Array.Empty<string>(),
            ],
            [
                "Hidden",
                "[GType] partial class B : Object, IBar { public virtual int P { get; set; } } [GType] sealed partial class D : B { public new int P { get; set; } }",
                Array.Empty<string>(),
            ],
            [
                "OverrideOwnAttribute",
                "[GType] partial class B : Object { [GProperty(\"b-p\")] public virtual int P { get; set; } } [GType] sealed partial class D : B { public override int P { get; set; } }",
                new[] { "b-p" },
            ],
            [
                "WithoutAttributeFirst",
                "[GType] sealed partial class D : Object, IQux, IBar { public int P { get; set; } }",
                new[] { "bar-p" },
            ],
            [
                "GTypeInterfaceFirst",
                "[GType] sealed partial class D : Object, IBar, IFoo { public int P { get; set; } }",
                new[] { "bar-p" },
            ],
            [
                "PlainInterfaceFirst",
                "[GType] sealed partial class D : Object, IFoo, IBar { public int P { get; set; } }",
                new[] { "foo-p" },
            ],
            [
                "PlainInterface",
                "[GType] sealed partial class D : Object, IFoo { public int P { get; set; } }",
                new[] { "foo-p" },
            ],
        ];

        [TestCaseSource(nameof(interfacePropertyCases))]
        public void TestInterfacePropertyCases(string row, string source, string[] expected)
        {
            var (generated, diagnostics) = Run(
                $$"""
                using GISharp.Lib.GObject;
                using GISharp.Runtime;
                using Object = GISharp.Lib.GObject.Object;

                [GType("Bar", IsProxyForUnmanagedType = true)]
                interface IBar
                {
                    [GProperty("bar-p")]
                    int P { get; set; }
                }

                interface IFoo
                {
                    [GProperty("foo-p")]
                    int P { get; set; }
                }

                interface IQux
                {
                    int P { get; set; }
                }

                {{source}}
                """
            );
            Assert.That(
                diagnostics.Where(x => x.Severity == DiagnosticSeverity.Error),
                Is.Empty,
                row
            );
            // (of D's TrySetGProperty())
            var of = generated.IndexOf("partial class D", StringComparison.Ordinal);
            Assert.That(of, Is.GreaterThanOrEqualTo(0), row);
            var set = generated.IndexOf(
                "TrySetGProperty(string name",
                of,
                StringComparison.Ordinal
            );
            var cases = new System.Collections.Generic.List<string>();
            if (set >= 0)
            {
                var end = generated.IndexOf(
                    "return base.TrySetGProperty",
                    set,
                    StringComparison.Ordinal
                );
                Assert.That(end, Is.GreaterThan(set), row + "\n" + generated);
                foreach (var line in generated.Substring(set, end - set).Split('\n'))
                {
                    var trimmed = line.Trim();
                    if (trimmed.StartsWith("case \"", StringComparison.Ordinal))
                    {
                        cases.Add(trimmed.Substring(6, trimmed.IndexOf('"', 6) - 6));
                    }
                }
            }
            Assert.That(cases, Is.EqualTo(expected), row + "\n" + generated);
        }
    }
}
