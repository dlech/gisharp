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
                    using GISharp.Lib.GObject;
                    using GISharp.Runtime;

                    """ + source
                )
                .Diagnostics.Where(x => x.Id.StartsWith("GI13", System.StringComparison.Ordinal))
                .Select(x => $"{x.Id}: {x.GetMessage(CultureInfo.InvariantCulture)}")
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

                static class B
                {
                    public static Binding Wrap(IntPtr handle) => new Binding(handle, Transfer.Full);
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

        const string Typed =
            " has a typed member, {0}.ConstructProperties.{1}: set it there, and create the object with new, instead of by its name with CreateInstance";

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

                    // (not a constant, or no names)
                    public static Binding Other(string name) =>
                        GISharp.Lib.GObject.Object.CreateInstance<Binding>(name, 1);

                    public static A Empty() => GISharp.Lib.GObject.Object.CreateInstance<A>();
                }
                """
            );
            Assert.That(
                diagnostics,
                Is.EquivalentTo(
                    new[]
                    {
                        "GI1302: The property \"my-value\" of 'A'"
                            + string.Format(Typed, "A", "MyValue"),
                        "GI1302: The property \"my_value\" of 'A'"
                            + string.Format(Typed, "A", "MyValue"),
                        "GI1302: The property \"flags\" of 'Binding'"
                            + string.Format(Typed, "Binding", "Flags"),
                    }
                ),
                string.Join("\n", diagnostics)
            );
        }
    }
}
