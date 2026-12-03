// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Linq;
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
            // (chaining to the parent's, and the generated one: no object
            // creation; a constructor for a handle of a type that isn't an
            // Object)
            var diagnostics = Run(
                """
                [GType("TestHandleChain")]
                partial class A : GISharp.Lib.GObject.Object
                {
                    public A(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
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

                    GISharp.Lib.GLib.Utf8 IActionImplementation.DoGetName() => new("y");

                    GISharp.Lib.GLib.VariantType? IActionImplementation.DoGetParameterType() => null;

                    GISharp.Lib.GLib.Variant? IActionImplementation.DoGetState() => null;

                    GISharp.Lib.GLib.Variant? IActionImplementation.DoGetStateHint() => null;

                    GISharp.Lib.GLib.VariantType? IActionImplementation.DoGetStateType() => null;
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
                        "name Act.ConstructProperties.Name",
                    }
                ),
                string.Join("\n", diagnostics)
            );
            Assert.That(
                Typed(diagnostics),
                Does.Not.Contain("t-foo S.ConstructProperties.Foo"),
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

        [Test]
        public void TestCreateInstanceWithoutTypedConstructor()
        {
            // (its constructor with ConstructProperties is private: the class
            // declares its own)
            var diagnostics = Run(
                """
                [GType("TestByNamePrivate")]
                sealed partial class A : GISharp.Lib.GObject.Object
                {
                    [GProperty("my-value")]
                    public int MyValue { get; set; }

                    public A(string s) : this(new ConstructProperties()) { }
                }

                static class B
                {
                    public static A Make() =>
                        GISharp.Lib.GObject.Object.CreateInstance<A>("my-value", 1);
                }
                """
            );
            Assert.That(diagnostics, Is.Empty, string.Join("\n", diagnostics));
        }
    }
}
