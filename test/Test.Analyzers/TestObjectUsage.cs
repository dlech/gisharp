// SPDX-License-Identifier: MIT

using System;
using System.Globalization;
using System.Linq;
using Microsoft.CodeAnalysis;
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

                [GType("TestByNameNamed")]
                partial class Named : GISharp.Lib.GObject.Object
                {
                    [GProperty("name")]
                    public virtual string? Name { get; init; }
                }

                [GType("TestByNameTitled")]
                partial class Titled : GISharp.Lib.GObject.Object
                {
                    [GProperty("name")]
                    public string? Title { get; init; }
                }

                [GType("TestByNameKid")]
                sealed partial class Kid : Named, IAction, IActionImplementation
                {
                    public override string? Name { get; init; }

                    public static Kid Make() => CreateInstance<Kid>("name", "y");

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

                [GType("TestByNameKid2")]
                sealed partial class Kid2 : Titled, IAction, IActionImplementation
                {
                    public string? Name { get; init; }

                    public static Kid2 Make() => CreateInstance<Kid2>("name", "y");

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

                [GType("TestByNameReadOnly")]
                partial class ReadOnlyNamed : GISharp.Lib.GObject.Object
                {
                    [GProperty("name")]
                    public string? Title { get; }
                }

                [GType("TestByNameKid3")]
                sealed partial class Kid3 : ReadOnlyNamed, IAction, IActionImplementation
                {
                    public string? Name { get; init; }

                    public static Kid3 Make() => CreateInstance<Kid3>("name", "y");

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
            // would refuse; but of one whose parent has a property "name",
            // which GLib takes for it, settable: Kid's and Kid2's)
            Assert.That(
                Typed(diagnostics),
                Has.None.StartsWith("name Act."),
                string.Join("\n", diagnostics)
            );
            // (nor of one whose parent's property "name", which GLib takes,
            // is read-only, or is a read-only interface property's
            // implementation: Kid3's, ParImpl's and Kid4's)
            Assert.That(
                Typed(diagnostics),
                Has.None.StartsWith("name Kid3.")
                    .And.None.StartsWith("name ParImpl.")
                    .And.None.StartsWith("name Kid4."),
                string.Join("\n", diagnostics)
            );
            Assert.That(
                Typed(diagnostics),
                Does.Contain("name Kid.ConstructProperties.Name")
                    .And.Contain("name Kid2.ConstructProperties.Name"),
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
            ["BindingSameName", "Gtk.Window", "title", "title Window.ConstructProperties.Title"],
            [
                "BindingRenamed",
                "Gtk.Window",
                "maximized",
                "maximized Window.ConstructProperties.IsMaximized",
            ],
            [
                "BindingRenamedOtherName",
                "Gtk.Window",
                "focus-widget",
                "focus-widget Window.ConstructProperties.Focus",
            ],
            [
                "BindingUnderscore",
                "Gtk.Window",
                "focus_widget",
                "focus_widget Window.ConstructProperties.Focus",
            ],
            [
                "BindingOfInterface",
                "Gtk.Entry",
                "xalign",
                "xalign Entry.ConstructProperties.Alignment",
            ],
            ["BindingLabel", "Gtk.Label", "label", "label Label.ConstructProperties.LabelText"],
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
                "maximized LibWindow.ConstructProperties.IsMaximized",
            ],
            [
                "LibraryOwn",
                "L.LibWindow",
                "lib-value",
                "lib-value LibWindow.ConstructProperties.Renamed",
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
                "xalign LibEntry.ConstructProperties.Alignment",
            ],
            ["CompilationUnderscore", "A", "x_y", "x_y A.ConstructProperties.Other"],
            ["CompilationNoSuchName", "A", "other", null],
            ["CompilationUnnamed", "A", "MyValue", "MyValue A.ConstructProperties.MyValue"],
            ["CompilationUnnamedOtherName", "A", "my-value", null],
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
                "u-score LibWindow.ConstructProperties.UScore",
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
