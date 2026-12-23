// SPDX-License-Identifier: MIT

using System;
using System.Globalization;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NUnit.Framework;

namespace GISharp.Test.Analyzers
{
    public class TestObjectUsage
    {
        static string[] Run(string source) =>
            TestGTypeClassGenerator
                .RunWithRules(
                    """
                    using System;
                    using GISharp.Lib.Gio;
                    using GISharp.Lib.GObject;
                    using GISharp.Runtime;

                    """ + source
                )
                .Diagnostics.Where(x => x.Id.StartsWith("GI13", System.StringComparison.Ordinal))
                .Select(x => $"{x.Id}: {x.GetMessage(CultureInfo.InvariantCulture)}")
                .ToArray();

        // (the type and the member of a GI1302)
        static string[] Typed(string[] diagnostics) =>
            diagnostics
                .Where(x => x.StartsWith("GI1302", System.StringComparison.Ordinal))
                .Select(x => x.Split('"')[1] + " " + x.Split(", ")[1].Split(':')[0])
                .ToArray();

        [Test]
        public void TestHandleConstructorCall()
        {
            var diagnostics = Run(
                """
                [GType("TestHandleCall")]
                sealed partial class A : GISharp.Lib.GObject.Object
                {
                    public static A Wrap(IntPtr handle) => new A(handle, Transfer.None);
                }

                class Gen<T> : GISharp.Lib.GObject.Object
                {
                    public Gen(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }

                static class B
                {
                    public static Binding Wrap(IntPtr handle) => new Binding(handle, Transfer.Full);

                    public static Gen<int> WrapGen(IntPtr handle) => new Gen<int>(handle, Transfer.None);
                }

                static partial class Outer
                {
                    [GType("TestHandleCallNested")]
                    public sealed partial class N : GISharp.Lib.GObject.Object { }
                }

                static class C
                {
                    public static Outer.N WrapN(IntPtr handle) => new Outer.N(handle, Transfer.None);
                }
                """
            );
            Assert.That(
                diagnostics.Select(x => x[..6] + x.Split('\'')[1]),
                Is.EquivalentTo(
                    new[]
                    {
                        "GI1301new A(handle, ownership)",
                        "GI1301new Binding(handle, ownership)",
                        "GI1301new Gen<int>(handle, ownership)",
                        "GI1301new Outer.N(handle, ownership)",
                    }
                ),
                string.Join("\n", diagnostics)
            );
            // (the fix, of the constructors that the class has, which builds:
            // TestHandleConstructorFix)
            Assert.That(
                diagnostics.Select(x => x.Split(" ownership must match the handle's; ")[1]),
                Is.EquivalentTo(
                    new[]
                    {
                        "use Opaque.GetInstance<A>(handle, ownership) for a handle from C, or new A() or new A(new() { … }) to create an object",
                        "use Opaque.GetInstance<Binding>(handle, ownership) for a handle from C, or new Binding(new() { … }) to create an object",
                        "use Opaque.GetInstance<Gen<int>>(handle, ownership) for a handle from C",
                        "use Opaque.GetInstance<Outer.N>(handle, ownership) for a handle from C, or new Outer.N() or new Outer.N(new() { … }) to create an object",
                    }
                ),
                string.Join("\n", diagnostics)
            );
        }

        // (not in a factory registered with the runtime, which an error of
        // the runtime tells a hand-written proxy to register; but in another
        // lambda)
        // the GI1301 of statements in a method of a proxy class A
        static int CountInRegister(string statements) =>
            Run(
                    $$"""
                    [GType("TestHandleFactory", IsProxyForUnmanagedType = true)]
                    sealed class A : GISharp.Lib.GObject.Object
                    {
                        public A(IntPtr handle, Transfer ownership)
                            : base(handle, ownership) { }

                        static readonly GType _GType = default;

                        public static void Register()
                        {
                            {{statements}}
                        }
                    }
                    """
                )
                .Count(x => x.StartsWith("GI1301", StringComparison.Ordinal));

        [Test]
        public void TestHandleConstructorInRegisteredFactory()
        {
            // (what a factory registered with the runtime returns: none)
            Assert.That(
                CountInRegister(
                    """
                    GTypeRegistry.Register("TestHandleFactory", typeof(A), static () => _GType, static (handle, ownership) => new A(handle, ownership));
                    """
                ),
                Is.Zero
            );
            Assert.That(
                CountInRegister(
                    """
                    GTypeRegistry.TryRegister("TestHandleFactory", typeof(A), null, (handle, ownership) =>
                    {
                        return new A(handle, ownership);
                    }, out _);
                    """
                ),
                Is.Zero
            );
            Assert.That(
                CountInRegister(
                    """
                    Opaque.AddFactory(typeof(A), (handle, ownership) =>
                    {
                        if (handle == IntPtr.Zero)
                        {
                            return new A(handle, ownership);
                        }
                        return ownership == Transfer.None
                            ? new A(handle, ownership)
                            : (new A(handle, ownership));
                    });
                    """
                ),
                Is.Zero
            );
            Assert.That(
                CountInRegister(
                    """
                    Func<IntPtr, Transfer, IOpaque>? f = null;
                    Opaque.AddFactory(typeof(A), f ?? ((handle, ownership) => new A(handle, ownership)));
                    """
                ),
                Is.Zero
            );
            // (another lambda; an object that the factory doesn't return,
            // which would be a second C# object of the handle; one in a
            // lambda or local function in a factory: reported)
            Assert.That(
                CountInRegister(
                    """
                    Func<IntPtr, Transfer, A> other = static (handle, ownership) => new A(handle, ownership);
                    """
                ),
                Is.EqualTo(1)
            );
            Assert.That(
                CountInRegister(
                    """
                    Opaque.AddFactory(typeof(A), (handle, ownership) =>
                    {
                        var a = new A(handle, ownership);
                        return a;
                    });
                    """
                ),
                Is.EqualTo(1)
            );
            Assert.That(
                CountInRegister(
                    """
                    Opaque.AddFactory(typeof(A), (handle, ownership) =>
                    {
                        Func<A> inner = () => new A(handle, ownership);
                        A Local() => new A(handle, ownership);
                        return Local();
                    });
                    """
                ),
                Is.EqualTo(2)
            );
        }

        // (the fixes of GI1301 and GI1302, followed literally, of a class
        // nested in another: they build, with no diagnostic)
        [Test]
        public void TestHandleConstructorFix()
        {
            var (_, all) = TestGTypeClassGenerator.RunWithRules(
                """
                using System;
                using GISharp.Lib.GObject;
                using GISharp.Runtime;

                static partial class Outer
                {
                    [GType("TestHandleFixNested")]
                    public sealed partial class N : GISharp.Lib.GObject.Object
                    {
                        [GProperty("x", Construct = GPropertyConstruct.Only)]
                        public partial int X { get; init; }
                    }
                }

                static class C
                {
                    public static Outer.N Wrap(IntPtr handle) =>
                        Opaque.GetInstance<Outer.N>(handle, Transfer.None);

                    public static Outer.N Make() => new Outer.N();

                    public static Outer.N MakeX() => new Outer.N(new() { X = 1 });

                    public static GISharp.Lib.GObject.Binding B(IntPtr handle) =>
                        Opaque.GetInstance<GISharp.Lib.GObject.Binding>(handle, Transfer.None);

                    public static GISharp.Lib.GObject.Binding MakeB() =>
                        new GISharp.Lib.GObject.Binding(new() { });

                    public static GISharp.Lib.Gtk.Label MakeL() => new GISharp.Lib.Gtk.Label(new() { });

                    public static GISharp.Lib.Gio.SimpleAction MakeS() =>
                        new GISharp.Lib.Gio.SimpleAction(new() { });
                }

                namespace X
                {
                    class GISharp { }

                    static class C
                    {
                        static global::GISharp.Lib.Gtk.Window M(IntPtr h) =>
                            Opaque.GetInstance<global::GISharp.Lib.Gtk.Window>(h, Transfer.None);

                        static global::GISharp.Lib.Gtk.Window N() => new global::GISharp.Lib.Gtk.Window();

                        static global::GISharp.Lib.Gtk.Window T() =>
                            new global::GISharp.Lib.Gtk.Window(new() { Title = "x" });
                    }
                }
                """
            );
            Assert.That(
                all.Where(x => x.Severity >= DiagnosticSeverity.Warning).Select(x => x.ToString()),
                Is.Empty
            );
        }

        // GI1301's ways to create an object, each only if it binds at the
        // call site to one constructor of the class:
        //
        // | class, call site                                        | new X() | new X(new() { … }) |
        // |---------------------------------------------------------|---------|--------------------|
        // | [GType] class                                           | yes     | yes                |
        // | no constructor without parameters (Binding, Label)      | no      | yes                |
        // | ThemedIcon (params string[], which throws of none)      | no      | yes                |
        // | a constructor of optional parameters only (not params)  | yes     | yes                |
        // | a handle constructor only (Gen<T>)                      | no      | no                 |
        // | a parent's protected constructor, in a subclass         | no      | (if public) yes    |
        // | a constructor [Obsolete] as an error (CS0619)           | no      | no                 |
        // | a required member [Obsolete] as an error (CS0619)       | no      | no                 |
        // | a required member named as a keyword                    | with { @class = … } | with { @class = … } |
        // | required members, no [SetsRequiredMembers]              | with { Q = … } | with { Q = … } |
        // | C# 12, another constructor of one argument (Label)      | –       | new X(new X.ConstructProperties { … }) |
        // | a member named Opaque in scope                          | global::GISharp.Runtime.Opaque.GetInstance |
        static readonly object[][] handleConstructorFormCases =
        [
            [
                "ProtectedInSubclass",
                "[GType(\"RvProt\")] partial class Prot : GISharp.Lib.GObject.Object { protected Prot() : base(PropertyValues.Empty) { } } [GType(\"RvSub\")] sealed partial class Sub : Prot { public static Prot InSub(IntPtr h, Transfer o) => new Prot(h, o); }",
                LanguageVersion.Preview,
                "use Opaque.GetInstance<Prot>(handle, ownership) for a handle from C, or new Prot(new() { … }) to create an object",
            ],
            [
                "Params",
                "static class C { static ThemedIcon W(IntPtr h) => new ThemedIcon(h, Transfer.None); }",
                LanguageVersion.Preview,
                "use Opaque.GetInstance<ThemedIcon>(handle, ownership) for a handle from C, or new ThemedIcon(new() { … }) to create an object",
            ],
            [
                "Required",
                "[GType(\"RvReq\")] sealed partial class Req : GISharp.Lib.GObject.Object { public required int Q { get; init; } } static class C { static object M(IntPtr h, Transfer o) => new Req(h, o) { Q = 1 }; }",
                LanguageVersion.Preview,
                "use Opaque.GetInstance<Req>(handle, ownership) for a handle from C, or new Req() { Q = … } or new Req(new() { … }) { Q = … } to create an object",
            ],
            [
                "Obsolete",
                "[GType(\"RvObs\")] sealed partial class Obs : GISharp.Lib.GObject.Object { [Obsolete(\"no\", true)] public Obs() : this(new ConstructProperties()) { } } static class C { static object M(IntPtr h, Transfer o) => new Obs(h, o); }",
                LanguageVersion.Preview,
                "use Opaque.GetInstance<Obs>(handle, ownership) for a handle from C, or new Obs(new() { … }) to create an object",
            ],
            [
                "RequiredObsolete",
                "[GType(\"RvObsReq\")] sealed partial class ObsReq : GISharp.Lib.GObject.Object { [Obsolete(\"q\", true)] public required int Q { get; init; } } static class C { static object M(IntPtr h, Transfer o) => new ObsReq(h, o); }",
                LanguageVersion.Preview,
                "use Opaque.GetInstance<ObsReq>(handle, ownership) for a handle from C",
            ],
            [
                "RequiredKeyword",
                "[GType(\"RvKw\")] sealed partial class RKw : GISharp.Lib.GObject.Object { public required int @class { get; init; } } static class C { static object M(IntPtr h, Transfer o) => new RKw(h, o) { @class = 1 }; }",
                LanguageVersion.Preview,
                "use Opaque.GetInstance<RKw>(handle, ownership) for a handle from C, or new RKw() { @class = … } or new RKw(new() { … }) { @class = … } to create an object",
            ],
            [
                "Optional",
                "[GType(\"RvOpt\")] sealed partial class Opt : GISharp.Lib.GObject.Object { private Opt() : this(new ConstructProperties()) { } public Opt(int a = 0) : this() { } } static class C { static object M(IntPtr h, Transfer o) => new Opt(h, o); }",
                LanguageVersion.Preview,
                "use Opaque.GetInstance<Opt>(handle, ownership) for a handle from C, or new Opt() or new Opt(new() { … }) to create an object",
            ],
            [
                "OpaqueMember",
                "static class C { static int Opaque => 0; static SimpleAction W(IntPtr h) => new SimpleAction(h, Transfer.None); }",
                LanguageVersion.Preview,
                "use global::GISharp.Runtime.Opaque.GetInstance<SimpleAction>(handle, ownership) for a handle from C, or new SimpleAction(new() { … }) to create an object",
            ],
            [
                "AmbiguousBelowCSharp13",
                "static class C { static ThemedIcon W(IntPtr h) => new ThemedIcon(h, Transfer.None); }",
                LanguageVersion.CSharp12,
                "use Opaque.GetInstance<ThemedIcon>(handle, ownership) for a handle from C, or new ThemedIcon(new ThemedIcon.ConstructProperties { … }) to create an object",
            ],
        ];

        [TestCaseSource(nameof(handleConstructorFormCases))]
        public void TestHandleConstructorForms(
            string row,
            string source,
            LanguageVersion version,
            string expected
        )
        {
            var diagnostics = TestGTypeClassGenerator
                .RunWithRules(
                    """
                    using System;
                    using GISharp.Lib.Gio;
                    using GISharp.Lib.GObject;
                    using GISharp.Runtime;

                    """ + source,
                    version
                )
                .Diagnostics.Where(x => x.Id == "GI1301")
                .Select(x =>
                    x.GetMessage(CultureInfo.InvariantCulture)
                        .Split(" ownership must match the handle's; ")[1]
                );
            Assert.That(diagnostics, Is.EqualTo(new[] { expected }), row);
        }

        // (GI1302 not of a member [Obsolete] as an error, which code can't
        // set (CS0619), which CreateInstance can)
        [Test]
        public void TestCreateInstanceByNameObsolete()
        {
            var diagnostics = TestGTypeClassGenerator
                .RunWithRules(
                    """
                    using System;
                    using GISharp.Lib.GObject;
                    using GISharp.Runtime;

                    [GType("RvOb4")]
                    sealed partial class Ob4 : GISharp.Lib.GObject.Object
                    {
                        [GProperty("x", Construct = GPropertyConstruct.Only)]
                        [Obsolete("member", true)]
                        public partial int X { get; init; }
                    }

                    static class C
                    {
                        static Ob4 M() => GISharp.Lib.GObject.Object.CreateInstance<Ob4>("x", 1);
                    }
                    """
                )
                .Diagnostics.Where(x => x.Id == "GI1302");
            Assert.That(diagnostics.Select(x => x.ToString()), Is.Empty);
        }

        // (GI1302 of a class with required members, whose form sets them,
        // and builds)
        [Test]
        public void TestCreateInstanceByNameRequired()
        {
            const string source = """
                using System;
                using GISharp.Lib.GObject;
                using GISharp.Runtime;

                [GType("RvReqC")]
                sealed partial class Req : GISharp.Lib.GObject.Object
                {
                    [GProperty("x", Construct = GPropertyConstruct.Only)]
                    public partial int X { get; init; }

                    public required int Q { get; init; }
                }

                static class C
                {
                    static Req M() => GISharp.Lib.GObject.Object.CreateInstance<Req>("x", 1);
                }
                """;
            var diagnostics = TestGTypeClassGenerator
                .RunWithRules(source)
                .Diagnostics.Where(x => x.Id == "GI1302")
                .Select(x => x.GetMessage(CultureInfo.InvariantCulture));
            Assert.That(
                diagnostics,
                Is.EqualTo(
                    new[]
                    {
                        "The property \"x\" of 'Req' has a typed member, Req.ConstructProperties.X: create the object with new Req(new() { X = value }) { Q = value } instead of by the name with CreateInstance",
                    }
                )
            );
            var fixedDiagnostics = TestGTypeClassGenerator
                .RunWithRules(
                    source.Replace(
                        "GISharp.Lib.GObject.Object.CreateInstance<Req>(\"x\", 1)",
                        "new Req(new() { X = 1 }) { Q = 2 }",
                        StringComparison.Ordinal
                    )
                )
                .Diagnostics.Where(x => x.Severity >= DiagnosticSeverity.Warning);
            Assert.That(fixedDiagnostics.Select(x => x.ToString()), Is.Empty);
        }

        // (GI1302 below C# 13, where new X(new() { … }) is ambiguous; and
        // its fix, which builds)
        [Test]
        public void TestCreateInstanceByNameBelowCSharp13()
        {
            const string source = """
                using System;
                using GISharp.Lib.Gio;
                using GISharp.Lib.GObject;

                static class C
                {
                    static ThemedIcon M() =>
                        GISharp.Lib.GObject.Object.CreateInstance<ThemedIcon>("name", "x");
                }
                """;
            var diagnostics = TestGTypeClassGenerator
                .RunWithRules(source, LanguageVersion.CSharp12)
                .Diagnostics.Where(x => x.Id == "GI1302")
                .Select(x => x.GetMessage(CultureInfo.InvariantCulture));
            Assert.That(
                diagnostics,
                Is.EqualTo(
                    new[]
                    {
                        "The property \"name\" of 'ThemedIcon' has a typed member, ThemedIcon.ConstructProperties.Name: create the object with new ThemedIcon(new ThemedIcon.ConstructProperties { Name = value }) instead of by the name with CreateInstance",
                    }
                )
            );
            var fixedDiagnostics = TestGTypeClassGenerator
                .RunWithRules(
                    source.Replace(
                        "GISharp.Lib.GObject.Object.CreateInstance<ThemedIcon>(\"name\", \"x\")",
                        "new ThemedIcon(new ThemedIcon.ConstructProperties { Name = \"x\" })",
                        StringComparison.Ordinal
                    ),
                    LanguageVersion.CSharp12
                )
                .Diagnostics.Where(x => x.Severity >= DiagnosticSeverity.Warning);
            Assert.That(fixedDiagnostics.Select(x => x.ToString()), Is.Empty);
        }

        // (the names, as the call site can write them: of a namespace without
        // a using, with global:: where a name hides it, without the ? of a
        // nullable type argument)
        [Test]
        public void TestHandleConstructorNames()
        {
            var diagnostics = Run(
                """
                #nullable enable
                namespace X
                {
                    class GISharp { }

                    static class C
                    {
                        static global::GISharp.Lib.Gtk.Window M(IntPtr h) =>
                            new global::GISharp.Lib.Gtk.Window(h, global::GISharp.Runtime.Transfer.None);

                        static global::GISharp.Lib.Gtk.Window N() =>
                            global::GISharp.Lib.GObject.Object.CreateInstance<global::GISharp.Lib.Gtk.Window>("title", "x");
                    }
                }

                static class D
                {
                    static GISharp.Lib.Gtk.Label L(IntPtr h) => new GISharp.Lib.Gtk.Label(h, Transfer.None);

                    static SimpleAction S(IntPtr h) => new SimpleAction(h, Transfer.None);

                    #pragma warning disable CS8631
                    static GISharp.Lib.Gtk.Window? W() =>
                        GISharp.Lib.GObject.Object.CreateInstance<GISharp.Lib.Gtk.Window?>("title", "x");
                }
                """
            );
            Assert.That(
                diagnostics.Select(x =>
                    x.StartsWith("GI1301", StringComparison.Ordinal)
                        ? x.Split(" ownership must match the handle's; ")[1]
                        : x
                ),
                Is.EquivalentTo(
                    new[]
                    {
                        "use Opaque.GetInstance<global::GISharp.Lib.Gtk.Window>(handle, ownership) for a handle from C, or new global::GISharp.Lib.Gtk.Window() or new global::GISharp.Lib.Gtk.Window(new() { … }) to create an object",
                        "GI1302: The property \"title\" of 'global::GISharp.Lib.Gtk.Window' has a typed member, global::GISharp.Lib.Gtk.Window.ConstructProperties.Title: create the object with new global::GISharp.Lib.Gtk.Window(new() { Title = value }) instead of by the name with CreateInstance",
                        "use Opaque.GetInstance<GISharp.Lib.Gtk.Label>(handle, ownership) for a handle from C, or new GISharp.Lib.Gtk.Label(new() { … }) to create an object",
                        "use Opaque.GetInstance<SimpleAction>(handle, ownership) for a handle from C, or new SimpleAction(new() { … }) to create an object",
                        "GI1302: The property \"title\" of 'GISharp.Lib.Gtk.Window' has a typed member, GISharp.Lib.Gtk.Window.ConstructProperties.Title: create the object with new GISharp.Lib.Gtk.Window(new() { Title = value }) instead of by the name with CreateInstance",
                    }
                ),
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestCreateInstanceByNameNested()
        {
            // (GI1302 names the class as the call site does)
            var diagnostics = Run(
                """
                static partial class Outer
                {
                    [GType("TestByNameNested")]
                    public sealed partial class N : GISharp.Lib.GObject.Object
                    {
                        [GProperty("x", Construct = GPropertyConstruct.Only)]
                        public partial int X { get; init; }

                        public static N Make() => CreateInstance<N>("x", 1);
                    }
                }

                static class C
                {
                    public static Outer.N Make() => Outer.N.CreateInstance<Outer.N>("x", 1);
                }
                """
            );
            Assert.That(
                diagnostics,
                Is.EquivalentTo(
                    new[]
                    {
                        "GI1302: The property \"x\" of 'N' has a typed member, N.ConstructProperties.X: create the object with new N(new() { X = value }) instead of by the name with CreateInstance",
                        "GI1302: The property \"x\" of 'Outer.N' has a typed member, Outer.N.ConstructProperties.X: create the object with new Outer.N(new() { X = value }) instead of by the name with CreateInstance",
                    }
                ),
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestHandleConstructorChain()
        {
            // (the generated ones, chaining to the parent's: no object
            // creation; a constructor for a handle of a type that isn't an
            // Object)
            var diagnostics = Run(
                """
                [GType("TestHandleChain")]
                partial class A : GISharp.Lib.GObject.Object
                {
                }

                [GType("TestHandleChainSub")]
                sealed partial class B : A
                {
                }

                sealed class C
                {
                    public C(IntPtr handle, Transfer ownership) { }

                    public static C Make() => new C(IntPtr.Zero, Transfer.None);
                }
                """
            );
            Assert.That(diagnostics, Is.Empty, string.Join("\n", diagnostics));
        }

        [Test]
        public void TestCreateInstanceByName()
        {
            var diagnostics = Run(
                """
                [GType("TestCreateByName")]
                sealed partial class A : GISharp.Lib.GObject.Object
                {
                    [GProperty("my_value")]
                    public int MyValue { get; set; }

                    // (not public: not registered, no member)
                    [GProperty("hidden")]
                    internal int Hidden { get; set; }

                    public static A Make() =>
                        CreateInstance<A>("my-value", 1, "my_value", 2, "hidden", 3, "nothing", 4);
                }

                static class B
                {
                    const string Name = "flags";

                    public static Binding Make() =>
                        GISharp.Lib.GObject.Object.CreateInstance<Binding>(Name, BindingFlags.Default);

                    // (as an array)
                    public static Binding Array() =>
                        GISharp.Lib.GObject.Object.CreateInstance<Binding>(
                            new object[] { "source-property", "x" }
                        );

                    // (as a collection expression)
                    public static Binding Collection() =>
                        GISharp.Lib.GObject.Object.CreateInstance<Binding>(["target-property", "y"]);

                    // (after a spread, which may hold any number of names
                    // and values: "flags" is a value here)
                    static readonly object[] first = ["source-property", "x"];

                    public static Binding Spread() =>
                        GISharp.Lib.GObject.Object.CreateInstance<Binding>(
                            ["source", null, .. first, "target-property", "flags"]
                        );

                    // (not a constant, or no names)
                    public static Binding Other(string name) =>
                        GISharp.Lib.GObject.Object.CreateInstance<Binding>(name, 1);

                    public static A Empty() => GISharp.Lib.GObject.Object.CreateInstance<A>();
                }
                """
            );
            Assert.That(
                Typed(diagnostics),
                Is.EquivalentTo(
                    new[]
                    {
                        "my-value A.ConstructProperties.MyValue",
                        "my_value A.ConstructProperties.MyValue",
                        "flags Binding.ConstructProperties.Flags",
                        "source-property Binding.ConstructProperties.SourceProperty",
                        "target-property Binding.ConstructProperties.TargetProperty",
                        "source Binding.ConstructProperties.Source",
                    }
                ),
                string.Join("\n", diagnostics)
            );
            Assert.That(
                diagnostics.First(x => x.Contains("\"flags\"", System.StringComparison.Ordinal)),
                Is.EqualTo(
                    "GI1302: The property \"flags\" of 'Binding' has a typed member, Binding.ConstructProperties.Flags: create the object with new Binding(new() { Flags = value }) instead of by the name with CreateInstance"
                )
            );
        }

        [Test]
        public void TestCreateInstanceByNameOfParentOrInterface()
        {
            // (a construct-only property of a binding without a C# property,
            // a parent's, a hidden one, and one of an interface)
            var diagnostics = Run(
                """
                [GType("TestByNameIcon")]
                sealed partial class Icon : ThemedIcon
                {
                    public static Icon Make() =>
                        CreateInstance<Icon>("name", "x", "use-default-fallbacks", true);
                }

                [GType("TestByNameBase")]
                partial class P : GISharp.Lib.GObject.Object
                {
                    [GProperty("foo")]
                    public int Foo { get; set; }
                }

                [GType("TestByNameSub")]
                sealed partial class S : P
                {
                    [GProperty("t-foo")]
                    internal new int Foo { get; set; }

                    public static S Make() => CreateInstance<S>("t-foo", 1, "foo", 2);
                }

                [GType("TestByNameAction")]
                sealed partial class Act : GISharp.Lib.GObject.Object, IAction, IActionImplementation
                {
                    public string? Name { get; init; }

                    public static Act Make() => CreateInstance<Act>("name", "y");

                    void IActionImplementation.DoActivate(GISharp.Lib.GLib.Variant? parameter) { }

                    void IActionImplementation.DoChangeState(GISharp.Lib.GLib.Variant value) { }

                    bool IActionImplementation.DoGetEnabled() => true;

                    GISharp.Runtime.UnownedUtf8 IActionImplementation.DoGetName() => default;

                    public bool Enabled => true;

                    public GISharp.Lib.GLib.VariantType? ParameterType => null;

                    public GISharp.Lib.GLib.Variant? State => null;

                    public GISharp.Lib.GLib.VariantType? StateType => null;

                    GISharp.Lib.GLib.VariantType? IActionImplementation.DoGetParameterType() => null;

                    GISharp.Lib.GLib.Variant? IActionImplementation.DoGetState() => null;

                    GISharp.Lib.GLib.Variant? IActionImplementation.DoGetStateHint() => null;

                    GISharp.Lib.GLib.VariantType? IActionImplementation.DoGetStateType() => null;
                }

                [GType("TestByNameParImpl")]
                partial class ParImpl : GISharp.Lib.GObject.Object, IAction, IActionImplementation
                {
                    public virtual string? Name { get; init; }

                    public static ParImpl Make() => CreateInstance<ParImpl>("name", "y");

                    void IActionImplementation.DoActivate(GISharp.Lib.GLib.Variant? parameter) { }

                    void IActionImplementation.DoChangeState(GISharp.Lib.GLib.Variant value) { }

                    bool IActionImplementation.DoGetEnabled() => true;

                    GISharp.Runtime.UnownedUtf8 IActionImplementation.DoGetName() => default;

                    public bool Enabled => true;

                    public GISharp.Lib.GLib.VariantType? ParameterType => null;

                    public GISharp.Lib.GLib.Variant? State => null;

                    public GISharp.Lib.GLib.VariantType? StateType => null;

                    GISharp.Lib.GLib.VariantType? IActionImplementation.DoGetParameterType() => null;

                    GISharp.Lib.GLib.Variant? IActionImplementation.DoGetState() => null;

                    GISharp.Lib.GLib.Variant? IActionImplementation.DoGetStateHint() => null;

                    GISharp.Lib.GLib.VariantType? IActionImplementation.DoGetStateType() => null;
                }

                [GType("TestByNameKid4")]
                sealed partial class Kid4 : ParImpl
                {
                    public override string? Name { get; init; }
                }

                """
            );
            Assert.That(
                Typed(diagnostics),
                Is.SupersetOf(
                    new[]
                    {
                        "name Icon.ConstructProperties.Name",
                        "use-default-fallbacks Icon.ConstructProperties.UseDefaultFallbacks",
                        "foo S.ConstructProperties.Foo",
                    }
                ),
                string.Join("\n", diagnostics)
            );
            Assert.That(
                Typed(diagnostics),
                Does.Not.Contain("t-foo S.ConstructProperties.Foo"),
                string.Join("\n", diagnostics)
            );
            // (nor of a property that implements GAction:name, which GLib
            // can't set: Act.ConstructProperties has no Name, which GLib
            // would refuse; a parent's property "name", which GLib would
            // take for it, is GI1219)
            Assert.That(
                Typed(diagnostics),
                Has.None.StartsWith("name Act."),
                string.Join("\n", diagnostics)
            );
            // (nor of one that is a read-only interface property's
            // implementation: ParImpl's and Kid4's)
            Assert.That(
                Typed(diagnostics),
                Has.None.StartsWith("name ParImpl.").And.None.StartsWith("name Kid4."),
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestCreateInstanceByNameOfRenamedMember()
        {
            // (of a reference: a member named with "_", as the class has a
            // property of the name without [GProperty])
            var diagnostics = Run(
                """
                static class B
                {
                    public static ApplicationCommandLine Make() =>
                        GISharp.Lib.GObject.Object.CreateInstance<ApplicationCommandLine>(
                            "arguments",
                            null
                        );
                }
                """
            );
            Assert.That(
                Typed(diagnostics),
                Is.EquivalentTo(
                    new[] { "arguments ApplicationCommandLine.ConstructProperties.Arguments_" }
                ),
                string.Join("\n", diagnostics)
            );
        }

        // GI1302 by the property that a member of a ConstructProperties sets,
        // by where the struct is declared and how its member is named; then
        // the member of the GI1302 expected, and why. (A member
        // of a binding, of CodeGen, or of a class defined in C#, of the
        // generator, has [GProperty] with the name, in the compilation too;
        // one without it, of a library of an older generator, is taken to
        // set the property of the name that its init accessor gives, else
        // of its own name, which these rows don't reach.)
        //
        // | struct of                        | member                         | name           | GI1302 | why |
        // |----------------------------------|--------------------------------|----------------|--------|-----|
        // | a binding (Gtk.Window)           | Title                          | "title"        | Title        | its [GProperty("title")] |
        // | a binding                        | IsMaximized                    | "maximized"    | IsMaximized  | its [GProperty("maximized")]: named after the C# property |
        // | a binding                        | Focus                          | "focus-widget" | Focus        | the same |
        // | a binding                        | Focus                          | "focus_widget" | Focus        | the same: '_' is '-' |
        // | a binding (Gtk.Entry)            | Alignment, of IEditable        | "xalign"       | Alignment    | its [GProperty("xalign")] |
        // | a binding (Gtk.Label)            | LabelText                      | "label"        | LabelText    | its [GProperty("label")] |
        // | a binding (ApplicationCommandLine)| Arguments_                    | "arguments"    | Arguments_   | its [GProperty("arguments")] |
        // | a binding                        | IsMaximized                    | "is-maximized" | none         | no property of the name |
        // | the compilation (W : Window)     | IsMaximized, copied            | "maximized"    | IsMaximized  | its [GProperty("maximized")], of the generator, of the parent's |
        // | the compilation                  | Other, of [GProperty("x-y")]   | "x-y"          | Other        | its [GProperty("x-y")], of the generator |
        // | a library (LibWindow : Window)   | IsMaximized, copied            | "maximized"    | IsMaximized  | its [GProperty("maximized")], of the generator |
        // | a library                        | Renamed, of [GProperty("lib-value")] | "lib-value" | Renamed  | its [GProperty("lib-value")], of the generator |
        // | a library                        | Renamed                        | "renamed"      | none         | no property of the name |
        // | the compilation (E : Gtk.Entry)  | Alignment, copied              | "xalign"       | Alignment    | its [GProperty("xalign")], of the generator, of the parent's |
        // | a library (LibEntry : Gtk.Entry) | Alignment, copied              | "xalign"       | Alignment    | its [GProperty("xalign")], of the generator |
        // | the compilation                  | Other                          | "x_y"          | Other        | the same: '_' is '-' |
        // | the compilation                  | Other                          | "other"        | none         | no property of the name |
        // | the compilation                  | MyValue, of [GProperty]        | "MyValue"      | MyValue      | its [GProperty("MyValue")], of the generator: the C# name, as the property's |
        // | the compilation                  | MyValue                        | "my-value"     | none         | no property of the name |
        // | the compilation (E2 : LibEntry)  | Alignment, copied              | "xalign"       | Alignment    | the same, of the library's |
        // | a library                        | UScore, of [GProperty("u_score")] | "u-score"  | UScore       | its [GProperty("u-score")], of the generator: '_' is '-' |
        //
        // (the other dimensions: the names in the call, an abstract class or
        // a constructor that can't be called, are of the tests above and
        // below)
        static readonly object?[][] createInstanceByMemberName =
        [
            [
                "BindingSameName",
                "Gtk.Window",
                "title",
                "title Gtk.Window.ConstructProperties.Title",
            ],
            [
                "BindingRenamed",
                "Gtk.Window",
                "maximized",
                "maximized Gtk.Window.ConstructProperties.IsMaximized",
            ],
            [
                "BindingRenamedOtherName",
                "Gtk.Window",
                "focus-widget",
                "focus-widget Gtk.Window.ConstructProperties.Focus",
            ],
            [
                "BindingUnderscore",
                "Gtk.Window",
                "focus_widget",
                "focus_widget Gtk.Window.ConstructProperties.Focus",
            ],
            [
                "BindingOfInterface",
                "Gtk.Entry",
                "xalign",
                "xalign Gtk.Entry.ConstructProperties.Alignment",
            ],
            ["BindingLabel", "Gtk.Label", "label", "label Gtk.Label.ConstructProperties.LabelText"],
            [
                "BindingSuffix",
                "ApplicationCommandLine",
                "arguments",
                "arguments ApplicationCommandLine.ConstructProperties.Arguments_",
            ],
            ["BindingNoSuchName", "Gtk.Window", "is-maximized", null],
            ["CompilationCopied", "W", "maximized", "maximized W.ConstructProperties.IsMaximized"],
            ["CompilationOwn", "A", "x-y", "x-y A.ConstructProperties.Other"],
            [
                "LibraryCopied",
                "L.LibWindow",
                "maximized",
                "maximized L.LibWindow.ConstructProperties.IsMaximized",
            ],
            [
                "LibraryOwn",
                "L.LibWindow",
                "lib-value",
                "lib-value L.LibWindow.ConstructProperties.Renamed",
            ],
            ["LibraryNoSuchName", "L.LibWindow", "renamed", null],
            [
                "CompilationCopiedOfInterface",
                "E",
                "xalign",
                "xalign E.ConstructProperties.Alignment",
            ],
            [
                "LibraryCopiedOfInterface",
                "L.LibEntry",
                "xalign",
                "xalign L.LibEntry.ConstructProperties.Alignment",
            ],
            ["CompilationUnderscore", "A", "x_y", "x_y A.ConstructProperties.Other"],
            ["CompilationNoSuchName", "A", "other", null],
            ["CompilationUnnamed", "A", "my-value", "my-value A.ConstructProperties.MyValue"],
            ["CompilationUnnamedOtherName", "A", "MyValue", null],
            // (a ConstructProperties written by hand has no names)
            [
                "LibraryHandWritten",
                "L.LibHand",
                "max-value",
                "max-value L.LibHand.ConstructProperties.MaxValue",
            ],
            ["LibraryHandWrittenOtherName", "L.LibHand", "MaxValue", null],
            [
                "CompilationCopiedOfHandWritten",
                "H",
                "max-value",
                "max-value H.ConstructProperties.MaxValue",
            ],
            ["CompilationCopiedOfHandWrittenOtherName", "H", "MaxValue", null],
            [
                "CompilationCopiedOfLibrary",
                "E2",
                "xalign",
                "xalign E2.ConstructProperties.Alignment",
            ],
            [
                "LibraryUnderscore",
                "L.LibWindow",
                "u-score",
                "u-score L.LibWindow.ConstructProperties.UScore",
            ],
        ];

        // (the library of TestCreateInstanceByMemberName, compiled once)
        static readonly Lazy<MetadataReference> memberLibrary = new(() =>
            TestGTypeClassGenerator.Library(
                """
                using GISharp.Lib.GObject;
                using GISharp.Runtime;

                namespace L
                {
                    [GType("TestLibWindow")]
                    public partial class LibWindow : GISharp.Lib.Gtk.Window
                    {
                        [GProperty("lib-value")]
                        public int Renamed { get; set; }

                        [GProperty("u_score")]
                        public int UScore { get; set; }
                    }

                    [GType("TestLibHand")]
                    public partial class LibHand : GISharp.Lib.GObject.Object
                    {
                        [GProperty]
                        public int MaxValue { get; set; }

                        public LibHand(ConstructProperties properties)
                            : base(properties.GetValues()) { }

                        public new struct ConstructProperties
                        {
                            PropertyValues values;

                            public int MaxValue
                            {
                                init => values = PropertyValues.With(values, "max-value", value);
                            }

                            public PropertyValues GetValues() => values;
                        }
                    }

                    [GType("TestLibEntry")]
                    public partial class LibEntry : GISharp.Lib.Gtk.Entry
                    {
                    }
                }
                """
            )
        );

        [TestCaseSource(nameof(createInstanceByMemberName))]
        public void TestCreateInstanceByMemberName(
            string row,
            string type,
            string name,
            string? expected
        )
        {
            var library = memberLibrary.Value;
            var (_, all) = TestGTypeClassGenerator.RunWithRules(
                $$"""
                using System;
                using GISharp.Lib.Gio;
                using GISharp.Lib.GObject;
                using GISharp.Runtime;
                using Gtk = GISharp.Lib.Gtk;

                [GType("TestByMemberW")]
                sealed partial class W : Gtk.Window
                {
                }

                [GType("TestByMemberE")]
                sealed partial class E : Gtk.Entry
                {
                }

                [GType("TestByMemberA")]
                sealed partial class A : GISharp.Lib.GObject.Object
                {
                    [GProperty("x-y")]
                    public int Other { get; set; }

                    [GProperty]
                    public int MyValue { get; set; }
                }

                [GType("TestByMemberH")]
                sealed partial class H : L.LibHand
                {
                }

                [GType("TestByMemberE2")]
                sealed partial class E2 : L.LibEntry
                {
                }

                static class B
                {
                    public static {{type}} Make() =>
                        GISharp.Lib.GObject.Object.CreateInstance<{{type}}>("{{name}}", 1);
                }
                """,
                [library]
            );
            var diagnostics = all.Select(x =>
                    $"{x.Id}: {x.GetMessage(CultureInfo.InvariantCulture)}"
                )
                .ToArray();
            // (of source that compiles)
            Assert.That(
                diagnostics.Where(x => x.StartsWith("CS", System.StringComparison.Ordinal)),
                Is.Empty,
                row
            );
            Assert.That(
                Typed(diagnostics),
                Is.EqualTo(expected is null ? [] : new[] { expected }),
                row + "\n" + string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestCreateInstanceOfAbstract()
        {
            // (a subclass can't call the protected constructor of an
            // abstract class with new)
            var diagnostics = Run(
                """
                [GType("TestByNameAbstract")]
                abstract partial class A : GISharp.Lib.GObject.Object
                {
                    [GProperty("foo")]
                    public int Foo { get; set; }
                }

                [GType("TestByNameAbstractSub")]
                sealed partial class S : A
                {
                    public static A Make() => CreateInstance<A>("foo", 1);
                }
                """
            );
            Assert.That(diagnostics, Is.Empty, string.Join("\n", diagnostics));
        }
    }
}
