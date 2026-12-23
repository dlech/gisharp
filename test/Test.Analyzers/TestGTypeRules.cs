// SPDX-License-Identifier: MIT

using System;
using System.Globalization;
using System.Linq;
using Microsoft.CodeAnalysis;
using NUnit.Framework;

namespace GISharp.Test.Analyzers
{
    public class TestGTypeRules
    {
        // the diagnostics of the source (with the generated code, and more
        // files), as "ID: message"
        static string[] Run(string source, params string[] files) =>
            TestGTypeClassGenerator
                .RunWithRules(source, files)
                .Diagnostics.Select(x => $"{x.Id}: {x.GetMessage(CultureInfo.InvariantCulture)}")
                .ToArray();

        static string[] Ids(string source) =>
            TestGTypeClassGenerator.RunWithRules(source).Diagnostics.Select(x => x.Id).ToArray();

        const string Usings = """
            using System;
            using System.ComponentModel;
            using GISharp.Lib.GObject;
            using GISharp.Runtime;

            """;

        [Test]
        public void TestValidClass()
        {
            var diagnostics = Run(
                Usings
                    + """
                    namespace Test
                    {
                        [GType]
                        sealed partial class C : GISharp.Lib.GObject.Object
                        {
                            [GProperty(Construct = GPropertyConstruct.Yes), DefaultValue(1)]
                            public partial int A { get; set; }

                            [GProperty("b_name")]
                            public string? B { get; init; }

                            [GSignal("my-signal")]
                            public event Action<int, string>? MySignal;

                            [GSignal]
                            public event Func<bool>? Other;

                            public C(int a) : this()
                            {
                            }

                            protected override void DoConstructed()
                            {
                                base.DoConstructed();
                            }

                            void Raise() { MySignal?.Invoke(1, ""); Other?.Invoke(); }
                        }

                        [GType]
                        enum E { A, B }

                        [GType]
                        enum U : uint { A }
                    }
                    """
            );
            Assert.That(diagnostics, Is.Empty, string.Join("\n", diagnostics));
        }

        [Test]
        public void TestNoGType()
        {
            var diagnostics = Run(
                Usings
                    + """
                    class A : GISharp.Lib.GObject.Object
                    {
                        public A() : base(PropertyValues.Empty) { }
                    }

                    class B : GISharp.Lib.GObject.Object
                    {
                        [GProperty]
                        public int P { get; set; }
                        public B(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }

                    // (only wrapping a handle: a proxy)
                    class C : GISharp.Lib.GObject.Object
                    {
                        public C(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                        public C() : this(IntPtr.Zero) { }
                        C(IntPtr handle) : base(handle, Transfer.Full) { }
                    }

                    // (by the ConstructProperties of a GLib class)
                    class D : GISharp.Lib.Gio.SimpleActionGroup
                    {
                        public D() : base(new ConstructProperties()) { }
                    }

                    // (Object(), which refuses a subclass: by the constructor
                    // that the compiler declares, or an implicit base())
                    class E : GISharp.Lib.GObject.Object { }

                    class F : GISharp.Lib.GObject.Object
                    {
                        public F() { }
                    }

                    // (once, for both)
                    class G : GISharp.Lib.GObject.Object
                    {
                        [GProperty]
                        public int P { get; set; }
                        public G() : base(PropertyValues.Empty) { }
                    }

                    // (a GLib class's own constructor: a proxy, of its GType)
                    class H : GISharp.Lib.Gio.SimpleActionGroup
                    {
                        public H() { }
                    }

                    // (an override of a property with [GProperty])
                    [GType]
                    partial class I : GISharp.Lib.GObject.Object
                    {
                        [GProperty]
                        public virtual int P { get; set; }
                    }

                    // (only by the [GType] of I, inherited: the runtime
                    // registers a class by its own [GType] only)
                    class J : I
                    {
                        public override int P { get; set; }
                        public J(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }

                    // (by an implicit base() to a constructor of a class
                    // defined in C#, which chains to base(PropertyValues))
                    class K : I { }

                    class L(int x) : I
                    {
                        public int X => x;
                    }
                    """
            );
            Assert.That(
                diagnostics
                    .Where(x => x.StartsWith("GI1101", StringComparison.Ordinal))
                    .Select(x => x.Split('\'')[1]),
                Is.EquivalentTo(new[] { "A", "B", "D", "E", "F", "G", "J", "K", "L" }),
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestWrongBaseConstructor()
        {
            // (of a class whose constructors are generated, any that chains
            // to a parent's, by the one that it names; none of one that
            // chains with this() to a generated one)
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    partial class A : GISharp.Lib.GObject.Object
                    {
                        // (implicit base())
                        public A(int x) { }

                        public A(string x) : base() { }

                        public A(bool x) : base(PropertyValues.Empty) { }

                        public A(long x) : this(PropertyValues.Empty) { }
                    }

                    // (chaining to a class defined in C#)
                    [GType]
                    sealed partial class B : A
                    {
                        public B(int x) : base(true) { }
                    }

                    // (by the ConstructProperties of a GLib class, which
                    // chains to base(PropertyValues))
                    [GType]
                    sealed partial class E : GISharp.Lib.Gio.SimpleActionGroup
                    {
                        public E(int x) : base(new GISharp.Lib.Gio.SimpleActionGroup.ConstructProperties()) { }
                    }

                    // (chaining to a constructor of a GLib class, which
                    // creates an object of its GType)
                    [GType]
                    sealed partial class D : GISharp.Lib.Gio.Cancellable
                    {
                        public D(int x) { }
                    }
                    """
            );
            Assert.That(
                diagnostics.Where(x => x.StartsWith("CS", StringComparison.Ordinal)),
                Is.Empty,
                string.Join("\n", diagnostics)
            );
            Assert.That(
                diagnostics
                    .Where(x => x.StartsWith("GI1102", StringComparison.Ordinal))
                    .Select(x => x.Split('\'')[3]),
                Is.EquivalentTo(
                    new[]
                    {
                        "GISharp.Lib.GObject.Object.Object()",
                        "GISharp.Lib.GObject.Object.Object()",
                        "GISharp.Lib.GObject.Object.Object(GISharp.Lib.GObject.Object.PropertyValues)",
                        "A.A(bool)",
                        "GISharp.Lib.Gio.SimpleActionGroup.SimpleActionGroup(GISharp.Lib.Gio.SimpleActionGroup.ConstructProperties)",
                        "GISharp.Lib.Gio.Cancellable.Cancellable()",
                    }
                ),
                string.Join("\n", diagnostics)
            );
        }

        // GI1102 of a constructor of a class defined in C# that is not its
        // constructor for a handle, (IntPtr, Transfer), by the constructor
        // that it chains to (the class 'Cls', of the parent 'Gio.Cancellable',
        // of GLib, or 'Parent', defined in C#); then the GI1102 expected (none,
        // "creates": chain to base(PropertyValues), or "wraps": the
        // constructor wraps a handle), and why. (GLib creates an object of
        // the class by g_object_new(), whose constructor, of the class's
        // GObjectClass, makes its proxy by Object.GetInstance(), by the
        // constructor for a handle, unless it is created from C#;
        // Object(IntPtr, Transfer) refuses a handle of an object that has a
        // live proxy, and, of a class with [GType] of its own, one of an
        // object of another GType.)
        //
        // | constructor                | chains to                           | GI1102  | why |
        // |----------------------------|-------------------------------------|---------|-----|
        // | (int)                      | base(PropertyValues.Empty)          | none    | creates an object of the class's GType |
        // | (int)                      | base(new SimpleActionGroup.ConstructProperties()) | none    | the same, by base(PropertyValues) |
        // | (int)                      | Parent's base()                     | none    | a constructor defined in C# chains to base(PropertyValues) |
        // | (int)                      | Cancellable's base()                | creates | g_cancellable_new(): an object of the parent's GType |
        // | (int), no initializer      | Cancellable's base(), implicitly    | creates | the same |
        // | (int)                      | Cancellable's base(IntPtr.Zero, ..) | wraps   | not a handle of an object of the class |
        // | (int)                      | this(IntPtr.Zero, ..)               | wraps   | the same |
        // | (IntPtr, Transfer, int)    | Cancellable's base(handle, ..)      | wraps   | of an object of the class, which has a proxy, or of another GType |
        // | (IntPtr, Transfer, int)    | Parent's base(handle, ..)           | wraps   | the same |
        // | (IntPtr, Transfer, int)    | this(handle, ..)                    | wraps   | the same |
        // | (IntPtr, Transfer, int = 0)| Cancellable's base(handle, ..)      | wraps   | the same: GLib calls only (IntPtr, Transfer) |
        // | (IntPtr, Transfer, int)    | base(PropertyValues.Empty)          | none    | creates an object of the class's GType |
        //
        // (also of one that only the constructor for a handle calls, by
        // this(), with its handle: its callers aren't followed, and it may be
        // called with another; do its work in the constructor for a handle.
        // A constructor of a parent defined in C# is taken to create an
        // object: one that wraps a handle gets GI1102 of its own. The
        // constructor for a handle is of the tests below; implicit
        // constructors, and a class registered by a parent's [GType], of the
        // test after this one. 'Cls' is not partial, GI1001, so its
        // constructors are not generated: those of a class whose
        // constructors are generated must chain with this() to one of
        // them, of TestOwnConstructor)
        static readonly object?[][] wrongBaseConstructorOfOtherConstructor =
        [
            ["Values", "Object", "public Cls(int x) : base(PropertyValues.Empty) { }", null],
            [
                "ConstructProperties",
                "Gio.SimpleActionGroup",
                "public Cls(int x) : base(new Gio.SimpleActionGroup.ConstructProperties()) { }",
                null,
            ],
            ["ParentDefinedInCSharp", "Parent", "public Cls(int x) : base() { }", null],
            ["ParentOfGLib", "Gio.Cancellable", "public Cls(int x) : base() { }", "creates"],
            ["ParentOfGLibImplicit", "Gio.Cancellable", "public Cls(int x) { }", "creates"],
            [
                "ParentHandle",
                "Gio.Cancellable",
                "public Cls(int x) : base(IntPtr.Zero, Transfer.None) { }",
                "wraps",
            ],
            [
                "OwnHandle",
                "Gio.Cancellable",
                "public Cls(int x) : this(IntPtr.Zero, Transfer.None) { }",
                "wraps",
            ],
            [
                "HandleAndMoreToParentHandle",
                "Gio.Cancellable",
                "public Cls(IntPtr handle, Transfer ownership, int x) : base(handle, ownership) { }",
                "wraps",
            ],
            [
                "HandleAndMoreToParentDefinedInCSharp",
                "Parent",
                "public Cls(IntPtr handle, Transfer ownership, int x) : base(handle, ownership) { }",
                "wraps",
            ],
            [
                "HandleAndMoreToOwnHandle",
                "Gio.Cancellable",
                "public Cls(IntPtr handle, Transfer ownership, int x) : this(handle, ownership) { }",
                "wraps",
            ],
            [
                "HandleAndOptional",
                "Gio.Cancellable",
                "public Cls(IntPtr handle, Transfer ownership, int x = 0) : base(handle, ownership) { }",
                "wraps",
            ],
            [
                "HandleAndMoreToValues",
                "Gio.Cancellable",
                "public Cls(IntPtr handle, Transfer ownership, int x) : base(PropertyValues.Empty) { }",
                null,
            ],
        ];

        [TestCaseSource(nameof(wrongBaseConstructorOfOtherConstructor))]
        public void TestWrongBaseConstructorOfOtherConstructor(
            string row,
            string parent,
            string constructor,
            string? expected
        )
        {
            var diagnostics = Run(
                Usings
                    + $$"""
                    using Object = GISharp.Lib.GObject.Object;
                    using Gio = GISharp.Lib.Gio;

                    [GType]
                    partial class Parent : Object { }

                    [GType]
                    sealed class Cls : {{parent}}
                    {
                        {{constructor}}

                        public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }
                    """
            );
            var messages = diagnostics
                .Where(x => x.StartsWith("GI1102", StringComparison.Ordinal))
                .ToArray();
            // (of source that compiles)
            Assert.That(
                diagnostics.Where(x => x.StartsWith("CS", StringComparison.Ordinal)),
                Is.Empty,
                row
            );
            Assert.That(
                messages.Select(x =>
                    x.Contains("which wraps a handle", StringComparison.Ordinal) ? "wraps"
                    : x.Contains("which creates an object", StringComparison.Ordinal) ? "creates"
                    : x
                ),
                Is.EqualTo(expected is null ? [] : new[] { expected }),
                row + "\n" + string.Join("\n", diagnostics)
            );
        }

        // GI1102 of an implicit constructor, and of a class registered by a
        // parent's [GType] (without its own, whose proxies GLib makes by its
        // own constructor for a handle too), by the constructor that it
        // chains to; then the GI1102 expected (none, "wraps", or "wraps,
        // add [GType]": with the advice to add [GType] to create an object,
        // as Object(PropertyValues) refuses a class without its own unless
        // only a subclass calls the constructor; or "generated": of a class
        // whose constructors are generated, one that doesn't chain with
        // this() to one of them, as of TestOwnConstructor), and why.
        //
        // (Parent2's constructor for a handle has optional parameters, so an
        // implicit constructor chains to it; Parent2 is not partial, GI1001,
        // which a generated one wouldn't have. Only the GI1102 of a constructor
        // that wraps a handle is skipped of a class that can't be registered
        // by its type arguments: the one of a constructor that chains to a
        // parent's that creates an object isn't, as before.)
        //
        // | class                                       | chains to                               | GI1102               | why |
        // |---------------------------------------------|-----------------------------------------|----------------------|-----|
        // | [GType], not partial, no constructors       | Parent2's (IntPtr = 0, Transfer = None) | wraps                | the compiler's constructor calls it |
        // | [GType], partial, no constructors           | Parent2's base(PropertyValues)          | none                 | the generated ones call it |
        // | [GType], a primary constructor              | Parent2's (IntPtr = 0, Transfer = None) | wraps                | the compiler's constructor calls it |
        // | [GType], abstract, public (int)             | Parent's base(IntPtr.Zero, ...)         | generated            | not with this() to a generated one, whatever its access |
        // | [GType], generic Cls<T, U>, (int)           | Parent's base(IntPtr.Zero, ...)         | none                 | its GType name has a ',': it can't be registered, and GLib makes no proxies of it |
        // | [GType("TestNamedG2")], Cls<T, U>, (int)    | Parent's base(IntPtr.Zero, ...)         | wraps                | registered by its own name |
        // | [GType], of G<int, int>, (int)              | G's base(IntPtr.Zero, ...)              | generated            | its constructors are generated (G<int, int> has those that they call), whether it can be registered or not |
        // | [GType], nested in Outer<T, U>, (int)       | Parent's base(IntPtr.Zero, ...)         | none                 | its name has a ',', as above |
        // | inherited, (IntPtr, Transfer, int)          | Parent's base(handle, ownership)        | wraps, add [GType]   | as of a class with [GType]; public, of a sealed class |
        // | inherited, (int)                            | this(IntPtr.Zero, Transfer.None)        | wraps, add [GType]   | the same |
        // | inherited, no constructors                  | Parent2's (IntPtr = 0, Transfer = None) | wraps, add [GType]   | the same, the compiler's constructor is public |
        // | inherited, abstract, no constructors        | Parent2's (IntPtr = 0, Transfer = None) | wraps                | the compiler's constructor is protected |
        // | inherited, a primary constructor (IntPtr)   | Parent(handle, Transfer.None)           | wraps, add [GType]   | public, of a sealed class |
        // | inherited, abstract, a primary constructor  | Parent(handle, Transfer.None)           | wraps                | of an abstract class |
        // | inherited, protected (int)                  | Parent's base(IntPtr.Zero, ...)         | wraps                | only a subclass calls it |
        // | inherited, protected (int)                  | this(IntPtr.Zero, Transfer.None)        | wraps                | the same |
        // | inherited, protected internal (int)         | Parent's base(IntPtr.Zero, ...)         | wraps, add [GType]   | the assembly calls it too |
        // | inherited, private (int)                    | Parent's base(IntPtr.Zero, ...)         | wraps, add [GType]   | its callers aren't followed (as of GI1101): the class may call it |
        // | inherited, abstract, public (int)           | Parent's base(IntPtr.Zero, ...)         | wraps                | the same, of an abstract class |
        // | inherited, abstract, (IntPtr, Transfer, int)| Parent's base(handle, ownership)        | wraps                | the same |
        // | inherited, generic Cls<T>, (int)            | Parent's base(IntPtr.Zero, ...)         | wraps, add [GType]   | registered as Cls<int> etc. |
        // | inherited, generic Cls<T, U>, (int)         | Parent's base(IntPtr.Zero, ...)         | none                 | its GType name has a ',': it can't be registered, and GLib makes no proxies of it |
        // | inherited, generic Cls<T, U>, none          | Parent2's (IntPtr = 0, Transfer = None) | none                 | the same |
        // | under a named [GType], (int)                | Named's base(IntPtr.Zero, ...)          | none                 | not registered: a proxy of the parent's GType |
        // | under a proxy, (int)                        | Cancellable's base(IntPtr.Zero, ...)    | none                 | the same |
        // | inherited, abstract, protected ()           | base(PropertyValues.Empty)              | none                 | creates an object of its GType |
        // | [GType], (int) without an initializer       | Parent2's (IntPtr = 0, Transfer = None) | generated            | its implicit base() is not this() to a generated one |
        // | inherited, (int) without an initializer     | Parent2's (IntPtr = 0, Transfer = None) | wraps, add [GType]   | the same; public, of a sealed class |
        // | [GType], a primary constructor (IntPtr)     | Parent(handle, Transfer.None)           | wraps                | once, of the primary constructor |
        // | [GType], generic Cls<T>, (int)              | Parent's base(IntPtr.Zero, ...)         | wraps                | registered as Cls<int> etc. |
        // | inherited, private protected (int)          | Parent's base(IntPtr.Zero, ...)         | wraps                | only a subclass calls it |
        // | inherited, sealed, protected (int)          | Parent's base(IntPtr.Zero, ...)         | wraps, add [GType]   | a sealed class has no subclasses: the class calls it (CS0628) |
        // | inherited, of Mid, inherited, (int)         | Parent's base(IntPtr.Zero, ...)         | wraps, add [GType]   | registered by Parent's [GType], as Mid |
        // | [GType], of G1<int[,]>, (int)               | G1's base(IntPtr.Zero, ...)             | generated            | as of G<int, int> |
        // | inherited, of G1<int[,]>, (int)             | G1's base(IntPtr.Zero, ...)             | none                 | its parent's GType name has a ',', of its type argument |
        // | [GType], of Mid without [GType] of Named    | Mid's base(IntPtr.Zero, ...)            | wraps                | GI1109 of Mid, which adding [GType] to Mid fixes |
        // | inherited, protected (int), by public this()| Parent's base(IntPtr.Zero, ...)         | wraps                | its callers aren't followed: GI1101 of the public one, once it chains to base(PropertyValues) |
        // | inherited, internal (int)                   | Parent's base(IntPtr.Zero, ...)         | wraps, add [GType]   | the assembly calls it |
        // | inherited, not sealed, no constructors      | Parent2's (IntPtr = 0, Transfer = None) | wraps, add [GType]   | the compiler's constructor is public, of a class that isn't abstract |
        // | [GType], of Mid without [GType], of a named G of H<int, int> | Mid's base(IntPtr.Zero, ...) | none | H<int, int> can't be registered, which adding [GType] to Mid doesn't fix |
        // | [GType], of Mid<int, int> without [GType], of Named | Mid's base(IntPtr.Zero, ...) | wraps | GI1109 of Mid, which a named [GType] on Mid fixes, as of NamedTwoArguments |
        // | [GType("Te,st")], (int)                     | Parent's base(IntPtr.Zero, ...)         | generated            | a name given by [GType] that isn't valid gets GI1103, and renaming it fixes that |
        // | inherited, of G1<int*[]>, (int)             | G1's base(IntPtr.Zero, ...)             | none                 | its parent's GType name has a '*', of its type argument |
        // | inherited, of G1<delegate*<void>[]>, (int)  | G1's base(IntPtr.Zero, ...)             | none                 | its parent's GType name has a '(', of its type argument |
        // | inherited, (int), without a constructor for a handle | Parent's base(IntPtr.Zero, ...) | wraps, add [GType]  | the message says to declare one |
        // | [GType], partial constructor (int)          | Parent's base(IntPtr.Zero, ...)         | generated            | once, of its implementation |
        // | [GType], generic Cls<T, U>, (int)           | Cancellable's base()                    | creates              | as before: only the GI1102 of one that wraps a handle is skipped |
        // | [GType], generic Cls<T, U>, none            | Parent2's (IntPtr = 0, Transfer = None) | none                 | its GType name has a ',' |
        // | inherited, nested in Outer<T, U>, (int)     | Parent's base(IntPtr.Zero, ...)         | none                 | the same |
        // | [GType], nested in Outer<T>, (int)          | Parent's base(IntPtr.Zero, ...)         | wraps                | registered as Outer<int>+Cls etc. |
        // | inherited, of G<int, int>, (int)            | G's base(IntPtr.Zero, ...)              | none                 | its parent can't be registered |
        // | [GType], (int)                              | Parent3's base(IntPtr.Zero, ..., 0)     | wraps; generated     | wraps of Parent3's (IntPtr, Transfer, int), not partial; generated of Cls's, not with this() |
        // | [GType], not partial, no constructors       | Parent10's (IntPtr = 0, Transfer = None), not its (params int[]) declared first | wraps | the one that the compiler's constructor calls: C# prefers one whose parameters all have default values to a params array |
        // | [GType], not partial, no constructors       | Parent12's (IntPtr = 0, Transfer = None) of [OverloadResolutionPriority(1)], not its () | wraps | the one that the compiler's constructor calls: C# prefers one of a higher priority |
        static readonly object?[][] wrongBaseConstructorImplicitOrInherited =
        [
            [
                "NotPartialImplicit",
                "[GType(\"TestImplicitWraps\")] sealed class Cls : Parent2 { }",
                "wraps",
            ],
            ["Primary", "[GType] sealed partial class Cls() : Parent2 { }", "wraps"],
            [
                "NotPartialImplicitParamsFirst",
                """
                [GType]
                class Parent10 : Object
                {
                    public Parent10(params int[] a) : base(PropertyValues.Empty) { }

                    public Parent10(IntPtr handle = 0, Transfer ownership = Transfer.None)
                        : base(handle, ownership) { }

                    protected Parent10(PropertyValues values) : base(values) { }
                }

                [GType("TestImplicitParams")]
                sealed class Cls : Parent10 { }
                """,
                "wraps",
            ],
            [
                "NotPartialImplicitPriority",
                """
                [GType]
                class Parent12 : Object
                {
                    public Parent12() : base(PropertyValues.Empty) { }

                    [System.Runtime.CompilerServices.OverloadResolutionPriority(1)]
                    public Parent12(IntPtr handle = 0, Transfer ownership = Transfer.None)
                        : base(handle, ownership) { }

                    protected Parent12(PropertyValues values) : base(values) { }
                }

                [GType("TestImplicitPriority")]
                sealed class Cls : Parent12 { }
                """,
                "wraps",
            ],
            [
                "InheritedHandleAndMore",
                """
                sealed class Cls : Parent
                {
                    public Cls(IntPtr handle, Transfer ownership, int x) : base(handle, ownership) { }

                    public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }
                """,
                null,
            ],
            [
                "InheritedOwnHandle",
                """
                sealed class Cls : Parent
                {
                    public Cls(int x) : this(IntPtr.Zero, Transfer.None) { }

                    public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }
                """,
                null,
            ],
            ["InheritedImplicit", "sealed class Cls : Parent2 { }", null],
            ["InheritedAbstractImplicit", "abstract class Cls : Parent2 { }", null],
            [
                "InheritedPrimary",
                "sealed class Cls(IntPtr handle) : Parent(handle, Transfer.None) { }",
                null,
            ],
            [
                "InheritedProtected",
                """
                class Cls : Parent
                {
                    protected Cls(int x) : base(IntPtr.Zero, Transfer.None) { }

                    public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }
                """,
                null,
            ],
            [
                "InheritedAbstractPublic",
                """
                abstract class Cls : Parent
                {
                    public Cls(int x) : base(IntPtr.Zero, Transfer.None) { }

                    public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }
                """,
                null,
            ],
            [
                "InheritedGeneric",
                """
                sealed class Cls<T> : Parent
                {
                    public Cls(int x) : base(IntPtr.Zero, Transfer.None) { }

                    public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }
                """,
                null,
            ],
            [
                "InheritedUnregistrable",
                """
                sealed class Cls<T, U> : Parent
                {
                    public Cls(int x) : base(IntPtr.Zero, Transfer.None) { }

                    public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }
                """,
                null,
            ],
            ["InheritedUnregistrableImplicit", "sealed class Cls<T, U> : Parent2 { }", null],
            ["PartialImplicit", "[GType] sealed partial class Cls : Parent2 { }", null],
            [
                "AbstractPublic",
                """
                [GType]
                abstract partial class Cls : Parent
                {
                    public Cls(int x) : base(IntPtr.Zero, Transfer.None) { }
                }
                """,
                "generated",
            ],
            [
                "Unregistrable",
                """
                [GType]
                sealed class Cls<T, U> : Parent
                {
                    public Cls(int x) : base(IntPtr.Zero, Transfer.None) { }

                    public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }
                """,
                null,
            ],
            [
                "NamedTwoArguments",
                """
                [GType("TestNamedG2")]
                sealed class Cls<T, U> : Parent
                {
                    public Cls(int x) : base(IntPtr.Zero, Transfer.None) { }

                    public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }
                """,
                "wraps",
            ],
            [
                "OfUnregistrableParent",
                """
                [GType]
                class G<T, U> : Parent
                {
                    protected G(PropertyValues values) : base(values) { }

                    public G(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }

                [GType]
                sealed partial class Cls : G<int, int>
                {
                    public Cls(int x) : base(IntPtr.Zero, Transfer.None) { }
                }
                """,
                "generated",
            ],
            [
                "NestedInUnregistrable",
                """
                partial class Outer<T, U>
                {
                    [GType]
                    public sealed partial class Cls : Parent
                    {
                        public Cls(int x) : base(IntPtr.Zero, Transfer.None) { }

                        public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }
                }
                """,
                null,
            ],
            [
                "InheritedAbstractPrimary",
                "abstract class Cls(IntPtr handle) : Parent(handle, Transfer.None) { }",
                null,
            ],
            [
                "InheritedProtectedOwnHandle",
                """
                class Cls : Parent
                {
                    protected Cls(int x) : this(IntPtr.Zero, Transfer.None) { }

                    public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }
                """,
                null,
            ],
            [
                "InheritedProtectedInternal",
                """
                class Cls : Parent
                {
                    protected internal Cls(int x) : base(IntPtr.Zero, Transfer.None) { }

                    public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }
                """,
                null,
            ],
            [
                "InheritedPrivate",
                """
                class Cls : Parent
                {
                    protected Cls() : this(0) { }

                    Cls(int x) : base(IntPtr.Zero, Transfer.None) { }

                    public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }
                """,
                null,
            ],
            [
                "InheritedAbstractHandleAndMore",
                """
                abstract class Cls : Parent
                {
                    public Cls(IntPtr handle, Transfer ownership, int x) : base(handle, ownership) { }

                    public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }
                """,
                null,
            ],
            [
                "UnderProxy",
                """
                sealed class Cls : GISharp.Lib.Gio.Cancellable
                {
                    public Cls(int x) : base(IntPtr.Zero, Transfer.None) { }

                    public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }
                """,
                null,
            ],
            [
                "OwnNoInitializer",
                """
                [GType]
                sealed partial class Cls : Parent2
                {
                    public Cls(int x) { }
                }
                """,
                "generated",
            ],
            [
                "InheritedNoInitializer",
                """
                sealed class Cls : Parent2
                {
                    public Cls(int x) { }

                    public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }
                """,
                null,
            ],
            [
                "OwnPrimaryArguments",
                """
                [GType]
                sealed partial class Cls(IntPtr handle) : Parent(handle, Transfer.None) { }
                """,
                "wraps",
            ],
            [
                "OwnGeneric",
                """
                [GType]
                sealed class Cls<T> : Parent
                {
                    public Cls(int x) : base(IntPtr.Zero, Transfer.None) { }

                    public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }
                """,
                "wraps",
            ],
            [
                "InheritedPrivateProtected",
                """
                class Cls : Parent
                {
                    private protected Cls(int x) : base(IntPtr.Zero, Transfer.None) { }

                    public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }
                """,
                null,
            ],
            [
                "InheritedSealedProtected",
                """
                sealed class Cls : Parent
                {
                    protected Cls(int x) : base(IntPtr.Zero, Transfer.None) { }

                    public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }
                """,
                null,
            ],
            [
                "InheritedOfInherited",
                """
                class Mid : Parent
                {
                    public Mid(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }

                sealed class Cls : Mid
                {
                    public Cls(int x) : base(IntPtr.Zero, Transfer.None) { }

                    public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }
                """,
                null,
            ],
            [
                "OwnOfCommaArgument",
                """
                [GType]
                class G1<T> : Parent
                {
                    protected G1(PropertyValues values) : base(values) { }

                    public G1(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }

                [GType]
                sealed partial class Cls : G1<int[,]>
                {
                    public Cls(int x) : base(IntPtr.Zero, Transfer.None) { }
                }
                """,
                "generated",
            ],
            [
                "InheritedOfCommaArgument",
                """
                [GType]
                class G1<T> : Parent
                {
                    protected G1(PropertyValues values) : base(values) { }

                    public G1(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }

                sealed class Cls : G1<int[,]>
                {
                    public Cls(int x) : base(IntPtr.Zero, Transfer.None) { }

                    public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }
                """,
                null,
            ],
            [
                "OfMidWithoutGType",
                """
                class Mid : Named
                {
                    public Mid(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }

                [GType]
                sealed partial class Cls : Mid
                {
                    public Cls(int x) : base(IntPtr.Zero, Transfer.None) { }

                    public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }
                """,
                "wraps",
            ],
            [
                "InheritedProtectedByThis",
                """
                class Cls : Parent
                {
                    public Cls() : this(0) { }

                    protected Cls(int x) : base(IntPtr.Zero, Transfer.None) { }

                    public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }
                """,
                null,
            ],
            [
                "InheritedInternal",
                """
                class Cls : Parent
                {
                    internal Cls(int x) : base(IntPtr.Zero, Transfer.None) { }

                    public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }
                """,
                null,
            ],
            [
                "PartialConstructor",
                """
                [GType]
                sealed partial class Cls : Parent
                {
                    public partial Cls(int x);

                    public partial Cls(int x) : base(IntPtr.Zero, Transfer.None) { }
                }
                """,
                "generated",
            ],
            [
                "UnregistrableCreating",
                """
                [GType]
                sealed class Cls<T, U> : GISharp.Lib.Gio.Cancellable
                {
                    public Cls(int x) : base() { }

                    public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }
                """,
                "creates",
            ],
            [
                "UnregistrableImplicit",
                """
                [GType]
                sealed class Cls<T, U> : Parent2 { }
                """,
                null,
            ],
            [
                "InheritedNestedInUnregistrable",
                """
                partial class Outer<T, U>
                {
                    public sealed class Cls : Parent
                    {
                        public Cls(int x) : base(IntPtr.Zero, Transfer.None) { }

                        public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }
                }
                """,
                null,
            ],
            [
                "NestedInGeneric",
                """
                partial class Outer<T>
                {
                    [GType]
                    public sealed partial class Cls : Parent
                    {
                        public Cls(int x) : base(IntPtr.Zero, Transfer.None) { }

                        public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }
                }
                """,
                "wraps",
            ],
            [
                "InheritedOfUnregistrableParent",
                """
                [GType]
                class G<T, U> : Parent
                {
                    protected G(PropertyValues values) : base(values) { }

                    public G(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }

                sealed class Cls : G<int, int>
                {
                    public Cls(int x) : base(IntPtr.Zero, Transfer.None) { }

                    public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }
                """,
                null,
            ],
            [
                "ParentHandleAndMore",
                """
                [GType]
                class Parent3 : Parent
                {
                    protected Parent3(PropertyValues values) : base(values) { }

                    public Parent3(IntPtr handle, Transfer ownership, int x) : base(handle, ownership) { }

                    public Parent3(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }

                [GType]
                sealed partial class Cls : Parent3
                {
                    public Cls(int x) : base(IntPtr.Zero, Transfer.None, 0) { }
                }
                """,
                "wraps; generated",
            ],
            [
                "InheritedNotSealedImplicit",
                """
                class Cls : Parent2 { }
                """,
                null,
            ],
            [
                "OfMidOfUnregistrable",
                """
                [GType]
                class H<T, U> : Parent
                {
                    protected H(PropertyValues values) : base(values) { }

                    public H(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }

                [GType("TestNamedOverH")]
                class G : H<int, int>
                {
                    protected G(PropertyValues values) : base(values) { }

                    public G(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }

                class Mid : G
                {
                    public Mid(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }

                [GType]
                sealed partial class Cls : Mid
                {
                    public Cls(int x) : base(IntPtr.Zero, Transfer.None) { }

                    public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }
                """,
                null,
            ],
            [
                "OfGenericMidWithoutGType",
                """
                class Mid<T, U> : Named
                {
                    public Mid(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }

                [GType]
                sealed partial class Cls : Mid<int, int>
                {
                    public Cls(int x) : base(IntPtr.Zero, Transfer.None) { }

                    public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }
                """,
                "wraps",
            ],
            [
                "InvalidExplicitName",
                """
                [GType("Te,st")]
                sealed partial class Cls : Parent
                {
                    public Cls(int x) : base(IntPtr.Zero, Transfer.None) { }
                }
                """,
                "generated",
            ],
            [
                "InheritedOfPointerArgument",
                """
                [GType]
                class G1<T> : Parent
                {
                    protected G1(PropertyValues values) : base(values) { }

                    public G1(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }

                unsafe sealed class Cls : G1<int*[]>
                {
                    public Cls(int x) : base(IntPtr.Zero, Transfer.None) { }

                    public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }
                """,
                null,
            ],
            [
                "InheritedOfFunctionPointerArgument",
                """
                [GType]
                class G1<T> : Parent
                {
                    protected G1(PropertyValues values) : base(values) { }

                    public G1(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }

                unsafe sealed class Cls : G1<delegate*<void>[]>
                {
                    public Cls(int x) : base(IntPtr.Zero, Transfer.None) { }

                    public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }
                """,
                null,
            ],
            [
                "InheritedWithoutHandleConstructor",
                """
                sealed class Cls : Parent
                {
                    public Cls(int x) : base(IntPtr.Zero, Transfer.None) { }
                }
                """,
                null,
            ],
            [
                "UnderNamed",
                """
                sealed class Cls : Named
                {
                    public Cls(int x) : base(IntPtr.Zero, Transfer.None) { }

                    public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }
                """,
                null,
            ],
            [
                "InheritedCreating",
                """
                abstract class Cls : Parent
                {
                    protected Cls() : base(PropertyValues.Empty) { }

                    public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }
                """,
                null,
            ],
        ];

        [TestCaseSource(nameof(wrongBaseConstructorImplicitOrInherited))]
        public void TestWrongBaseConstructorImplicitOrInherited(
            string row,
            string cls,
            string? expected
        )
        {
            var diagnostics = Run(
                Usings
                    + """
                    using Object = GISharp.Lib.GObject.Object;

                    [GType]
                    partial class Parent : Object { }

                    // (not partial, GI1001: its constructor for a handle has
                    // default values, which a generated one wouldn't)
                    [GType]
                    class Parent2 : Object
                    {
                        protected Parent2(PropertyValues values) : base(values) { }

                        public Parent2(IntPtr handle = 0, Transfer ownership = Transfer.None)
                            : base(handle, ownership) { }
                    }

                    [GType("TestImplicitNamed")]
                    partial class Named : Object { }

                    """
                    + cls
            );
            // (of source that compiles; CS0628 is a warning, of a protected
            // constructor of a sealed class, and CS0227 of unsafe code, which
            // the test's compilation doesn't allow)
            Assert.That(
                diagnostics.Where(x =>
                    x.StartsWith("CS", StringComparison.Ordinal)
                    && !x.StartsWith("CS0628", StringComparison.Ordinal)
                    && !x.StartsWith("CS0227", StringComparison.Ordinal)
                ),
                Is.Empty,
                row
            );
            Assert.That(
                diagnostics
                    .Where(x => x.StartsWith("GI1102", StringComparison.Ordinal))
                    .Select(x =>
                        x.Contains("which creates an object", StringComparison.Ordinal) ? "creates"
                        : x.Contains("that the generator writes", StringComparison.Ordinal)
                            ? "generated"
                        : !x.Contains("which wraps a handle", StringComparison.Ordinal) ? x
                        : x.Contains("or add [GType]", StringComparison.Ordinal)
                            ? "wraps, add [GType]"
                        : x.Contains("or chain to base(PropertyValues)", StringComparison.Ordinal)
                            ? "wraps"
                        : x
                    ),
                Is.EquivalentTo(expected?.Split("; ") ?? []),
                row + "\n" + string.Join("\n", diagnostics)
            );
            // (a class registered by a parent's [GType] only gets GI1101 of
            // its own instead: the runtime registers a class by its own
            // [GType] only)
            Assert.That(
                diagnostics.Count(x =>
                    x.StartsWith(
                        "GI1101: 'Cls' has [GType] only by inheriting",
                        StringComparison.Ordinal
                    )
                    || x.StartsWith(
                        // (of a generic class: a parent's name, not Object)
                        "GI1101: 'Cls' is a subclass of '",
                        StringComparison.Ordinal
                    )
                ),
                Is.EqualTo(inheritedOnly.Contains(row) ? 1 : 0),
                row + "\n" + string.Join("\n", diagnostics)
            );
        }

        // (the rows of a class registered by a parent's [GType] only, which
        // get GI1101 of their own, and no GI1102)
        static readonly string[] inheritedOnly =
        [
            "InheritedHandleAndMore",
            "InheritedOwnHandle",
            "InheritedImplicit",
            "InheritedAbstractImplicit",
            "InheritedPrimary",
            "InheritedProtected",
            "InheritedAbstractPublic",
            "InheritedGeneric",
            "InheritedAbstractPrimary",
            "InheritedProtectedOwnHandle",
            "InheritedProtectedInternal",
            "InheritedPrivate",
            "InheritedAbstractHandleAndMore",
            "InheritedNoInitializer",
            "InheritedPrivateProtected",
            "InheritedSealedProtected",
            "InheritedOfInherited",
            "InheritedProtectedByThis",
            "InheritedInternal",
            "InheritedNotSealedImplicit",
            "InheritedWithoutHandleConstructor",
            "InheritedValues",
            "InheritedParentCreating",
            "InheritedOwnCreating",
            "InheritedUnregistrable",
            "InheritedPrimaryImplicit",
            "InheritedThisToPrimary",
            "InheritedThisToProtected",
            "InheritedPrimaryExplicit",
            "InheritedParentHandleAndMoreCreating",
            "InheritedAbstract",
            "InheritedWrapping",
            "InheritedUnregistrableImplicit",
            "InheritedOfCommaArgument",
            "InheritedNestedInUnregistrable",
            "InheritedOfUnregistrableParent",
            "InheritedOfPointerArgument",
            "InheritedOfFunctionPointerArgument",
            "UnderNamed",
            "InheritedCreating",
        ];

        // GI1102 of the constructor for a handle, (IntPtr, Transfer), of a
        // class registered in C# ('Cls', with [GType] or registered by a
        // parent's), by the constructor that it chains to; then the GI1102
        // expected ("handle": of the constructor for a handle, or "wraps",
        // of another one that wraps a handle, as in the tests above), and
        // why. (GLib makes the proxies of objects of the class and of its
        // subclasses by it, ObjectClass's constructor by
        // Object.GetInstance(), for the handle that it passes, so it must
        // chain to the parent's constructor for a handle with it; another
        // creates another object, or none. Parent, defined in C#, has a
        // public () that creates an object; Parent2's constructor for a
        // handle has default values (not partial, GI1001); Named has a
        // named [GType]. Of a class with [GType] whose constructors are
        // generated, the generator declares the one for a handle, and one
        // that the class declares gets GI1102, of TestOwnConstructor: the
        // rows are of classes whose constructors are not generated, by a
        // primary constructor, type parameters, a parent without [GType] of
        // its own, or a parent without an accessible one for a handle.)
        //
        // | class    | chains to                                        | GI1102 | why |
        // |----------|--------------------------------------------------|--------|-----|
        // | [GType], primary  | Parent(handle, ownership)               | none   | wraps the handle |
        // | [GType], primary  | Parent()                                | handle | creates another object (its parameters used by a member) |
        // | inherited | Parent's base(handle, ownership)                | none   | wraps the handle |
        // | inherited | base(PropertyValues.Empty)                      | handle | GLib makes its proxies by it, as of a class with [GType] |
        // | inherited | Parent's base()                                 | handle | the same |
        // | inherited | this(1), to base(PropertyValues.Empty)          | handle | the same |
        // | [GType], Cls<T, U> | base(PropertyValues.Empty)             | none   | its GType can't be registered, by its type arguments: GLib makes no proxies of it |
        // | inherited, Cls<T, U> | base(PropertyValues.Empty)           | none   | the same (nor GI1101, which adding [GType] doesn't fix) |
        // | under a proxy | Cancellable's base()                        | none   | not registered: GLib makes proxies of the parent's type for it |
        // | under a named [GType] | Named's base()                      | none   | the same |
        // | [GType], primary  | Parent's (), implicitly                 | handle | creates another object, as Parent() |
        // | [GType], primary  | Cancellable's (), implicitly            | handle | the same |
        // | [GType], primary  | Parent2's (IntPtr = 0, ...), implicitly | handle | passes no handle |
        // | inherited, primary | Parent's (), implicitly                | handle | as of a class with [GType] |
        // | inherited | this(1), to a primary Cls(int) : Parent(PropertyValues.Empty) | handle | creates another object (and GI1101 of the primary constructor) |
        // | [GType]  | this(1), to a primary Cls(int) : Parent(PropertyValues.Empty) | handle | the same |
        // | [GType]  | this(handle, ownership, 0), to a primary (IntPtr, Transfer, int) : Parent(h, o) | wraps | of the primary constructor, as by this() to an explicit one |
        // | inherited | this(1), to protected Cls(int) : base(PropertyValues.Empty) | handle | GI1102 instead of GI1101 of before |
        // | inherited, primary | Parent()                               | handle | the same |
        // | inherited | Parent6's base(), Parent6's for a handle private  | none   | GI1101 as before: none can wrap one, and Object(PropertyValues) refuses it |
        // | inherited, primary | Parent6's (), implicitly               | none   | the same |
        // | inherited | Parent7's base(handle, ownership, 0), which chains to base(PropertyValues) | handle | followed: creates another object |
        // | [GType]  | this(1), to a primary Cls(int) : Parent, implicitly | handle | creates another object, as Parent() |
        // | inherited | this(1), to protected Cls(int) : base(), of Parent6 | none | GI1101 as before, of the this() |
        // | [GType]  | this(1), to a primary Cls(int) : Parent8, implicitly, to Parent8's public (int = 0, ...) | handle | creates another object: Parent8's private (IntPtr = 0, Transfer = None, int = 0) isn't called |
        // | [GType]  | this(1), to a primary Cls(int) : Parent9, implicitly, to Parent9's (IntPtr = 0, Transfer = None, int = 0) | handle | passes no handle: wraps none (Parent9's gets GI1102 of its own) |
        // | [GType], primary | Parent10's (IntPtr = 0, Transfer = None), implicitly, not its (params int[]) | handle | passes no handle; the message names the one that C# calls |
        // | [GType]  | Parent14's base(handle, ownership), to its (IntPtr, Transfer, int = 0) that creates an object, its only one that takes a handle, not partial | none | none of the parent's wraps a handle: base(handle, ownership) can't (none of Cls is generated, as Parent14 has none for a handle) |
        // | [GType]  | base(PropertyValues.Empty), of Parent15, whose only one that takes a handle is (IntPtr, Transfer, int = 0), which wraps it, not partial | handle, wraps | base(handle, ownership) calls that one (which gets GI1102 of its own) |
        // | [GType]  | base(PropertyValues.Empty), of Parent17, whose only one that takes a handle is (IntPtr, Transfer, int), which wraps it, not partial | handle, wraps | base(handle, ownership, 0) wraps it, which the message names, as base(handle, ownership) doesn't compile (and Parent17's gets GI1102 of its own) |
        // | [GType]  | this(own: ownership, x: 1), to a primary Cls(IntPtr = 0, Transfer = None, int = 0) : Parent(ptr, own) | handle, wraps | passes no handle; the message says to chain to the primary constructor with its handle, which wraps it (and gets GI1102 of its own) |
        // | [GType], primary | Parent21's (params int[]), implicitly, not its (int = 0, params int[]) declared first | handle | creates another object; the message names the one that C# calls, of no default values |
        // | [GType]  | base(PropertyValues.Empty), of Parent23, whose only one that takes a handle is (IntPtr, Transfer, params object[]), which wraps it, not partial | handle, wraps | base(handle, ownership) calls it, which the message says (and Parent23's gets GI1102 of its own) |
        // | inherited, abstract | base(PropertyValues.Empty), protected   | handle | a subclass's proxy is made by it too |
        // | [GType], primary, on another part than the parent | Parent's (), implicitly | handle | creates another object |
        //
        // (Of a class with a primary constructor that isn't the one for a
        // handle, which every other constructor must call, the message says
        // to declare none, not only to chain to base(handle, ownership).)

        static readonly object?[][] wrongBaseConstructorOfHandleConstructor =
        [
            [
                "PrimaryWrapping",
                """
                [GType]
                sealed partial class Cls(IntPtr handle, Transfer ownership) : Parent(handle, ownership) { }
                """,
                null,
            ],
            [
                "PrimaryCreating",
                """
                [GType]
                sealed partial class Cls(IntPtr ptr, Transfer own) : Parent()
                {
                    public bool Owned => ptr != IntPtr.Zero && own == Transfer.Full;
                }
                """,
                "handle",
            ],
            [
                "InheritedWrapping",
                """
                sealed class Cls : Parent
                {
                    public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }
                """,
                null,
            ],
            [
                "InheritedValues",
                """
                sealed class Cls : Parent
                {
                    public Cls(IntPtr handle, Transfer ownership) : base(PropertyValues.Empty) { }
                }
                """,
                null,
            ],
            [
                "InheritedParentCreating",
                """
                sealed class Cls : Parent
                {
                    public Cls(IntPtr handle, Transfer ownership) : base() { }
                }
                """,
                null,
            ],
            [
                "InheritedOwnCreating",
                """
                sealed class Cls : Parent
                {
                    Cls(int x) : base(PropertyValues.Empty) { }

                    public Cls(IntPtr handle, Transfer ownership) : this(1) { }
                }
                """,
                null,
            ],
            [
                "Unregistrable",
                """
                [GType]
                sealed class Cls<T, U> : Parent
                {
                    public Cls(IntPtr handle, Transfer ownership) : base(PropertyValues.Empty) { }
                }
                """,
                null,
            ],
            [
                "InheritedUnregistrable",
                """
                sealed class Cls<T, U> : Parent
                {
                    public Cls(IntPtr handle, Transfer ownership) : base(PropertyValues.Empty) { }
                }
                """,
                null,
            ],
            [
                "UnderProxy",
                """
                sealed class Cls : Gio.Cancellable
                {
                    public Cls(IntPtr handle, Transfer ownership) : base() { }
                }
                """,
                null,
            ],
            [
                "UnderNamed",
                """
                sealed class Cls : Named
                {
                    public Cls(IntPtr handle, Transfer ownership) : base() { }
                }
                """,
                null,
            ],
            [
                "PrimaryImplicit",
                """
                [GType]
                sealed partial class Cls(IntPtr ptr, Transfer own) : Parent
                {
                    public bool Owned => ptr != IntPtr.Zero && own == Transfer.Full;
                }
                """,
                "handle",
            ],
            [
                "PrimaryImplicitOfGLib",
                """
                [GType]
                sealed partial class Cls(IntPtr ptr, Transfer own) : Gio.Cancellable
                {
                    public bool Owned => ptr != IntPtr.Zero && own == Transfer.Full;
                }
                """,
                "handle",
            ],
            [
                "PrimaryImplicitDefaults",
                """
                [GType]
                sealed partial class Cls(IntPtr ptr, Transfer own) : Parent2
                {
                    public bool Owned => ptr != IntPtr.Zero && own == Transfer.Full;
                }
                """,
                "handle",
            ],
            [
                "InheritedPrimaryImplicit",
                """
                sealed class Cls(IntPtr ptr, Transfer own) : Parent
                {
                    public bool Owned => ptr != IntPtr.Zero && own == Transfer.Full;
                }
                """,
                null,
            ],
            [
                "InheritedThisToPrimary",
                """
                sealed class Cls(int x) : Parent(PropertyValues.Empty)
                {
                    public int X => x;

                    public Cls(IntPtr handle, Transfer ownership) : this(1) { }
                }
                """,
                null,
            ],
            [
                "ThisToPrimary",
                """
                [GType]
                sealed partial class Cls(int x) : Parent(PropertyValues.Empty)
                {
                    public int X => x;

                    public Cls(IntPtr handle, Transfer ownership) : this(1) { }
                }
                """,
                "handle",
            ],
            [
                "ThisToPrimaryWrapping",
                """
                [GType]
                sealed partial class Cls(IntPtr ptr, Transfer own, int x) : Parent(ptr, own)
                {
                    public int X => x;

                    public Cls(IntPtr handle, Transfer ownership) : this(handle, ownership, 0) { }
                }
                """,
                "wraps",
            ],
            [
                "InheritedThisToProtected",
                """
                class Cls : Parent
                {
                    protected Cls(int x) : base(PropertyValues.Empty) { }

                    public Cls(IntPtr handle, Transfer ownership) : this(1) { }
                }
                """,
                null,
            ],
            [
                "InheritedPrimaryExplicit",
                """
                sealed class Cls(IntPtr ptr, Transfer own) : Parent()
                {
                    public bool Owned => ptr != IntPtr.Zero && own == Transfer.Full;
                }
                """,
                null,
            ],
            [
                "InheritedParentWithoutHandle",
                """
                [GType]
                class Parent6 : Object
                {
                    public Parent6() : base(PropertyValues.Empty) { }

                    protected Parent6(PropertyValues values) : base(values) { }

                    private Parent6(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }

                sealed class Cls : Parent6
                {
                    public Cls(IntPtr handle, Transfer ownership) : base() { }
                }
                """,
                null,
            ],
            [
                "InheritedPrimaryParentWithoutHandle",
                """
                [GType]
                class Parent6 : Object
                {
                    public Parent6() : base(PropertyValues.Empty) { }

                    protected Parent6(PropertyValues values) : base(values) { }

                    private Parent6(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }

                sealed class Cls(IntPtr ptr, Transfer own) : Parent6
                {
                    public bool Owned => ptr != IntPtr.Zero && own == Transfer.Full;
                }
                """,
                null,
            ],
            [
                "InheritedParentHandleAndMoreCreating",
                """
                [GType]
                class Parent7 : Object
                {
                    protected Parent7(PropertyValues values) : base(values) { }

                    public Parent7(IntPtr handle, Transfer ownership) : base(handle, ownership) { }

                    protected Parent7(IntPtr handle, Transfer ownership, int x) : base(PropertyValues.Empty) { }
                }

                sealed class Cls : Parent7
                {
                    public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership, 0) { }
                }
                """,
                null,
            ],
            [
                "ThisToPrimaryImplicitBase",
                """
                [GType]
                sealed partial class Cls(int x) : Parent
                {
                    public int X => x;

                    public Cls(IntPtr handle, Transfer ownership) : this(1) { }
                }
                """,
                "handle",
            ],
            [
                "InheritedThisParentWithoutHandle",
                """
                [GType]
                class Parent6 : Object
                {
                    public Parent6() : base(PropertyValues.Empty) { }

                    protected Parent6(PropertyValues values) : base(values) { }

                    private Parent6(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }

                class Cls : Parent6
                {
                    protected Cls(int x) : base() { }

                    public Cls(IntPtr handle, Transfer ownership) : this(1) { }
                }
                """,
                null,
            ],
            [
                "ThisToPrimaryInaccessibleParent",
                """
                [GType]
                class Parent8 : Object
                {
                    private Parent8(IntPtr handle = 0, Transfer ownership = Transfer.None, int z = 0)
                        : base(handle, ownership) { }

                    protected Parent8(PropertyValues values) : base(values) { }

                    public Parent8(int a = 0, int b = 0, int c = 0, int d = 0) : base(PropertyValues.Empty) { }

                    public Parent8(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }

                [GType]
                sealed partial class Cls(int x) : Parent8
                {
                    public int X => x;

                    public Cls(IntPtr handle, Transfer ownership) : this(1) { }
                }
                """,
                "handle",
            ],
            [
                "ThisToPrimaryWithoutHandleAndMore",
                """
                [GType]
                class Parent9 : Object
                {
                    protected Parent9(IntPtr handle = 0, Transfer ownership = Transfer.None, int z = 0)
                        : base(handle, ownership) { }

                    protected Parent9(PropertyValues values) : base(values) { }

                    public Parent9(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }

                [GType]
                sealed partial class Cls(int x) : Parent9
                {
                    public int X => x;

                    public Cls(IntPtr handle, Transfer ownership) : this(1) { }
                }
                """,
                "handle",
            ],
            [
                "PrimaryParamsLast",
                """
                [GType]
                class Parent10 : Object
                {
                    public Parent10(params int[] a) : base(PropertyValues.Empty) { }

                    public Parent10(IntPtr handle = 0, Transfer ownership = Transfer.None)
                        : base(handle, ownership) { }

                    protected Parent10(PropertyValues values) : base(values) { }
                }

                [GType]
                sealed partial class Cls(IntPtr ptr, Transfer own) : Parent10
                {
                    public bool Owned => ptr != IntPtr.Zero && own == Transfer.Full;
                }
                """,
                "handle",
            ],
            [
                "ParentHandleAndMoreCreatingOnly",
                """
                [GType("TestHandleParent14")]
                class Parent14 : Object
                {
                    protected Parent14(PropertyValues values) : base(values) { }

                    public Parent14(IntPtr handle, Transfer ownership, int x = 0)
                        : base(PropertyValues.Empty) { }
                }

                [GType]
                sealed partial class Cls : Parent14
                {
                    public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }
                """,
                null,
            ],
            [
                "ParentHandleAndMoreOnly",
                """
                [GType("TestHandleParent15")]
                class Parent15 : Object
                {
                    protected Parent15(PropertyValues values) : base(values) { }

                    public Parent15(IntPtr handle, Transfer ownership, int x = 0)
                        : base(handle, ownership) { }
                }

                [GType]
                sealed partial class Cls : Parent15
                {
                    public Cls(IntPtr handle, Transfer ownership) : base(PropertyValues.Empty) { }
                }
                """,
                "handle, wraps",
            ],
            [
                "ParentHandleAndMoreRequired",
                """
                [GType("TestHandleParent17")]
                class Parent17 : Object
                {
                    protected Parent17(PropertyValues values) : base(values) { }

                    public Parent17(IntPtr handle, Transfer ownership, int x)
                        : base(handle, ownership) { }
                }

                [GType]
                sealed partial class Cls : Parent17
                {
                    public Cls(IntPtr handle, Transfer ownership) : base(PropertyValues.Empty) { }
                }
                """,
                "handle, wraps",
            ],
            [
                "ThisToPrimaryHandleAndMore",
                """
                [GType]
                sealed partial class Cls(IntPtr ptr = 0, Transfer own = Transfer.None, int x = 0)
                    : Parent(ptr, own)
                {
                    public int X => x;

                    public Cls(IntPtr handle, Transfer ownership) : this(own: ownership, x: 1) { }
                }
                """,
                "handle, wraps",
            ],
            [
                "PrimaryParamsOnly",
                """
                [GType]
                class Parent21 : Object
                {
                    public Parent21(int x = 0, params int[] a) : base(PropertyValues.Empty) { }

                    public Parent21(params int[] a) : base(PropertyValues.Empty) { }

                    protected Parent21(PropertyValues values) : base(values) { }

                    public Parent21(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }

                [GType]
                sealed partial class Cls(IntPtr ptr, Transfer own) : Parent21
                {
                    public bool Owned => ptr != IntPtr.Zero && own == Transfer.Full;
                }
                """,
                "handle",
            ],
            [
                "ParentHandleAndParams",
                """
                [GType("TestHandleParent23")]
                class Parent23 : Object
                {
                    protected Parent23(PropertyValues values) : base(values) { }

                    public Parent23(IntPtr handle, Transfer ownership, params object[] more)
                        : base(handle, ownership) { }
                }

                [GType]
                sealed partial class Cls : Parent23
                {
                    public Cls(IntPtr handle, Transfer ownership) : base(PropertyValues.Empty) { }
                }
                """,
                "handle, wraps",
            ],
            [
                "InheritedAbstract",
                """
                abstract class Cls : Parent
                {
                    protected Cls(IntPtr handle, Transfer ownership) : base(PropertyValues.Empty) { }
                }
                """,
                null,
            ],
            [
                "PrimaryOnAnotherPart",
                """
                partial class Cls : Parent
                {
                    public int Y => 1;
                }

                [GType]
                sealed partial class Cls(IntPtr ptr, Transfer own)
                {
                    public bool Owned => ptr != IntPtr.Zero && own == Transfer.Full;
                }
                """,
                "handle",
            ],
        ];

        [TestCaseSource(nameof(wrongBaseConstructorOfHandleConstructor))]
        public void TestWrongBaseConstructorOfHandleConstructor(
            string row,
            string cls,
            string? expected
        )
        {
            var diagnostics = Run(
                Usings
                    + """
                    using Object = GISharp.Lib.GObject.Object;
                    using Gio = GISharp.Lib.Gio;

                    [GType]
                    partial class Parent : Object { }

                    // (not partial, GI1001: its constructor for a handle has
                    // default values, which a generated one wouldn't)
                    [GType]
                    class Parent2 : Object
                    {
                        protected Parent2(PropertyValues values) : base(values) { }

                        public Parent2(IntPtr handle = 0, Transfer ownership = Transfer.None)
                            : base(handle, ownership) { }
                    }

                    [GType("TestHandleNamed")]
                    partial class Named : Object { }

                    """
                    + cls
            );
            // (of source that compiles)
            Assert.That(
                diagnostics.Where(x => x.StartsWith("CS", StringComparison.Ordinal)),
                Is.Empty,
                row
            );
            // (and no GI1101: the constructor for a handle of a class registered
            // by a parent's [GType] gets GI1102 instead, primary or not; but of
            // InheritedOwnCreating's Cls(int), which creates an object, and
            // InheritedThisToPrimary's primary one, of UnderNamed, not
            // registered, whose base() creates one of Named's GType, and of a
            // class whose parent's constructor for a handle it can't chain to,
            // as before)
            Assert.That(
                diagnostics.Count(x => x.StartsWith("GI1101", StringComparison.Ordinal)),
                Is.EqualTo(
                    row
                        is "UnderNamed"
                            or "InheritedParentWithoutHandle"
                            or "InheritedPrimaryParentWithoutHandle"
                            or "InheritedThisParentWithoutHandle"
                    || inheritedOnly.Contains(row)
                        ? 1
                        : 0
                ),
                row
            );
            // (and GI1102 of Parent8's and Parent9's constructors that take a
            // handle and more and wrap it, as of any constructor but the one
            // for a handle: Parent8's, private, that
            // ThisToPrimaryInaccessibleParent's primary constructor can't
            // call, and Parent9's, protected, which the primary constructor
            // calls with no handle)
            static bool OfParent(string x) =>
                x.StartsWith("GI1102: This constructor of 'Parent8'", StringComparison.Ordinal)
                || x.StartsWith("GI1102: This constructor of 'Parent9'", StringComparison.Ordinal);
            Assert.That(
                diagnostics.Count(OfParent),
                Is.EqualTo(
                    row is "ThisToPrimaryInaccessibleParent" or "ThisToPrimaryWithoutHandleAndMore"
                        ? 1
                        : 0
                ),
                row
            );
            Assert.That(
                diagnostics.Where(x =>
                    x.Contains("for a handle chains to", StringComparison.Ordinal)
                    && x.Contains("declare no primary constructor", StringComparison.Ordinal)
                        != cls.Contains("class Cls(int x)", StringComparison.Ordinal)
                ),
                Is.Empty,
                row
            );
            // (the advice: to the parent's constructor that wraps a handle, by
            // its name where base(handle, ownership) can't call it, or to a
            // primary constructor that wraps it)
            if (row is "ParentHandleAndMoreRequired")
            {
                Assert.That(
                    diagnostics.Where(x =>
                        x.Contains("for a handle chains to", StringComparison.Ordinal)
                    ),
                    Has.All.Contains(
                        "chain to 'Parent17.Parent17(nint, GISharp.Runtime.Transfer, int)' with its handle"
                    ),
                    row
                );
            }
            if (row is "ThisToPrimaryHandleAndMore")
            {
                Assert.That(
                    diagnostics.Where(x =>
                        x.Contains("for a handle chains to", StringComparison.Ordinal)
                    ),
                    Has.All.Contains("chain to the primary constructor with its handle"),
                    row
                );
            }
            if (row is "ParentHandleAndParams")
            {
                Assert.That(
                    diagnostics.Where(x =>
                        x.Contains("for a handle chains to", StringComparison.Ordinal)
                    ),
                    Has.All.Contains("; chain to base(handle, ownership)"),
                    row
                );
            }
            if (row is "PrimaryParamsOnly")
            {
                Assert.That(
                    diagnostics.Where(x => x.StartsWith("GI1102", StringComparison.Ordinal)),
                    Has.All.Contains("'Parent21.Parent21(params int[])'"),
                    row
                );
            }
            // (the constructor that C# calls without arguments, not one with a
            // params array)
            if (row is "PrimaryParamsLast")
            {
                Assert.That(
                    diagnostics.Where(x => x.StartsWith("GI1102", StringComparison.Ordinal)),
                    Has.All.Contains("'Parent10.Parent10(nint, GISharp.Runtime.Transfer)'"),
                    row
                );
            }
            Assert.That(
                diagnostics
                    .Where(x => x.StartsWith("GI1102", StringComparison.Ordinal) && !OfParent(x))
                    .Select(x =>
                        x.Contains("for a handle chains to", StringComparison.Ordinal) ? "handle"
                        : x.Contains("which wraps a handle", StringComparison.Ordinal) ? "wraps"
                        : x
                    ),
                Is.EquivalentTo(expected?.Split(", ") ?? []),
                row + "\n" + string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestNoGTypeThisToPartial()
        {
            // (Object(PropertyValues) refuses a class without [GType] of its
            // own: a this() to a protected partial constructor that chains
            // to it, from a public one, is followed to its implementation)
            var diagnostics = Run(
                Usings
                    + """
                    using Object = GISharp.Lib.GObject.Object;

                    [GType]
                    partial class Parent : Object { }

                    class Cls : Parent
                    {
                        protected partial Cls(int x);

                        protected partial Cls(int x) : base(PropertyValues.Empty) { }

                        public Cls(string s) : this(1) { }

                        public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }
                    """
            );
            Assert.That(
                Of(diagnostics, "GI1101"),
                Is.EqualTo(new[] { "Cls: GI1101" }),
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestWrongBaseConstructorNotPartial()
        {
            // (the constructor that the compiler declares; also with GI1001,
            // since making it partial doesn't always fix it)
            var diagnostics = Ids(
                Usings
                    + """
                    [GType("TestNotPartialClass")]
                    sealed class A : GISharp.Lib.GObject.Object
                    {
                    }

                    [GType("TestNotPartialGeneric")]
                    sealed class B<T> : GISharp.Lib.GObject.Object
                    {
                    }

                    [GType("TestNotPartialPrimary")]
                    sealed class C() : GISharp.Lib.GObject.Object
                    {
                    }
                    """
            );
            Assert.That(
                diagnostics,
                Is.EquivalentTo(
                    new[] { "GI1001", "GI1102", "GI1005", "GI1102", "GI1001", "GI1004", "GI1102" }
                )
            );
        }

        [TestCase("ab", true)]
        [TestCase("1abc", true)]
        [TestCase("ab.cd", true)]
        [TestCase("Ab-c+d_e", false)]
        [TestCase("_ab", false)]
        public void TestGTypeName(string name, bool invalid)
        {
            var diagnostics = Ids(
                Usings
                    + $$"""
                    [GType("{{name}}")]
                    sealed partial class A : GISharp.Lib.GObject.Object
                    {
                    }
                    """
            );
            Assert.That(diagnostics.Contains("GI1103"), Is.EqualTo(invalid));
        }

        [Test]
        public void TestGTypeNameDerived()
        {
            // (from Type.ToString(): "Ab", too short; "Ns-Outer+Inner")
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    enum Ab { A }

                    namespace Ns
                    {
                        partial class Outer
                        {
                            [GType]
                            internal enum Inner { A }

                            [GType]
                            internal enum Énum { A }
                        }
                    }
                    """
            );
            Assert.That(
                diagnostics.Where(x => x.StartsWith("GI1103", StringComparison.Ordinal)),
                Is.EquivalentTo(
                    new[]
                    {
                        "GI1103: The GType name 'Ab' of 'Ab' is not valid: it needs at least 3 characters, of A-Z, a-z, 0-9, '_', '-' and '+', starting with a letter or '_'",
                        "GI1103: The GType name 'Ns-Outer+Énum' of 'Énum' is not valid: it needs at least 3 characters, of A-Z, a-z, 0-9, '_', '-' and '+', starting with a letter or '_'",
                    }
                )
            );
        }

        [Test]
        public void TestDuplicateGTypeName()
        {
            var diagnostics = Ids(
                Usings
                    + """
                    [GType("MyName")]
                    sealed partial class A : GISharp.Lib.GObject.Object
                    {
                    }

                    [GType("MyName")]
                    enum B { A }

                    namespace My
                    {
                        [GType]
                        enum Enum { A }
                    }

                    [GType("My-Enum")]
                    enum C { A }
                    """
            );
            Assert.That(diagnostics.Count(x => x == "GI1104"), Is.EqualTo(4));
        }

        [Test]
        public void TestEnumType()
        {
            var diagnostics = Ids(
                Usings
                    + """
                    [GType]
                    enum Long : long { A }

                    [GType]
                    enum Byte : byte { A }

                    // (not registered)
                    enum Short : short { A }
                    """
            );
            Assert.That(diagnostics.Count(x => x == "GI1105"), Is.EqualTo(2));
        }

        // GI1113 of an enum with [GType] in a generic type, which registers
        // its name once of each type argument:
        //
        // | enum                                              | diagnostic     |
        // |---------------------------------------------------|----------------|
        // | in G<T>, with a name                              | GI1113         |
        // | in G<T>.M (M not generic), of byte                | GI1113, GI1105 |
        // | in G<T>.H<U>: out of G<T>, the outermost          | GI1113 'G<T>'  |
        // | in G<T>, of a name that isn't valid ("x")         | GI1113, GI1103 (moving it out doesn't fix it) |
        // | in G<T>, of a GLib name ("GEnum")                 | GI1113, GI1104 |
        // | in G<T>, of the name of another enum              | GI1113, GI1104 of both |
        // | in a file-local G<T>, without a name              | GI1113 (no GI1103) |
        // | a proxy (IsProxyForUnmanagedType), in G<T>        | none           |
        // | in a class that isn't generic                     | none           |
        [TestCase(
            "static class G<T> { [GType(\"TestEnumInGenericA\")] public enum Inner { A } }",
            "GI1113 Inner G<T>"
        )]
        [TestCase(
            "static class G<T> { public static class M { [GType] public enum Inner : byte { A } } }",
            "GI1105 Inner byte\nGI1113 Inner G<T>"
        )]
        [TestCase(
            "file static class G<T> { [GType] public enum Inner { A } }",
            "GI1113 Inner G<T>"
        )]
        [TestCase(
            "static class G<T> { [GType(\"x\")] public enum Inner { A } }",
            "GI1103 x Inner\nGI1113 Inner G<T>"
        )]
        [TestCase(
            "static class G<T> { [GType(\"GEnum\")] public enum Inner { A } }",
            "GI1104 GEnum G<T>.Inner\nGI1113 Inner G<T>"
        )]
        [TestCase(
            "static class G<T> { [GType(\"TestEnumInGenericDup\")] public enum Inner { A } } [GType(\"TestEnumInGenericDup\")] enum Other { A }",
            "GI1104 TestEnumInGenericDup G<T>.Inner\nGI1104 TestEnumInGenericDup Other\nGI1113 Inner G<T>"
        )]
        [TestCase(
            "static class G<T> { public static class H<U> { [GType(\"TestEnumInGenericH\")] public enum Inner { A } } }",
            "GI1113 Inner G<T>"
        )]
        [TestCase(
            "static class G<T> { [GType(\"TestEnumInGenericP\", IsProxyForUnmanagedType = true)] public enum Inner { A } }",
            ""
        )]
        [TestCase("static class N { [GType(\"TestEnumInGenericN\")] public enum Inner { A } }", "")]
        public void TestEnumInGeneric(string source, string expected)
        {
            var diagnostics = TestGTypeClassGenerator
                .RunWithRules("", "using GISharp.Runtime;\n" + source)
                .Diagnostics.Where(x => x.Id.StartsWith("GI", StringComparison.Ordinal))
                .Select(x =>
                    x.Id
                    + " "
                    + string.Join(
                        " ",
                        x.GetMessage(CultureInfo.InvariantCulture)
                            .Split('\'')
                            .Where((_, i) => i is 1 or 3)
                    )
                )
                .Order(StringComparer.Ordinal);
            Assert.That(string.Join("\n", diagnostics), Is.EqualTo(expected));
        }

        // (GI1103 of a file-local type, or one in a file-local type, by the
        // name that C# gives it, as of a file of a path, as in a build: of a
        // class, none, GI1001's; of a struct, none, GI1108's; of an enum,
        // with a fix that names no name, which another file's may have)
        [TestCase("[GType] file partial class FileCls : GISharp.Lib.GObject.Object { }", "")]
        [TestCase(
            "file partial class Outer { [GType] public partial class Inner : GISharp.Lib.GObject.Object { } }",
            ""
        )]
        [TestCase("[GType] file struct Fstruct { }", "")]
        [TestCase(
            "[GType] file enum Fenum { A }",
            "Fenum: give [GType] a name of its own, unique in the program (of at least 3 characters, of A-Z, a-z, 0-9, '_', '-' and '+', starting with a letter or '_')"
        )]
        [TestCase(
            "file static class Outer { [GType] public enum Inner { A } }",
            "Inner: give [GType] a name of its own, unique in the program (of at least 3 characters, of A-Z, a-z, 0-9, '_', '-' and '+', starting with a letter or '_')"
        )]
        // (of an enum in a file-local generic type, none: GI1113's)
        [TestCase("file static class GOuter<T> { [GType] public enum Inner { A } }", "")]
        // (of a name that isn't valid, without 'file' too)
        [TestCase(
            "[GType] file enum Fe { A }",
            "Fe: give [GType] a name of its own, unique in the program (of at least 3 characters, of A-Z, a-z, 0-9, '_', '-' and '+', starting with a letter or '_')"
        )]
        [TestCase("[GType(\"FileEnum\")] file enum Fenum { A }", "")]
        public void TestFileLocalGTypeName(string source, string expected)
        {
            var diagnostics = TestGTypeClassGenerator
                .RunWithRules("", "using GISharp.Runtime;\n" + source)
                .Diagnostics.Where(x => x.Id == "GI1103")
                .Select(x => x.GetMessage(CultureInfo.InvariantCulture))
                .Select(x =>
                    x.Split('\'')[1]
                    + ": "
                    + x[(x.IndexOf("is not valid: ", StringComparison.Ordinal) + 14)..]
                );
            Assert.That(string.Join("\n", diagnostics), Is.EqualTo(expected));
        }

        // (of a signal of an enum of another assembly, of byte, which the
        // runtime throws of at registration: GI1208, where no GI1105 is)
        [Test]
        public void TestEnumTypeOfSignalOfLibrary()
        {
            var lib = TestGTypeClassGenerator.Library(
                """
                using GISharp.Runtime;

                namespace Lib
                {
                    [GType("TestEnumTypeOfSignalLibByte")]
                    public enum ByteE : byte { A }

                    [GType("TestEnumTypeOfSignalLibInt")]
                    public enum IntE { A }
                }
                """
            );
            var diagnostics = TestGTypeClassGenerator
                .RunWithRules(
                    """
                    using System;
                    using GISharp.Runtime;

                    [GType("TestEnumTypeOfSignalLibCls")]
                    sealed partial class Cls : GISharp.Lib.GObject.Object
                    {
                        [GSignal] public event Action<Lib.ByteE>? B;

                        [GSignal] public event Action<Lib.IntE>? I;
                    }
                    """,
                    [lib]
                )
                .Diagnostics.Where(x => x.Severity >= DiagnosticSeverity.Warning)
                .Select(x =>
                    x.Id + " " + x.GetMessage(CultureInfo.InvariantCulture).Split('\'')[3]
                );
            Assert.That(diagnostics, Is.EqualTo(new[] { "GI1208 B" }));
        }

        // (of an enum of generated code, where no GI1105 is reported: GI1202
        // of a property, GI1208 of a signal, always of the use; of a comment
        // of another case, which Roslyn doesn't take as generated code,
        // GI1105 too)
        [Test]
        public void TestEnumTypeOfGeneratedCodeOtherCase()
        {
            var diagnostics = TestGTypeClassGenerator
                .RunWithRules(
                    """
                    using System;
                    using GISharp.Runtime;

                    [GType("TestEnumTypeOfGeneratedCaseCls")]
                    sealed partial class Cls : GISharp.Lib.GObject.Object
                    {
                        [GProperty] public partial GenE B { get; set; }
                    }
                    """,
                    """
                    // <Auto-Generated/>
                    using GISharp.Runtime;

                    [GType("TestEnumTypeOfGeneratedCaseByte")]
                    public enum GenE : byte { A }
                    """
                )
                .Diagnostics.Where(x => x.Severity >= DiagnosticSeverity.Warning)
                .Select(x => x.Id);
            Assert.That(diagnostics, Is.EquivalentTo(new[] { "GI1105", "GI1202" }));
        }

        [TestCase("// <auto-generated/>\n")]
        [TestCase("/* <autogenerated> */\n")]
        [TestCase("#nullable enable\n// <auto-generated/>\n")]
        [TestCase("#line hidden\n")]
        [TestCase("#pragma warning disable CS1591\n// <auto-generated/>\n")]
        [TestCase("", "[System.CodeDom.Compiler.GeneratedCode(\"t\", \"1\")]")]
        public void TestEnumTypeOfGeneratedCode(string header, string attribute = "")
        {
            var diagnostics = TestGTypeClassGenerator
                .RunWithRules(
                    """
                    using System;
                    using GISharp.Runtime;

                    [GType("TestEnumTypeOfGeneratedCls")]
                    sealed partial class Cls : GISharp.Lib.GObject.Object
                    {
                        [GProperty] public partial GenE B { get; set; }

                        [GSignal] public event Action<GenE>? S;
                    }
                    """,
                    header
                        + """
                        using GISharp.Runtime;

                        [GType("TestEnumTypeOfGeneratedByte")]

                        """
                        + attribute
                        + """

                        public enum GenE : byte { A }
                        """
                )
                .Diagnostics.Where(x => x.Severity >= DiagnosticSeverity.Warning)
                .Select(x => x.Id);
            Assert.That(diagnostics, Is.EquivalentTo(new[] { "GI1202", "GI1208" }));
        }

        // (of a signal of an enum of source of byte: GI1208 of the use, next
        // to GI1105 of the enum)
        [Test]
        public void TestEnumTypeOfSignal()
        {
            var diagnostics = TestGTypeClassGenerator
                .RunWithRules(
                    """
                    using System;
                    using GISharp.Runtime;

                    [GType("TestEnumTypeOfSignalByte")]
                    public enum ByteE : byte { A }

                    [GType("TestEnumTypeOfSignalCls")]
                    sealed partial class Cls : GISharp.Lib.GObject.Object
                    {
                        [GSignal] public event Action<ByteE>? B;
                    }
                    """
                )
                .Diagnostics.Where(x => x.Severity >= DiagnosticSeverity.Warning)
                .Select(x => x.Id);
            Assert.That(diagnostics, Is.EquivalentTo(new[] { "GI1105", "GI1208" }));
        }

        // (of an enum of another assembly, GI1202, where no GI1105 is)
        [Test]
        public void TestEnumTypeOfPropertyOfLibrary()
        {
            var lib = TestGTypeClassGenerator.Library(
                """
                using GISharp.Runtime;

                namespace Lib
                {
                    [GType("TestEnumTypeOfPropertyLibByte")]
                    public enum ByteE : byte { A }
                }
                """
            );
            var diagnostics = TestGTypeClassGenerator
                .RunWithRules(
                    """
                    using GISharp.Runtime;

                    [GType("TestEnumTypeOfPropertyLibCls")]
                    sealed partial class Cls : GISharp.Lib.GObject.Object
                    {
                        [GProperty] public partial Lib.ByteE B { get; set; }
                    }
                    """,
                    [lib]
                )
                .Diagnostics.Select(x => x.Id);
            Assert.That(diagnostics, Has.Exactly(1).EqualTo("GI1202"));
        }

        // (of a property of such an enum, GI1202 of the use too, next to
        // GI1105 of the enum: GI1105 isn't reported everywhere (another
        // assembly, generated code), and GI1202 of the use is, always)
        [Test]
        public void TestEnumTypeOfProperty()
        {
            var diagnostics = Run(
                Usings
                    + """
                    [GType("TestEnumTypeOfPropertyByte")]
                    public enum Byte : byte { A }

                    public enum Plain : byte { A }

                    [GType("TestEnumTypeOfPropertyCls")]
                    sealed partial class Cls : GISharp.Lib.GObject.Object
                    {
                        [GProperty] public partial Byte B { get; set; }

                        [GProperty] public partial Byte? N { get; set; }

                        [GProperty] public partial Plain P { get; set; }
                    }
                    """
            );
            Assert.That(
                diagnostics
                    .Where(x =>
                        x.StartsWith("GI1105", StringComparison.Ordinal)
                        || x.StartsWith("GI1202", StringComparison.Ordinal)
                    )
                    .Select(x => x[..6] + " " + x.Split('\'')[1]),
                Is.EquivalentTo(
                    new[] { "GI1105 Byte", "GI1202 Byte", "GI1202 Byte?", "GI1202 Plain" }
                ),
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestImplementationInterface()
        {
            var diagnostics = Run(
                Usings
                    + """
                    [GInterfaceImplementation(typeof(IFooImplementation))]
                    interface IFoo { }

                    interface IFooImplementation : IFoo { }

                    [GType]
                    partial class A : GISharp.Lib.GObject.Object, IFoo
                    {
                    }

                    [GType]
                    partial class B : GISharp.Lib.GObject.Object, IFooImplementation
                    {
                    }

                    // (implemented by the parent)
                    [GType]
                    sealed partial class C : B, IFoo
                    {
                    }
                    """
            );
            Assert.That(
                diagnostics.Where(x => x.StartsWith("GI1106", StringComparison.Ordinal)),
                Is.EqualTo(
                    new[]
                    {
                        "GI1106: 'A' implements 'IFoo' but not 'IFooImplementation', which has the properties and virtual methods that GLib needs",
                    }
                )
            );
        }

        // GI1106 of a class registered in C# by how it implements the GType
        // interface IFoo, whose implementation interface IFooImplementation
        // has GLib's virtual methods: B is a proxy (bound) class with
        // virtual M(), P (with a setter, which IFoo hasn't) and E (IFoo's
        // has a default implementation) of IFoo, B2 one with M() and P not
        // virtual, B3 one with abstract M(), B5 a proxy subclass of B that
        // overrides M(), and R a class registered in C# that
        // implements IFooImplementation, with virtual M() (the proxies with
        // a constructor with PropertyValues, as bound classes have, which
        // the generated ones of A call). The runtime
        // (TypeExtensions.IsInherited()) leaves out an interface that the
        // parent implements, unless Type.GetInterfaceMap() of the class has
        // a member of its own: then it adds it again, and throws without
        // the implementation interface. The map's member of a parent's
        // virtual implementation that the class overrides is the override.
        //
        // | class                                       | GI1106 | why |
        // |---------------------------------------------|--------|-----|
        // | A : Object, IFoo                            | A      | implements IFoo itself |
        // | A : Object, IFooImplementation              | none   | implements the implementation interface |
        // | A : Object, IBar (IBar : IFoo)              | A      | implements IFoo itself, by IBar |
        // | A : R, IFoo, without members                | none   | R implements IFooImplementation |
        // | A : R, overrides M()                        | none   | A implements IFooImplementation, inherited (the runtime adds IFoo again, of A's M()) |
        // | A : B                                       | none   | inherited: GLib copies B's implementation |
        // | A : B, overrides M()                        | A      | the map's M() is A's override: implements IFoo itself |
        // | A : B, overrides P                          | A      | the same, of P's getter |
        // | A : B, overrides P's setter only            | none   | the map's getter is B's (IFoo's P has no setter) |
        // | A : B, overrides E                          | A      | the same, of E's accessors |
        // | A<T> : B, overrides M()                     | A      | the same, of a generic class |
        // | A : B, abstract override of M()             | A      | the same |
        // | A : B, sealed override of M()               | A      | the same |
        // | A : B3, overrides abstract M()              | A      | the same |
        // | A : B, overrides a virtual method not of IFoo | none | not a member of IFoo |
        // | A : B, new virtual M()                      | none   | hides B's M() without implementing IFoo: the map's is B's |
        // | Mid : B, overrides M(); A : Mid             | Mid    | Mid's override (A inherits Mid's) |
        // | A : B5                                      | none   | the map's M() is B5's |
        // | A : B5, overrides M()                       | A      | the map's M() is A's |
        // | A : B2, IFoo, new M()                       | A      | implements IFoo again, by its own M() |
        // | A : B2, IFoo, without members               | none   | the map's members are B2's |
        // | A : B, IFoo, explicit IFoo.M()              | A      | implements IFoo again, by its own M() |
        // | A : B, overrides M(), not registered        | none   | not registered: GLib doesn't add the interface |
        static readonly object?[][] implementationInterfaceByClass =
        [
            [
                "Own",
                "[GType] sealed partial class A : Object, IFoo { public void M() { } public int P => 0; }",
                new string[] { "A" },
            ],
            [
                "Implementation",
                "[GType] sealed partial class A : Object, IFooImplementation { public void M() { } public int P => 0; }",
                Array.Empty<string>(),
            ],
            [
                "Derived",
                "[GType] sealed partial class A : Object, IBar { public void M() { } public int P => 0; }",
                new string[] { "A" },
            ],
            ["Registered", "[GType] sealed partial class A : R, IFoo { }", Array.Empty<string>()],
            [
                "RegisteredOverride",
                "[GType] sealed partial class A : R { public override void M() { } }",
                Array.Empty<string>(),
            ],
            ["Inherited", "[GType] sealed partial class A : B { }", Array.Empty<string>()],
            [
                "Override",
                "[GType] sealed partial class A : B { public override void M() { } }",
                new string[] { "A" },
            ],
            [
                "OverrideProperty",
                "[GType] sealed partial class A : B { public override int P => 1; }",
                new string[] { "A" },
            ],
            [
                "SealedOverride",
                "[GType] partial class A : B { public sealed override void M() { } }",
                new string[] { "A" },
            ],
            [
                "OverrideSetter",
                "[GType] sealed partial class A : B { public override int P { set { } } }",
                Array.Empty<string>(),
            ],
            [
                "OverrideEvent",
                "[GType] sealed partial class A : B { public override event EventHandler? E { add { } remove { } } }",
                new string[] { "A" },
            ],
            [
                "Generic",
                "[GType] sealed partial class A<T> : B { public A(IntPtr handle, Transfer ownership) : base(handle, ownership) { } public override void M() { } }",
                new string[] { "A" },
            ],
            [
                "AbstractOverride",
                "[GType] abstract partial class A : B { public abstract override void M(); }",
                new string[] { "A" },
            ],
            [
                "OverrideAbstract",
                "[GType] sealed partial class A : B3 { public override void M() { } }",
                new string[] { "A" },
            ],
            [
                "OverrideOther",
                "[GType] sealed partial class A : B { public override void Other() { } }",
                Array.Empty<string>(),
            ],
            [
                "NewVirtual",
                "[GType] partial class A : B { public new virtual void M() { } }",
                Array.Empty<string>(),
            ],
            [
                "OverrideInParent",
                "[GType] partial class Mid : B { public override void M() { } } [GType] sealed partial class A : Mid { }",
                new string[] { "Mid" },
            ],
            [
                "InheritedProxyOverride",
                "[GType] sealed partial class A : B5 { }",
                Array.Empty<string>(),
            ],
            [
                "ProxyOverride",
                "[GType] sealed partial class A : B5 { public override void M() { } }",
                new string[] { "A" },
            ],
            [
                "Reimplemented",
                "[GType] sealed partial class A : B2, IFoo { public new void M() { } }",
                new string[] { "A" },
            ],
            ["Relisted", "[GType] sealed partial class A : B2, IFoo { }", Array.Empty<string>()],
            [
                "Explicit",
                "[GType] sealed partial class A : B, IFoo { void IFoo.M() { } }",
                new string[] { "A" },
            ],
            [
                "NotRegistered",
                "class A : B { public A(IntPtr handle, Transfer ownership) : base(handle, ownership) { } public override void M() { } }",
                Array.Empty<string>(),
            ],
        ];

        [TestCaseSource(nameof(implementationInterfaceByClass))]
        public void TestImplementationInterfaceByClass(string row, string source, string[] expected)
        {
            var diagnostics = Run(
                Usings
                    + $$"""
                    using Object = GISharp.Lib.GObject.Object;

                    [GInterfaceImplementation(typeof(IFooImplementation))]
                    interface IFoo
                    {
                        void M();

                        int P { get; }

                        event EventHandler? E
                        {
                            add { }
                            remove { }
                        }
                    }

                    interface IFooImplementation : IFoo { }

                    interface IBar : IFoo { }

                    [GType("TestProxyB", IsProxyForUnmanagedType = true)]
                    class B : Object, IFoo
                    {
                        public B(IntPtr handle, Transfer ownership) : base(handle, ownership) { }

                        protected B(PropertyValues values) : base(values) { }

                        public virtual void M() { }

                        public virtual int P
                        {
                            get => 0;
                            set { }
                        }

                        public virtual event EventHandler? E
                        {
                            add { }
                            remove { }
                        }

                        public virtual void Other() { }
                    }

                    [GType("TestProxyB5", IsProxyForUnmanagedType = true)]
                    class B5 : B
                    {
                        public B5(IntPtr handle, Transfer ownership) : base(handle, ownership) { }

                        protected B5(PropertyValues values) : base(values) { }

                        public override void M() { }
                    }

                    [GType("TestProxyB2", IsProxyForUnmanagedType = true)]
                    class B2 : Object, IFoo
                    {
                        public B2(IntPtr handle, Transfer ownership) : base(handle, ownership) { }

                        protected B2(PropertyValues values) : base(values) { }

                        public void M() { }

                        public int P => 0;
                    }

                    [GType("TestProxyB3", IsProxyForUnmanagedType = true)]
                    abstract class B3 : Object, IFoo
                    {
                        protected B3(IntPtr handle, Transfer ownership) : base(handle, ownership) { }

                        protected B3(PropertyValues values) : base(values) { }

                        public abstract void M();

                        public int P => 0;
                    }

                    [GType]
                    partial class R : Object, IFooImplementation
                    {
                        public virtual void M() { }

                        public int P => 0;
                    }

                    {{source}}
                    """
            );
            // (of source that compiles)
            Assert.That(
                diagnostics.Where(x => x.StartsWith("CS", StringComparison.Ordinal)),
                Is.Empty,
                row
            );
            Assert.That(
                Of(diagnostics, "GI1106"),
                Is.EquivalentTo(expected.Select(x => x + ": GI1106")),
                row + "\n" + string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestChainUp()
        {
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    partial class A : GISharp.Lib.GObject.Object
                    {
                        protected override void DoConstructed() { }

                        protected override void DoDispose() => base.DoDispose();
                    }

                    [GType]
                    sealed partial class B : A
                    {
                        protected override void DoConstructed()
                        {
                            if (true)
                            {
                                base.DoConstructed();
                            }
                        }

                        protected override void DoDispose() { DoConstructed(); }
                    }

                    // (a proxy: GLib doesn't call its overrides)
                    class C : GISharp.Lib.GObject.Object
                    {
                        public C(IntPtr handle, Transfer ownership) : base(handle, ownership) { }

                        protected override void DoDispose() { }
                    }
                    """
            );
            Assert.That(
                diagnostics.Where(x => x.StartsWith("GI1107", StringComparison.Ordinal)),
                Is.EquivalentTo(
                    new[]
                    {
                        "GI1107: 'DoConstructed' must call base.DoConstructed(): GLib needs the parent's implementation",
                        "GI1107: 'DoDispose' must call base.DoDispose(): GLib needs the parent's implementation",
                    }
                )
            );
        }

        // GI1107 of an override of DoConstructed(), DoDispose() or
        // DoFinalize() (the virtual methods of Object whose overrides must
        // chain up; and Application's DoStartup() and DoShutdown(), and
        // Widget's documented ones, below), by how it calls the parent's, in a class registered in
        // C# (with [GType], or inheriting one registered in C#) but where
        // the row says. A call anywhere in the override's body counts,
        // whether it runs or not. "Can't call" names the class whose
        // abstract override drops the parent's implementation.
        //
        // | override                                            | GI1107                    | why |
        // |-----------------------------------------------------|---------------------------|-----|
        // | DoDispose() { }                                     | should call               | GLib's dispose of the parent isn't called |
        // | DoConstructed() { }                                 | should call               | the same |
        // | DoFinalize() { }                                    | should call               | the same |
        // | DoDispose() { base.DoDispose(); }                   | none                      | chains up |
        // | DoDispose() => base.DoDispose();                    | none                      | the same |
        // | DoDispose() { if (C) base.DoDispose(); }            | none                      | a call in the body |
        // | DoDispose() { Action a = () => base.DoDispose(); }  | none                      | the same (whether it runs isn't followed) |
        // | DoDispose() { this.DoDispose(); }                   | should call               | a virtual call, not the parent's |
        // | DoDispose() { DoConstructed(); }                    | should call               | another method |
        // | sealed override DoDispose() { }                     | should call               | the same as an override |
        // | L : M, M chains up, L doesn't                       | should call (L)           | L's override is the one GLib calls |
        // | L : M, M abstract override DoDispose(); L { }       | can't call (L), of M      | base.DoDispose() is abstract (CS0205): M drops the parent's |
        // | L : K : M, K and M abstract overrides; L { }        | can't call (L), of M      | the same: M drops it, K overrides M's abstract one |
        // | L : K : M : N, N chains up, M and K abstract        | can't call (L), of M      | the same, of N's |
        // | L : K : M, M abstract, K { }, L { }                 | can't (K), should (L)     | K's base is abstract; L's base is K's |
        // | L : M<int>, M<T> abstract override, no [GType]      | can't call (L), of M<int> | the same, of a generic parent (registered by none: a proxy-like parent with a handle constructor, which L's own calls, as none is generated, GI1005) |
        // | M abstract override DoDispose(), alone              | none                      | no body: its overrides are checked |
        // | L : M, M new virtual DoDispose(); L overrides       | none                      | not Object's DoDispose() |
        // | DoDispatchPropertiesChanged() { }                   | none                      | not one of the three |
        // | not registered (a proxy class)                      | none                      | GLib doesn't call its overrides |
        // | class without [GType] of a registered parent        | should call               | registered in C#, by its parent's [GType] |
        // | [GType] class of a proxy parent (SimpleActionGroup) | should call               | the parent's is GLib's own |
        // | Gio.Application DoStartup() { }, DoShutdown() { }   | should call               | GLib checks it: critical "failed to chain up" |
        // | Gtk.Application DoStartup() { }                     | should call               | the same (and GTK isn't initialized) |
        // | Gio.Application DoStartup() { base.DoStartup(); }   | none                      | chains up |
        // | Gio.Application DoActivate() { }                    | none                      | not documented to chain up (replacing it is its use) |
        // | Gtk.Application DoAddPlatformData(), DoBeforeEmit(), DoAfterEmit() { } | should call | "Must chain up" (GApplicationClass) |
        // | Widget DoRoot(), DoUnroot(), DoSetFocusChild(), DoSystemSettingChanged() { } | should call, GTK | "Must chain up" (gtkwidget.h); css_changed too, but GISharp doesn't bind it |
        // | Widget DoRealize() { }                              | none                      | not documented to chain up |
        static readonly object[][] chainUpByOverride =
        [
            [
                "NoCall",
                "[GType] partial class A : Object { protected override void DoDispose() { } }",
                new[] { "A.DoDispose: should" },
            ],
            [
                "Constructed",
                "[GType] partial class A : Object { protected override void DoConstructed() { } }",
                new[] { "A.DoConstructed: should" },
            ],
            [
                "Finalize",
                "[GType] partial class A : Object { protected override void DoFinalize() { } }",
                new[] { "A.DoFinalize: should" },
            ],
            [
                "Call",
                "[GType] partial class A : Object { protected override void DoDispose() { base.DoDispose(); } }",
                Array.Empty<string>(),
            ],
            [
                "ExpressionBody",
                "[GType] partial class A : Object { protected override void DoDispose() => base.DoDispose(); }",
                Array.Empty<string>(),
            ],
            [
                "CallInBranch",
                "[GType] partial class A : Object { bool C => GetHashCode() > 0; protected override void DoDispose() { if (C) { base.DoDispose(); } } }",
                Array.Empty<string>(),
            ],
            [
                "CallInLambda",
                "[GType] partial class A : Object { protected override void DoDispose() { Action a = () => base.DoDispose(); } }",
                Array.Empty<string>(),
            ],
            [
                "VirtualCall",
                "[GType] partial class A : Object { protected override void DoDispose() { this.DoDispose(); } }",
                new[] { "A.DoDispose: should" },
            ],
            [
                "OtherCall",
                "[GType] partial class A : Object { protected override void DoDispose() { DoConstructed(); } }",
                new[] { "A.DoDispose: should" },
            ],
            [
                "Sealed",
                "[GType] partial class A : Object { protected sealed override void DoDispose() { } }",
                new[] { "A.DoDispose: should" },
            ],
            [
                "ParentChains",
                "[GType] partial class M : Object { protected override void DoDispose() { base.DoDispose(); } } [GType] sealed partial class L : M { protected override void DoDispose() { } }",
                new[] { "L.DoDispose: should" },
            ],
            [
                "ReAbstracted",
                "[GType] abstract partial class M : Object { protected abstract override void DoDispose(); } [GType] sealed partial class L : M { protected override void DoDispose() { } }",
                new[] { "L.DoDispose: can't, M" },
            ],
            [
                "ReAbstractedTwice",
                "[GType] abstract partial class M : Object { protected abstract override void DoDispose(); } [GType] abstract partial class K : M { protected abstract override void DoDispose(); } [GType] sealed partial class L : K { protected override void DoDispose() { } }",
                new[] { "L.DoDispose: can't, M" },
            ],
            [
                "ReAbstractedTwiceAfterChain",
                "[GType] partial class N : Object { protected override void DoDispose() { base.DoDispose(); } } [GType] abstract partial class M : N { protected abstract override void DoDispose(); } [GType] abstract partial class K : M { protected abstract override void DoDispose(); } [GType] sealed partial class L : K { protected override void DoDispose() { } }",
                new[] { "L.DoDispose: can't, M" },
            ],
            [
                "ReAbstractedThenConcrete",
                "[GType] abstract partial class M : Object { protected abstract override void DoDispose(); } [GType] partial class K : M { protected override void DoDispose() { } } [GType] sealed partial class L : K { protected override void DoDispose() { } }",
                new[] { "K.DoDispose: can't, M", "L.DoDispose: should" },
            ],
            [
                "ReAbstractedGeneric",
                "abstract class M<T> : Object { protected M(IntPtr handle, Transfer ownership) : base(handle, ownership) { } protected abstract override void DoDispose(); } [GType] sealed partial class L : M<int> { public L(IntPtr handle, Transfer ownership) : base(handle, ownership) { } protected override void DoDispose() { } }",
                new[] { "L.DoDispose: can't, M<int>" },
            ],
            [
                "ReAbstractedAlone",
                "[GType] abstract partial class M : Object { protected abstract override void DoDispose(); }",
                Array.Empty<string>(),
            ],
            [
                "NewVirtual",
                "[GType] partial class M : Object { protected new virtual void DoDispose() { } } [GType] sealed partial class L : M { protected override void DoDispose() { } }",
                Array.Empty<string>(),
            ],
            [
                "DispatchPropertiesChanged",
                "[GType] partial class A : Object { protected override void DoDispatchPropertiesChanged(uint nPspecs, ParamSpec pspecs) { } }",
                Array.Empty<string>(),
            ],
            [
                "NotRegistered",
                "class A : Object { public A(IntPtr handle, Transfer ownership) : base(handle, ownership) { } protected override void DoDispose() { } }",
                Array.Empty<string>(),
            ],
            [
                "InheritsRegistered",
                "[GType] partial class N : Object { } class A : N { public A(IntPtr handle, Transfer ownership) : base(handle, ownership) { } protected override void DoDispose() { } }",
                // (A gets GI1101 instead: the runtime registers a class by
                // its own [GType] only)
                Array.Empty<string>(),
            ],
            [
                "ProxyParent",
                "[GType] sealed partial class A : GISharp.Lib.Gio.SimpleActionGroup { protected override void DoDispose() { } }",
                new[] { "A.DoDispose: should" },
            ],
            [
                "Startup",
                "[GType] sealed partial class A : GISharp.Lib.Gio.Application { protected override void DoStartup() { } }",
                new[] { "A.DoStartup: should" },
            ],
            [
                "Shutdown",
                "[GType] sealed partial class A : GISharp.Lib.Gio.Application { protected override void DoShutdown() { } }",
                new[] { "A.DoShutdown: should" },
            ],
            [
                "GtkStartup",
                "[GType] sealed partial class A : GISharp.Lib.Gtk.Application { protected override void DoStartup() { } }",
                new[] { "A.DoStartup: should" },
            ],
            [
                "StartupChains",
                "[GType] sealed partial class A : GISharp.Lib.Gio.Application { protected override void DoStartup() { base.DoStartup(); } }",
                Array.Empty<string>(),
            ],
            [
                "PlatformData",
                "[GType] sealed partial class A : GISharp.Lib.Gtk.Application { protected override void DoAddPlatformData(GISharp.Lib.GLib.VariantBuilder builder) { } protected override void DoBeforeEmit(GISharp.Lib.GLib.Variant platformData) { } protected override void DoAfterEmit(GISharp.Lib.GLib.Variant platformData) { } }",
                new[]
                {
                    "A.DoAddPlatformData: should",
                    "A.DoBeforeEmit: should",
                    "A.DoAfterEmit: should",
                },
            ],
            [
                "Activate",
                "[GType] sealed partial class A : GISharp.Lib.Gio.Application { protected override void DoActivate() { } }",
                Array.Empty<string>(),
            ],
            [
                "WidgetMustChainUp",
                "[GType] partial class A : GISharp.Lib.Gtk.Widget { protected override void DoRoot() { } protected override void DoUnroot() { } protected override void DoSetFocusChild(GISharp.Lib.Gtk.Widget? child) { } protected override void DoSystemSettingChanged(GISharp.Lib.Gtk.SystemSetting settings) { } }",
                new[]
                {
                    "A.DoRoot: should, GTK",
                    "A.DoUnroot: should, GTK",
                    "A.DoSetFocusChild: should, GTK",
                    "A.DoSystemSettingChanged: should, GTK",
                },
            ],
            [
                "Realize",
                "[GType] partial class A : GISharp.Lib.Gtk.Widget { protected override void DoRealize() { } }",
                Array.Empty<string>(),
            ],
        ];

        [TestCaseSource(nameof(chainUpByOverride))]
        public void TestChainUpByOverride(string row, string source, string[] expected)
        {
            var diagnostics = TestGTypeClassGenerator
                .RunWithRules(
                    Usings
                        + $$"""
                        using Object = GISharp.Lib.GObject.Object;

                        {{source}}
                        """
                )
                .Diagnostics;
            // (of source that compiles)
            Assert.That(
                diagnostics.Where(x => x.Id.StartsWith("CS", StringComparison.Ordinal)),
                Is.Empty,
                row
            );
            // (by the class of the override, and by the message: "should
            // call", or "can't call" of the class that it names, whose whole
            // message is checked)
            var actual = diagnostics
                .Where(x => x.Id == "GI1107")
                .Select(x =>
                {
                    var message = x.GetMessage(CultureInfo.InvariantCulture);
                    var method = x
                        .Location.SourceTree!.GetRoot()
                        .FindToken(x.Location.SourceSpan.Start)
                        .Parent!.AncestorsAndSelf()
                        .OfType<Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax>()
                        .First();
                    var name = method.Identifier.Text;
                    var type = method
                        .Ancestors()
                        .OfType<Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax>()
                        .First()
                        .Identifier.Text;
                    if (
                        message
                        == $"'{name}' must call base.{name}(): GLib needs the parent's implementation"
                    )
                    {
                        return $"{type}.{name}: should";
                    }
                    if (
                        message
                        == $"'{name}' must call base.{name}(): GTK needs the parent's implementation"
                    )
                    {
                        return $"{type}.{name}: should, GTK";
                    }
                    var abstracting = message.Split('\'')[3];
                    Assert.That(
                        message,
                        Is.EqualTo(
                            $"'{name}' cannot call base.{name}(), which '{abstracting}' makes abstract: GLib needs the implementation of {name}() that '{abstracting}' overrides; override {name}() in '{abstracting}', not abstract, calling base.{name}()"
                        ),
                        row
                    );
                    return $"{type}.{name}: can't, {abstracting}";
                })
                .ToArray();
            Assert.That(actual, Is.EquivalentTo(expected), row);
        }

        // GI1111 of an override of Object's DoSetProperty() or
        // DoGetProperty() in a class that a generated class init registers:
        // it replaces the class's set_property or get_property (the
        // runtime's), by which GLib sets and gets the properties that the
        // class installs or overrides, whatever they are (of none, GLib never
        // calls it), so no other diagnostic's fix changes it.
        //
        // | class                                                    | GI1111 | why |
        // |----------------------------------------------------------|--------|-----|
        // | [GProperty] P, overrides DoSetProperty / DoGetProperty   | A      | P can't be set / got |
        // | [GProperty] P, DoSetProperty calls base                  | A      | the base is GObject's, which knows no P |
        // | no [GProperty], or only rejected or static ones          | A      | any override (independent of GI1201, GI1202, GI1205, GI1212) |
        // | only a get-only P, overrides DoSetProperty (and the reverse) | A  | the same |
        // | M has [GProperty] P; L : M overrides DoSetProperty only  | L      | the same |
        // | overrides, of an override or of an interface's property  | the class | the same |
        // | generic class (GI1005), not partial (GI1001), C# 8 (GI1007) | none | no class init: nothing is replaced |
        // | a proxy class (not registered)                           | none   | GLib calls its class's own |
        // | M new virtual DoSetProperty; L overrides it              | none   | not Object's |
        static readonly object[][] propertyDispatchCases =
        [
            [
                "Set",
                "[GType] sealed partial class A : Object { [GProperty] public int P { get; set; } protected override void DoSetProperty(uint propertyId, in Value value, ParamSpec pspec) { } }",
                "A.DoSetProperty",
            ],
            [
                "Get",
                "[GType] sealed partial class A : Object { [GProperty] public int P { get; set; } protected override void DoGetProperty(uint propertyId, ref Value value, ParamSpec pspec) { } }",
                "A.DoGetProperty",
            ],
            [
                "BaseCall",
                "[GType] sealed partial class A : Object { [GProperty] public int P { get; set; } protected override void DoSetProperty(uint propertyId, in Value value, ParamSpec pspec) => base.DoSetProperty(propertyId, value, pspec); }",
                "A.DoSetProperty",
            ],
            [
                "NoProperty",
                "[GType] sealed partial class A : Object { protected override void DoSetProperty(uint propertyId, in Value value, ParamSpec pspec) { } }",
                "A.DoSetProperty",
            ],
            [
                "RejectedProperty",
                "[GType] sealed partial class A : Object { [GProperty] public int? P { get; set; } protected override void DoSetProperty(uint propertyId, in Value value, ParamSpec pspec) { } }",
                "A.DoSetProperty",
            ],
            [
                "StaticProperty",
                "[GType] sealed partial class A : Object { [GProperty] public static int P { get; set; } protected override void DoSetProperty(uint propertyId, in Value value, ParamSpec pspec) { } }",
                "A.DoSetProperty",
            ],
            [
                "GetOnly",
                "[GType] sealed partial class A : Object { [GProperty] public int P => 7; protected override void DoSetProperty(uint propertyId, in Value value, ParamSpec pspec) { } }",
                "A.DoSetProperty",
            ],
            [
                "GetOnlyGet",
                "[GType] sealed partial class A : Object { [GProperty] public int P => 7; protected override void DoGetProperty(uint propertyId, ref Value value, ParamSpec pspec) { } }",
                "A.DoGetProperty",
            ],
            [
                "SetOnly",
                "[GType] sealed partial class A : Object { int p; [GProperty] public int P { set => p = value; } protected override void DoGetProperty(uint propertyId, ref Value value, ParamSpec pspec) { } }",
                "A.DoGetProperty",
            ],
            [
                "Generic",
                "[GType] sealed partial class A<T> : Object { [GProperty] public int P { get; set; } protected override void DoSetProperty(uint propertyId, in Value value, ParamSpec pspec) { } }",
                "",
            ],
            [
                "NotPartial",
                "[GType] sealed class A : Object { [GProperty] public int P { get; set; } protected override void DoSetProperty(uint propertyId, in Value value, ParamSpec pspec) { } }",
                "",
            ],
            [
                "RootWritable",
                "[GType] partial class AAA : Object { [GProperty] public virtual int P { get; set; } } [GType] partial class BBB : AAA { public override int P { get => base.P; } } [GType] sealed partial class C : BBB { public override int P { get => 1; } protected override void DoSetProperty(uint propertyId, in Value value, ParamSpec pspec) { } }",
                "C.DoSetProperty",
            ],
            [
                "OverrideNotGProperty",
                "[GType] partial class M : Object { public virtual int P { get; set; } } [GType] sealed partial class L : M { [GProperty] public override int P { get; set; } protected override void DoSetProperty(uint propertyId, in Value value, ParamSpec pspec) { } }",
                "L.DoSetProperty",
            ],
            [
                "BelowRejectedOverride",
                "[GType] partial class M : Object { public virtual int P { get; set; } } [GType] partial class L : M { [GProperty] public override int P { get; set; } } [GType] sealed partial class K : L { public override int P { get; set; } protected override void DoSetProperty(uint propertyId, in Value value, ParamSpec pspec) { } }",
                "K.DoSetProperty",
            ],
            [
                "DuplicateName",
                "[GType] sealed partial class A : Object { [GProperty(\"p\")] public int X => 1; [GProperty(\"p\")] public int Y { set { } } protected override void DoSetProperty(uint propertyId, in Value value, ParamSpec pspec) { } }",
                "A.DoSetProperty",
            ],
            [
                "ParentProperty",
                "[GType] partial class M : Object { [GProperty] public int P { get; set; } } [GType] sealed partial class L : M { protected override void DoSetProperty(uint propertyId, in Value value, ParamSpec pspec) { } }",
                "L.DoSetProperty",
            ],
            [
                "OverriddenProperty",
                "[GType] partial class M : Object { [GProperty] public virtual int P { get; set; } } [GType] sealed partial class L : M { public override int P { get; set; } protected override void DoSetProperty(uint propertyId, in Value value, ParamSpec pspec) { } }",
                "L.DoSetProperty",
            ],
            [
                "InterfaceProperty",
                "[GType] interface IA : GISharp.Lib.GObject.GInterface<Object> { [GProperty] int P { get; } } [GType] sealed partial class A : Object, IA { public int P => 0; protected override void DoGetProperty(uint propertyId, ref Value value, ParamSpec pspec) { } }",
                "A.DoGetProperty",
            ],
            [
                "Proxy",
                "class A : Object { public A(IntPtr handle, Transfer ownership) : base(handle, ownership) { } protected override void DoSetProperty(uint propertyId, in Value value, ParamSpec pspec) { } }",
                "",
            ],
            [
                "NewVirtual",
                "[GType] partial class M : Object { [GProperty] public int P { get; set; } protected new virtual void DoSetProperty(uint propertyId, in Value value, ParamSpec pspec) { } } [GType] sealed partial class L : M { protected override void DoSetProperty(uint propertyId, in Value value, ParamSpec pspec) { } }",
                "",
            ],
        ];

        [TestCaseSource(nameof(propertyDispatchCases))]
        public void TestPropertyDispatchOverride(string row, string source, string expected)
        {
            var diagnostics = TestGTypeClassGenerator
                .RunWithRules(
                    Usings
                        + $$"""
                        using Object = GISharp.Lib.GObject.Object;

                        {{source}}
                        """
                )
                .Diagnostics;
            Assert.That(
                diagnostics.Where(x => x.Id.StartsWith("CS", StringComparison.Ordinal)),
                Is.Empty,
                row
            );
            var actual = diagnostics.Where(x => x.Id == "GI1111").ToArray();
            if (expected == "")
            {
                Assert.That(actual, Is.Empty, row);
                return;
            }
            var (type, method) = (expected.Split('.')[0], expected.Split('.')[1]);
            var set = method == "DoSetProperty";
            Assert.That(
                actual.Select(x => x.GetMessage(CultureInfo.InvariantCulture)),
                Is.EqualTo(
                    new[]
                    {
                        $"'{type}.{method}' overrides Object.{method}(), which replaces the runtime's {(set ? "set_property" : "get_property")} of the class, which GLib calls only for the [GProperty] properties that '{type}' installs or overrides, and which calls their {(set ? "setters" : "getters")}: remove the override, and put any code of it that they need in their {(set ? "setters" : "getters")}",
                    }
                ),
                row + "\n" + string.Join("\n", diagnostics)
            );
        }

        // GI1216 of a field-like or abstract override of an event whose signal a parent
        // defined in C# installs (of its own [GSignal], not of a parent's
        // signal's name, installed: not GI1206 nor GI1208): the signal's
        // class closure raises the parent's event, of its field, so handlers
        // added to the override (of a field of its own) don't run. Also with
        // no CS0067 of the override (the generated code uses it).
        //
        // | events                                                         | GI1216 | why |
        // |----------------------------------------------------------------|--------|-----|
        // | M [GSignal] virtual V; L override V                            | L.V, of M | M's closure raises M's V |
        // | the same, L's override sealed                                  | L.V, of M | the same |
        // | the same, L's override with [GSignal("y")] of its own          | L.V, of M | M's signal still doesn't reach it ("y" does) |
        // | the same, L's override with add/remove that call base.V        | none   | its handlers are M's |
        // | M virtual V (no [GSignal]); L [GSignal] override V; L sealed   | none   | L installs it: L's closure raises L's V |
        // | the same, L not sealed; K : L override V                       | K.V, of L | L's closure raises L's V |
        // | M [GSignal("v")]; L [GSignal("v")] override, accessors to base; K override | K.V, of M | M installs "v" (L's repeats it), K's field isn't M's |
        // | M [GSignal("v")]; L [GSignal("v")] field-like override; K override | L.V, of M | K's base is L's field: not K's until L's is fixed |
        // | M [GSignal] V; K override V, raised by K (V?.Invoke())        | K.V, of M | the same message: renaming it builds (TestRenamedReplacedEvent) |
        // | the same, Func<int>                                            | K.V, of M | the same |
        // | the same, Action<int>, raised in a static member of k.V        | K.V, of M | the same |
        // | the same, only nameof(V), a parameter V, a nested type's V    | K.V, of M | the same |
        // | M [GSignal("h")] H; L new virtual H (field-like) in another assembly; K override H | none | the same as L's field (TestReplacedSignalPastLibraryEvent) |
        // | M [GSignal("h")] H; L new virtual H (field-like); K override H | none   | the same as L's field (GI1218 of L) |
        // | M [GSignal] virtual V alone                                    | none   | nothing overrides it |
        // | M [GSignal] virtual V, M a proxy (not registered)              | none   | no signal installed of it |
        // | M [GSignal] abstract V (GI1206); L override V                  | none   | not installed (GI1206's) |
        // | M [GSignal] virtual V of StringBuilder (GI1208); L override V  | none   | not installed (GI1208's) |
        // | M [GSignal] virtual V; L abstract override V; K override V     | L.V, of M | no subclass of L can call base.V: not K's |
        // | the same, L's abstract override with [GSignal("y")] (GI1206)   | none   | the same (L's is GI1206's) |
        // | M [GSignal("h")] H; L abstract new H; K override H             | none   | the same (L's is GI1218's) |
        // | M [GSignal] V; L new virtual V, accessors to base; K override  | K.V, of M | K's field isn't M's |
        // | M [GSignal] virtual V; L override V with accessors of its own field | none | deliberately: the user raises it |
        // | the same, M in another assembly                                | L.V, of M | (TestOverrideOfSignalOfLibrary) |
        static readonly object[][] overrideOfSignalCases =
        [
            [
                "Override",
                "[GType] partial class M : Object { [GSignal] public virtual event Action? V; } [GType] sealed partial class L : M { public override event Action? V; }",
                new[] { "L.V, M.V, V" },
            ],
            [
                "Sealed",
                "[GType] partial class M : Object { [GSignal] public virtual event Action? V; } [GType] sealed partial class L : M { public sealed override event Action? V; }",
                new[] { "L.V, M.V, V" },
            ],
            [
                "OwnSignal",
                "[GType] partial class M : Object { [GSignal] public virtual event Action? V; } [GType] sealed partial class L : M { [GSignal(\"y\")] public override event Action? V; }",
                new[] { "L.V, M.V, V" },
            ],
            [
                "Forwarding",
                "[GType] partial class M : Object { [GSignal] public virtual event Action? V; } [GType] sealed partial class L : M { public override event Action? V { add => base.V += value; remove => base.V -= value; } }",
                Array.Empty<string>(),
            ],
            [
                "SignalOfOverride",
                "[GType] partial class M : Object { public virtual event Action? V; void Raise() => V?.Invoke(); } [GType] sealed partial class L : M { [GSignal] public override event Action? V; }",
                Array.Empty<string>(),
            ],
            [
                "OverrideOfSignalOfOverride",
                "[GType] partial class M : Object { public virtual event Action? V; void Raise() => V?.Invoke(); } [GType] partial class L : M { [GSignal] public override event Action? V; } [GType] sealed partial class K : L { public override event Action? V; }",
                new[] { "K.V, L.V, V" },
            ],
            [
                "ThroughForwarding",
                "[GType] partial class M : Object { [GSignal(\"v\")] public virtual event Action? V; } [GType] partial class L : M { [GSignal(\"v\")] public override event Action? V { add => base.V += value; remove => base.V -= value; } } [GType] sealed partial class K : L { public override event Action? V; }",
                new[] { "K.V, M.V, v" },
            ],
            [
                "RepeatedName",
                "[GType] partial class M : Object { [GSignal(\"v\")] public virtual event Action? V; } [GType] partial class L : M { [GSignal(\"v\")] public override event Action? V; } [GType] sealed partial class K : L { public override event Action? V; void Raise() => V?.Invoke(); }",
                new[] { "L.V, M.V, v" },
            ],
            [
                "Alone",
                "[GType] partial class M : Object { [GSignal] public virtual event Action? V; }",
                Array.Empty<string>(),
            ],
            [
                "Proxy",
                "class M : Object { public M(IntPtr handle, Transfer ownership) : base(handle, ownership) { } [GSignal] public virtual event Action? V; void Raise() => V?.Invoke(); } [GType] sealed partial class L : M { public L(IntPtr handle, Transfer ownership) : base(handle, ownership) { } public override event Action? V; void Raise() => V?.Invoke(); }",
                Array.Empty<string>(),
            ],
            [
                "Abstract",
                "[GType] abstract partial class M : Object { [GSignal] public abstract event Action? V; } [GType] sealed partial class L : M { public override event Action? V; void Raise() => V?.Invoke(); }",
                Array.Empty<string>(),
            ],
            [
                "InvalidType",
                "[GType] partial class M : Object { [GSignal] public virtual event Action<System.Text.StringBuilder>? V; } [GType] sealed partial class L : M { public override event Action<System.Text.StringBuilder>? V; void Raise() => V?.Invoke(null!); }",
                Array.Empty<string>(),
            ],
            [
                "AbstractBetween",
                "[GType] partial class M : Object { [GSignal] public virtual event Action? V; } [GType] abstract partial class L : M { public abstract override event Action? V; } [GType] sealed partial class K : L { public override event Action? V; void Raise() => V?.Invoke(); }",
                new[] { "L.V, M.V, V" },
            ],
            [
                "Raised",
                "[GType] partial class M : Object { [GSignal] public virtual event Action? V; } [GType] sealed partial class K : M { public override event Action? V; void Raise() => V?.Invoke(); }",
                new[] { "K.V, M.V, V" },
            ],
            [
                "RaisedReturn",
                "[GType] partial class M : Object { [GSignal] public virtual event Func<int>? V; } [GType] sealed partial class K : M { public override event Func<int>? V; int Raise() => V?.Invoke() ?? 0; }",
                new[] { "K.V, M.V, V" },
            ],
            [
                "RaisedStatic",
                "[GType] partial class M : Object { [GSignal] public virtual event Action<int>? V; } [GType] sealed partial class K : M { public override event Action<int>? V; static void Raise(K k) => k.V?.Invoke(1); }",
                new[] { "K.V, M.V, V" },
            ],
            [
                "NotRaisedByName",
                "[GType] partial class M : Object { [GSignal] public virtual event Action? V; } [GType] sealed partial class K : M { public override event Action? V; string N() => nameof(V); int P(int V) => V; class Nested { public event Action? V; void R() => V?.Invoke(); } }",
                new[] { "K.V, M.V, V" },
            ],
            [
                "OverrideOfNewVirtual",
                "[GType] partial class M : Object { [GSignal(\"h\")] public event Action? H; } [GType] partial class L : M { public new virtual event Action? H; } [GType] sealed partial class K : L { public override event Action? H; void Raise() => H?.Invoke(); }",
                Array.Empty<string>(),
            ],
            [
                "OverrideOfAbstractNew",
                "[GType] partial class M : Object { [GSignal(\"h\")] public event Action? H; } [GType] abstract partial class L : M { public abstract new event Action? H; } [GType] sealed partial class K : L { public override event Action? H; void Raise() => H?.Invoke(); }",
                Array.Empty<string>(),
            ],
            [
                "PastAbstractOwnSignal",
                "[GType] partial class M : Object { [GSignal] public virtual event Action? V; } [GType] abstract partial class L : M { [GSignal(\"y\")] public abstract override event Action? V; } [GType] sealed partial class K : L { public override event Action? V; void Raise() => V?.Invoke(); }",
                Array.Empty<string>(),
            ],
            [
                "ThroughNewVirtual",
                "[GType] partial class M : Object { [GSignal] public event Action? V; } [GType] partial class L : M { public new virtual event Action? V { add => base.V += value; remove => base.V -= value; } } [GType] sealed partial class K : L { public override event Action? V; }",
                new[] { "K.V, M.V, V" },
            ],
            [
                "OwnAccessors",
                "[GType] partial class M : Object { [GSignal] public virtual event Action? V; } [GType] sealed partial class L : M { Action? f; public override event Action? V { add => f += value; remove => f -= value; } void Raise() => f?.Invoke(); }",
                Array.Empty<string>(),
            ],
        ];

        // (of GI1216 and GI1218: "event, replaced, signal")
        static string ReplacedMessage(string row)
        {
            var x = row.Split(", ");
            var name = x[1].Split('.')[1];
            return $"'{x[0]}' replaces '{x[1]}', whose signal '{x[2]}' GLib emits by raising '{x[1]}', so the handlers added to '{x[0]}' don't run when GLib emits '{x[2]}': rename '{x[0]}' as an event of its own, without override, sealed or new (virtual, if events override it and it isn't abstract), and not with [GSignal(\"{x[2]}\")], rename the events that override or hide it to match (keeping their override or new), and add the handlers that are to run when GLib emits '{x[2]}' to the inherited '{name}' ({name} += …)";
        }

        // Following GI1216 and GI1218 literally: the class before (one
        // GI1216 or GI1218, no CS error), and after renaming the event and
        // those that override or hide it, and adding the handlers to the
        // inherited event; then the CS and GI12 diagnostics of the latter.
        // Mmm has [GSignal("v")] public virtual event Action? V (not
        // virtual of OtherTypeOfInterface); Kkk : Mmm (and IHas, if the
        // row declares it).
        //
        // | before                                                     | after                                  | result | why |
        // |------------------------------------------------------------|----------------------------------------|--------|-----|
        // | sealed Kkk override V, raised by a copy, V!(), a nested type | event V2, raised so                  | none | the raises are of Kkk's own event |
        // | abstract Kkk abstract override V; Lll override V           | abstract event V2; Lll override V2     | none | "isn't abstract": not virtual |
        // | Kkk override V; Lll override V                             | virtual event V2; Lll override V2      | none | "virtual, if events override it" |
        // | sealed Kkk sealed override V                               | event V2                               | none | "without sealed" (CS0238 else) |
        // | Kkk override V; Lll new V                                  | event V2; Lll new V2                   | none | "rename the events that hide it" (GI1218 of Lll's else) |
        // | sealed Kkk [GSignal("v")] override V                       | event V2, without [GSignal("v")]       | none | (GI1210 of Mmm's name else) |
        // | sealed Kkk : IHas override V, of IHas's V                  | event V2                               | none | Mmm's public V implements IHas's |
        // | sealed Kkk private new V, which Kkk adds handlers to       | private event V2                       | none | |
        // | sealed Kkk : IHas new Action<int> V, of IHas's Action<int> V | event Action<int> V2                 | CS0738 | known limit: Mmm's V, of another type, doesn't implement IHas's |
        static readonly object[][] renamedReplacedEventCases =
        [
            [
                "Raised",
                "sealed",
                "public override event Action? V; public void A() { var h = V; h?.Invoke(); V!(); } class Nested { void R(Kkk k) => k.V?.Invoke(); }",
                "public event Action? V2; public void A() { var h = V2; h?.Invoke(); V2!(); V += () => { }; } class Nested { void R(Kkk k) => k.V2?.Invoke(); }",
                Array.Empty<string>(),
            ],
            [
                "AbstractOverride",
                "abstract",
                "public abstract override event Action? V; } [GType] sealed partial class Lll : Kkk { public override event Action? V { add { } remove { } }",
                "public abstract event Action? V2; void A() => V += () => { }; } [GType] sealed partial class Lll : Kkk { public override event Action? V2 { add { } remove { } }",
                Array.Empty<string>(),
            ],
            [
                "OverriddenOverride",
                "",
                "public override event Action? V; } [GType] sealed partial class Lll : Kkk { public override event Action? V { add { } remove { } }",
                "public virtual event Action? V2; void R() => V2?.Invoke(); } [GType] sealed partial class Lll : Kkk { public override event Action? V2 { add { } remove { } }",
                Array.Empty<string>(),
            ],
            [
                "SealedOverride",
                "sealed",
                "public sealed override event Action? V; void R() => V?.Invoke();",
                "public event Action? V2; void R() => V2?.Invoke();",
                Array.Empty<string>(),
            ],
            [
                "HiddenBelow",
                "",
                "public override event Action? V; void R() => V?.Invoke(); } [GType] sealed partial class Lll : Kkk { public new event Action? V; void Q() => V?.Invoke();",
                "public event Action? V2; void R() => V2?.Invoke(); } [GType] sealed partial class Lll : Kkk { public new event Action? V2; void Q() => V2?.Invoke();",
                Array.Empty<string>(),
            ],
            [
                "OwnGSignal",
                "sealed",
                "[GSignal(\"v\")] public override event Action? V; void R() => V?.Invoke();",
                "public event Action? V2; void R() => V2?.Invoke();",
                Array.Empty<string>(),
            ],
            [
                "Interface",
                "sealed",
                "public override event Action? V; void R() => V?.Invoke(); } interface IHas { event Action? V;",
                "public event Action? V2; void R() => V2?.Invoke(); } interface IHas { event Action? V;",
                Array.Empty<string>(),
            ],
            [
                "PrivateNew",
                "sealed",
                "private new event Action? V; public void Init() { V += F; } void F() { }",
                "private event Action? V2; public void Init() { V2 += F; V += F; } void F() { } void R() => V2?.Invoke();",
                Array.Empty<string>(),
            ],
            [
                "OtherTypeOfInterface",
                "sealed",
                "public new event Action<int>? V; void R() => V?.Invoke(1); } interface IHas { event Action<int>? V;",
                "public event Action<int>? V2; void R() => V2?.Invoke(1); } interface IHas { event Action<int>? V;",
                new[] { "CS0738" },
            ],
        ];

        [TestCaseSource(nameof(renamedReplacedEventCases))]
        public void TestRenamedReplacedEvent(
            string row,
            string modifiers,
            string before,
            string after,
            string[] expected
        )
        {
            string Source(string members) =>
                Usings
                + $$"""
                    using Object = GISharp.Lib.GObject.Object;

                    [GType]
                    partial class Mmm : Object
                    {
                        [GSignal("v")]
                        public {{(row == "OtherTypeOfInterface" ? "" : "virtual")}} event Action? V;
                    }

                    [GType]
                    {{modifiers}} partial class Kkk : Mmm{{(
                        members.Contains("interface IHas", StringComparison.Ordinal) ? ", IHas" : ""
                    )}}
                    {
                        {{members}}
                    }
                    """;
            var diagnostics = Run(Source(before));
            Assert.That(
                diagnostics.Where(x =>
                    x.StartsWith("GI1216", StringComparison.Ordinal)
                    || x.StartsWith("GI1218", StringComparison.Ordinal)
                ),
                Has.Exactly(1).Items,
                row + "\n" + string.Join("\n", diagnostics)
            );
            Assert.That(
                diagnostics.Where(x =>
                    x.StartsWith("CS", StringComparison.Ordinal)
                    && !x.StartsWith("CS0067", StringComparison.Ordinal)
                ),
                Is.Empty,
                row + "\n" + string.Join("\n", diagnostics)
            );
            var fixedDiagnostics = Run(Source(after));
            Assert.That(
                fixedDiagnostics
                    .Where(x =>
                        x.StartsWith("CS", StringComparison.Ordinal)
                        || x.StartsWith("GI12", StringComparison.Ordinal)
                    )
                    .Select(x => x[..6]),
                Is.EqualTo(expected),
                row + "\n" + string.Join("\n", fixedDiagnostics)
            );
        }

        [Test]
        public void TestReplacedSignalPastLibraryEvent()
        {
            var lib = TestGTypeClassGenerator.Library(
                Usings
                    + """
                    using Object = GISharp.Lib.GObject.Object;

                    namespace Lib
                    {
                        [GType]
                        public partial class Parent : Object
                        {
                            [GSignal("h")]
                            public event Action? H;
                        }

                        [GType]
                        public partial class Middle : Parent
                        {
                            public new virtual event Action? H;

                            void R() => H?.Invoke();
                        }
                    }
                    """
            );
            var diagnostics = TestGTypeClassGenerator
                .RunWithRules(
                    Usings
                        + """
                        [GType]
                        sealed partial class Child : Lib.Middle
                        {
                            public override event Action? H;

                            void R() => H?.Invoke();
                        }
                        """,
                    [lib]
                )
                .Diagnostics;
            Assert.That(
                diagnostics.Where(x => x.Id is "GI1216" or "GI1218"),
                Is.Empty,
                string.Join("\n", diagnostics)
            );
        }

        // (of a parent of a referenced assembly, which has no syntax)
        [Test]
        public void TestOverrideOfSignalOfLibrary()
        {
            var lib = TestGTypeClassGenerator.Library(
                Usings
                    + """
                    using Object = GISharp.Lib.GObject.Object;

                    namespace Lib
                    {
                        [GType]
                        public partial class Parent : Object
                        {
                            [GSignal]
                            public virtual event Action? V;
                        }
                    }
                    """
            );
            var diagnostics = TestGTypeClassGenerator
                .RunWithRules(
                    Usings
                        + """
                        [GType]
                        sealed partial class Child : Lib.Parent
                        {
                            public override event Action? V;
                        }
                        """,
                    [lib]
                )
                .Diagnostics;
            Assert.That(
                diagnostics.Select(x => x.GetMessage(CultureInfo.InvariantCulture)),
                Is.EqualTo(new[] { ReplacedMessage("Child.V, Parent.V, V") }),
                string.Join("\n", diagnostics)
            );
        }

        [TestCaseSource(nameof(overrideOfSignalCases))]
        public void TestOverrideOfSignal(string row, string source, string[] expected)
        {
            var diagnostics = TestGTypeClassGenerator
                .RunWithRules(
                    Usings
                        + $$"""
                        using Object = GISharp.Lib.GObject.Object;

                        {{source}}
                        """
                )
                .Diagnostics;
            // (also no CS0067: the generated code uses the reported ones)
            Assert.That(
                diagnostics.Where(x => x.Id.StartsWith("CS", StringComparison.Ordinal)),
                Is.Empty,
                row + "\n" + string.Join("\n", diagnostics)
            );
            Assert.That(
                diagnostics
                    .Where(x => x.Id == "GI1216")
                    .Select(x => x.GetMessage(CultureInfo.InvariantCulture)),
                Is.EquivalentTo(expected.Select(ReplacedMessage)),
                row + "\n" + string.Join("\n", diagnostics)
            );
        }

        // GI1217 of a signal that returns a value whose class closure runs
        // in the cleanup stage (When = EmissionStage.Cleanup,
        // G_SIGNAL_RUN_CLEANUP): GLib discards the value that the class
        // closure returns, of the event's handlers.
        //
        // | event                                             | GI1217 |
        // |---------------------------------------------------|--------|
        // | Func<bool>, When = Cleanup                        | yes    |
        // | Func<int, string>, When = Cleanup                 | yes    |
        // | a delegate of its own that returns bool, Cleanup  | yes    |
        // | Func<bool> (When First, the default)              | none   |
        // | Func<bool>, When = First                          | none   |
        // | Func<bool>, When = Last                           | none   |
        // | Action, When = Cleanup                            | none   |
        // | Action<int>, When = Cleanup                       | none   |
        // | Func<StringBuilder>, When = Cleanup (GI1208)      | none   | (not installed) |
        // | a delegate that returns ref int, Cleanup (GI1208) | none   | (the same) |
        static readonly object[][] cleanupReturnCases =
        [
            ["Func<bool>", ", When = EmissionStage.Cleanup", "bool"],
            ["Func<int, string>", ", When = EmissionStage.Cleanup", "string"],
            ["D", ", When = EmissionStage.Cleanup", "bool"],
            ["Func<bool>", "", ""],
            ["Func<bool>", ", When = EmissionStage.First", ""],
            ["Func<bool>", ", When = EmissionStage.Last", ""],
            ["Action", ", When = EmissionStage.Cleanup", ""],
            ["Action<int>", ", When = EmissionStage.Cleanup", ""],
            ["Func<System.Text.StringBuilder>", ", When = EmissionStage.Cleanup", ""],
            ["RefD", ", When = EmissionStage.Cleanup", ""],
        ];

        [TestCaseSource(nameof(cleanupReturnCases))]
        public void TestCleanupReturn(string type, string when, string expected)
        {
            var diagnostics = TestGTypeClassGenerator
                .RunWithRules(
                    Usings
                        + $$"""
                        using Object = GISharp.Lib.GObject.Object;

                        public delegate bool D();

                        public delegate ref int RefD();

                        [GType]
                        sealed partial class Cleaned : Object
                        {
                        #pragma warning disable CS0067
                            [GSignal("v"{{when}})]
                            public event {{type}}? V;
                        #pragma warning restore CS0067
                        }
                        """
                )
                .Diagnostics;
            var row = type + when;
            Assert.That(
                diagnostics.Where(x =>
                    x.Severity >= DiagnosticSeverity.Warning && x.Id is not ("GI1217" or "GI1208")
                ),
                Is.Empty,
                row + "\n" + string.Join("\n", diagnostics)
            );
            Assert.That(
                diagnostics
                    .Where(x => x.Id == "GI1217")
                    .Select(x => x.GetMessage(CultureInfo.InvariantCulture)),
                Is.EqualTo(
                    expected == ""
                        ? Array.Empty<string>()
                        : new[]
                        {
                            $"'V' returns '{expected}', but its [GSignal] has When = EmissionStage.Cleanup, a stage in which GLib discards the value that the event's handlers return: remove When = EmissionStage.Cleanup, or make the event's delegate return void",
                        }
                ),
                row + "\n" + string.Join("\n", diagnostics)
            );
        }

        // GI1218 (a warning) of a field-like or abstract instance event
        // without [GSignal] that hides (new) an instance event with
        // [GSignal] of a parent (the same message as GI1216's), of a binding or installed by its class (not GI1206 nor
        // GI1208): GLib's emission of the signal raises the parent's event,
        // not the one that hides it, of a field of its own. Also with no
        // CS0067 of it (the generated code uses it).
        //
        // | events                                                  | GI1218 | why |
        // |---------------------------------------------------------|--------|-----|
        // | M [GSignal("h")] H; L new H                             | L.H, of M | M's closure raises M's H |
        // | M [GSignal("h")] H; K : L : M, K new H                  | K.H, of M | the same |
        // | Object's NotifySignal (bound); L new NotifySignal       | L.NotifySignal, of Object | "notify" reaches Object's |
        // | M [GSignal] virtual H; L override H (accessors to base); K new H | K.H, of M | L's has M's signal |
        // | M [GSignal("h")] H; L new H with add/remove to base.H   | none   | its handlers are M's |
        // | M [GSignal("h")] H; L [GSignal("y")] new H              | none   | a signal of its own |
        // | M H without [GSignal]; L new H                          | none   | no signal |
        // | M [GSignal("h")] H; L public static new H               | none   | not an instance event: no handlers of the object |
        // | M [GSignal] H of StringBuilder (GI1208); L new H        | none   | M's isn't installed |
        // | M [GSignal("h")] virtual H; L [GSignal("h")] override H (accessors to base); K new H | K.H, of M | L's repeats M's |
        // | M [GSignal("h")] H; L private new H; K : L new H        | K.H and L.H, of M | a private one too (renaming it builds); K's skips L's, which it can't access |
        // | M [GSignal("h")] Action H; L new Action<int> H, raised  | L.H, of M | the same message (renaming it builds) |
        // | M [GSignal("h")] H; L private new H, which L adds to   | L.H, of M | L's handlers don't run |
        // | M [GSignal("h")] Action H; L new virtual Action<int> H  | L.H, of M | the same message |
        // | M [GSignal("h")] H; L abstract new H                    | L.H, of M | no handlers (subclasses override it) |
        // | M [GSignal("h")] H; L new virtual H                     | L.H, of M | the same |
        // | M [GSignal("h")] H in another assembly; L new H         | L.H, of M | (TestHiddenSignalOfLibrary) |
        static readonly object[][] hiddenSignalCases =
        [
            [
                "Hide",
                "[GType] partial class M : Object { [GSignal(\"h\")] public event Action? H; } [GType] sealed partial class L : M { public new event Action? H; }",
                new[] { "L.H, M.H, h" },
            ],
            [
                "Grandparent",
                "[GType] partial class M : Object { [GSignal(\"h\")] public event Action? H; } [GType] partial class L : M { } [GType] sealed partial class K : L { public new event Action? H; }",
                new[] { "K.H, M.H, h" },
            ],
            [
                "Bound",
                "[GType] sealed partial class L : Object { public new event Object.NotifySignalHandler? NotifySignal; }",
                new[] { "L.NotifySignal, Object.NotifySignal, notify" },
            ],
            [
                "ThroughOverride",
                "[GType] partial class M : Object { [GSignal] public virtual event Action? H; } [GType] partial class L : M { public override event Action? H { add => base.H += value; remove => base.H -= value; } } [GType] sealed partial class K : L { public new event Action? H; }",
                new[] { "K.H, M.H, H" },
            ],
            [
                "Forwarding",
                "[GType] partial class M : Object { [GSignal(\"h\")] public event Action? H; } [GType] sealed partial class L : M { public new event Action? H { add => base.H += value; remove => base.H -= value; } }",
                Array.Empty<string>(),
            ],
            [
                "OwnSignal",
                "[GType] partial class M : Object { [GSignal(\"h\")] public event Action? H; } [GType] sealed partial class L : M { [GSignal(\"y\")] public new event Action? H; }",
                Array.Empty<string>(),
            ],
            [
                "NoSignal",
                "[GType] partial class M : Object { public event Action? H; void R() => H?.Invoke(); } [GType] sealed partial class L : M { public new event Action? H; void R() => H?.Invoke(); }",
                Array.Empty<string>(),
            ],
            [
                "Static",
                "[GType] partial class M : Object { [GSignal(\"h\")] public event Action? H; } [GType] sealed partial class L : M { public static new event Action? H; static void R() => H?.Invoke(); }",
                Array.Empty<string>(),
            ],
            [
                "ThroughRepeated",
                "[GType] partial class M : Object { [GSignal(\"h\")] public virtual event Action? H; } [GType] partial class L : M { [GSignal(\"h\")] public override event Action? H { add => base.H += value; remove => base.H -= value; } } [GType] sealed partial class K : L { public new event Action? H; }",
                new[] { "K.H, M.H, h" },
            ],
            [
                "PrivateBetween",
                "[GType] partial class M : Object { [GSignal(\"h\")] public event Action? H; } [GType] partial class L : M { private new event Action? H; void R() => H?.Invoke(); } [GType] sealed partial class K : L { public new event Action? H; }",
                new[] { "K.H, M.H, h", "L.H, M.H, h" },
            ],
            [
                "OtherType",
                "[GType] partial class M : Object { [GSignal(\"h\")] public event Action? H; } [GType] sealed partial class L : M { public new event Action<int>? H; void R() => H?.Invoke(1); }",
                new[] { "L.H, M.H, h" },
            ],
            [
                "PrivateAdded",
                "[GType] partial class M : Object { [GSignal(\"h\")] public event Action? H; } [GType] sealed partial class L : M { private new event Action? H; public void Init() { H += F; } void F() { } }",
                new[] { "L.H, M.H, h" },
            ],
            [
                "NewVirtual",
                "[GType] partial class M : Object { [GSignal(\"h\")] public event Action? H; } [GType] partial class L : M { public new virtual event Action? H; }",
                new[] { "L.H, M.H, h" },
            ],
            [
                "NewVirtualOtherType",
                "[GType] partial class M : Object { [GSignal(\"h\")] public event Action? H; } [GType] partial class L : M { public new virtual event Action<int>? H; }",
                new[] { "L.H, M.H, h" },
            ],
            [
                "AbstractNew",
                "[GType] partial class M : Object { [GSignal(\"h\")] public event Action? H; } [GType] abstract partial class L : M { public abstract new event Action? H; }",
                new[] { "L.H, M.H, h" },
            ],
            [
                "InvalidType",
                "[GType] partial class M : Object { [GSignal] public event Action<System.Text.StringBuilder>? H; } [GType] sealed partial class L : M { public new event Action<System.Text.StringBuilder>? H; void R() => H?.Invoke(null!); }",
                Array.Empty<string>(),
            ],
        ];

        // (of a parent of a referenced assembly, which has no syntax)
        [Test]
        public void TestHiddenSignalOfLibrary()
        {
            var lib = TestGTypeClassGenerator.Library(
                Usings
                    + """
                    using Object = GISharp.Lib.GObject.Object;

                    namespace Lib
                    {
                        [GType]
                        public partial class Parent : Object
                        {
                            [GSignal("h")]
                            public event Action? H;
                        }
                    }
                    """
            );
            var diagnostics = TestGTypeClassGenerator
                .RunWithRules(
                    Usings
                        + """
                        [GType]
                        sealed partial class Child : Lib.Parent
                        {
                            public new event Action? H;
                        }
                        """,
                    [lib]
                )
                .Diagnostics;
            Assert.That(
                diagnostics.Select(x => x.GetMessage(CultureInfo.InvariantCulture)),
                Is.EqualTo(new[] { ReplacedMessage("Child.H, Parent.H, h") }),
                string.Join("\n", diagnostics)
            );
        }

        [TestCaseSource(nameof(hiddenSignalCases))]
        public void TestHiddenSignal(string row, string source, string[] expected)
        {
            var diagnostics = TestGTypeClassGenerator
                .RunWithRules(
                    Usings
                        + $$"""
                        using Object = GISharp.Lib.GObject.Object;

                        {{source}}
                        """
                )
                .Diagnostics;
            // (also no CS0067: the generated code uses the reported ones)
            Assert.That(
                diagnostics.Where(x => x.Id.StartsWith("CS", StringComparison.Ordinal)),
                Is.Empty,
                row + "\n" + string.Join("\n", diagnostics)
            );
            Assert.That(
                diagnostics
                    .Where(x => x.Id == "GI1218")
                    .Select(x => x.GetMessage(CultureInfo.InvariantCulture)),
                Is.EquivalentTo(expected.Select(ReplacedMessage)),
                row + "\n" + string.Join("\n", diagnostics)
            );
        }

        // GI1219 of a GType interface that a class lists itself (here
        // GtkOrientable, of the writable GtkOrientation "orientation"): of
        // one that a bound parent implements; else of a parent's property
        // of the name of its property, which GLib's
        // g_object_class_override_property() takes before the interface's
        // (C# and GLib then read different properties); else of one that it
        // implements by an inherited property, which the generator doesn't
        // override. One cause at a time. Following the fixes
        // (InterfacePropertyOfParentTests runs them).
        //
        // | class                                                   | GI1219 |
        // |---------------------------------------------------------|--------|
        // | Par's virtual "orientation", Kid overrides it           | parent: another name, and new |
        // | the same, of GPx's, which Par overrides                 | parent: GPx's (not the override's) |
        // | Par's virtual "dir", Kid overrides it                   | overrides: new (one property, of two names) |
        // | the same, Kid declares it with new (fix)                | none |
        // | Par's virtual "dir", inherited (none declared)          | not found: new |
        // | Par's int "orientation", Kid declares Orientation       | parent |
        // | the same, of the grandparent                            | parent |
        // | the same, Kid implements it explicitly                  | parent, of Kid.IOrientable.Orientation |
        // | Par's int "orientation", internal (GI1201: not installed) | none |
        // | Par's "orientation" inherited (none declared)           | parent, of Kid (not also not found) |
        // | Par's Orientation, no [GProperty], inherited            | not found: new |
        // | the same, Kid declares it with new (fix)                | none |
        // | Par's virtual Orientation, no [GProperty], inherited    | not found: override |
        // | the same, Kid overrides it (fix)                        | none |
        // | Par implements GtkOrientable, Kid overrides it          | none (the parent's property is the interface's) |
        // | the same, Kid declares none                             | none |
        // | the same, Kid declares it with new                      | implementing parent: override |
        // | the same, Kid implements it explicitly                  | implementing parent: override |
        // | the same, Par's not virtual, Kid declares it with new   | implementing parent: don't implement |
        // | Par's int "number"                                      | none |
        // | Kid : Box (which implements it), declares Orientation   | bound parent |
        // | the same, with new (no CS0108)                          | bound parent |
        // | Kid : Box, declares none                                | none (C# and GLib take Box's; InterfacePropertyOfParentTests) |
        // | Kid : Par : Box, Par declares Orientation, lists none   | bound parent, of Kid |
        // | Kid : Box, IBuildable (methods only)                    | none (GLib takes the class's; InterfacePropertyOfParentTests) |
        static readonly object[][] interfacePropertyOfParentCases =
        [
            [
                "Overridden",
                "[GType] partial class Par : Object { [GProperty(\"orientation\")] public virtual partial Orientation Orientation { get; set; } } [GType] sealed partial class Kid : Par, IOrientableImplementation { public override partial Orientation Orientation { get; set; } }",
                new[]
                {
                    Parent(
                        "Kid.Orientation",
                        "Par.Orientation",
                        ", and declare 'Kid.Orientation' with new, not override"
                    ),
                },
            ],
            [
                "OverriddenOfOverride",
                "[GType] partial class GPx : Object { [GProperty(\"orientation\")] public virtual partial Orientation Orientation { get; set; } } [GType] partial class Par : GPx { public override partial Orientation Orientation { get; set; } } [GType] sealed partial class Kid : Par, IOrientableImplementation { public override partial Orientation Orientation { get; set; } }",
                new[]
                {
                    Parent(
                        "Kid.Orientation",
                        "GPx.Orientation",
                        ", and declare 'Kid.Orientation' with new, not override"
                    ),
                },
            ],
            [
                "OverriddenOtherName",
                "[GType] partial class Par : Object { [GProperty(\"dir\")] public virtual partial Orientation Orientation { get; set; } } [GType] sealed partial class Kid : Par, IOrientableImplementation { public override partial Orientation Orientation { get; set; } }",
                new[]
                {
                    "'Kid.Orientation' implements 'IOrientable.Orientation', the GObject property 'orientation' of a GType interface, and overrides 'Par.Orientation', the GObject property 'dir', so that one C# property stands for both, and the generator notifies only 'orientation' when it changes: declare it with new, not override",
                },
            ],
            [
                "OverriddenOtherNameNew",
                "[GType] partial class Par : Object { [GProperty(\"dir\")] public virtual partial Orientation Orientation { get; set; } } [GType] sealed partial class Kid : Par, IOrientableImplementation { public new partial Orientation Orientation { get; set; } }",
                Array.Empty<string>(),
            ],
            [
                "InheritedOtherName",
                "[GType] partial class Par : Object { [GProperty(\"dir\")] public virtual partial Orientation Orientation { get; set; } } [GType] sealed partial class Kid : Par, IOrientableImplementation { }",
                new[]
                {
                    NotFound(
                        "Par.Orientation",
                        "declare the property 'Orientation' in 'Kid', with new and the accessors of 'IOrientable.Orientation'"
                    ),
                },
            ],
            [
                "OtherType",
                "[GType] partial class Par : Object { [GProperty(\"orientation\")] public partial int Number { get; set; } } [GType] sealed partial class Kid : Par, IOrientableImplementation { public partial Orientation Orientation { get; set; } }",
                new[] { Parent("Kid.Orientation", "Par.Number") },
            ],
            [
                "Grandparent",
                "[GType] partial class Par : Object { [GProperty(\"orientation\")] public partial int Number { get; set; } } [GType] partial class Mid : Par { } [GType] sealed partial class Kid : Mid, IOrientableImplementation { public partial Orientation Orientation { get; set; } }",
                new[] { Parent("Kid.Orientation", "Par.Number") },
            ],
            [
                "Explicit",
                "[GType] partial class Par : Object { [GProperty(\"orientation\")] public partial int Number { get; set; } } [GType] sealed partial class Kid : Par, IOrientableImplementation { Orientation IOrientable.Orientation { get => field; set { field = value; ((Object)this).Notify(\"orientation\"); } } }",
                new[] { Parent("Kid.IOrientable.Orientation", "Par.Number") },
            ],
            [
                "UnregisteredParent",
                "[GType] partial class Par : Object { [GProperty(\"orientation\")] internal int Number { get; } } [GType] sealed partial class Kid : Par, IOrientableImplementation { public partial Orientation Orientation { get; set; } }",
                Array.Empty<string>(),
            ],
            [
                "Inherited",
                "[GType] partial class Par : Object { [GProperty(\"orientation\")] public partial Orientation Orientation { get; set; } } [GType] sealed partial class Kid : Par, IOrientableImplementation { }",
                new[] { Parent("Kid", "Par.Orientation") },
            ],
            [
                "NotFound",
                "[GType] partial class Par : Object { public Orientation Orientation { get; set; } } [GType] sealed partial class Kid : Par, IOrientableImplementation { }",
                new[]
                {
                    NotFound(
                        "Par.Orientation",
                        "declare the property 'Orientation' in 'Kid', with new and the accessors of 'IOrientable.Orientation'"
                    ),
                },
            ],
            [
                "NotFoundNew",
                "[GType] partial class Par : Object { public Orientation Orientation { get; set; } } [GType] sealed partial class Kid : Par, IOrientableImplementation { public new partial Orientation Orientation { get; set; } }",
                Array.Empty<string>(),
            ],
            [
                "NotFoundVirtual",
                "[GType] partial class Par : Object { public virtual Orientation Orientation { get; set; } } [GType] sealed partial class Kid : Par, IOrientableImplementation { }",
                new[] { NotFound("Par.Orientation", "override 'Orientation' in 'Kid'") },
            ],
            [
                "NotFoundOverride",
                "[GType] partial class Par : Object { public virtual Orientation Orientation { get; set; } } [GType] sealed partial class Kid : Par, IOrientableImplementation { public override partial Orientation Orientation { get; set; } }",
                Array.Empty<string>(),
            ],
            [
                "ParentImplements",
                "[GType] partial class Par : Object, IOrientableImplementation { public virtual partial Orientation Orientation { get; set; } } [GType] sealed partial class Kid : Par, IOrientableImplementation { public override partial Orientation Orientation { get; set; } }",
                Array.Empty<string>(),
            ],
            [
                "ParentImplementsNoneDeclared",
                "[GType] partial class Par : Object, IOrientableImplementation { public virtual partial Orientation Orientation { get; set; } } [GType] sealed partial class Kid : Par, IOrientableImplementation { }",
                Array.Empty<string>(),
            ],
            [
                "ParentImplementsNew",
                "[GType] partial class Par : Object, IOrientableImplementation { public virtual partial Orientation Orientation { get; set; } } [GType] sealed partial class Kid : Par, IOrientableImplementation { public new partial Orientation Orientation { get; set; } }",
                new[]
                {
                    ImplementingParent(
                        "Kid.Orientation",
                        "declare it 'public override', of 'Par.Orientation'"
                    ),
                },
            ],
            [
                "ParentImplementsExplicit",
                "[GType] partial class Par : Object, IOrientableImplementation { public virtual partial Orientation Orientation { get; set; } } [GType] sealed partial class Kid : Par, IOrientableImplementation { Orientation IOrientable.Orientation { get => field; set { field = value; ((Object)this).Notify(\"orientation\"); } } }",
                new[]
                {
                    ImplementingParent(
                        "Kid.IOrientable.Orientation",
                        "declare it 'public override', of 'Par.Orientation'"
                    ),
                },
            ],
            [
                "ParentImplementsNotVirtual",
                "[GType] partial class Par : Object, IOrientableImplementation { public partial Orientation Orientation { get; set; } } [GType] sealed partial class Kid : Par, IOrientableImplementation { public new partial Orientation Orientation { get; set; } }",
                new[]
                {
                    ImplementingParent(
                        "Kid.Orientation",
                        "don't implement 'IOrientableImplementation' in 'Kid', and remove 'Kid.Orientation': 'Kid' then has the implementation of 'Par.Orientation'"
                    ),
                },
            ],
            [
                "OtherName",
                "[GType] partial class Par : Object { [GProperty(\"number\")] public partial int Number { get; set; } } [GType] sealed partial class Kid : Par, IOrientableImplementation { public partial Orientation Orientation { get; set; } }",
                Array.Empty<string>(),
            ],
            [
                "BoundParentImplements",
                "[GType] sealed partial class Kid : Box, IOrientableImplementation { public partial Orientation Orientation { get; set; } }",
                new[] { BoundParent("Box") },
            ],
            [
                "NewOfBoundParentImplements",
                "[GType] sealed partial class Kid : Box, IOrientableImplementation { public new partial Orientation Orientation { get; set; } }",
                new[] { BoundParent("Box") },
            ],
            [
                "BoundParentImplementsNoneDeclared",
                "[GType] sealed partial class Kid : Box, IOrientableImplementation { }",
                Array.Empty<string>(),
            ],
            [
                "BoundGrandparentImplements",
                "[GType] partial class Par : Box { public Orientation Orientation { get; set; } } [GType] sealed partial class Kid : Par, IOrientableImplementation { }",
                new[] { BoundParent("Box", "Par") },
            ],
            [
                "BoundParentImplementsMethodsOnly",
                "[GType] sealed partial class Kid : Box, IBuildableImplementation { public void DoAddChild(Builder builder, Object child, string? type) { } public void DoCustomFinished(Builder builder, Object? child, string tagname, System.IntPtr data) { } public void DoCustomTagEnd(Builder builder, Object? child, string tagname, System.IntPtr data) { } public GISharp.Runtime.UnownedUtf8 DoGetId() => default; public Object? DoGetInternalChild(Builder builder, string childname) => null; public void DoParserFinished(Builder builder) { } public void DoSetBuildableProperty(Builder builder, string name, in GISharp.Lib.GObject.Value value) { } public void DoSetId(string id) { } }",
                Array.Empty<string>(),
            ],
        ];

        static string Parent(string self, string parent, string more = "") =>
            $"'{self}' implements 'IOrientable.Orientation', the GObject property 'orientation' of a GType interface, but the parent's property '{parent}' has that GObject name, and GLib takes it for 'IOrientable.Orientation' (C# and GLib then read and write different properties): give '{parent}' another GObject name, by its [GProperty]{more}";

        static string NotFound(string inherited, string fix) =>
            $"'Kid' implements 'IOrientable.Orientation', the GObject property 'orientation' of a GType interface, by the inherited '{inherited}', which the generator doesn't implement it by (only by a property that 'Kid' declares), so GLib finds no property 'orientation' for 'Kid' and refuses it: {fix}";

        static string ImplementingParent(string self, string fix) =>
            $"'{self}' implements 'IOrientable.Orientation', the GObject property 'orientation' of a GType interface, which its parent implements by 'Par.Orientation', but doesn't override 'Par.Orientation', so 'Par.Orientation' doesn't see what GLib and '{self}' set: {fix}";

        static string BoundParent(string parent, string owner = "Kid") =>
            $"'Kid' implements 'IOrientable' again, which its bound parent '{parent}' implements, with the GObject properties 'orientation': C# then takes a property of '{owner}' for the interface's, which '{parent}' doesn't see the value of: don't implement 'IOrientableImplementation' in 'Kid'{(owner == "Kid" ? ", and remove the properties of 'Kid' that implement those of 'IOrientable'" : "")}";

        [TestCaseSource(nameof(interfacePropertyOfParentCases))]
        public void TestInterfacePropertyOfParent(string row, string source, string[] expected)
        {
            var diagnostics = TestGTypeClassGenerator
                .RunWithRules(
                    Usings
                        + $$"""
                        using GISharp.Lib.Gtk;
                        using Object = GISharp.Lib.GObject.Object;

                        {{source}}
                        """
                )
                .Diagnostics;
            Assert.That(
                diagnostics.Where(x =>
                    x.Severity >= DiagnosticSeverity.Warning
                    && x.Id != "GI1219"
                    && !(row == "UnregisteredParent" && x.Id == "GI1201")
                    // (of the bound parent's public property, without new)
                    && !(row.StartsWith("Bound", StringComparison.Ordinal) && x.Id == "CS0108")
                ),
                Is.Empty,
                row + "\n" + string.Join("\n", diagnostics)
            );
            Assert.That(
                diagnostics
                    .Where(x => x.Id == "GI1219")
                    .Select(x => x.GetMessage(CultureInfo.InvariantCulture)),
                Is.EquivalentTo(expected),
                row + "\n" + string.Join("\n", diagnostics)
            );
        }

        // (one property of the interface is a C# parent's, another the class's)
        [Test]
        public void TestInterfacePropertiesOfBoundParentHiddenByTwo()
        {
            var messages = TestGTypeClassGenerator
                .RunWithRules(
                    Usings
                        + """
                        using GISharp.Lib.Gtk;

                        [GType]
                        partial class Par : TextView
                        {
                            public new Adjustment? Hadjustment { get; set; }
                        }

                        [GType]
                        sealed partial class Kid : Par, IScrollableImplementation
                        {
                            public new partial Adjustment? Vadjustment { get; set; }
                        }
                        """
                )
                .Diagnostics.Where(x => x.Id == "GI1219")
                .Select(x => x.GetMessage(CultureInfo.InvariantCulture))
                .ToList();
            Assert.That(messages, Has.Count.EqualTo(1));
            Assert.That(
                messages[0],
                Does.Contain("a property of 'Kid' for the interface's")
                    .And.EndsWith(
                        "and remove the properties of 'Kid' that implement those of 'IScrollable'"
                    )
            );
        }

        // (of a parent of another assembly, a library's, whose property
        // the class can't rename)
        [Test]
        public void TestInterfacePropertyOfLibraryParent()
        {
            var lib = TestGTypeClassGenerator.Library(
                Usings
                    + """
                    using Object = GISharp.Lib.GObject.Object;

                    namespace Lib
                    {
                        [GType]
                        public partial class LibPar : Object
                        {
                            [GProperty("orientation")]
                            public GISharp.Lib.Gtk.Orientation Dir { get; private set; }
                        }

                        [GType]
                        public partial class LibVirt : Object
                        {
                            [GProperty("orientation")]
                            public virtual partial GISharp.Lib.Gtk.Orientation Orientation { get; set; }
                        }
                    }
                    """
            );
            var diagnostics = TestGTypeClassGenerator
                .RunWithRules(
                    Usings
                        + """
                        [GType]
                        sealed partial class Kid : Lib.LibPar, GISharp.Lib.Gtk.IOrientableImplementation
                        {
                            public partial GISharp.Lib.Gtk.Orientation Orientation { get; set; }
                        }

                        [GType]
                        partial class Mid : Lib.LibVirt
                        {
                            public override partial GISharp.Lib.Gtk.Orientation Orientation { get; set; }
                        }

                        [GType]
                        sealed partial class Kid2 : Mid, GISharp.Lib.Gtk.IOrientableImplementation
                        {
                            public new partial GISharp.Lib.Gtk.Orientation Orientation { get; set; }
                        }
                        """,
                    [lib]
                )
                .Diagnostics;
            Assert.That(
                diagnostics
                    .Where(x => x.Id == "GI1219")
                    .Select(x => x.GetMessage(CultureInfo.InvariantCulture)),
                Is.EquivalentTo(
                    new[]
                    {
                        "'Kid.Orientation' implements 'IOrientable.Orientation', the GObject property 'orientation' of a GType interface, but the parent's property 'LibPar.Dir' has that GObject name, and GLib takes it for 'IOrientable.Orientation' (C# and GLib then read and write different properties): don't implement 'IOrientableImplementation' in a subclass of 'LibPar'",
                        "'Kid2.Orientation' implements 'IOrientable.Orientation', the GObject property 'orientation' of a GType interface, but the parent's property 'LibVirt.Orientation' has that GObject name, and GLib takes it for 'IOrientable.Orientation' (C# and GLib then read and write different properties): don't implement 'IOrientableImplementation' in a subclass of 'LibVirt'",
                    }
                ),
                string.Join("\n", diagnostics)
            );
        }

        // (of a bound parent: Gtk.Svg's uint "state", GtkWidget's "name" of
        // GAction's)
        [Test]
        public void TestInterfacePropertyOfBoundParent()
        {
            var action = """
                public bool Enabled => true;

                public GISharp.Lib.GLib.VariantType? ParameterType => null;

                public GISharp.Lib.GLib.VariantType? StateType => null;

                void GISharp.Lib.Gio.IActionImplementation.DoActivate(GISharp.Lib.GLib.Variant? parameter) { }

                void GISharp.Lib.Gio.IActionImplementation.DoChangeState(GISharp.Lib.GLib.Variant value) { }

                bool GISharp.Lib.Gio.IActionImplementation.DoGetEnabled() => true;

                GISharp.Runtime.UnownedUtf8 GISharp.Lib.Gio.IActionImplementation.DoGetName() => default;

                GISharp.Lib.GLib.VariantType? GISharp.Lib.Gio.IActionImplementation.DoGetParameterType() => null;

                GISharp.Lib.GLib.Variant? GISharp.Lib.Gio.IActionImplementation.DoGetState() => null;

                GISharp.Lib.GLib.Variant? GISharp.Lib.Gio.IActionImplementation.DoGetStateHint() => null;

                GISharp.Lib.GLib.VariantType? GISharp.Lib.Gio.IActionImplementation.DoGetStateType() => null;
                """;
            var diagnostics = TestGTypeClassGenerator
                .RunWithRules(
                    Usings
                        + $$"""
                        [GType]
                        sealed partial class MySvg : GISharp.Lib.Gtk.Svg, GISharp.Lib.Gio.IActionImplementation
                        {
                            public string Name => "a";

                            GISharp.Lib.GLib.Variant? GISharp.Lib.Gio.IAction.State => null;

                            {{action}}
                        }

                        [GType]
                        sealed partial class MyWidget : GISharp.Lib.Gtk.Widget, GISharp.Lib.Gio.IActionImplementation
                        {
                            string GISharp.Lib.Gio.IAction.Name => "a";

                            public GISharp.Lib.GLib.Variant? State => null;

                            {{action}}
                        }
                        """
                )
                .Diagnostics;
            Assert.That(
                diagnostics
                    .Where(x => x.Id == "GI1219")
                    .Select(x => x.GetMessage(CultureInfo.InvariantCulture)),
                Is.EquivalentTo(
                    new[]
                    {
                        "'MySvg.IAction.State' implements 'IAction.State', the GObject property 'state' of a GType interface, but the parent's property 'Svg.State' has that GObject name, and GLib takes it for 'IAction.State' (C# and GLib then read and write different properties): don't implement 'IActionImplementation' in a subclass of 'Svg'",
                        "'MyWidget.IAction.Name' implements 'IAction.Name', the GObject property 'name' of a GType interface, but the parent's property 'Widget.Name' has that GObject name, and GLib takes it for 'IAction.Name' (C# and GLib then read and write different properties): don't implement 'IActionImplementation' in a subclass of 'Widget'",
                    }
                ),
                string.Join("\n", diagnostics)
            );
        }

        // GI1112 of a class registered in C# that implements a GType
        // interface whose prerequisite (the T of its GInterface<T>) isn't a
        // parent of the class: g_type_add_interface_static() refuses it, so
        // the registration throws. ICellEditable : GInterface<Widget>.
        //
        // | class                                                  | GI1112 | why |
        // |--------------------------------------------------------|--------|-----|
        // | A : Object, ICellEditableImplementation                | A      | not a Widget |
        // | A : Widget, ICellEditableImplementation                | none   | a Widget |
        // | A : Box (a subclass of Widget), the same               | none   | the same |
        // | A : W, W : Widget registered in C#, the same           | none   | the same |
        // | A : Object, IListModelImplementation (GInterface<Object>) | none | an Object |
        // | a proxy class (not registered), the same as the first  | none   | GLib doesn't add the interface |
        // | A : B, B : Object, ICellEditableImplementation         | B      | A's follows from B's (fixing B's fixes it) |
        // | A : Object, IMine (IMine : GInterface<Widget>, no [GType]) | none | the runtime adds no interface without [GType] |
        // | A : Object, ICellEditableImplementation, IMine2 (IMine2 : ICellEditable) | A, of both | once: the runtime adds ICellEditable once (dropping only one leaves it, GI1106) |
        // | A : Object, IRootImplementation, INativeImplementation | A, of both | once: both need Widget (IRoot : INative) |
        // | A<T> : Object, ICellEditableImplementation (GI1005)    | none   | never registered |
        // | A : Object, IMine ([GType] IMine : GInterface<Widget>, GI1108) | none | GLib adds no interface of C# |
        // | A : Object, ICellEditableImplementation, ICellEditable | A, of both | once, of each declared interface: dropping only one leaves GI1106 |
        // | A : Object, IRootImplementation, INative               | A, of both | the same (and GI1106) |
        // | A : Object, three implementation interfaces of Widget  | A, of the three | a list |
        static readonly object[][] prerequisiteCases =
        [
            [
                "Object",
                "[GType] sealed partial class A : Object, ICellEditableImplementation { "
                    + CellEditable
                    + " }",
                "A",
            ],
            [
                "Widget",
                "[GType] sealed partial class A : GISharp.Lib.Gtk.Widget, ICellEditableImplementation { "
                    + CellEditable
                    + " }",
                "",
            ],
            [
                "Box",
                "[GType] sealed partial class A : GISharp.Lib.Gtk.Box, ICellEditableImplementation { "
                    + CellEditable
                    + " }",
                "",
            ],
            [
                "CSharpWidget",
                "[GType] partial class W : GISharp.Lib.Gtk.Widget { } [GType] sealed partial class A : W, ICellEditableImplementation { "
                    + CellEditable
                    + " }",
                "",
            ],
            [
                "ObjectPrerequisite",
                "[GType] sealed partial class A : Object, GISharp.Lib.Gio.IListModelImplementation { public GType DoGetItemType() => GType.Object; public uint DoGetNItems() => 0; public Object? DoGetItem(uint position) => null; }",
                "",
            ],
            [
                "Parent",
                "[GType] partial class B : Object, ICellEditableImplementation { "
                    + CellEditable
                    + " } [GType] sealed partial class A : B { }",
                "B",
            ],
            [
                "NoGType",
                "interface IMine : GISharp.Lib.GObject.GInterface<GISharp.Lib.Gtk.Widget> { } [GType] sealed partial class A : Object, IMine { }",
                "",
            ],
            [
                "Two",
                "#pragma warning disable CS0618\n interface IMine2 : GISharp.Lib.Gtk.ICellEditable { } [GType] sealed partial class A : Object, ICellEditableImplementation, IMine2 { "
                    + CellEditable
                    + " }",
                "A=GISharp.Lib.Gtk.ICellEditableImplementation+IMine2",
            ],
            [
                "RootAndNative",
                "[GType] sealed partial class A : Object, GISharp.Lib.Gtk.IRootImplementation, GISharp.Lib.Gtk.INativeImplementation { }",
                "A=GISharp.Lib.Gtk.IRootImplementation+GISharp.Lib.Gtk.INativeImplementation",
            ],
            [
                "UserGType",
                "[GType] interface IMine : GISharp.Lib.GObject.GInterface<GISharp.Lib.Gtk.Widget> { } [GType] sealed partial class A : Object, IMine { }",
                "",
            ],
            [
                "Redundant",
                "#pragma warning disable CS0618\n [GType] sealed partial class A : Object, ICellEditableImplementation, GISharp.Lib.Gtk.ICellEditable { "
                    + CellEditable
                    + " }",
                "A=GISharp.Lib.Gtk.ICellEditableImplementation+GISharp.Lib.Gtk.ICellEditable",
            ],
            [
                "RootAndNativeInterface",
                "[GType] sealed partial class A : Object, GISharp.Lib.Gtk.IRootImplementation, GISharp.Lib.Gtk.INative { }",
                "A=GISharp.Lib.Gtk.IRootImplementation+GISharp.Lib.Gtk.INative",
            ],
            [
                "Three",
                "#pragma warning disable CS0618\n [GType] sealed partial class A : Object, ICellEditableImplementation, GISharp.Lib.Gtk.IRootImplementation, GISharp.Lib.Gtk.INativeImplementation { "
                    + CellEditable
                    + " }",
                "A=GISharp.Lib.Gtk.ICellEditableImplementation+GISharp.Lib.Gtk.IRootImplementation+GISharp.Lib.Gtk.INativeImplementation",
            ],
            [
                "Generic",
                "[GType] sealed partial class A<T> : Object, ICellEditableImplementation { "
                    + CellEditable
                    + " }",
                "",
            ],
            [
                "Proxy",
                "class A : Object, ICellEditableImplementation { public A(IntPtr handle, Transfer ownership) : base(handle, ownership) { } "
                    + CellEditable
                    + " }",
                "",
            ],
        ];

        const string CellEditable =
            "bool GISharp.Lib.Gtk.ICellEditable.EditingCanceled { get; set; } public void DoEditingDone() { } public void DoRemoveWidget() { }";

        [TestCaseSource(nameof(prerequisiteCases))]
        public void TestPrerequisite(string row, string source, string expected)
        {
            var diagnostics = TestGTypeClassGenerator
                .RunWithRules(
                    Usings
                        + $$"""
                        using Object = GISharp.Lib.GObject.Object;
                        using ICellEditableImplementation = GISharp.Lib.Gtk.ICellEditableImplementation;

                        {{source}}
                        """
                )
                .Diagnostics;
            Assert.That(
                diagnostics.Where(x => x.Id.StartsWith("CS", StringComparison.Ordinal)),
                Is.Empty,
                row + "\n" + string.Join("\n", diagnostics)
            );
            Assert.That(
                diagnostics
                    .Where(x => x.Id == "GI1112")
                    .Select(x => x.GetMessage(CultureInfo.InvariantCulture)),
                Is.EquivalentTo(
                    expected == ""
                        ? Array.Empty<string>()
                        : expected
                            .Split(' ')
                            .Select(x =>
                                x.Contains('=')
                                    ? (x.Split('=')[0], x.Split('=')[1].Split('+'))
                                    : (x, new[] { "GISharp.Lib.Gtk.ICellEditableImplementation" })
                            )
                            .Select(x =>
                                (
                                    x.Item1,
                                    x.Item2.Length,
                                    List: x.Item2.Length < 2
                                        ? $"'{x.Item2[0]}'"
                                        : string.Join(", ", x.Item2[..^1].Select(y => $"'{y}'"))
                                            + $" and '{x.Item2[^1]}'"
                                )
                            )
                            .Select(x =>
                                $"'{x.Item1}' implements {x.List}, whose GType interfaces GLib adds only to a subclass of 'GISharp.Lib.Gtk.Widget' (their prerequisite): make '{x.Item1}' a subclass of 'GISharp.Lib.Gtk.Widget', or {(x.Length == 1 ? "don't implement" : "implement none of")} {x.List}"
                            )
                ),
                row + "\n" + string.Join("\n", diagnostics)
            );
        }

        // the attributes of GISharp.Runtime found by the attribute class's
        // name (as GTypeClassGenerator finds them, by GTypeModel): also those
        // of a second assembly with classes of the same names, which only
        // an extern alias reaches (lib::). The diagnostics of GTypeRules
        // (GI1xxx, GI12xx) and AD0001 (an analyzer's exception).
        //
        // | source                                                       | diagnostics | why |
        // |--------------------------------------------------------------|-------------|-----|
        // | [lib::GType(IsProxyForUnmanagedType = true)] [GType] class A  | none | the first [GType] by name, a proxy's: not registered in C# (no AD0001) |
        // | [lib::GType] partial class B, class K : B with [GProperty] P, static Q | GI1101 K, GI1201 Q | K is registered by B's [GType], which is B's own (no GI1109); GI1101 of K's implicit constructor, as of any parent with [GType] |
        // | [GType] class A, [lib::GProperty] static S, [lib::GSignal] internal event | GI1201 S, GI1206 E | the same as of [GProperty] and [GSignal] |
        // | class C : lib::GISharp.Lib.GObject.Object, [GProperty] static Q | GI1101 C (of its constructor), GI1201 Q | the same as of a subclass of Object (ObjectReal) |
        // | [GType] class C : lib::GISharp.Lib.GObject.Object, [GProperty] static Q | GI1102 C, GI1201 Q | registered as a subclass of Object (no GI1109), whose constructors the lib::Object lacks: none is generated |
        // | class C : Object, [GProperty] static Q                         | GI1101 C (of its constructor), GI1201 Q | (ObjectReal) |
        static readonly object[][] attributeByNameCases =
        [
            [
                "ProxyFirst",
                """
                [lib::GISharp.Runtime.GType(IsProxyForUnmanagedType = true)]
                [GType]
                public partial class A : Object
                {
                    [GProperty] public int P { get; set; }
                }
                """,
                Array.Empty<string>(),
            ],
            [
                "ParentByName",
                """
                [lib::GISharp.Runtime.GType]
                public partial class B : Object { }
                public class K : B
                {
                    [GProperty] public int P { get; set; }
                    [GProperty] public static int Q { get; set; }
                }
                """,
                new string[]
                {
                    "GI1101: 'K' has [GType] only by inheriting that of 'B': the runtime registers a class defined in C# only by its own [GType], with the code generated for it; add [GType] (and make it, and any class that it is nested in, partial)",
                },
            ],
            [
                "PropertyAndSignalByName",
                """
                [GType]
                public partial class A : Object
                {
                    [lib::GISharp.Runtime.GProperty] public static int S { get; set; }
                    [lib::GISharp.Runtime.GSignal] internal event Action? E;
                }
                """,
                new string[]
                {
                    "GI1201: 'S' has [GProperty], but it is static: a GObject property is a public instance property, not an indexer, or an explicit implementation of an interface's property (the runtime doesn't register a property that is not public, and can't get or set a static one or an indexer)",
                    "GI1206: The event 'E' has [GSignal], but it is not a public field-like instance event, which GLib's signal calls: declare it 'public event' with no add and remove accessors, and not static, abstract, extern or partial",
                },
            ],
            [
                "ObjectByName",
                """
                public class C : lib::GISharp.Lib.GObject.Object
                {
                    [GProperty] public static int Q { get; set; }
                }
                """,
                new[]
                {
                    "GI1101: 'C' is a subclass of Object without [GType] of its own, which a class defined in C# needs, for its constructors and its [GProperty] and [GSignal] members; add [GType]",
                    "GI1201: 'Q' has [GProperty], but it is static: a GObject property is a public instance property, not an indexer, or an explicit implementation of an interface's property (the runtime doesn't register a property that is not public, and can't get or set a static one or an indexer)",
                },
            ],
            [
                "ObjectByNameGType",
                """
                [GType]
                public partial class C : lib::GISharp.Lib.GObject.Object
                {
                    [GProperty] public static int Q { get; set; }
                }
                """,
                new[]
                {
                    "GI1102: This constructor of 'C' chains to 'GISharp.Lib.GObject.Object.Object()', which creates an object of the parent's GType (or none); chain to base(PropertyValues), as base(PropertyValues.Empty), or to another constructor of 'C'",
                    "GI1201: 'Q' has [GProperty], but it is static: a GObject property is a public instance property, not an indexer, or an explicit implementation of an interface's property (the runtime doesn't register a property that is not public, and can't get or set a static one or an indexer)",
                },
            ],
            [
                "ObjectReal",
                """
                public class C : Object
                {
                    [GProperty] public static int Q { get; set; }
                }
                """,
                new[]
                {
                    "GI1101: 'C' is a subclass of Object without [GType] of its own, which a class defined in C# needs, for its constructors and its [GProperty] and [GSignal] members; add [GType]",
                    "GI1201: 'Q' has [GProperty], but it is static: a GObject property is a public instance property, not an indexer, or an explicit implementation of an interface's property (the runtime doesn't register a property that is not public, and can't get or set a static one or an indexer)",
                },
            ],
        ];

        [TestCaseSource(nameof(attributeByNameCases))]
        public void TestAttributeByName(string row, string source, string[] expected)
        {
            var lib = TestGTypeClassGenerator
                .Library(
                    """
                    namespace GISharp.Lib.GObject
                    {
                        public class Object { }
                    }
                    namespace GISharp.Runtime
                    {
                        public sealed class GTypeAttribute : System.Attribute
                        {
                            public GTypeAttribute(string? name = null) { }
                            public bool IsProxyForUnmanagedType { get; init; }
                        }
                        public sealed class GPropertyAttribute : System.Attribute
                        {
                            public GPropertyAttribute(string? name = null) { }
                        }
                        public sealed class GSignalAttribute : System.Attribute
                        {
                            public GSignalAttribute(string? name = null) { }
                        }
                    }
                    """
                )
                .WithAliases(["lib"]);
            var diagnostics = TestGTypeClassGenerator
                .RunWithRules(
                    "extern alias lib;\n"
                        + Usings
                        + $$"""
                        using Object = GISharp.Lib.GObject.Object;

                        namespace Ns
                        {
                            {{source}}
                        }
                        """,
                    [lib]
                )
                .Diagnostics;
            Assert.That(
                diagnostics.Where(x =>
                    x.Id.StartsWith("CS", StringComparison.Ordinal)
                    && x.Severity == DiagnosticSeverity.Error
                    // (of the generated code: of the lib::Object, which has
                    // no constructors that it calls)
                    && x.Location.SourceTree?.FilePath.EndsWith(".g.cs", StringComparison.Ordinal)
                        != true
                ),
                Is.Empty,
                row
            );
            Assert.That(
                diagnostics
                    .Where(x =>
                        x.Id.StartsWith("GI1", StringComparison.Ordinal) || x.Id == "AD0001"
                    )
                    .Select(x => $"{x.Id}: {x.GetMessage(CultureInfo.InvariantCulture)}"),
                Is.EquivalentTo(expected),
                row + "\n" + string.Join("\n", diagnostics)
            );
        }

        // GI1104 of the GType names of the types with [GType] (or that
        // inherit one) of a compilation, which GLib registers a name of
        // once: of a type that the runtime registers (an enum of int or
        // uint, or a subclass of Object), by its name that is valid
        // (GI1103), against the others of the compilation, the proxies of
        // the compilation and of the references, and GLib's fundamental
        // types and their subtypes then. In namespace Ns.
        //
        // | types                                              | GI1104      | why |
        // |----------------------------------------------------|-------------|-----|
        // | classes A and B, [GType("MyName")]                 | A, B        | the same name |
        // | class A and enum E, [GType("MyName")]              | A, E        | the same |
        // | enum E, [GType("GObject")]                         | E (proxy)   | the name of a proxy of a reference (Object) |
        // | proxy P and enum E, [GType("Thing")]               | E (proxy)   | the name of a proxy of the compilation |
        // | enum E, [GType("gint")]                            | E (GLib)    | a fundamental type's |
        // | enum E, [GType("gpointer")]                        | E (GLib)    | the same |
        // | enum E, [GType("void")]                            | E (GLib)    | the same, of G_TYPE_NONE |
        // | enum E, [GType("GEnum")]                           | E (GLib)    | the same |
        // | enum E, [GType("GFlags")]                          | E (GLib)    | the same |
        // | enum E, [GType("GInterface")]                      | E (GLib)    | the same |
        // | enum E, [GType("gdouble")]                         | E (GLib)    | the same |
        // | enum E, [GType("gboolean")]                        | E (proxy)   | the same, also a proxy's of a reference (which is reported) |
        // | enum E, [GType("GTypePlugin")]                     | E (GLib)    | a subtype's of a fundamental type, which GLib registers then |
        // | class C, [GType("GValueArray")]                    | C (GLib)    | the same, of a class |
        // | class C, [GType("GTypeModule")]                    | C (GLib)    | GObject's, registered when first used (no proxy) |
        // | enum E, [GType("GValueArray")]                     | E (GLib)    | the same, of an enum |
        // | enum E, [GType("GParamInt")]                       | E (proxy)   | the same, also a proxy's of a reference |
        // | enum E, [GType("GType")]                           | E (proxy)   | the same, also a proxy's of a reference |
        // | class A and [Flags] enum F : uint, [GType("MyName")] | A, F      | registered, of uint |
        // | class A and interface I, [GType("MyName")]         | none        | I isn't registered |
        // | class O.A and enum O.E nested, [GType("Ns-O+E")]   | A, E        | O.E is registered by its name given |
        // | class A and struct S, [GType("MyName")]            | none        | S isn't registered (GI1108) |
        // | class A and enum L : long, [GType("MyName")]       | none        | L isn't registered (GI1105) |
        // | class A and class C (not Object), [GType("MyName")] | none       | C isn't registered (GI1108) |
        // | struct S, [GType("GObject")]                       | none        | the same (GI1108) |
        // | enum E : long, [GType("gint")]                     | none        | the same (GI1105) |
        // | class Sub of N ([GType]), enum E [GType("Ns-Sub")] | E, Sub      | Sub is registered by N's [GType], by its runtime name |
        // | generic class G and enum E, [GType("Same")]        | E, G        | the same name, given |
        // | classes A and B, [GType("my name")]                | none        | not a valid name (GI1103) |
        static readonly object[][] duplicateNameByTypes =
        [
            [
                "TwoClasses",
                "[GType(\"MyName\")] sealed partial class A : Object { } [GType(\"MyName\")] sealed partial class B : Object { }",
                new[] { "A", "B" },
            ],
            [
                "ClassAndEnum",
                "[GType(\"MyName\")] sealed partial class A : Object { } [GType(\"MyName\")] enum E { X }",
                new[] { "A", "E" },
            ],
            ["ProxyOfReference", "[GType(\"GObject\")] enum E { X }", new[] { "E (proxy)" }],
            [
                "ProxyOfCompilation",
                "[GType(\"Thing\", IsProxyForUnmanagedType = true)] enum P { X } [GType(\"Thing\")] enum E { X }",
                new[] { "E (proxy)" },
            ],
            ["FundamentalInt", "[GType(\"gint\")] enum E { X }", new[] { "E (GLib)" }],
            ["FundamentalPointer", "[GType(\"gpointer\")] enum E { X }", new[] { "E (GLib)" }],
            ["FundamentalVoid", "[GType(\"void\")] enum E { X }", new[] { "E (GLib)" }],
            ["FundamentalEnum", "[GType(\"GEnum\")] enum E { X }", new[] { "E (GLib)" }],
            ["FundamentalFlags", "[GType(\"GFlags\")] enum E { X }", new[] { "E (GLib)" }],
            ["FundamentalInterface", "[GType(\"GInterface\")] enum E { X }", new[] { "E (GLib)" }],
            ["FundamentalDouble", "[GType(\"gdouble\")] enum E { X }", new[] { "E (GLib)" }],
            ["FundamentalProxy", "[GType(\"gboolean\")] enum E { X }", new[] { "E (proxy)" }],
            ["GLibPlugin", "[GType(\"GTypePlugin\")] enum E { X }", new[] { "E (GLib)" }],
            [
                "GLibClass",
                "[GType(\"GValueArray\")] sealed partial class C : Object { }",
                new[] { "C (GLib)" },
            ],
            ["GLibValueArray", "[GType(\"GValueArray\")] enum E { X }", new[] { "E (GLib)" }],
            [
                "GLibRegex",
                "[GType(\"GRegex\")] sealed partial class C : Object { }",
                new[] { "C (GLib)" },
            ],
            [
                "GLibUri",
                "[GType(\"GUri\")] sealed partial class C : Object { }",
                new[] { "C (GLib)" },
            ],
            [
                "GLibDate",
                "[GType(\"GDate\")] sealed partial class C : Object { }",
                new[] { "C (GLib)" },
            ],
            [
                "GLibTypeModule",
                "[GType(\"GTypeModule\")] sealed partial class C : Object { }",
                new[] { "C (GLib)" },
            ],
            ["GLibParamInt", "[GType(\"GParamInt\")] enum E { X }", new[] { "E (proxy)" }],
            ["GLibGType", "[GType(\"GType\")] enum E { X }", new[] { "E (proxy)" }],
            [
                "FlagsUInt",
                "[GType(\"MyName\")] sealed partial class A : Object { } [GType(\"MyName\"), Flags] enum F : uint { X = 1 }",
                new[] { "A", "F" },
            ],
            [
                "Interface",
                "[GType(\"MyName\")] sealed partial class A : Object { } [GType(\"MyName\")] interface I { }",
                Array.Empty<string>(),
            ],
            [
                "Nested",
                "static class O { [GType(\"Ns-O+E\")] public sealed partial class A : Object { } [GType(\"Ns-O+E\")] public enum E { X } }",
                new[] { "A", "E" },
            ],
            [
                "Struct",
                "[GType(\"MyName\")] sealed partial class A : Object { } [GType(\"MyName\")] struct S { }",
                Array.Empty<string>(),
            ],
            [
                "LongEnum",
                "[GType(\"MyName\")] sealed partial class A : Object { } [GType(\"MyName\")] enum L : long { X }",
                Array.Empty<string>(),
            ],
            [
                "NotObject",
                "[GType(\"MyName\")] sealed partial class A : Object { } [GType(\"MyName\")] sealed class C { }",
                Array.Empty<string>(),
            ],
            ["StructOfProxyName", "[GType(\"GObject\")] struct S { }", Array.Empty<string>()],
            [
                "LongEnumOfFundamentalName",
                "[GType(\"gint\")] enum E : long { X }",
                Array.Empty<string>(),
            ],
            [
                "Inherited",
                "[GType] partial class N : Object { } class Sub : N { public Sub(IntPtr h, Transfer t) : base(h, t) { } } [GType(\"Ns-Sub\")] enum E { X }",
                Array.Empty<string>(),
            ],
            [
                "Generic",
                "[GType(\"Same\")] partial class G<T> : Object { public G(IntPtr h, Transfer t) : base(h, t) { } } [GType(\"Same\")] enum E { X }",
                new[] { "E", "G" },
            ],
            [
                "InvalidName",
                "[GType(\"my name\")] sealed partial class A : Object { } [GType(\"my name\")] sealed partial class B : Object { }",
                Array.Empty<string>(),
            ],
        ];

        [TestCaseSource(nameof(duplicateNameByTypes))]
        public void TestDuplicateNameByTypes(string row, string source, string[] expected)
        {
            var diagnostics = TestGTypeClassGenerator
                .RunWithRules(
                    Usings
                        + $$"""
                        using Object = GISharp.Lib.GObject.Object;

                        namespace Ns
                        {
                            {{source}}
                        }
                        """
                )
                .Diagnostics;
            // (of source that compiles)
            Assert.That(
                diagnostics.Where(x => x.Id.StartsWith("CS", StringComparison.Ordinal)),
                Is.Empty,
                row
            );
            // (by the type, and the message: of a proxy, or of a fundamental
            // type, whose whole messages are checked)
            var actual = diagnostics
                .Where(x => x.Id == "GI1104")
                .Select(x =>
                {
                    var type = x
                        .Location.SourceTree!.GetRoot()
                        .FindToken(x.Location.SourceSpan.Start)
                        .Parent!.AncestorsAndSelf()
                        .OfType<Microsoft.CodeAnalysis.CSharp.Syntax.BaseTypeDeclarationSyntax>()
                        .First()
                        .Identifier.Text;
                    var message = x.GetMessage(CultureInfo.InvariantCulture);
                    var args = message.Split('\'');
                    // (of the type, e.g. Ns.G<T> or Ns.O.E)
                    Assert.That(args[3], Does.StartWith("Ns.").And.Contain(type), row);
                    if (message.Contains("a type of GLib,", StringComparison.Ordinal))
                    {
                        Assert.That(
                            message,
                            Is.EqualTo(
                                $"The GType name '{args[1]}' of '{args[3]}' is the name of a type of GLib, which registers a name only once: give '{args[3]}' another name, such as [GType(\"My{args[1]}\")]"
                            ),
                            row
                        );
                        return $"{type} (GLib)";
                    }
                    Assert.That(
                        message,
                        Is.EqualTo(
                            $"The GType name '{args[1]}' of '{args[3]}' is also the name of '{args[5]}': GLib registers a name only once"
                        ),
                        row
                    );
                    return args[5].StartsWith("Ns.", StringComparison.Ordinal) && args[5] != "Ns.P"
                        ? type
                        : $"{type} (proxy)";
                })
                .ToArray();
            Assert.That(
                actual,
                Is.EquivalentTo(expected),
                row + "\n" + string.Join("\n", diagnostics)
            );
        }

        // GI1104 of the GType names of the types of a reference (in
        // namespace Lib, of a library that uses GISharp): of its proxies and
        // the types that the runtime registers (by GTypeModel), against an
        // enum E of the compilation with the same name.
        //
        // | of the reference                                   | GI1104 of E | why |
        // |----------------------------------------------------|-------------|-----|
        // | [GType("MyName")] class A : Object                 | Lib.A       | registered |
        // | [GType("MyName")] enum F                           | Lib.F       | the same |
        // | [GType("MyName", IsProxyForUnmanagedType)] enum P  | Lib.P       | of a proxy |
        // | [GType] class N : Object, class Sub : N ("Lib-Sub") | Lib.Sub    | Sub is registered by N's [GType], by its runtime name |
        // | [GType("MyName")] class G<T> : Object             | Lib.G<T>    | registered, by the name given |
        // | [GType("MyName")] struct S                         | none        | S isn't registered |
        // | [GType("MyName")] enum L : long                    | none        | the same |
        // | [GType("MyName")] interface I                      | none        | the same |
        // | [GType("MyName")] class C (not Object)             | none        | the same |
        static readonly object[][] duplicateNameOfReferences =
        [
            [
                "Class",
                "[GType(\"MyName\")] public sealed partial class A : Object { }",
                "MyName",
                "Lib.A",
            ],
            ["Enum", "[GType(\"MyName\")] public enum F { X }", "MyName", "Lib.F"],
            [
                "Proxy",
                "[GType(\"MyName\", IsProxyForUnmanagedType = true)] public enum P { X }",
                "MyName",
                "Lib.P",
            ],
            [
                "Inherited",
                "[GType] public partial class N : Object { } public class Sub : N { public Sub(IntPtr h, Transfer t) : base(h, t) { } }",
                "Lib-Sub",
                "Lib.Sub",
            ],
            [
                "Generic",
                "[GType(\"MyName\")] public partial class G<T> : Object { public G(IntPtr h, Transfer t) : base(h, t) { } }",
                "MyName",
                "Lib.G<T>",
            ],
            ["Struct", "[GType(\"MyName\")] public struct S { }", "MyName", null!],
            ["LongEnum", "[GType(\"MyName\")] public enum L : long { X }", "MyName", null!],
            ["Interface", "[GType(\"MyName\")] public interface I { }", "MyName", null!],
            ["NotObject", "[GType(\"MyName\")] public sealed class C { }", "MyName", null!],
        ];

        [TestCaseSource(nameof(duplicateNameOfReferences))]
        public void TestDuplicateNameOfReferences(
            string row,
            string library,
            string name,
            string? expected
        )
        {
            var lib = TestGTypeClassGenerator.Library(
                Usings
                    + $$"""
                    using Object = GISharp.Lib.GObject.Object;

                    namespace Lib
                    {
                        {{library}}
                    }
                    """
            );
            var diagnostics = TestGTypeClassGenerator
                .RunWithRules(
                    Usings
                        + $$"""
                        namespace Ns
                        {
                            [GType("{{name}}")]
                            enum E { X }
                        }
                        """,
                    [lib]
                )
                .Diagnostics;
            Assert.That(
                diagnostics.Where(x =>
                    x.Id.StartsWith("CS", StringComparison.Ordinal)
                    && x.Severity == DiagnosticSeverity.Error
                ),
                Is.Empty,
                row
            );
            Assert.That(
                diagnostics
                    .Where(x => x.Id == "GI1104")
                    .Select(x => x.GetMessage(CultureInfo.InvariantCulture)),
                Is.EquivalentTo(
                    expected is null
                        ? []
                        : new[]
                        {
                            $"The GType name '{name}' of 'Ns.E' is also the name of '{expected}': GLib registers a name only once",
                        }
                ),
                row + "\n" + string.Join("\n", diagnostics)
            );
        }

        // GI1104 of a reference (Lib1) whose class Sub, registered by the
        // [GType] of its parent Lib0.N, is of another reference (Lib0): of a
        // compilation without Lib0, which can't tell, none; of one with it,
        // GI1104; and then of one without it, none again, though they share
        // the reference to Lib1 (as the compilations of a project in the IDE
        // do)
        [Test]
        public void TestDuplicateNameOfReferenceOfParentLater()
        {
            var lib0 = TestGTypeClassGenerator.Library(
                Usings
                    + """
                    using Object = GISharp.Lib.GObject.Object;

                    namespace Lib0
                    {
                        [GType]
                        public partial class N : Object { }
                    }
                    """,
                "Lib0"
            );
            var lib1 = TestGTypeClassGenerator.Library(
                Usings
                    + """
                    namespace Lib1
                    {
                        public class Sub : Lib0.N
                        {
                            public Sub(IntPtr handle, Transfer ownership)
                                : base(handle, ownership) { }
                        }
                    }
                    """,
                "Lib1",
                lib0
            );
            var source =
                Usings
                + """
                    namespace Ns
                    {
                        [GType("Lib1-Sub")]
                        enum E { X }
                    }
                    """;
            string[] DuplicateNames(MetadataReference[] references) =>
                [
                    .. TestGTypeClassGenerator
                        .RunWithRules(source, references)
                        .Diagnostics.Where(x => x.Id == "GI1104")
                        .Select(x => x.GetMessage(CultureInfo.InvariantCulture)),
                ];
            Assert.That(DuplicateNames([lib1]), Is.Empty);
            Assert.That(
                DuplicateNames([lib1, lib0]),
                Is.EqualTo(
                    new[]
                    {
                        "The GType name 'Lib1-Sub' of 'Ns.E' is also the name of 'Lib1.Sub': GLib registers a name only once",
                    }
                )
            );
            Assert.That(DuplicateNames([lib1]), Is.Empty);
        }

        [Test]
        public void TestNotObject()
        {
            var diagnostics = Ids(
                Usings
                    + """
                    [GType]
                    sealed class A
                    {
                    }
                    """
            );
            Assert.That(diagnostics, Does.Contain("GI1108"));
        }

        [Test]
        public void TestPropertyNotRegistered()
        {
            var diagnostics = Run(
                Usings
                    + """
                    interface IFoo
                    {
                        [GProperty]
                        int Bar { get; }
                    }

                    [GType]
                    sealed partial class A : GISharp.Lib.GObject.Object, IFoo
                    {
                        [GProperty]
                        internal int Internal { get; set; }

                        [GProperty]
                        int IFoo.Bar => 0;
                    }
                    """
            );
            Assert.That(
                diagnostics.Where(x => x.StartsWith("GI12", StringComparison.Ordinal)),
                Is.EqualTo(
                    new[]
                    {
                        "GI1201: 'Internal' has [GProperty], but it is not public: a GObject property is a public instance property, not an indexer, or an explicit implementation of an interface's property (the runtime doesn't register a property that is not public, and can't get or set a static one or an indexer)",
                        "GI1212: 'IFoo.Bar' is a GObject property by its [GProperty], and it implements 'IFoo.Bar', of an interface without [GType], which has no GObject property for GLib to override; remove its [GProperty]",
                    }
                )
            );
        }

        // GI1202: the type of a [GProperty], by the ParamSpec that the
        // runtime makes for it (GTypeModel.ParamKindOf()), or none:
        //
        // | type                                  | ParamSpec | GI1202 |
        // |---------------------------------------|-----------|--------|
        // | bool                                  | Boolean   | no     |
        // | sbyte; byte                           | Char; UChar | no   |
        // | int; uint                             | Int; UInt | no     |
        // | long; ulong                           | Int64; UInt64 | no |
        // | float; double                         | Float; Double | no |
        // | CLong; CULong                         | Long; ULong | no   |
        // | string, Utf8, Filename                | String    | no     |
        // | ByteString                            | none      | yes (the runtime converts no gchararray to it, either way) |
        // | IntPtr, nint                          | Pointer   | no     |
        // | GType                                 | GType     | no     |
        // | Variant                               | Variant   | no     |
        // | Object, its subclass with [GType]     | Object    | no     |
        // | a subclass by a parent's [GType]      | Object    | no     |
        // | a proxy's subclass of Boxed (also a   | Boxed     | no     |
        // | generic one, e.g. Array<T>)           |           |        |
        // | Value (a proxy struct)                | none      | yes (can't be NULL, which a GValue property can be) |
        // | another proxy struct (PollFD)         | Boxed     | no     |
        // | a generic type without [GType] of a   | the proxy's | no   |
        // | proxy (e.g. Strv<T>, of Object)       |           |        |
        // | [GType] enum of int or uint, a proxy  | Enum      | no     |
        // | the same, with [Flags]                | Flags     | no     |
        // | [GType] enum of long (GI1105 too)     | none      | yes    |
        // | [GType] struct of C#                  | none      | yes    |
        // | [GType] subclass of Boxed of C#       | none      | yes    |
        // | enum without [GType] (also generated) | none      | yes    |
        // | a subclass without a GType (also of a | none      | yes    |
        // | parent with a name in [GType])        |           |        |
        // | int?, short, char, int[], object      | none      | yes    |
        // | an interface, ParamSpec, Boxed, Enum  | none      | yes    |
        static readonly object[][] propertyTypeCases =
        [
            ["Bool", "bool", false],
            ["SByte", "sbyte", false],
            ["Byte", "byte", false],
            ["Int", "int", false],
            ["UInt", "uint", false],
            ["Long", "long", false],
            ["ULong", "ulong", false],
            ["Float", "float", false],
            ["Double", "double", false],
            ["CLong", "System.Runtime.InteropServices.CLong", false],
            ["CULong", "System.Runtime.InteropServices.CULong", false],
            ["String", "string?", false],
            ["Utf8", "Utf8?", false],
            ["Filename", "Filename?", false],
            ["ByteString", "ByteString?", true],
            ["IntPtr", "IntPtr", false],
            ["NInt", "nint", false],
            ["GType", "GType", false],
            ["Variant", "GISharp.Lib.GLib.Variant?", false],
            ["Object", "GISharp.Lib.GObject.Object?", false],
            ["Own", "C?", false],
            ["Inherited", "Sub?", false],
            ["ProxyObject", "GISharp.Lib.Gio.Cancellable?", false],
            ["ProxyBoxed", "GISharp.Lib.GLib.Bytes?", false],
            ["Value", "Value", true],
            ["ProxyStruct", "GISharp.Lib.GLib.PollFD", false],
            ["GenericOfProxy", "GISharp.Lib.GLib.Strv<Utf8>?", false],
            ["GenericProxyBoxed", "GISharp.Lib.GLib.Array<int>?", false],
            ["GenericOfObject", "Gen<int>?", false],
            ["Enum", "MyEnum", false],
            ["EnumUInt", "MyUInt", false],
            ["Flags", "MyFlags", false],
            ["ProxyEnum", "GISharp.Lib.Gio.FileType", false],
            ["ProxyFlags", "GISharp.Lib.Gio.ApplicationFlags", false],
            // (next to GI1105 of the enum: TestEnumTypeOfProperty)
            ["EnumLong", "MyLong", true],
            ["Struct", "MyStruct", true],
            ["BoxedOfCSharp", "MyBoxed?", true],
            ["EnumNoGType", "NoGType", true],
            ["NoGType", "Wrap?", true],
            ["Named", "OfNamed?", true],
            ["FlagsNoGType", "ParamFlags", true],
            ["Nullable", "int?", true],
            ["Short", "short", true],
            ["Char", "char", true],
            ["Array", "int[]?", true],
            ["SystemObject", "object?", true],
            ["Interface", "GISharp.Lib.Gio.IFile?", true],
            ["ParamSpec", "ParamSpec?", true],
            ["Boxed", "Boxed?", true],
            ["SystemEnum", "System.Enum?", true],
        ];

        [TestCaseSource(nameof(propertyTypeCases))]
        public void TestPropertyType(string row, string type, bool expected)
        {
            var diagnostics = Run(
                Usings
                    + $$"""
                    [GType] enum MyEnum { A }
                    [GType] enum MyUInt : uint { A }
                    [GType, Flags] enum MyFlags { A = 1 }
                    [GType] enum MyLong : long { A }
                    [GType] struct MyStruct { }
                    [GType] sealed class MyBoxed : Boxed { MyBoxed() : base(IntPtr.Zero) { } }
                    enum NoGType { A }

                    class Wrap : GISharp.Lib.GObject.Object
                    {
                        public Wrap(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }

                    [GType("Named")]
                    partial class Named : GISharp.Lib.GObject.Object { }

                    class OfNamed : Named
                    {
                        public OfNamed(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }

                    sealed class Gen<T> : GISharp.Lib.GObject.Object
                    {
                        public Gen(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }

                    [GType]
                    partial class Parent : GISharp.Lib.GObject.Object { }

                    sealed class Sub : Parent
                    {
                        public Sub(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }

                    [GType]
                    sealed partial class C : GISharp.Lib.GObject.Object
                    {
                        [GProperty]
                        public {{type}} P { get; set; }
                    }
                    """
            );
            Assert.That(
                diagnostics.Where(x => x.StartsWith("CS", StringComparison.Ordinal)),
                Is.Empty,
                row
            );
            Assert.That(
                diagnostics.Where(x => x.StartsWith("GI1202", StringComparison.Ordinal)),
                expected
                    ? Has.Exactly(1)
                        .Contains(
                            "' of the property 'P' is not one that the runtime makes a GObject property of"
                        )
                    : Is.Empty,
                row + "\n" + string.Join("\n", diagnostics)
            );
        }

        // the whole message of GI1202, whose advice for ByteString and Value
        // names the types to use instead
        [TestCase("ByteString?", "GISharp.Runtime.ByteString?")]
        [TestCase("Value", "GISharp.Lib.GObject.Value")]
        public void TestPropertyTypeMessage(string declared, string type)
        {
            var diagnostics = TestGTypeClassGenerator
                .RunWithRules(
                    Usings
                        + $$"""
                        [GType]
                        sealed partial class Typed : GISharp.Lib.GObject.Object
                        {
                            [GProperty]
                            public {{declared}} P { get; set; }
                        }
                        """
                )
                .Diagnostics;
            Assert.That(
                diagnostics.Select(x => $"{x.Id}: {x.GetMessage(CultureInfo.InvariantCulture)}"),
                Is.EqualTo(
                    new[]
                    {
                        $"GI1202: The type '{type}' of the property 'P' is not one that the runtime makes a GObject property of: a subclass of Object with a GType, a proxy of a boxed type or an enum with [GType] of int or uint (of a proxy, one with IsProxyForUnmanagedType = true needs a static _GType field of its GType that isn't public, as a binding's: in the type, of an enum in the static class <enum>Extensions (<enum>Domain, of an error domain), of a generic class in its parent, a proxy with [GType] (a generic struct or interface can't be one)), or one of bool, sbyte, byte, int, uint, long, ulong, float, double, CLong, CULong, string, Utf8, Filename, IntPtr, GType and Variant (not ByteString, which the runtime converts to no gchararray: use Utf8 or Filename; not Value, which can't be the NULL that a GValue property can be: use Variant, or the type of its values)",
                    }
                )
            );
        }

        // GI1214: the default value of the ParamSpec that the runtime makes
        // for a [GProperty] (of its [DefaultValue], or else 0), which GLib
        // takes of the property's type only:
        //
        // | the property's ParamSpec   | [DefaultValue]                   | GI1214           |
        // |----------------------------|----------------------------------|------------------|
        // | of a number, bool, string  | none, or null                    | no               |
        // |                            | a constant of the type           | no               |
        // |                            | a constant of another type       | yes, its type    |
        // |                            | (Type, string)                   | yes, converted   |
        // | of a float or double       | NaN (as any constant expression) | yes, NaN         |
        // |                            | an infinity, -0.0                | no               |
        // | of CLong, CULong, Variant  | any (the runtime gives 0, null:  | no (GI1215)      |
        // |                            | TestNoEffect)                    |                  |
        // | of an enum                 | a value of the enum              | no               |
        // |                            | none, of an enum with 0          | no               |
        // |                            | none, of an enum without 0       | yes, not a value |
        // |                            | a number of the enum, not a value| yes, not a value |
        // |                            | a constant of another type       | yes, its type    |
        // | of flags                   | none, or of their bits           | no               |
        // |                            | of other bits                    | yes, other bits  |
        // | of a pointer, GType, boxed | any (the runtime ignores it)     | no               |
        // | type or object             |                                  |                  |
        // | an override, or of a GType | any (GLib overrides it, and the  | no               |
        // | interface's property       | runtime makes no ParamSpec)      |                  |
        static readonly object[][] defaultValueCases =
        [
            ["Int", "int", "", null!],
            ["IntOfNull", "int", "DefaultValue(null)", null!],
            ["IntOfInt", "int", "DefaultValue(1)", null!],
            ["IntOfLong", "int", "DefaultValue(1L)", "type long int"],
            ["IntOfShort", "int", "DefaultValue((short)1)", "type short int"],
            ["SByteOfChar", "sbyte", "DefaultValue('a')", "type char sbyte"],
            ["LongOfInt", "long", "DefaultValue(1)", "type int long"],
            ["LongOfLong", "long", "DefaultValue(1L)", null!],
            ["UIntOfUInt", "uint", "DefaultValue(1u)", null!],
            ["UIntOfInt", "uint", "DefaultValue(1)", "type int uint"],
            ["ULongOfULong", "ulong", "DefaultValue(1ul)", null!],
            ["SByteOfSByte", "sbyte", "DefaultValue((sbyte)1)", null!],
            ["ByteOfByte", "byte", "DefaultValue((byte)1)", null!],
            ["ByteOfInt", "byte", "DefaultValue(1)", "type int byte"],
            ["FloatOfFloat", "float", "DefaultValue(1f)", null!],
            ["FloatOfDouble", "float", "DefaultValue(1.0)", "type double float"],
            ["DoubleOfDouble", "double", "DefaultValue(1.0)", null!],
            ["DoubleOfNaN", "double", "DefaultValue(double.NaN)", "nan"],
            ["DoubleOfInfinity", "double", "DefaultValue(double.PositiveInfinity)", null!],
            ["FloatOfNaN", "float", "DefaultValue(float.NaN)", "nan"],
            ["FloatOfInfinity", "float", "DefaultValue(float.NegativeInfinity)", null!],
            ["DoubleOfZeroByZero", "double", "DefaultValue(0.0 / 0.0)", "nan"],
            ["DoubleOfMinusNaN", "double", "DefaultValue(-double.NaN)", "nan"],
            ["FloatOfDoubleNaN", "float", "DefaultValue((float)double.NaN)", "nan"],
            ["DoubleOfMinusZero", "double", "DefaultValue(-0.0)", null!],
            ["DoubleOfInt", "double", "DefaultValue(1)", "type int double"],
            ["BoolOfBool", "bool", "DefaultValue(true)", null!],
            ["StringOfString", "string?", "DefaultValue(\"x\")", null!],
            ["StringOfNull", "string?", "DefaultValue(null)", null!],
            ["StringOfInt", "string?", "DefaultValue(1)", "type int string"],
            ["Utf8OfString", "Utf8?", "DefaultValue(\"x\")", null!],
            ["FilenameOfString", "Filename?", "DefaultValue(\"x\")", null!],
            ["IntOfArray", "int", "DefaultValue(new[] { 1 })", "type int[] int"],
            ["Converted", "int", "DefaultValue(typeof(int), \"1\")", "converted int"],
            ["CLong", "System.Runtime.InteropServices.CLong", "", null!],
            ["CLongOfInt", "System.Runtime.InteropServices.CLong", "DefaultValue(1)", null!],
            ["CLongOfEnum", "System.Runtime.InteropServices.CLong", "DefaultValue(E.A)", null!],
            [
                "CULongOfType",
                "System.Runtime.InteropServices.CULong",
                "DefaultValue(typeof(int))",
                null!,
            ],
            ["VariantOfNull", "GISharp.Lib.GLib.Variant?", "DefaultValue(null)", null!],
            ["VariantOfString", "GISharp.Lib.GLib.Variant?", "DefaultValue(\"x\")", null!],
            ["Enum", "E", "", null!],
            ["EnumOfValue", "E", "DefaultValue(E.B)", null!],
            ["EnumOfInt", "E", "DefaultValue(1)", "type int Ns.E"],
            ["EnumOfNumber", "E", "DefaultValue((E)5)", "enum 5 Ns.E"],
            ["EnumWithoutZero", "NoZero", "", "enum 0 Ns.NoZero"],
            ["EnumWithoutZeroOfNull", "NoZero", "DefaultValue(null)", "enum 0 Ns.NoZero"],
            ["EnumWithoutZeroOfValue", "NoZero", "DefaultValue(NoZero.One)", null!],
            ["EnumUIntOfValue", "U", "DefaultValue(U.Max)", null!],
            ["EnumUIntOfNumber", "U", "DefaultValue((U)1)", "enum 1 Ns.U"],
            [
                "ProxyEnumOfValue",
                "GISharp.Lib.Gio.FileType",
                "DefaultValue(GISharp.Lib.Gio.FileType.Directory)",
                null!,
            ],
            ["Flags", "Fl", "", null!],
            ["FlagsOfBits", "Fl", "DefaultValue(Fl.A | Fl.B)", null!],
            ["FlagsOfOtherBits", "Fl", "DefaultValue((Fl)5)", "flags 5 Ns.Fl"],
            ["FlagsOfHighBit", "Fl", "DefaultValue((Fl)int.MinValue)", "flags -2147483648 Ns.Fl"],
            ["Pointer", "IntPtr", "DefaultValue(1)", null!],
            ["GType", "GType", "DefaultValue(1)", null!],
            ["Object", "GISharp.Lib.GObject.Object?", "DefaultValue(1)", null!],
            ["Boxed", "GISharp.Lib.GLib.Bytes?", "DefaultValue(1)", null!],
        ];

        [TestCaseSource(nameof(defaultValueCases))]
        public void TestDefaultValue(string row, string type, string attribute, string? expected)
        {
            var diagnostics = Run(
                Usings
                    + $$"""
                    namespace Ns
                    {
                        [GType] public enum E { A, B }
                        [GType] public enum NoZero { One = 1 }
                        [GType] public enum U : uint { Max = uint.MaxValue }
                        [GType, Flags] public enum Fl { A = 1, B = 2 }

                        [GType]
                        sealed partial class C : GISharp.Lib.GObject.Object
                        {
                            [GProperty{{(attribute == "" ? "" : ", " + attribute)}}]
                            public {{type}} P { get; set; }
                        }
                    }
                    """
            );
            Assert.That(
                diagnostics.Where(x => x.StartsWith("CS", StringComparison.Ordinal)),
                Is.Empty,
                row
            );
            var messages = new System.Collections.Generic.Dictionary<string, string>
            {
                ["type"] =
                    "GI1214: The [DefaultValue] of the property 'P' is a '{0}', not a '{1}': the runtime takes a default value of the property's type only",
                ["converted"] =
                    "GI1214: The [DefaultValue] of the property 'P' is a string to convert, not a constant of its type '{0}': the runtime takes what the string converts to, or nothing (the type's default) if it doesn't convert; give a constant, as [DefaultValue(value)]",
                ["enum"] =
                    "GI1214: The default value of the property 'P', {0}, is not a value of the enum '{1}': GLib makes no property of it; give the property [DefaultValue] of a value of '{1}', and initialize it to the same value, which GLib takes for a new object's (of a partial one, which the generator implements, [DefaultValue] alone, which the generator initializes it to)",
                ["flags"] =
                    "GI1214: The default value of the property 'P', {0}, has bits that no value of the flags '{1}' has: GLib makes no property of it",
                ["nan"] =
                    "GI1214: The [DefaultValue] of the property 'P' is NaN, which is in no range, so GLib makes no property of it: give a number, or remove [DefaultValue] (the default is 0)",
            };
            var words = expected?.Split(' ');
            Assert.That(
                diagnostics.Where(x => x.StartsWith("GI1214", StringComparison.Ordinal)),
                words is null
                    ? Is.Empty
                    : Is.EqualTo(
                        new[]
                        {
                            string.Format(
                                CultureInfo.InvariantCulture,
                                messages[words[0]],
                                words.Skip(1).ToArray()
                            ),
                        }
                    ),
                row + "\n" + string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestDefaultValueOfOverride()
        {
            // (GLib overrides the property by its name, with its ParamSpec:
            // the override's [DefaultValue] is not of a ParamSpec)
            var diagnostics = Run(
                Usings
                    + """
                    namespace Ns
                    {
                        [GType]
                        partial class A : GISharp.Lib.GObject.Object
                        {
                            [GProperty]
                            public virtual long P { get; set; }
                        }

                        [GType]
                        sealed partial class B : A
                        {
                            [DefaultValue(1)]
                            public override long P { get; set; }
                        }
                    }
                    """
            );
            Assert.That(Of(diagnostics, "GI1214"), Is.Empty, string.Join("\n", diagnostics));
        }

        [Test]
        public void TestConstruct()
        {
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    sealed partial class A : GISharp.Lib.GObject.Object
                    {
                        [GProperty(Construct = GPropertyConstruct.Only)]
                        public int NoSetter => 0;

                        [GProperty(Construct = GPropertyConstruct.Yes)]
                        public int Initialized { get; set; } = 3;

                        [GProperty]
                        public int NotConstruct { get; set; } = 3;

                        [GProperty(Construct = GPropertyConstruct.Only)]
                        public int Init { get; init; }

                        // (GLib doesn't set it: no setter)
                        [GProperty(Construct = GPropertyConstruct.Yes)]
                        public int GetOnly { get; } = 3;
                    }
                    """
            );
            Assert.That(
                diagnostics
                    .Where(x => x.StartsWith("GI120", StringComparison.Ordinal))
                    .Select(x => x[..6] + x.Split('\'')[1]),
                Is.EquivalentTo(new[] { "GI1203NoSetter", "GI1204Initialized", "GI1203GetOnly" }),
                string.Join("\n", diagnostics)
            );
        }

        // GI1203: a construct property (by [GProperty]'s Construct, which
        // ObjectClass compares with GPropertyConstruct.Yes and Only) without
        // a setter, which GLib can't set:
        //
        // | Construct            | accessors       | GI1203 |
        // |----------------------|-----------------|--------|
        // | none, No             | any             | no     |
        // | Yes, Only            | set, or init    | no     |
        // | Yes, Only            | get only        | yes    |
        // | another value        | get only        | no     |
        // | of an override       | get only        | no     |
        static readonly object[][] constructSetterCases =
        [
            ["None", "", "{ get; }", false],
            ["No", "(Construct = GPropertyConstruct.No)", "{ get; }", false],
            ["YesSet", "(Construct = GPropertyConstruct.Yes)", "{ get; set; }", false],
            ["YesInit", "(Construct = GPropertyConstruct.Yes)", "{ get; init; }", false],
            ["OnlySet", "(Construct = GPropertyConstruct.Only)", "{ get; set; }", false],
            ["OnlyInit", "(Construct = GPropertyConstruct.Only)", "{ get; init; }", false],
            ["YesGet", "(Construct = GPropertyConstruct.Yes)", "{ get; }", true],
            ["OnlyGet", "(Construct = GPropertyConstruct.Only)", "=> 0;", true],
            ["Other", "(Construct = (GPropertyConstruct)3)", "{ get; }", false],
            ["Negative", "(Construct = (GPropertyConstruct)(-1))", "{ get; }", false],
        ];

        [TestCaseSource(nameof(constructSetterCases))]
        public void TestConstructSetter(
            string row,
            string arguments,
            string accessors,
            bool expected
        )
        {
            var diagnostics = Run(
                Usings
                    + $$"""
                    [GType]
                    sealed partial class A : GISharp.Lib.GObject.Object
                    {
                        [GProperty{{arguments}}]
                        public int P {{accessors}}
                    }
                    """
            );
            Assert.That(
                diagnostics.Where(x => x.StartsWith("CS", StringComparison.Ordinal)),
                Is.Empty,
                row
            );
            Assert.That(
                diagnostics.Where(x => x.StartsWith("GI1203", StringComparison.Ordinal)),
                expected
                    ? Is.EqualTo(
                        new[]
                        {
                            "GI1203: The property 'P' is a construct property, but it has no set or init accessor, so GLib can't set it",
                        }
                    )
                    : Is.Empty,
                row + "\n" + string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestConstructInitializerOfOtherValue()
        {
            // (GI1204: not a construct property, whose initializer GLib
            // doesn't override; of an override too, by the parent's)
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    partial class A : GISharp.Lib.GObject.Object
                    {
                        [GProperty(Construct = (GPropertyConstruct)3)]
                        public virtual int P { get; set; } = 5;
                    }

                    [GType]
                    sealed partial class B : A
                    {
                        public override int P { get; set; } = 5;
                    }
                    """
            );
            Assert.That(Of(diagnostics, "GI1204"), Is.Empty, string.Join("\n", diagnostics));
        }

        [Test]
        public void TestConstructSetterOfOverride()
        {
            // (GLib overrides it with the parent's flags)
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    partial class A : GISharp.Lib.GObject.Object
                    {
                        [GProperty(Construct = GPropertyConstruct.Yes)]
                        public virtual int P { get; set; }
                    }

                    [GType]
                    sealed partial class B : A
                    {
                        public override int P => 0;
                    }
                    """
            );
            Assert.That(Of(diagnostics, "GI1203"), Is.Empty, string.Join("\n", diagnostics));
        }

        [Test]
        public void TestDuplicatePropertyName()
        {
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    sealed partial class A : GISharp.Lib.GObject.Object
                    {
                        [GProperty("my-prop")]
                        public int First { get; set; }

                        [GProperty("my_prop")]
                        public int Second { get; set; }

                        [GProperty]
                        public int First_ { get; set; }
                    }
                    """
            );
            Assert.That(
                diagnostics.Where(x => x.StartsWith("GI1205", StringComparison.Ordinal)),
                Is.EqualTo(
                    new[]
                    {
                        "GI1205: The property 'Second' has the GObject name 'my-prop', as 'First' has",
                    }
                )
            );
        }

        [Test]
        public void TestSignalEvent()
        {
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    sealed partial class A : GISharp.Lib.GObject.Object
                    {
                        [GSignal]
                        internal event Action? NotPublic;

                        [GSignal]
                        public static event Action? Static;

                        [GSignal]
                        public event Action? Accessors { add { } remove { } }

                        [GSignal]
                        public event Action? Ok;

                        void Raise() { NotPublic?.Invoke(); Static?.Invoke(); Ok?.Invoke(); }
                    }
                    """
            );
            Assert.That(
                diagnostics
                    .Where(x => x.StartsWith("GI12", StringComparison.Ordinal))
                    .Select(x => x[..6] + x.Split('\'')[1]),
                Is.EquivalentTo(new[] { "GI1206NotPublic", "GI1206Static", "GI1206Accessors" }),
                string.Join("\n", diagnostics)
            );
        }

        [TestCase("my-signal", false)]
        [TestCase("my_signal", false)]
        [TestCase("a", false)]
        [TestCase("my-sig_nal", true)]
        [TestCase("1signal", true)]
        [TestCase("my.signal", true)]
        public void TestSignalName(string name, bool invalid)
        {
            var diagnostics = Ids(
                Usings
                    + $$"""
                    [GType]
                    sealed partial class A : GISharp.Lib.GObject.Object
                    {
                        [GSignal("{{name}}")]
                        public event Action? S;

                        void Raise() => S?.Invoke();
                    }
                    """
            );
            Assert.That(diagnostics.Contains("GI1207"), Is.EqualTo(invalid));
        }

        [Test]
        public void TestSignalType()
        {
            var diagnostics = Run(
                Usings
                    + """
                    delegate void ByRef(ref int x);

                    [GType]
                    sealed partial class A : GISharp.Lib.GObject.Object
                    {
                        [GSignal]
                        public event EventHandler? Handler;

                        [GSignal]
                        public event ByRef? Ref;

                        [GSignal]
                        public event Func<short>? Return;

                        void Raise() { Handler?.Invoke(null, EventArgs.Empty); int x = 0; Ref?.Invoke(ref x); Return?.Invoke(); }
                    }
                    """
            );
            Assert.That(
                diagnostics
                    .Where(x => x.StartsWith("GI1208", StringComparison.Ordinal))
                    .Select(x => x.Split('\'')[3] + ":" + x.Split('\'')[1]),
                Is.EquivalentTo(
                    new[]
                    {
                        "Handler:object?",
                        "Handler:System.EventArgs",
                        "Ref:int",
                        "Return:short",
                    }
                ),
                string.Join("\n", diagnostics)
            );
        }

        // GI1208 of a proxy type of the compilation's own
        // (IsProxyForUnmanagedType = true), whose GType the runtime finds by
        // its static _GType field that isn't public (of an enum, in its
        // Extensions class), as a binding's, and throws at class init
        // without it ("Could not find _GType field"); not of a binding's
        // (whose internal _GType isn't seen)
        //
        // | type of the signal                                       | GI1208 |
        // |----------------------------------------------------------|--------|
        // | proxy enum, no Extensions class                          | yes    |
        // | proxy enum, private static _GType in its Extensions      | none   |
        // | proxy enum, public static _GType in its Extensions       | yes (the runtime looks for one that isn't public) |
        // | proxy interface, without / with private static _GType    | yes / none |
        // | proxy class, no _GType                                   | yes    |
        // | a binding's (Gio.ApplicationFlags, Gio.IAction)          | none   |
        // | generic proxy struct, its parent System.ValueType (_GType of its own, which the runtime doesn't look for) | yes |
        // GI1202 of a property of a proxy type of the compilation's own
        // without the _GType field, as GI1208 of a signal's (the runtime
        // throws at class init)
        [Test]
        public void TestPropertyTypeOfProxy()
        {
            var diagnostics = Run(
                Usings
                    + """
                    [GType("NoField", IsProxyForUnmanagedType = true)]
                    enum NoField { X }

                    [GType("WithField", IsProxyForUnmanagedType = true)]
                    enum WithField { X }

                    static class WithFieldExtensions
                    {
                        static readonly GType _GType = GType.Invalid;
                    }

                    [GType("GenStruct", IsProxyForUnmanagedType = true)]
                    struct GenStruct<T>
                    {
                        static readonly GType _GType = GType.Invalid;
                    }

                    [GType]
                    sealed partial class Holder : GISharp.Lib.GObject.Object
                    {
                        [GProperty] public NoField Aa { get; init; }
                        [GProperty] public WithField Bb { get; init; }
                        [GProperty] public GenStruct<int> Cc { get; init; }
                        [GProperty] public GISharp.Lib.Gio.ApplicationFlags Dd { get; init; }
                    }
                    """
            );
            Assert.That(
                diagnostics
                    .Where(x => x.StartsWith("GI1202", StringComparison.Ordinal))
                    .Select(x => x.Split('\'')[3] + ":" + x.Split('\'')[1]),
                Is.EquivalentTo(new[] { "Aa:NoField", "Cc:GenStruct<int>" }),
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestSignalTypeOfProxy()
        {
            var diagnostics = Run(
                Usings
                    + """
                    [GType("NoField", IsProxyForUnmanagedType = true)]
                    enum NoField { X }

                    [GType("WithField", IsProxyForUnmanagedType = true)]
                    enum WithField { X }

                    static class WithFieldExtensions
                    {
                        static readonly GType _GType = GType.Invalid;
                    }

                    [GType("PublicField", IsProxyForUnmanagedType = true)]
                    enum PublicField { X }

                    static class PublicFieldExtensions
                    {
                        public static readonly GType _GType = GType.Invalid;
                    }

                    [GType("INoField", IsProxyForUnmanagedType = true)]
                    interface INoField { }

                    [GType("IWithField", IsProxyForUnmanagedType = true)]
                    interface IWithField
                    {
                        private static readonly GType _GType = GType.Invalid;
                    }

                    [GType("ClsNoField", IsProxyForUnmanagedType = true)]
                    class ClsNoField : GISharp.Lib.GObject.Object
                    {
                        public ClsNoField(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }

                    [GType("GenStruct", IsProxyForUnmanagedType = true)]
                    struct GenStruct<T>
                    {
                        static readonly GType _GType = GType.Invalid;
                    }

                    [GType]
                    sealed partial class Sender : GISharp.Lib.GObject.Object
                    {
                        [GSignal] public event Action<NoField>? Aa;
                        [GSignal] public event Action<WithField>? Bb;
                        [GSignal] public event Action<PublicField>? Cc;
                        [GSignal] public event Action<INoField>? Dd;
                        [GSignal] public event Action<IWithField>? Ee;
                        [GSignal] public event Action<ClsNoField>? Ff;
                        [GSignal] public event Action<GISharp.Lib.Gio.ApplicationFlags>? Gg;
                        [GSignal] public event Action<GISharp.Lib.Gio.IAction>? Hh;
                        [GSignal] public event Action<GenStruct<int>>? Ii;

                        void Raise()
                        {
                            Aa?.Invoke(default);
                            Bb?.Invoke(default);
                            Cc?.Invoke(default);
                            Dd?.Invoke(null!);
                            Ee?.Invoke(null!);
                            Ff?.Invoke(null!);
                            Gg?.Invoke(default);
                            Hh?.Invoke(null!);
                            Ii?.Invoke(default);
                        }
                    }
                    """
            );
            Assert.That(
                diagnostics
                    .Where(x => x.StartsWith("GI1208", StringComparison.Ordinal))
                    .Select(x => x.Split('\'')[3] + ":" + x.Split('\'')[1]),
                Is.EquivalentTo(
                    new[]
                    {
                        "Aa:NoField",
                        "Cc:PublicField",
                        "Dd:INoField",
                        "Ff:ClsNoField",
                        "Ii:GenStruct<int>",
                    }
                ),
                string.Join("\n", diagnostics)
            );
            Assert.That(
                diagnostics.Where(x =>
                    x.StartsWith("CS", StringComparison.Ordinal)
                    && !x.StartsWith("CS0414", StringComparison.Ordinal)
                    && !x.StartsWith("CS0169", StringComparison.Ordinal)
                ),
                Is.Empty,
                string.Join("\n", diagnostics)
            );
        }

        // a signal of a type that GI1208 rejects has no code in the class
        // init, whose dispatcher couldn't pass its arguments (e.g. CS1620
        // of a ref parameter): GI1208 is its only diagnostic (C# doesn't
        // also report the event as unused, CS0067, as it isn't raised)
        [TestCase("void D(ref int x)", "int")]
        [TestCase("void D(out int x)", "int")]
        [TestCase("void D(in int x)", "int")]
        [TestCase("ref int D()", "int")]
        [TestCase("void D(Span<int> x)", "System.Span<int>")]
        [TestCase("Span<int> D()", "System.Span<int>")]
        [TestCase("void D(ReadOnlySpan<byte> x)", "System.ReadOnlySpan<byte>")]
        [TestCase("void D(int[] x)", "int[]")]
        [TestCase("void D(object x)", "object")]
        [TestCase("void D(int? x)", "int?")]
        // (the runtime converts no gchararray to a ByteString, either way)
        [TestCase("void D(ByteString? x)", "GISharp.Runtime.ByteString?")]
        [TestCase("ByteString? D()", "GISharp.Runtime.ByteString?")]
        public void TestSignalTypeHasNoCode(string signature, string type)
        {
            var (source, diagnostics) = TestGTypeClassGenerator.RunWithRules(
                Usings
                    + $$"""
                    delegate {{signature}};

                    namespace Signals
                    {
                        [GType]
                        sealed partial class Sender : GISharp.Lib.GObject.Object
                        {
                            [GSignal]
                            public event D? Signal;
                        }
                    }
                    """
            );
            Assert.That(
                diagnostics.Select(x => $"{x.Id}: {x.GetMessage(CultureInfo.InvariantCulture)}"),
                Is.EqualTo(
                    new[]
                    {
                        $"GI1208: The type '{type}' of the signal 'Signal' is not one that the runtime passes to GLib (or is by reference): it must be by value, and a type with [GType] (an enum of int or uint; one with IsProxyForUnmanagedType = true needs a static _GType field of its GType that isn't public, as a binding's: in the type, of an enum in the static class <enum>Extensions (<enum>Domain, of an error domain), of a generic class in its parent, a proxy with [GType] (a generic struct or interface can't be one)) or one of void, bool, sbyte, byte, int, uint, long, ulong, float, double, CLong, CULong, string, Utf8, Filename, IntPtr, GType, Object, ParamSpec and Variant (not ByteString, which the runtime converts to no gchararray: use Utf8 or Filename)",
                    }
                )
            );
            Assert.That(source, Does.Not.Contain("NewManagedSignal"));
        }

        // (of an event of another shape, GI1206, which isn't installed
        // either: the generated code reads a field-like one, so neither is
        // CS0067, and no other, which C# reads only by += and -=, CS0079;
        // and C#'s own errors of the event)
        [TestCase("public static event Action? Signal;", "GI1206")]
        [TestCase("event Action? Signal;", "GI1206")]
        [TestCase("public static event Action? Signal, @event;", "GI1206 GI1206")]
        [TestCase(
            "public partial event Action? Signal; public partial event Action? Signal { add { } remove { } }",
            "GI1206"
        )]
        [TestCase(
            "public partial event Action? Signal { add { } remove { } } public partial event Action? Signal;",
            "GI1206"
        )]
        [TestCase("public extern event D? Signal;", "CS0626 GI1206 GI1208")]
        [TestCase("public extern event Action? Signal;", "CS0626 GI1206")]
        [TestCase("public event Action? Signal { add { } remove { } }", "GI1206")]
        [TestCase("public static event Action? Signal; int _;", "CS0169 GI1206")]
        public void TestSignalShapeHasNoCode(string declaration, string ids)
        {
            var (source, diagnostics) = TestGTypeClassGenerator.RunWithRules(
                Usings
                    + $$"""
                    delegate void D(ref int x);

                    namespace Signals
                    {
                        [GType]
                        abstract partial class Sender : GISharp.Lib.GObject.Object
                        {
                            [GSignal]
                            {{declaration}}
                        }
                    }
                    """
            );
            Assert.That(
                diagnostics.Select(x => x.Id).Order(),
                Is.EqualTo(ids.Split(' ')),
                string.Join("\n", diagnostics.Select(x => x.ToString()))
            );
            Assert.That(source, Does.Not.Contain("NewManagedSignal"));
        }

        // (an abstract event has no field to read)
        [Test]
        public void TestAbstractSignalHasNoCode()
        {
            var (source, diagnostics) = TestGTypeClassGenerator.RunWithRules(
                Usings
                    + """
                    namespace Signals
                    {
                        [GType]
                        abstract partial class Sender : GISharp.Lib.GObject.Object
                        {
                            [GSignal]
                            public abstract event Action? Signal;
                        }
                    }
                    """
            );
            Assert.That(diagnostics.Select(x => x.Id), Is.EqualTo(new[] { "GI1206" }));
            Assert.That(source, Does.Not.Contain("__UseUninstalledSignals"));
        }

        // the diagnostics with the ID, as "name of the member: ID"
        static string[] Of(string[] diagnostics, params string[] ids) =>
            diagnostics
                .Where(x => ids.Any(id => x.StartsWith(id + ":", StringComparison.Ordinal)))
                .Select(x => x.Split('\'')[1] + ": " + x[..6])
                .ToArray();

        [Test]
        public void TestOverriddenProperty()
        {
            // ([GProperty] is inherited, as the runtime gets it: the
            // override is registered, by the name of the parent's)
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    partial class A : GISharp.Lib.GObject.Object
                    {
                        [GProperty]
                        public virtual int X { get; set; }
                    }

                    [GType]
                    sealed partial class B : A
                    {
                        public override int X { get; set; }

                        [GProperty("x")]
                        public int Y { get; set; }
                    }
                    """
            );
            Assert.That(
                Of(diagnostics, "GI1205"),
                Is.EqualTo(new[] { "Y: GI1205" }),
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestDuplicateNonPublicPropertyName()
        {
            // (FindPropertyInfo() refuses it, registered or not)
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    sealed partial class A : GISharp.Lib.GObject.Object
                    {
                        [GProperty("p")]
                        public int P { get; set; }

                        [GProperty("p")]
                        int Q { get; set; }
                    }
                    """
            );
            Assert.That(
                Of(diagnostics, "GI1201", "GI1205"),
                Is.EquivalentTo(new[] { "Q: GI1201", "Q: GI1205" }),
                string.Join("\n", diagnostics)
            );
        }

        // GI1205 of a name derived from the C# name (of a [GProperty] without
        // one): one that another property of the class, or of a parent, has
        //
        // | property of B : A                     | name of another          | diagnostic      |
        // |---------------------------------------|--------------------------|-----------------|
        // | [GProperty] Url                       | B.URL, derived           | GI1205          |
        // | [GProperty] MaxValue                  | B.X, "max-value"         | GI1205          |
        // | [GProperty] MaxValue                  | B.X, "MaxValue"          | none            |
        // | [GProperty] new Foo                   | A.Foo, derived           | GI1205 (parent) |
        // | [GProperty("foo")] new Foo            | A.Foo, derived           | none (given)    |
        // | [GProperty] override Foo              | A.Foo, derived           | none            |
        // | [GProperty] TooltipText               | Widget's (a binding's)   | GI1205 (parent) |
        // | [GProperty("tooltip-text")] TooltipText | Widget's               | none (given)    |
        // | [GProperty] Orientation               | Box's, of IOrientable    | GI1205 (parent) |
        // | [GProperty] new Orientation           | Box's, of IOrientable    | GI1205 (parent) |
        // | [GProperty("orientation")] new Orientation | Box's, of IOrientable | none (given)  |
        // | [GProperty] Orientation, implementing | IOrientable's            | none            |
        // | [GProperty] Foo                       | none                     | none            |
        // | [GProperty("foo")] Limit              | A.Foo, derived           | GI1205 (parent) |
        // | [GProperty("foo")] Limit              | A.Foo, "foo"             | none (given)    |
        // | [GProperty("label")] Limit            | Frame.Label, "label"     | none (given)    |
        // | the first, next to new Foo, not a GObject property | A.Foo, derived | GI1205 (parent) |
        // | the first, next to [GProperty("other")] new Foo    | A.Foo, derived | GI1205 (parent) |
        // | the first, next to override Foo     | B.Foo                    | GI1205 (B.Foo)  |
        // (the last six by TestNameOfParentsDerivedProperty)
        [TestCase("", "public int URL { get; set; } [GProperty] public int Url", "Url")]
        [TestCase(
            "",
            "public int X_ { get; set; } [GProperty(\"max-value\")] public int X { get; set; } [GProperty] public int MaxValue",
            "MaxValue"
        )]
        [TestCase(
            "",
            "public int X_ { get; set; } [GProperty(\"MaxValue\")] public int X { get; set; } [GProperty] public int MaxValue",
            null
        )]
        [TestCase("Object", "public new int Foo", "Foo: A.Foo")]
        [TestCase(
            "Object",
            "public int X_ { get; set; } [GProperty(\"foo\")] public new int Foo",
            null
        )]
        [TestCase("Object", "public override int Foo", null)]
        [TestCase(
            "GISharp.Lib.Gtk.Widget",
            "public new string? TooltipText",
            "TooltipText: Widget.TooltipText"
        )]
        [TestCase(
            "GISharp.Lib.Gtk.Widget",
            "public int X_ { get; set; } [GProperty(\"tooltip-text\")] public new string? TooltipText",
            null
        )]
        [TestCase("GISharp.Lib.Gtk.Box", "public int Orientation", "Orientation: Box.Orientation")]
        [TestCase(
            "GISharp.Lib.Gtk.Box",
            "public new GISharp.Lib.Gtk.Orientation Orientation",
            "Orientation: Box.Orientation"
        )]
        [TestCase(
            "GISharp.Lib.Gtk.Box",
            "public int X_ { get; set; } [GProperty(\"orientation\")] public new GISharp.Lib.Gtk.Orientation Orientation",
            null
        )]
        [TestCase(
            "Object, GISharp.Lib.Gtk.IOrientableImplementation",
            "public GISharp.Lib.Gtk.Orientation Orientation",
            null
        )]
        [TestCase("Object", "public int Bar", null)]
        public void TestDerivedPropertyName(string parent, string property, string? expected)
        {
            var isBinding = parent.Contains("Gtk", StringComparison.Ordinal);
            var diagnostics = Run(
                Usings
                    + $$"""
                    using Object = GISharp.Lib.GObject.Object;

                    [GType]
                    partial class A : {{(isBinding ? parent : "Object")}}
                    {
                        {{(
                        isBinding
                            ? ""
                            : $"[GProperty] public virtual partial int {(property.Contains("Foo", StringComparison.Ordinal) ? "Foo" : "Other")} {{ get; set; }}"
                    )}}
                    }

                    [GType]
                    sealed partial class B : {{(
                        isBinding && parent.StartsWith("Object", StringComparison.Ordinal)
                            ? parent
                            : "A"
                    )}}
                    {
                        [GProperty]
                        {{property}} { get; set; }
                    }
                    """
            );
            var found = diagnostics
                .Where(x => x.StartsWith("GI1205", StringComparison.Ordinal))
                .Select(x =>
                    x.Split('\'') is var p && x.Contains("of its parent", StringComparison.Ordinal)
                        ? $"{p[1]}: {p[5]}"
                        : p[1]
                );
            Assert.That(
                found,
                Is.EqualTo(expected is null ? [] : new[] { expected }),
                string.Join("\n", diagnostics)
            );
        }

        [TestCase("", "foo", "", "Limit: A.Foo")]
        [TestCase("(\"foo\")", "foo", "", null)]
        [TestCase("", "label", "", null)]
        [TestCase("", "foo", "public new int Foo => 0;", "Limit: A.Foo")]
        [TestCase(
            "",
            "foo",
            "[GProperty(\"other\")] public new partial int Foo { get; set; }",
            "Limit: A.Foo"
        )]
        [TestCase("", "foo", "public override partial int Foo { get; set; }", "Limit: Foo")]
        public void TestNameOfParentsDerivedProperty(
            string ofParent,
            string name,
            string other,
            string? expected
        )
        {
            var diagnostics = Run(
                Usings
                    + $$"""
                    [GType]
                    partial class A : GISharp.Lib.Gtk.Frame
                    {
                        [GProperty{{ofParent}}]
                        public virtual partial int Foo { get; set; }
                    }

                    [GType]
                    sealed partial class B : A
                    {
                        {{other}}

                        [GProperty("{{name}}")]
                        public partial int Limit { get; set; }
                    }
                    """
            );
            Assert.That(
                diagnostics
                    .Where(x => x.StartsWith("GI1205", StringComparison.Ordinal))
                    .Select(x => x.Split('\'') is var p ? $"{p[1]}: {p[5]}" : ""),
                Is.EqualTo(expected is null ? [] : new[] { expected }),
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestPropertyName()
        {
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    sealed partial class A : GISharp.Lib.GObject.Object
                    {
                        [GProperty]
                        public int _Foo { get; set; }

                        [GProperty("bad name")]
                        public int Bad { get; set; }

                        [GProperty]
                        public int Ébc { get; set; }

                        [GProperty("ok_name-2")]
                        public int Ok { get; set; }
                    }
                    """
            );
            Assert.That(
                diagnostics
                    .Where(x => x.StartsWith("GI1209", StringComparison.Ordinal))
                    .Select(x => x.Split('\'')[3]),
                Is.EquivalentTo(new[] { "_Foo", "Bad", "Ébc" }),
                string.Join("\n", diagnostics)
            );
        }

        // GI1101 of a class without [GType] counts only the members that the
        // runtime would register: of another shape, or implementing
        // interfaces' properties that GI1212 rejects, a member gets its own
        // error (GI1201, GI1206, GI1212), not GI1101 (audit decision A). IBar
        // and IBaz are GType interfaces with [GProperty] P, IPlain an
        // interface without [GType] with P, and IPlainR one with [GProperty]
        // R.
        //
        // | Cls's member                                   | diagnostics |
        // |------------------------------------------------|-------------|
        // | [GProperty] public int P                       | GI1101 |
        // | [GProperty] int P (private)                    | GI1201 |
        // | [GProperty] internal / protected int P         | GI1201 |
        // | [GProperty] public static int P                | GI1201 |
        // | [GProperty] public int this[int i]             | GI1201 |
        // | [GProperty] int IBar.P (explicit)              | GI1101 |
        // | int IBar.P (explicit, no [GProperty] of its own) | none (as before) |
        // | [GSignal] public event Action? E;              | GI1101 |
        // | [GSignal] event Action? E; (private)           | GI1206 |
        // | [GSignal] public static event Action? E;       | GI1206 |
        // | [GSignal] public event Action? E { add; remove; } | GI1206 |
        // | [GSignal] public extern event Action? E;       | GI1206 |
        // | override of A's [GProperty] P (registered by A's [GType]) | none |
        // | override of Plain's [GProperty] P (Plain without [GType]) | GI1101 of Plain only |
        // | a public [GProperty] and a private one         | GI1101, GI1201 of the private one |
        // | [GProperty] public int P, of IPlain            | GI1212 |
        // | [GProperty] int IPlain.P (explicit)            | GI1212 |
        // | [GProperty] public int P, of IBar and IBaz     | GI1212 |
        // | [GProperty] public int P, of IBar              | GI1101 |
        // | [GProperty] public int P of IPlain, and [GProperty] public int Q | GI1101, GI1212 of P |
        // | public int R, of IPlainR (its [GProperty])     | none (as before) |
        static readonly object[][] noGTypeMemberCases =
        [
            ["Public", "Object", "", "[GProperty] public int P { get; set; }", "GI1101 Cls"],
            ["Private", "Object", "", "[GProperty] int P { get; set; }", "GI1201 P"],
            ["Internal", "Object", "", "[GProperty] internal int P { get; set; }", "GI1201 P"],
            ["Protected", "Object", "", "[GProperty] protected int P { get; set; }", "GI1201 P"],
            ["Static", "Object", "", "[GProperty] public static int P { get; set; }", "GI1201 P"],
            ["Indexer", "Object", "", "[GProperty] public int this[int i] => i;", "GI1201 this[]"],
            ["Explicit", "Object", ", IBar", "[GProperty] int IBar.P { get; set; }", "GI1101 Cls"],
            ["ExplicitWithout", "Object", ", IBar", "int IBar.P { get; set; }", ""],
            ["Signal", "Object", "", "[GSignal] public event Action? E;", "GI1101 Cls"],
            ["PrivateSignal", "Object", "", "[GSignal] event Action? E;", "GI1206 E"],
            ["StaticSignal", "Object", "", "[GSignal] public static event Action? E;", "GI1206 E"],
            [
                "AccessorSignal",
                "Object",
                "",
                "[GSignal] public event Action? E { add { } remove { } }",
                "GI1206 E",
            ],
            ["ExternSignal", "Object", "", "[GSignal] public extern event Action? E;", "GI1206 E"],
            ["Override", "A", "", "public override int P { get; set; }", "GI1101 Cls"],
            ["OverrideOfPlain", "Plain", "", "public override int P { get; set; }", "GI1101 Plain"],
            [
                "PublicAndPrivate",
                "Object",
                "",
                "[GProperty] public int P { get; set; } [GProperty] int Q { get; set; }",
                "GI1101 Cls; GI1201 Q",
            ],
            ["Plain", "Object", ", IPlain", "[GProperty] public int P { get; set; }", "GI1212 P"],
            [
                "PlainExplicit",
                "Object",
                ", IPlain",
                "[GProperty] int IPlain.P { get; set; }",
                "GI1212 IPlain.P",
            ],
            [
                "TwoGType",
                "Object",
                ", IBar, IBaz",
                "[GProperty] public int P { get; set; }",
                "GI1212 P",
            ],
            [
                "GTypeInterface",
                "Object",
                ", IBar",
                "[GProperty] public int P { get; set; }",
                "GI1101 Cls",
            ],
            [
                "PlainAndPublic",
                "Object",
                ", IPlain",
                "[GProperty] public int P { get; set; } [GProperty] public int Q { get; set; }",
                "GI1101 Cls; GI1212 P",
            ],
            ["PlainGProperty", "Object", ", IPlainR", "public int R { get; set; }", ""],
        ];

        // (a parent without [GType], whose own GI1101 is of its member)
        const string PlainParent = """
            class Plain : GISharp.Lib.GObject.Object
            {
                public Plain(IntPtr handle, Transfer ownership) : base(handle, ownership) { }

                [GProperty]
                public virtual int P { get; set; }
            }
            """;

        [TestCaseSource(nameof(noGTypeMemberCases))]
        public void TestNoGTypeMembers(
            string row,
            string parent,
            string interfaces,
            string member,
            string expected
        )
        {
            var diagnostics = Run(
                Usings
                    + $$"""
                    [GType("Bar", IsProxyForUnmanagedType = true)]
                    interface IBar
                    {
                        [GProperty("bar-p")]
                        int P { get; set; }
                    }

                    [GType("Baz", IsProxyForUnmanagedType = true)]
                    interface IBaz
                    {
                        [GProperty("baz-p")]
                        int P { get; set; }
                    }

                    interface IPlain
                    {
                        int P { get; set; }
                    }

                    interface IPlainR
                    {
                        [GProperty]
                        int R { get; set; }
                    }

                    [GType]
                    partial class A : GISharp.Lib.GObject.Object
                    {
                        [GProperty]
                        public virtual int P { get; set; }
                    }

                    {{(parent == "Plain" ? PlainParent : "")}}

                    class Cls : {{(
                        parent == "Object" ? "GISharp.Lib.GObject.Object" : parent
                    )}}{{interfaces}}
                    {
                        public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership) { }

                        {{member}}
                    }
                    """
            );
            var actual = diagnostics
                .Where(x =>
                    x.StartsWith("GI1101:", StringComparison.Ordinal)
                    || x.StartsWith("GI1201:", StringComparison.Ordinal)
                    || x.StartsWith("GI1206:", StringComparison.Ordinal)
                    || x.StartsWith("GI1212:", StringComparison.Ordinal)
                )
                .Select(x => x[..6] + " " + x.Split('\'')[1])
                .Order(StringComparer.Ordinal);
            Assert.That(
                string.Join("; ", actual),
                Is.EqualTo(expected),
                row + "\n" + string.Join("\n", diagnostics)
            );
        }

        // GI1201: [GProperty] of a member that is not a public instance
        // property, not an indexer (the runtime registers no property that
        // is not public, and can't get or set a static one or an indexer;
        // one diagnostic, of the first of static, an indexer, not public);
        // an explicit implementation of an interface's property is
        // allowed.
        //
        // | P                                         | GI1201 |
        // |-------------------------------------------|--------|
        // | public int P { get; set; }                | none |
        // | internal / protected / private            | not public |
        // | public static                             | static |
        // | private static                            | static |
        // | public int this[int i]                    | an indexer |
        // | internal int this[int i]                  | an indexer |
        // | explicit IBar.P (of a GType interface)    | none |
        static readonly object[][] propertyShapeCases =
        [
            ["Public", "", "[GProperty] public int P { get; set; }", ""],
            ["Internal", "", "[GProperty] internal int P { get; set; }", "not public"],
            ["Protected", "", "[GProperty] protected int P { get; set; }", "not public"],
            ["Private", "", "[GProperty] int P { get; set; }", "not public"],
            ["Static", "", "[GProperty] public static int P { get; set; }", "static"],
            ["PrivateStatic", "", "[GProperty] static int P { get; set; }", "static"],
            ["Indexer", "", "[GProperty] public int this[int i] => i;", "an indexer"],
            ["InternalIndexer", "", "[GProperty] internal int this[int i] => i;", "an indexer"],
            ["Explicit", ", IBar", "int IBar.P { get; set; }", ""],
        ];

        [TestCaseSource(nameof(propertyShapeCases))]
        public void TestPropertyShape(string row, string interfaces, string member, string expected)
        {
            var diagnostics = Run(
                Usings
                    + $$"""
                    [GType("Bar", IsProxyForUnmanagedType = true)]
                    interface IBar
                    {
                        [GProperty("bar-p")]
                        int P { get; set; }
                    }

                    [GType]
                    partial class Cls : GISharp.Lib.GObject.Object{{interfaces}}
                    {
                        {{member}}
                    }
                    """
            );
            var actual = diagnostics
                .Where(x => x.StartsWith("GI1201:", StringComparison.Ordinal))
                .Select(x => x.Split("but it is ")[1].Split(':')[0]);
            Assert.That(
                string.Join("\n", actual),
                Is.EqualTo(expected),
                row + "\n" + string.Join("\n", diagnostics)
            );
            Assert.That(
                diagnostics.Where(x => x.StartsWith("GI1211", StringComparison.Ordinal)),
                Is.Empty
            );
        }

        [Test]
        public void TestDuplicateSignalName()
        {
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    partial class A : GISharp.Lib.GObject.Object
                    {
                        // (of GObject)
                        [GSignal("notify")]
                        public event Action? MyNotify;

                        [GSignal("x-y")]
                        public event Action? First;

                        [GSignal("x_y")]
                        public event Action? Second;

                        [GSignal]
                        public virtual event Action? Virtual;

                        void Raise() { MyNotify?.Invoke(); First?.Invoke(); Second?.Invoke(); Virtual?.Invoke(); }
                    }

                    [GType]
                    sealed partial class B : A
                    {
                        // (an override: A registers the signal, B not again)
                        public override event Action? Virtual;

                        void Raise() => Virtual?.Invoke();
                    }
                    """
            );
            Assert.That(
                Of(diagnostics, "GI1210"),
                Is.EquivalentTo(new[] { "MyNotify: GI1210", "Second: GI1210" }),
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestNotObjectStructOrInterface()
        {
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    struct MyStruct { }

                    [GType]
                    interface IMyIface { }
                    """
            );
            Assert.That(
                Of(diagnostics, "GI1108"),
                Is.EquivalentTo(new[] { "MyStruct: GI1108", "IMyIface: GI1108" }),
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestPrimaryConstructorImplicitBase()
        {
            var diagnostics = Ids(
                Usings
                    + """
                    [GType]
                    partial class A(int x) : GISharp.Lib.GObject.Object
                    {
                        public int X => x;
                    }
                    """
            );
            Assert.That(diagnostics, Does.Contain("GI1102"));
        }

        [Test]
        public void TestGTypeNameNewline()
        {
            // ($ would match before it)
            var diagnostics = Ids(
                Usings
                    + """
                    [GType("Foo\n")]
                    enum A { A }
                    """
            );
            Assert.That(diagnostics, Does.Contain("GI1103"));
        }

        [Test]
        public void TestSignalAbstractValueType()
        {
            // (GBoxed and GEnum are abstract value types, which GLib refuses)
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    sealed partial class A : GISharp.Lib.GObject.Object
                    {
                        [GSignal]
                        public event Action<Boxed>? B;

                        [GSignal]
                        public event Func<System.Enum>? E;

                        [GSignal]
                        public event Action<GISharp.Lib.GObject.Object, GISharp.Lib.Gio.IFile>? Ok;

                        void Raise() { B?.Invoke(null!); E?.Invoke(); Ok?.Invoke(null!, null!); }
                    }
                    """
            );
            Assert.That(
                diagnostics
                    .Where(x => x.StartsWith("GI1208", StringComparison.Ordinal))
                    .Select(x => x.Split('\'')[3]),
                Is.EquivalentTo(new[] { "B", "E" }),
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestOverrideNotGProperty()
        {
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    abstract partial class A : GISharp.Lib.GObject.Object
                    {
                        public abstract int X { get; set; }

                        [GProperty]
                        public virtual int Y { get; set; }
                    }

                    [GType]
                    sealed partial class B : A
                    {
                        [GProperty]
                        public override int X { get; set; }

                        [GProperty]
                        public override int Y { get; set; }
                    }
                    """
            );
            Assert.That(
                Of(diagnostics, "GI1212"),
                Is.EqualTo(new[] { "X: GI1212" }),
                string.Join("\n", diagnostics)
            );
        }

        // GI1212's fixes: removing [GProperty] (and partial, of a partial
        // property, which the generator would no longer implement), or of a
        // parent of this compilation with [GType], giving its property
        // [GProperty]; followed, they build
        [Test]
        public void TestOverrideNotGPropertyFix()
        {
            var lib = TestGTypeClassGenerator.Library(
                Usings
                    + """
                    namespace Lib
                    {
                        [GType]
                        public partial class LibA : GISharp.Lib.GObject.Object
                        {
                            public virtual int X { get; set; }
                        }
                    }
                    """
            );
            const string before = """
                [GType]
                partial class ParA : GISharp.Lib.GObject.Object
                {
                    public virtual int X { get; set; }

                    public virtual int Y { get; set; }
                }

                [GType]
                sealed partial class KidB : ParA
                {
                    [GProperty]
                    public override int X { get; set; }

                    [GProperty]
                    public override partial int Y { get; set; }
                }

                [GType]
                sealed partial class KidC : Lib.LibA
                {
                    [GProperty]
                    public override int X { get; set; }
                }
                """;
            var diagnostics = TestGTypeClassGenerator
                .RunWithRules(Usings + before, [lib])
                .Diagnostics.Where(x => x.Id == "GI1212")
                .Select(x => x.GetMessage(CultureInfo.InvariantCulture));
            const string head =
                "overrides or implements '{0}', which is not a GObject property (with [GProperty], of a parent or of an interface with [GType]): GLib overrides it by its name, and finds none: ";
            Assert.That(
                diagnostics,
                Is.EquivalentTo(
                    new[]
                    {
                        "'X' "
                            + head.Replace("{0}", "ParA.X", StringComparison.Ordinal)
                            + "remove [GProperty] from 'X', which then overrides it as a C# property only, or give 'ParA.X' [GProperty]",
                        "'Y' "
                            + head.Replace("{0}", "ParA.Y", StringComparison.Ordinal)
                            + "remove [GProperty] and partial from 'Y', which then overrides it as a C# property only, or give 'ParA.Y' [GProperty]",
                        "'X' "
                            + head.Replace("{0}", "LibA.X", StringComparison.Ordinal)
                            + "remove [GProperty] from 'X', which then overrides it as a C# property only",
                    }
                ),
                string.Join("\n", diagnostics)
            );
            // (removed)
            var removed = TestGTypeClassGenerator
                .RunWithRules(
                    Usings
                        + before
                            .Replace(
                                "[GProperty]\n    public override partial int Y",
                                "public override int Y",
                                StringComparison.Ordinal
                            )
                            .Replace("[GProperty]\n", "", StringComparison.Ordinal),
                    [lib]
                )
                .Diagnostics.Where(x => x.Severity >= DiagnosticSeverity.Warning);
            Assert.That(removed.Select(x => x.ToString()), Is.Empty);
            // (given: the parent's properties, partial as GI1220 says)
            var given = TestGTypeClassGenerator
                .RunWithRules(
                    Usings
                        + """
                        [GType]
                        partial class ParA : GISharp.Lib.GObject.Object
                        {
                            [GProperty]
                            public virtual partial int X { get; set; }

                            [GProperty]
                            public virtual partial int Y { get; set; }
                        }

                        [GType]
                        sealed partial class KidB : ParA
                        {
                            [GProperty]
                            public override int X { get => field; set { field = value; ((GISharp.Lib.GObject.Object)this).Notify("x"); } }

                            [GProperty]
                            public override partial int Y { get; set; }
                        }
                        """
                )
                .Diagnostics.Where(x => x.Severity >= DiagnosticSeverity.Warning);
            Assert.That(given.Select(x => x.ToString()), Is.Empty);
        }

        // (of GI1212: "and partial" only of one that the generator
        // implements; of a grandparent's property, it, not the parent's
        // override; no GI1220, whose fix GI1212's undoes)
        [Test]
        public void TestOverrideNotGPropertyOther()
        {
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    partial class ParU : GISharp.Lib.GObject.Object
                    {
                        public virtual int X { get; set; }

                        public virtual int Y { get; set; }
                    }

                    [GType]
                    sealed partial class KidU : ParU
                    {
                        int x;

                        [GProperty]
                        public override partial int X { get; set; }

                        public override partial int X
                        {
                            get => x;
                            set
                            {
                                x = value;
                                this.Notify("x");
                            }
                        }

                        [GProperty]
                        public override int Y { get; set; }
                    }

                    [GType]
                    partial class GrandP : GISharp.Lib.GObject.Object
                    {
                        public virtual int Z { get; set; }
                    }

                    [GType]
                    partial class MidP : GrandP
                    {
                        public override int Z { get; set; }
                    }

                    [GType]
                    sealed partial class KidP : MidP
                    {
                        [GProperty]
                        public override partial int Z { get; set; }
                    }
                    """
            );
            const string head =
                "overrides or implements '{0}', which is not a GObject property (with [GProperty], of a parent or of an interface with [GType]): GLib overrides it by its name, and finds none: ";
            Assert.That(
                diagnostics.Where(x =>
                    x.StartsWith("GI1212", StringComparison.Ordinal)
                    || x.StartsWith("GI1220", StringComparison.Ordinal)
                ),
                Is.EquivalentTo(
                    new[]
                    {
                        "GI1212: 'X' "
                            + head.Replace("{0}", "ParU.X", StringComparison.Ordinal)
                            + "remove [GProperty] from 'X', which then overrides it as a C# property only, or give 'ParU.X' [GProperty]",
                        "GI1212: 'Y' "
                            + head.Replace("{0}", "ParU.Y", StringComparison.Ordinal)
                            + "remove [GProperty] from 'Y', which then overrides it as a C# property only, or give 'ParU.Y' [GProperty]",
                        "GI1212: 'Z' "
                            + head.Replace("{0}", "GrandP.Z", StringComparison.Ordinal)
                            + "remove [GProperty] and partial from 'Z', which then overrides it as a C# property only, or give 'GrandP.Z' [GProperty]",
                    }
                ),
                string.Join("\n", diagnostics)
            );
        }

        // (GI1220 of an auto property of CLong, CULong or Variant with a
        // [DefaultValue], GI1215, which doesn't hide it)
        [Test]
        public void TestAutoSetterOfDefaultValueFixed()
        {
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    sealed partial class Cls : GISharp.Lib.GObject.Object
                    {
                        [GProperty, DefaultValue(1)]
                        public System.Runtime.InteropServices.CLong A { get; set; }

                        [GProperty, DefaultValue("x")]
                        public GISharp.Lib.GLib.Variant? V { get; set; }
                    }
                    """
            );
            Assert.That(
                diagnostics.Select(x => x[..6] + " " + x.Split('\'')[1]),
                Is.EquivalentTo(new[] { "GI1215 A", "GI1220 A", "GI1215 V", "GI1220 V" }),
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestOverrideOfInterfaceGProperty()
        {
            // (of a GType interface's property, by an override of the
            // parent's without [GProperty]: GLib overrides the interface's)
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    partial class A : GISharp.Lib.GObject.Object
                    {
                        public virtual bool Enabled => false;
                    }

                    [GType]
                    sealed partial class B : A, GISharp.Lib.Gio.IAction
                    {
                        public override bool Enabled => true;
                    }
                    """
            );
            Assert.That(Of(diagnostics, "GI1212"), Is.Empty, string.Join("\n", diagnostics));
        }

        [Test]
        public void TestPartialSignalEvent()
        {
            // (its implementation has accessors: no field for the closure)
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    sealed partial class A : GISharp.Lib.GObject.Object
                    {
                        [GSignal]
                        public partial event Action? P;

                        public partial event Action? P { add { } remove { } }
                    }
                    """
            );
            Assert.That(
                Of(diagnostics, "GI1206"),
                Is.EqualTo(new[] { "P: GI1206" }),
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestSignalNameOfNonPublicParentEvent()
        {
            // (not registered: GetEvents() gets the public ones)
            var diagnostics = Run(
                Usings
                    + """
                    #pragma warning disable GI1206
                    [GType]
                    partial class Parent : GISharp.Lib.GObject.Object
                    {
                        [GSignal]
                        internal event Action? Foo;

                        void Raise() => Foo?.Invoke();
                    }
                    #pragma warning restore GI1206

                    [GType]
                    sealed partial class Child : Parent
                    {
                        [GSignal("Foo")]
                        public event Action? Bar;

                        void Raise() => Bar?.Invoke();
                    }
                    """
            );
            Assert.That(diagnostics, Is.Empty, string.Join("\n", diagnostics));
        }

        [Test]
        public void TestParentHandleConstructor()
        {
            // (only from the class's own constructor for a handle, which is
            // generated: another one would wrap a handle of an object of the
            // parent's GType, and chains with this() to a generated one)
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    sealed partial class A : GISharp.Lib.Gio.Cancellable
                    {
                        public A(int x) : base(IntPtr.Zero, Transfer.None) { }
                    }
                    """
            );
            Assert.That(
                diagnostics
                    .Where(x => x.StartsWith("GI1102", StringComparison.Ordinal))
                    .Select(x => x.Split('\'')[3]),
                Is.EqualTo(
                    new[]
                    {
                        "GISharp.Lib.Gio.Cancellable.Cancellable(nint, GISharp.Runtime.Transfer)",
                    }
                ),
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestGTypeNameOfProxy()
        {
            // (GLib already has it)
            var diagnostics = Run(
                Usings
                    + """
                    [GType("GObject")]
                    sealed partial class A : GISharp.Lib.GObject.Object
                    {
                    }

                    [GType("GCancellable")]
                    enum E { A }
                    """
            );
            Assert.That(
                Of(diagnostics, "GI1104"),
                Is.EquivalentTo(new[] { "GObject: GI1104", "GCancellable: GI1104" }),
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestSignalNameOfInterface()
        {
            // (GLib looks it up in the GType interfaces too)
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    sealed partial class A : GISharp.Lib.Gio.SimpleActionGroup
                    {
                        [GSignal("action-added")]
                        public event Action<string>? Added;

                        void Raise() => Added?.Invoke("");
                    }
                    """
            );
            Assert.That(
                Of(diagnostics, "GI1210"),
                Is.EqualTo(new[] { "Added: GI1210" }),
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestSignalNameOfImplementationOfAbstractEvent()
        {
            // (an abstract event of a proxy interface, which the class's
            // implements: removing it is CS0535; its accessors connect)
            const string iface = """
                [GType("GListModel", IsProxyForUnmanagedType = true)]
                public interface IMod
                {
                    private static readonly GType _GType = GType.Object;

                    [GSignal("items-changed")]
                    event System.Action Changed;
                }

                """;
            var diagnostics = Run(
                Usings
                    + iface
                    + """
                    [GType]
                    sealed partial class Imp : GISharp.Lib.GObject.Object, IMod
                    {
                        [GSignal("items-changed")]
                        public event System.Action? Changed;
                    }
                    """
            );
            Assert.That(
                diagnostics.Where(x => x.StartsWith("GI1210", StringComparison.Ordinal)),
                Is.EqualTo(
                    new[]
                    {
                        "GI1210: The event 'Changed' has the signal name 'items-changed', as 'IMod.Changed' has, which GLib registers once in a class and its parents: remove its [GSignal], and give it the accessors 'add => AddEventSignalHandler(\"items-changed\", value);' and 'remove => RemoveEventSignalHandler(\"items-changed\", value);', which connect the handlers added to it to the signal, as 'IMod.Changed', which it implements, has none",
                    }
                ),
                string.Join("\n", diagnostics)
            );
            // (followed)
            var after = Run(
                Usings
                    + iface
                    + """
                    [GType]
                    sealed partial class Imp : GISharp.Lib.GObject.Object, IMod
                    {
                        public event System.Action? Changed
                        {
                            add => AddEventSignalHandler("items-changed", value);
                            remove => RemoveEventSignalHandler("items-changed", value);
                        }
                    }
                    """
            );
            Assert.That(
                after.Where(x =>
                    x.StartsWith("CS", StringComparison.Ordinal)
                    || x.StartsWith("GI12", StringComparison.Ordinal)
                ),
                Is.Empty,
                string.Join("\n", after)
            );
        }

        [Test]
        public void TestSignalNameOfOverrideOrImplementation()
        {
            // (of an override with [GSignal] of its own of another's name,
            // with GI1216, which is independent: renaming the event, not
            // with [GSignal("aa")], leaves its [GSignal("bb")]; of an event
            // that implements a bound interface's event of the signal,
            // "remove" it, as the interface's event connects to the signal,
            // and the class's own, without [GSignal], wouldn't)
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    partial class Ppp : GISharp.Lib.GObject.Object
                    {
                        [GSignal("aa")]
                        public virtual event Action? Aa;

                        [GSignal("bb")]
                        public event Action? Bb;

                        protected void Raise() { Aa?.Invoke(); Bb?.Invoke(); }
                    }

                    [GType]
                    sealed partial class Ccc : Ppp
                    {
                        [GSignal("bb")]
                        public override event Action? Aa;

                        void RaiseC() => Aa?.Invoke();
                    }

                    [GType]
                    sealed partial class Lmm : GISharp.Lib.GObject.Object, GISharp.Lib.Gio.IListModelImplementation
                    {
                        [GSignal("items-changed")]
                        public event GISharp.Lib.Gio.IListModel.ItemsChangedSignalHandler? ItemsChangedSignal;

                        void R() => ItemsChangedSignal?.Invoke(this, 0, 0, 0);

                        GISharp.Lib.GObject.Object? GISharp.Lib.Gio.IListModelImplementation.DoGetItem(uint position) => null;

                        GType GISharp.Lib.Gio.IListModelImplementation.DoGetItemType() => GType.Object;

                        uint GISharp.Lib.Gio.IListModelImplementation.DoGetNItems() => 0;
                    }
                    """
            );
            Assert.That(
                diagnostics
                    .Where(x =>
                        x.StartsWith("GI1210", StringComparison.Ordinal)
                        || x.StartsWith("GI1216", StringComparison.Ordinal)
                    )
                    .Select(x => x[..6] + " " + x.Split('\'')[1]),
                Is.EquivalentTo(
                    new[] { "GI1216 Ccc.Aa", "GI1210 Aa", "GI1210 ItemsChangedSignal" }
                ),
                string.Join("\n", diagnostics)
            );
            Assert.That(
                diagnostics.Where(x =>
                    x.Contains("'ItemsChangedSignal'", StringComparison.Ordinal)
                ),
                Is.EqualTo(
                    new[]
                    {
                        "GI1210: The event 'ItemsChangedSignal' has the signal name 'items-changed', as 'IListModel.ItemsChangedSignal' has, which GLib registers once in a class and its parents: remove 'ItemsChangedSignal': 'IListModel.ItemsChangedSignal', which it implements, connects the handlers added to it to the signal",
                    }
                ),
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestSignalNameOfUnboundSignal()
        {
            // (of a bound signal that GISharp doesn't bind: its name only,
            // by an event that can't be used, e.g. GtkTextBuffer's
            // "insert-child-anchor"; GLib refuses it as any other)
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    sealed partial class Paged : GISharp.Lib.Gtk.PrintOperation
                    {
                        [GSignal("request-page-setup")]
                        public event Action? PageSetup;

                        void Raise() => PageSetup?.Invoke();
                    }
                    """
            );
            Assert.That(
                Of(diagnostics, "GI1210"),
                Is.EqualTo(new[] { "PageSetup: GI1210" }),
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestSignalNameOfNonIntrospectableSignal()
        {
            // (also of one that isn't introspectable, introspectable="0", of
            // an interface: GtkTreeModel's "rows-reordered")
            var diagnostics = Run(
                Usings
                    + """
                    #pragma warning disable CS0618
                    [GType]
                    sealed partial class Reordering : GISharp.Lib.Gtk.ListStore
                    {
                        [GSignal("rows-reordered")]
                        public event Action? Reordered;

                        void Raise() => Reordered?.Invoke();
                    }
                    """
            );
            Assert.That(
                Of(diagnostics, "GI1210"),
                Is.EqualTo(new[] { "Reordered: GI1210" }),
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestEventOfUnboundSignalOfItsName()
        {
            // (an event of the name of the event that can't be used of a
            // signal that GISharp doesn't bind, which nothing raises, isn't
            // one that replaces a signal's, GI1218: CS0108 only)
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    sealed partial class Hider : GISharp.Lib.Gtk.PrintOperation
                    {
                        public new event Action? RequestPageSetupSignal;

                        void Raise() => RequestPageSetupSignal?.Invoke();
                    }
                    """
            );
            Assert.That(
                diagnostics.Where(x =>
                    x.Contains("GI12", StringComparison.Ordinal)
                    || x.Contains(": CS", StringComparison.Ordinal)
                ),
                Is.Empty,
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestParentNoGType()
        {
            var diagnostics = Run(
                Usings
                    + """
                    abstract class Mid : GISharp.Lib.GObject.Object
                    {
                        protected Mid(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }

                    [GType]
                    sealed partial class Leaf : Mid
                    {
                        public Leaf(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }
                    """
            );
            Assert.That(
                Of(diagnostics, "GI1109"),
                Is.EqualTo(new[] { "Leaf: GI1109" }),
                string.Join("\n", diagnostics)
            );
        }

        // GI1109 of a class registered in C# by its parents up to Object,
        // by the first one without [GType] of its own nor inherited from one
        // registered in C#: whether it's generic (or nested in a generic
        // one) and its parent; then the parent that GI1109 names (or none),
        // and why. Registering the class registers its parents first
        // (TypeExtensions.Register()): a class with the [GType] of a proxy,
        // inherited, is looked up by its own _GType field, which none
        // defined in C# has, but a generic one by its parent's.
        //
        // | parent                      | its parent                | GI1109    | why |
        // |-----------------------------|---------------------------|-----------|-----|
        // | Mid                         | Object                    | Mid       | no _GType of its own |
        // | MidProxy                    | InitiallyUnowned (proxy)  | MidProxy  | the same |
        // | MidProxyG<int>              | InitiallyUnowned (proxy)  | none      | generic: the GType of its parent's _GType |
        // | Outer2<int>.MidNested       | InitiallyUnowned (proxy)  | none      | the same, nested in a generic class (a generic type to the runtime) |
        // | Outer3.MidNestedG<int>      | InitiallyUnowned (proxy)  | none      | the same, generic, nested in a class that isn't |
        // | GO<int>                     | Object (proxy)            | none      | the same, of Object's _GType |
        // | AG<int>, abstract           | InitiallyUnowned (proxy)  | none      | the same |
        // | GM<int>                     | MidProxy, without [GType] | GM        | its parent isn't a proxy: no _GType of its own |
        // | Outer2<int>.Nested          | MidProxy, without [GType] | Nested    | the same, nested in a generic class |
        // | G2<int>                     | MidProxyG<int>            | G2        | the same: the parent's _GType is its parent's, not its own |
        // | Mid2                        | MidProxyG<int>            | Mid2      | not generic: no _GType of its own |
        // | GB<int>                     | Base, [GType]             | none      | inherits Base's [GType]: registered by its own name |
        // | GGB<int>                    | GB<int>                   | none      | the same |
        // | GN<int>                     | Named2, named [GType]     | GN        | inherits the name, "TestNamed2", registered already by Named2 |
        static readonly object?[][] parentNoGTypeByParent =
        [
            ["NotGeneric", "Mid", "Mid"],
            ["NotGenericOfProxy", "MidProxy", "MidProxy"],
            ["GenericOfProxy", "MidProxyG<int>", null],
            ["NestedInGenericOfProxy", "Outer2<int>.MidNested", null],
            ["GenericNestedOfProxy", "Outer3.MidNestedG<int>", null],
            ["GenericOfObject", "GO<int>", null],
            ["AbstractGenericOfProxy", "AG<int>", null],
            ["GenericOfNotProxy", "GM<int>", "GM"],
            ["NestedInGenericOfNotProxy", "Outer2<int>.Nested", "Nested"],
            ["GenericOfGenericOfProxy", "G2<int>", "G2"],
            ["NotGenericOfGenericOfProxy", "Mid2", "Mid2"],
            ["GenericOfRegistered", "GB<int>", null],
            ["GenericOfGenericOfRegistered", "GGB<int>", null],
            ["GenericOfNamed", "GN<int>", "GN"],
        ];

        [TestCaseSource(nameof(parentNoGTypeByParent))]
        public void TestParentNoGTypeByParent(string row, string parent, string? expected)
        {
            var diagnostics = Run(
                Usings
                    + $$"""
                    using Object = GISharp.Lib.GObject.Object;

                    class Mid : Object
                    {
                        public Mid(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }

                    class MidProxy : InitiallyUnowned
                    {
                        public MidProxy(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }

                    class MidProxyG<T> : InitiallyUnowned
                    {
                        public MidProxyG(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }

                    class Outer2<T>
                    {
                        public class MidNested : InitiallyUnowned
                        {
                            public MidNested(IntPtr handle, Transfer ownership)
                                : base(handle, ownership) { }
                        }

                        public class Nested : MidProxy
                        {
                            public Nested(IntPtr handle, Transfer ownership)
                                : base(handle, ownership) { }
                        }
                    }

                    class Outer3
                    {
                        public class MidNestedG<T> : InitiallyUnowned
                        {
                            public MidNestedG(IntPtr handle, Transfer ownership)
                                : base(handle, ownership) { }
                        }
                    }

                    class GO<T> : Object
                    {
                        public GO(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }

                    abstract class AG<T> : InitiallyUnowned
                    {
                        protected AG(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }

                    class GM<T> : MidProxy
                    {
                        public GM(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }

                    class G2<T> : MidProxyG<T>
                    {
                        public G2(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }

                    class Mid2 : MidProxyG<int>
                    {
                        public Mid2(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }

                    [GType]
                    abstract partial class Base : Object { }

                    class GB<T> : Base
                    {
                        public GB(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }

                    class GGB<T> : GB<T>
                    {
                        public GGB(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }

                    [GType("TestNamed2")]
                    partial class Named2 : Object { }

                    class GN<T> : Named2
                    {
                        public GN(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }

                    [GType]
                    sealed partial class Cls : {{parent}}
                    {
                        public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }
                    """
            );
            // (of source that compiles)
            Assert.That(
                diagnostics.Where(x => x.StartsWith("CS", StringComparison.Ordinal)),
                Is.Empty,
                row
            );
            // (of Cls, by the parent that the message names)
            Assert.That(
                diagnostics
                    .Where(x => x.StartsWith("GI1109", StringComparison.Ordinal))
                    .Select(x =>
                        System.Text.RegularExpressions.Regex.Match(
                            x,
                            "'Cls' has the parent '([^']*)'"
                        )
                            is { Success: true } m
                            ? m.Groups[1].Value
                            : x
                    ),
                Is.EqualTo(expected is null ? [] : new[] { expected }),
                row + "\n" + string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestDuplicateNameNotRegistered()
        {
            // (FindPropertyInfo() looks up the names of the registered ones)
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    sealed partial class A : GISharp.Lib.GObject.Object
                    {
                        [GProperty("p")]
                        int P { get; set; }

                        [GProperty("p")]
                        int Q { get; set; }
                    }
                    """
            );
            Assert.That(Of(diagnostics, "GI1205"), Is.Empty, string.Join("\n", diagnostics));
        }

        [Test]
        public void TestInheritedGType()
        {
            // (the runtime registers a class by its own [GType] only: GI1101
            // of NoAttr only, at the class; none of Holder, which refers to it)
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    partial class Base : GISharp.Lib.GObject.Object
                    {
                    }

                    class NoAttr : Base
                    {
                        public NoAttr(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }

                    [GType]
                    sealed partial class Holder : GISharp.Lib.GObject.Object
                    {
                        [GProperty]
                        public NoAttr? P { get; set; }

                        [GSignal]
                        public event Action<NoAttr>? S;

                        void Raise() => S?.Invoke(null!);
                    }
                    """
            );
            Assert.That(
                diagnostics.Where(x => !x.StartsWith("GI1220", StringComparison.Ordinal)),
                Is.EqualTo(
                    new[]
                    {
                        "GI1101: 'NoAttr' has [GType] only by inheriting that of 'Base': the runtime registers a class defined in C# only by its own [GType], with the code generated for it; add [GType] (and make it, and any class that it is nested in, partial)",
                    }
                ),
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestInheritedGTypeOnly()
        {
            // (GI1101 only: not GI1107 of an override of DoDispose() without
            // base.DoDispose(), nor GI1204 of a construct property's
            // initializer, nor its [GType] by Base's; the message of a
            // generic class, which can't have [GType])
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    partial class Base : GISharp.Lib.GObject.Object
                    {
                        [GProperty(Construct = GPropertyConstruct.Yes)]
                        public virtual int P { get; set; }
                    }

                    class Sub : Base
                    {
                        public override int P { get; set; } = 3;

                        protected override void DoDispose() { }

                        public Sub(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }

                    class Generic<T> : Base
                    {
                        public Generic(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }

                    partial class Outer<T>
                    {
                        class Inner : Base
                        {
                            public Inner(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                        }
                    }
                    """
            );
            Assert.That(
                diagnostics.Where(x =>
                    !x.StartsWith("GI1103", StringComparison.Ordinal)
                    && !x.StartsWith("GI1220", StringComparison.Ordinal)
                ),
                Is.EquivalentTo(
                    new[]
                    {
                        "GI1101: 'Sub' has [GType] only by inheriting that of 'Base': the runtime registers a class defined in C# only by its own [GType], with the code generated for it; add [GType] (and make it, and any class that it is nested in, partial)",
                        "GI1101: 'Generic' is a subclass of 'Base', which is defined in C#, but is generic, or nested in a generic class: the runtime registers a class defined in C# only by its own [GType], with the code generated for it, which a generic class can't have",
                        "GI1101: 'Inner' is a subclass of 'Base', which is defined in C#, but is generic, or nested in a generic class: the runtime registers a class defined in C# only by its own [GType], with the code generated for it, which a generic class can't have",
                    }
                ),
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestOverrideConstructInitializer()
        {
            // (GLib sets it as the parent's construct property)
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    partial class A : GISharp.Lib.GObject.Object
                    {
                        [GProperty(Construct = GPropertyConstruct.Yes)]
                        public virtual int X { get; set; }
                    }

                    [GType]
                    sealed partial class B : A
                    {
                        public override int X { get; set; } = 5;
                    }
                    """
            );
            Assert.That(
                Of(diagnostics, "GI1204"),
                Is.EqualTo(new[] { "X: GI1204" }),
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestTypeWithoutOwnGType()
        {
            // (by a proxy's [GType], inherited, the runtime finds no GType of
            // its own; by a name, it registers the name again)
            var diagnostics = Run(
                Usings
                    + """
                    class Wrap : GISharp.Lib.GObject.Object
                    {
                        public Wrap(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }

                    [GType("Named")]
                    partial class Named : GISharp.Lib.GObject.Object { }

                    class OfNamed : Named
                    {
                        public OfNamed(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }

                    [GType]
                    sealed partial class Holder : GISharp.Lib.GObject.Object
                    {
                        [GProperty]
                        public Wrap? P { get; set; }

                        [GProperty]
                        public OfNamed? Q { get; set; }

                        [GSignal]
                        public event Action<Wrap>? S;

                        void Raise() => S?.Invoke(null!);
                    }
                    """
            );
            Assert.That(
                diagnostics
                    .Where(x =>
                        x.StartsWith("GI1202", StringComparison.Ordinal)
                        || x.StartsWith("GI1208", StringComparison.Ordinal)
                    )
                    .Select(x => x[..6] + " " + x.Split('\'')[3]),
                Is.EquivalentTo(new[] { "GI1202 P", "GI1202 Q", "GI1208 S" }),
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestAbstractParentWithoutOwnGType()
        {
            // (abstract too: registering Leaf registers its parents, so Mid
            // needs [GType] of its own; GI1101 only, and none of its members)
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    partial class Base : GISharp.Lib.GObject.Object
                    {
                    }

                    abstract class Mid : Base
                    {
                        [GProperty]
                        public int MidValue { get; set; }

                        protected Mid(PropertyValues values) : base(values) { }

                        protected Mid(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }

                    [GType]
                    sealed partial class Leaf : Mid
                    {
                    }
                    """
            );
            Assert.That(
                diagnostics,
                Is.EqualTo(
                    new[]
                    {
                        "GI1101: 'Mid' has [GType] only by inheriting that of 'Base': the runtime registers a class defined in C# only by its own [GType], with the code generated for it; add [GType] (and make it, and any class that it is nested in, partial)",
                    }
                ),
                string.Join("\n", diagnostics)
            );
        }

        // GI1213: what an override or implementation of a GObject property
        // gives that has no effect: GLib overrides that property (the
        // original) by its name, with its ParamSpec (of the class or GType
        // interface that registers it), so its own name, Construct and
        // [DefaultValue] have none (one diagnostic of each, at the
        // attribute). A.P is "p", Construct Yes; IBar.Q is "bar_q",
        // Construct Yes.
        //
        // | Cls's member                                         | GI1213 |
        // |------------------------------------------------------|--------|
        // | override P, no attribute                             | none |
        // | [GProperty] override P                               | none |
        // | [GProperty("p")] override P                          | none |
        // | [GProperty("x")] override P                          | name x (p) |
        // | [GProperty(Construct = Yes)] override P              | none |
        // | [GProperty(Construct = No)] override P               | Construct No (Yes) |
        // | [GProperty(Construct = (GPropertyConstruct)3)]       | Construct (GPropertyConstruct)3 (Yes), no GI1215 |
        // | [DefaultValue(1)] override P                         | DefaultValue |
        // | [GProperty("x", Construct = Only), DefaultValue(1)]  | name, Construct, DefaultValue |
        // | [GProperty("x")] override of Mid.P, of A.P           | name x (p), of Mid.P; Construct of A.P's |
        // | [GProperty(Construct = No)] override of Mid.P        | Construct No (Yes: A.P's, the root's) |
        // | [GProperty("x")] Q, implements IBar.Q                | name x (bar-q) |
        // | [GProperty("bar-q")] Q (canonical: the same)         | none |
        // | [GProperty] IBar.Q (explicit)                        | none |
        // | [GProperty(Construct = No)] IBar.Q (explicit)        | Construct No (Yes) |
        // | [DefaultValue(1)] Q, implements IBar.Q               | DefaultValue |
        // | [GProperty("x", Construct = Yes), DefaultValue(1)] R | none: no original |
        static readonly object[][] overrideNoEffectCases =
        [
            ["None", "A", "", "public override int P { get; set; }", ""],
            ["Bare", "A", "", "[GProperty] public override int P { get; set; }", ""],
            ["SameName", "A", "", "[GProperty(\"p\")] public override int P { get; set; }", ""],
            [
                "Name",
                "A",
                "",
                "[GProperty(\"x\")] public override int P { get; set; }",
                "name x A.P p",
            ],
            [
                "SameConstruct",
                "A",
                "",
                "[GProperty(Construct = GPropertyConstruct.Yes)] public override int P { get; set; }",
                "",
            ],
            [
                "Construct",
                "A",
                "",
                "[GProperty(Construct = GPropertyConstruct.No)] public override int P { get; set; }",
                "Construct No A.P Yes",
            ],
            [
                "OtherConstruct",
                "A",
                "",
                "[GProperty(Construct = (GPropertyConstruct)3)] public override int P { get; set; }",
                "Construct (GPropertyConstruct)3 A.P Yes",
            ],
            [
                "DefaultValue",
                "A",
                "",
                "[DefaultValue(1)] public override int P { get; set; }",
                "DefaultValue A.P",
            ],
            [
                "All",
                "A",
                "",
                "[GProperty(\"x\", Construct = GPropertyConstruct.Only), DefaultValue(1)] public override int P { get; set; }",
                "name x A.P p; Construct Only A.P Yes; DefaultValue A.P",
            ],
            [
                "OfOverride",
                "Mid",
                "",
                "[GProperty(\"x\")] public override int P { get; set; }",
                "name x Mid.P p",
            ],
            [
                "ConstructOfOverride",
                "Mid",
                "",
                "[GProperty(Construct = GPropertyConstruct.No)] public override int P { get; set; }",
                "Construct No Mid.P Yes",
            ],
            [
                "InterfaceName",
                "Object",
                ", IBar",
                "[GProperty(\"x\")] public int Q { get; set; }",
                "name x IBar.Q bar-q",
            ],
            [
                "InterfaceSameName",
                "Object",
                ", IBar",
                "[GProperty(\"bar-q\")] public int Q { get; set; }",
                "",
            ],
            ["ExplicitBare", "Object", ", IBar", "[GProperty] int IBar.Q { get; set; }", ""],
            [
                "ExplicitConstruct",
                "Object",
                ", IBar",
                "[GProperty(Construct = GPropertyConstruct.No)] int IBar.Q { get; set; }",
                "Construct No IBar.Q Yes",
            ],
            [
                "InterfaceDefaultValue",
                "Object",
                ", IBar",
                "[DefaultValue(1)] public int Q { get; set; }",
                "DefaultValue IBar.Q",
            ],
            [
                "NoOriginal",
                "Object",
                "",
                "[GProperty(\"x\", Construct = GPropertyConstruct.Yes), DefaultValue(1)] public int R { get; set; }",
                "",
            ],
        ];

        [TestCaseSource(nameof(overrideNoEffectCases))]
        public void TestOverrideNoEffect(
            string row,
            string parent,
            string interfaces,
            string member,
            string expected
        )
        {
            var diagnostics = Run(
                Usings
                    + $$"""
                    [GType("Bar", IsProxyForUnmanagedType = true)]
                    interface IBar
                    {
                        [GProperty("bar_q", Construct = GPropertyConstruct.Yes)]
                        int Q { get; set; }
                    }

                    [GType]
                    partial class A : GISharp.Lib.GObject.Object
                    {
                        [GProperty("p", Construct = GPropertyConstruct.Yes)]
                        public virtual int P { get; set; }
                    }

                    [GType]
                    partial class Mid : A
                    {
                        public override int P { get; set; }
                    }

                    [GType]
                    sealed partial class Cls : {{(
                        parent == "Object" ? "GISharp.Lib.GObject.Object" : parent
                    )}}{{interfaces}}
                    {
                        {{member}}
                    }
                    """
            );
            var actual = diagnostics
                .Where(x => x.StartsWith("GI1213:", StringComparison.Ordinal))
                .Select(x =>
                {
                    var quoted = x.Split('\'');
                    return x.StartsWith("GI1213: The name", StringComparison.Ordinal)
                            ? $"name {quoted[1]} {quoted[7]} {quoted[9]}"
                        : x.StartsWith("GI1213: The Construct", StringComparison.Ordinal)
                            ? $"Construct {x.Split('(', 2)[1].Split(") that")[0]} {quoted[5]} {x.Split("(Construct ")[1].TrimEnd(')')}"
                        : $"DefaultValue {quoted[5]}";
                });
            Assert.That(
                string.Join("; ", actual),
                Is.EqualTo(expected),
                row + "\n" + string.Join("\n", diagnostics)
            );
            // (not GI1215 of what GI1213 reports)
            Assert.That(
                diagnostics.Where(x => x.StartsWith("GI1215", StringComparison.Ordinal)),
                Is.Empty,
                row
            );
        }

        // GI1215: a [DefaultValue] or Construct that the runtime doesn't take,
        // of a property that registers its own ParamSpec: a [DefaultValue] of
        // a pointer, GType, boxed type or object, whose ParamSpec has no
        // default value (GI1214 checks the others); a Construct other than
        // No, Yes or Only, of which the runtime makes no construct property.
        //
        // | member                                              | GI1215 |
        // |-----------------------------------------------------|--------|
        // | [DefaultValue(null)] IntPtr                         | a pointer |
        // | [DefaultValue(null)] GType                          | a GType |
        // | [DefaultValue(null)] Object?                        | an object |
        // | [DefaultValue(1)] CLong; (1u) CULong; ("x") Variant? | fixed: a C long, 0; a C unsigned long, 0; a Variant, null |
        // | [DefaultValue(null)] Variant?; [DefaultValue(typeof(CLong), "1")] CLong | fixed |
        // | [DefaultValue(1)] int                               | none |
        // | int, no [DefaultValue]; IntPtr, no [DefaultValue]   | none |
        // | Construct = No / Yes / Only                         | none |
        // | Construct = (GPropertyConstruct)3                   | Construct (GPropertyConstruct)3 |
        // | Construct = (GPropertyConstruct)(-1)                | Construct (GPropertyConstruct)-1 |
        static readonly object[][] noEffectCases =
        [
            [
                "Pointer",
                "[GProperty, DefaultValue((object?)null)] public IntPtr V { get; set; }",
                "DefaultValue a pointer",
            ],
            [
                "GType",
                "[GProperty, DefaultValue((object?)null)] public GType V { get; set; }",
                "DefaultValue a GType",
            ],
            [
                "Object",
                "[GProperty, DefaultValue((object?)null)] public GISharp.Lib.GObject.Object? V { get; set; }",
                "DefaultValue an object",
            ],
            [
                "CLong",
                "[GProperty, DefaultValue(1)] public System.Runtime.InteropServices.CLong V { get; set; }",
                "Fixed a C long 0",
            ],
            [
                "CULong",
                "[GProperty, DefaultValue(1u)] public System.Runtime.InteropServices.CULong V { get; set; }",
                "Fixed a C unsigned long 0",
            ],
            [
                "Variant",
                "[GProperty, DefaultValue(\"x\")] public GISharp.Lib.GLib.Variant? V { get; set; }",
                "Fixed a Variant null",
            ],
            [
                "VariantOfNull",
                "[GProperty, DefaultValue((object?)null)] public GISharp.Lib.GLib.Variant? V { get; set; }",
                "Fixed a Variant null",
            ],
            [
                "CLongConverted",
                "[GProperty, DefaultValue(typeof(System.Runtime.InteropServices.CLong), \"1\")] public System.Runtime.InteropServices.CLong V { get; set; }",
                "Fixed a C long 0",
            ],
            ["Int", "[GProperty, DefaultValue(1)] public int V { get; set; }", ""],
            [
                "None",
                "[GProperty] public int V { get; set; } [GProperty] public IntPtr W { get; set; }",
                "",
            ],
            ["No", "[GProperty(Construct = GPropertyConstruct.No)] public int V { get; set; }", ""],
            [
                "Yes",
                "[GProperty(Construct = GPropertyConstruct.Yes)] public int V { get; set; }",
                "",
            ],
            [
                "Only",
                "[GProperty(Construct = GPropertyConstruct.Only)] public int V { get; set; }",
                "",
            ],
            [
                "Other",
                "[GProperty(Construct = (GPropertyConstruct)3)] public int V { get; set; }",
                "Construct (GPropertyConstruct)3",
            ],
            [
                "Negative",
                "[GProperty(Construct = (GPropertyConstruct)(-1))] public int V { get; set; }",
                "Construct (GPropertyConstruct)-1",
            ],
        ];

        [TestCaseSource(nameof(noEffectCases))]
        public void TestNoEffect(string row, string member, string expected)
        {
            var diagnostics = Run(
                Usings
                    + $$"""
                    [GType]
                    sealed partial class Cls : GISharp.Lib.GObject.Object
                    {
                        {{member}}
                    }
                    """
            );
            var actual = diagnostics
                .Where(x => x.StartsWith("GI1215:", StringComparison.Ordinal))
                .Select(x =>
                    x.Contains("with the default value", StringComparison.Ordinal)
                        ? "Fixed "
                            + x.Split("the ParamSpec of ")[1].Split(" for it")[0]
                            + " "
                            + x.Split("with the default value ")[1].Split(',')[0]
                    : x.StartsWith("GI1215: The [DefaultValue]", StringComparison.Ordinal)
                        ? "DefaultValue " + x.Split("the ParamSpec of ")[1].Split(',')[0]
                    : "Construct " + x.Split('(', 2)[1].Split(") that")[0]
                );
            // (the fix, the same for all)
            Assert.That(
                diagnostics.Where(x =>
                    x.StartsWith("GI1215: The [DefaultValue]", StringComparison.Ordinal)
                    && !x.EndsWith(": remove it", StringComparison.Ordinal)
                ),
                Is.Empty
            );
            Assert.That(
                string.Join("; ", actual),
                Is.EqualTo(expected),
                row + "\n" + string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestOverrideConstructFlags()
        {
            // (of the parent's property, which GLib overrides)
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    partial class A : GISharp.Lib.GObject.Object
                    {
                        [GProperty("x", Construct = GPropertyConstruct.Yes)]
                        public virtual int X { get; set; }

                        [GProperty("y")]
                        public virtual int Y { get; set; }
                    }

                    [GType]
                    sealed partial class B : A
                    {
                        [GProperty("x")]
                        public override int X { get; set; } = 5;

                        [GProperty("y", Construct = GPropertyConstruct.Yes)]
                        public override int Y { get; set; } = 5;
                    }
                    """
            );
            Assert.That(
                Of(diagnostics, "GI1204"),
                Is.EqualTo(new[] { "X: GI1204" }),
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestOverrideOfParentsInterfaceGProperty()
        {
            // (the parent's implements a GType interface's: GLib finds it by
            // its name, among the parent's)
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    partial class A : GISharp.Lib.GObject.Object, GISharp.Lib.Gio.IAction
                    {
                        public virtual bool Enabled => true;
                    }

                    [GType]
                    sealed partial class B : A
                    {
                        [GProperty("enabled")]
                        public override bool Enabled => false;
                    }

                    [GType]
                    partial class C : GISharp.Lib.GObject.Object, GISharp.Lib.Gio.IAction
                    {
                        public virtual bool Enabled => true;
                    }

                    // (a bare [GProperty]: of the interface's name, as B's)
                    [GType]
                    sealed partial class D : C
                    {
                        [GProperty]
                        public override bool Enabled => false;
                    }
                    """
            );
            Assert.That(
                Of(diagnostics, "GI1212", "GI1213"),
                Is.Empty,
                string.Join("\n", diagnostics)
            );
        }

        // GI1212 of the implementation of an interface's property. IBar and
        // IBaz are GType interfaces (proxies), each with P with [GProperty]
        // ("bar-p", "baz-p"), and IBar with Q with a setter only; IFoo is a
        // plain one with P with [GProperty], and IQux with P and Q without.
        // GLib overrides a GType interface's property by its name; a plain
        // interface has none, and the runtime takes the first interface's
        // property with [GProperty], in the order of the interfaces.
        //
        // | D                                             | GI1212 |
        // |-----------------------------------------------|--------|
        // | : IBar, P                                     | none (overrides bar-p) |
        // | : IBar, explicit IBar.P                       | none |
        // | : IBar, Q { get; set; } (IBar.Q { set; })     | none (by its setter) |
        // | : IQux, P without [GProperty]                 | none (no GObject property) |
        // | : IQux, P with [GProperty]                    | implements: implement IQux.P explicitly |
        // | : IQux, Q with [GProperty] (IQux.Q { set; })  | implements (by its setter) |
        // | : IQux, explicit IQux.P with [GProperty]      | explicit: remove its [GProperty] |
        // | : IQux, P with [GProperty], explicit IQux.P   | none (the explicit one gets or sets P) |
        // | : IFoo, P                                     | of interface: remove IFoo.P's [GProperty] |
        // | : IFoo, explicit IFoo.P                       | of interface |
        // | : IFoo, P with [GProperty]                    | implements |
        // | : IQux, IBar, P, Q                            | implements, of P and Q |
        // | : IBar, IQux, P, Q                            | the same (the order decides nothing) |
        // | : IQux, IBar, P, Q, explicit IQux.P and IQux.Q | none |
        // | : IBar, IBaz, P                               | two: implement each explicitly |
        // | : IBar, IBaz, explicit IBar.P and IBaz.P      | none |
        static readonly object[][] interfaceImplementationCases =
        [
            ["GType", "IBar", "public int P { get; set; }", ""],
            ["GTypeExplicit", "IBar", "int IBar.P { get; set; }", ""],
            ["GTypeSetter", "IBar", "public int P { get; set; } public int Q { get; set; }", ""],
            [
                "PlainNotGProperty",
                "IQux",
                "public int P { get; set; } public int Q { get; set; }",
                "",
            ],
            [
                "Plain",
                "IQux",
                "[GProperty] public int P { get; set; } public int Q { get; set; }",
                "P: implements",
            ],
            [
                "PlainSetter",
                "IQux",
                "public int P { get; set; } [GProperty] public int Q { get; set; }",
                "Q: implements",
            ],
            [
                "PlainExplicitOwn",
                "IQux",
                "[GProperty] int IQux.P { get; set; } public int Q { get; set; }",
                "IQux.P: explicit",
            ],
            [
                "PlainForwarding",
                "IQux",
                "[GProperty] public int P { get; set; } int IQux.P { get => P; set => P = value; } public int Q { get; set; }",
                "",
            ],
            ["PlainGProperty", "IFoo", "public int P { get; set; }", "P: of interface"],
            ["PlainGPropertyExplicit", "IFoo", "int IFoo.P { get; set; }", "IFoo.P: of interface"],
            [
                "PlainGPropertyOwn",
                "IFoo",
                "[GProperty] public int P { get; set; }",
                "P: implements",
            ],
            [
                "PlainFirst",
                "IQux, IBar",
                "public int P { get; set; } public int Q { get; set; }",
                "P: implements\nQ: implements",
            ],
            [
                "GTypeFirst",
                "IBar, IQux",
                "public int P { get; set; } public int Q { get; set; }",
                "P: implements\nQ: implements",
            ],
            [
                "GTypeAndForwarding",
                "IQux, IBar",
                "public int P { get; set; } int IQux.P { get => P; set => P = value; } public int Q { get; set; } int IQux.Q { set => Q = value; }",
                "",
            ],
            [
                "TwoGType",
                "IBar, IBaz",
                "public int P { get; set; } public int Q { get; set; }",
                "P: two",
            ],
            [
                "TwoGTypeExplicit",
                "IBar, IBaz",
                "int IBar.P { get; set; } int IBaz.P { get; set; } public int Q { get; set; }",
                "",
            ],
        ];

        [TestCaseSource(nameof(interfaceImplementationCases))]
        public void TestInterfaceImplementation(
            string row,
            string interfaces,
            string members,
            string expected
        )
        {
            var diagnostics = Run(
                Usings
                    + $$"""
                    [GType("Bar", IsProxyForUnmanagedType = true)]
                    interface IBar
                    {
                        [GProperty("bar-p")]
                        int P { get; set; }

                        [GProperty("bar-q")]
                        int Q { set; }
                    }

                    [GType("Baz", IsProxyForUnmanagedType = true)]
                    interface IBaz
                    {
                        [GProperty("baz-p")]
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

                        int Q { set; }
                    }

                    [GType]
                    sealed partial class D : GISharp.Lib.GObject.Object, {{interfaces}}
                    {
                        {{members}}
                    }
                    """
            );
            var actual = diagnostics
                .Where(x => x.StartsWith("GI1212:", StringComparison.Ordinal))
                .Select(x =>
                    x.Split('\'')[1]
                    + ": "
                    + (
                        x.Contains("remove its [GProperty]", StringComparison.Ordinal) ? "explicit"
                        : x.Contains("remove [GProperty] from", StringComparison.Ordinal)
                            ? "of interface"
                        : x.Contains("two interfaces", StringComparison.Ordinal) ? "two"
                        : x.Contains("implement '", StringComparison.Ordinal) ? "implements"
                        : x
                    )
                );
            Assert.That(
                string.Join("\n", actual),
                Is.EqualTo(expected),
                row + "\n" + string.Join("\n", diagnostics)
            );
        }

        // The constructors of a class whose constructors are generated (for
        // a handle, without parameters, with ConstructProperties and, unless
        // it is sealed, with PropertyValues): one of those that the class
        // declares gets GI1102 ("copy"), and the generator leaves it out (no
        // CS0111, nor CS0121 of a this() to it); any other chains with
        // this(…) to a generated one, or to another of its own that does
        // (GI1102). No CS error in any row.
        //
        // | C declares                                              | result |
        // |---------------------------------------------------------|--------|
        // | (IntPtr, Transfer) : base(handle, ownership)            | GI1102: copy |
        // | () : base(PropertyValues.Empty)                         | GI1102: copy |
        // | (ConstructProperties) : base(…)                         | GI1102: copy |
        // | (PropertyValues) : base(…), not sealed                  | GI1102: copy |
        // | () : base(…), and (int) : this()                        | GI1102: copy, of () only |
        // | () : base(…), of a sealed class                         | GI1102: copy |
        // | (PropertyValues) : base(…), sealed                      | GI1102: not with this() |
        // | (int) : this()                                          | none |
        // | (int) : this(new ConstructProperties())                 | none |
        // | (int) : this(PropertyValues.Empty), not sealed          | none |
        // | (int) : this(x, 0), and (int, int) : this()             | none |
        // | (int) : this(), of an abstract class                    | none |
        // | (int) : base(PropertyValues.Empty)                      | GI1102: not with this() |
        // | (int), with no initializer (base())                     | GI1102: not with this() |
        // | (int) : base(IntPtr.Zero, Transfer.None)                | GI1102: not with this() |
        // | (int) : this(IntPtr.Zero, Transfer.None)                | GI1102: to the one for a handle |
        // | (int) : this(x, 0), and (int, int) : base(…)            | GI1102 of the second only |
        // | (ConstructProperties) : base(…), of its own class ConstructProperties | GI1102: not with this() (none is generated) |
        // | (ref IntPtr, Transfer) : this(), (out IntPtr, Transfer) : this() | none (C# overloads it with the generated one) |
        // | (ref PropertyValues) : this(), not sealed               | none (the same) |
        static readonly object[][] ownConstructorCases =
        [
            [
                "RefHandle",
                "partial",
                "public C(ref IntPtr handle, Transfer ownership) : this() { }",
                "",
            ],
            [
                "OutHandle",
                "partial",
                "public C(out IntPtr handle, Transfer ownership) : this() { handle = default; }",
                "",
            ],
            ["RefValues", "partial", "protected C(ref PropertyValues values) : this() { }", ""],
            [
                "Handle",
                "partial",
                "public C(IntPtr handle, Transfer ownership) : base(handle, ownership) { }",
                "GI1102: copy",
            ],
            [
                "Parameterless",
                "partial",
                "public C() : base(PropertyValues.Empty) { }",
                "GI1102: copy",
            ],
            [
                "ParameterlessAndThis",
                "partial",
                "public C() : base(PropertyValues.Empty) { } public C(int x) : this() { }",
                "GI1102: copy",
            ],
            [
                "ParameterlessOfSealed",
                "sealed partial",
                "public C() : base(PropertyValues.Empty) { }",
                "GI1102: copy",
            ],
            [
                "Struct",
                "partial",
                "public C(ConstructProperties properties) : base(properties.GetValues()) { }",
                "GI1102: copy",
            ],
            [
                "Values",
                "partial",
                "protected C(PropertyValues values) : base(values) { }",
                "GI1102: copy",
            ],
            [
                "ValuesOfSealed",
                "sealed partial",
                "C(PropertyValues values) : base(values) { }",
                "GI1102: generated",
            ],
            ["ThisParameterless", "partial", "public C(int x) : this() { }", ""],
            ["ThisStruct", "partial", "public C(int x) : this(new ConstructProperties()) { }", ""],
            ["ThisValues", "partial", "public C(int x) : this(PropertyValues.Empty) { }", ""],
            [
                "ThisOwn",
                "partial",
                "public C(int x) : this(x, 0) { } public C(int x, int y) : this() { }",
                "",
            ],
            ["Abstract", "abstract partial", "public C(int x) : this() { }", ""],
            [
                "BaseValues",
                "partial",
                "public C(int x) : base(PropertyValues.Empty) { }",
                "GI1102: generated",
            ],
            ["Implicit", "partial", "public C(int x) { }", "GI1102: generated"],
            [
                "BaseHandle",
                "partial",
                "public C(int x) : base(IntPtr.Zero, Transfer.None) { }",
                "GI1102: generated",
            ],
            [
                "ThisHandle",
                "partial",
                "public C(int x) : this(IntPtr.Zero, Transfer.None) { }",
                "GI1102: handle",
            ],
            [
                "ThisOwnBase",
                "partial",
                "public C(int x) : this(x, 0) { } public C(int x, int y) : base(PropertyValues.Empty) { }",
                "GI1102: generated",
            ],
            [
                "OwnStruct",
                "partial",
                "public class ConstructProperties { } public C(ConstructProperties properties) : base(PropertyValues.Empty) { }",
                "GI1102: generated",
            ],
        ];

        // (the message of a copy, by its parameters, and following it: the
        // code in DoConstructed(), which builds, without GI1102)
        [TestCase(
            "public Cls() : base(PropertyValues.Empty) { Count = 1; }",
            "Cls()",
            "the constructor without parameters, which creates the object",
            "put its code in an override of DoConstructed() that calls base.DoConstructed() first, which runs for each object of 'Cls' (also one that GLib creates), or in member initializers"
        )]
        [TestCase(
            "public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership) { Count = 1; }",
            "Cls(IntPtr handle, Transfer ownership)",
            "the constructor for a handle, by which GLib makes the proxies of objects of 'Cls'",
            "put any code of it in member initializers, which run in it"
        )]
        [TestCase(
            "protected Cls(PropertyValues properties) : base(properties) { Count = 1; }",
            "Cls(PropertyValues properties)",
            "the constructor with PropertyValues, by which subclasses create objects",
            "put its code in an override of DoConstructed() that calls base.DoConstructed() first, which runs for each object of 'Cls' (also one that GLib creates), or in member initializers"
        )]
        [TestCase(
            "public Cls(ConstructProperties p) : base(p.GetValues()) { Count = 1; }",
            "Cls(ConstructProperties properties)",
            "the constructor with ConstructProperties, which creates the object",
            "put its code in an override of DoConstructed() that calls base.DoConstructed() first, which runs for each object of 'Cls' (also one that GLib creates), or in member initializers"
        )]
        public void TestCopyOfGeneratedConstructor(
            string constructor,
            string signature,
            string copy,
            string fix
        )
        {
            var diagnostics = Run(
                Usings
                    + $$"""
                    [GType]
                    partial class Cls : GISharp.Lib.GObject.Object
                    {
                        public int Count { get; private set; }

                        {{constructor}}
                    }
                    """
            );
            Assert.That(
                diagnostics.Where(x =>
                    x.StartsWith("GI1102", StringComparison.Ordinal)
                    || x.StartsWith("CS", StringComparison.Ordinal)
                ),
                Is.EqualTo(
                    new[]
                    {
                        $"GI1102: The generator already writes '{signature}', {copy}: remove this constructor and {fix}",
                    }
                ),
                string.Join("\n", diagnostics)
            );
            var fixedDiagnostics = Run(
                Usings
                    + """
                    [GType]
                    partial class Cls : GISharp.Lib.GObject.Object
                    {
                        public int Count { get; private set; }

                        protected override void DoConstructed()
                        {
                            base.DoConstructed();
                            Count = 1;
                        }
                    }
                    """
            );
            Assert.That(
                fixedDiagnostics.Where(x =>
                    x.StartsWith("GI", StringComparison.Ordinal)
                    || x.StartsWith("CS", StringComparison.Ordinal)
                ),
                Is.Empty,
                string.Join("\n", fixedDiagnostics)
            );
        }

        [TestCaseSource(nameof(ownConstructorCases))]
        public void TestOwnConstructor(
            string row,
            string modifiers,
            string members,
            string expected
        )
        {
            var diagnostics = Run(
                Usings
                    + $$"""
                    [GType]
                    {{modifiers}} class C : GISharp.Lib.GObject.Object
                    {
                        {{members}}
                    }
                    """
            );
            var actual = diagnostics
                .Where(x =>
                    x.StartsWith("CS", StringComparison.Ordinal)
                    || x.StartsWith("GI1102:", StringComparison.Ordinal)
                )
                .Select(x =>
                    x.StartsWith("CS", StringComparison.Ordinal) ? x[..6]
                    : x.StartsWith("GI1102: The generator already writes", StringComparison.Ordinal)
                        ? "GI1102: copy"
                    : x.Contains("which wraps the handle", StringComparison.Ordinal)
                        ? "GI1102: handle"
                    : x.Contains("that the generator writes", StringComparison.Ordinal)
                        ? "GI1102: generated"
                    : x
                );
            Assert.That(
                string.Join("\n", actual),
                Is.EqualTo(expected),
                row + "\n" + string.Join("\n", diagnostics)
            );
        }

        // (a constructor with ConstructProperties by that name, of another
        // type of the generator's input, a parent's or the namespace's,
        // which the generated struct hides: a copy, GI1102 only, not
        // CS0111; by its full name, not)
        [TestCase(
            "GISharp.Lib.Gtk.Window",
            "public Cls(ConstructProperties p) : base(p.GetValues()) { }",
            "",
            "GI1102: copy"
        )]
        [TestCase(
            "GISharp.Lib.Gio.SimpleActionGroup",
            "public Cls(ConstructProperties p) : this() { }",
            "",
            "GI1102: copy"
        )]
        [TestCase(
            "GISharp.Lib.GObject.Object",
            "public Cls(ConstructProperties p) : this() { }",
            "struct ConstructProperties { }",
            "GI1102: copy"
        )]
        [TestCase(
            "GISharp.Lib.GObject.Object",
            "public Cls(Cls.ConstructProperties p) : this() { }",
            "struct ConstructProperties { }",
            "GI1102: copy"
        )]
        [TestCase(
            "GISharp.Lib.Gtk.Window",
            "public Cls(GISharp.Lib.Gtk.Window.ConstructProperties p) : this() { }",
            "",
            ""
        )]
        [TestCase(
            "GISharp.Lib.Gtk.Window",
            "public Cls(global::Cls.ConstructProperties p) : this() { }",
            "",
            "GI1102: copy"
        )]
        public void TestCopyOfStructConstructorByName(
            string parent,
            string member,
            string other,
            string expected
        )
        {
            var diagnostics = Run(
                Usings
                    + $$"""
                    {{other}}

                    [GType]
                    partial class Cls : {{parent}}
                    {
                        {{member}}
                    }
                    """
            );
            var actual = diagnostics
                .Where(x =>
                    x.StartsWith("CS", StringComparison.Ordinal)
                    || x.StartsWith("GI1102:", StringComparison.Ordinal)
                )
                .Select(x =>
                    x.StartsWith("CS", StringComparison.Ordinal) ? x[..6]
                    : x.StartsWith("GI1102: The generator already writes", StringComparison.Ordinal)
                        ? "GI1102: copy"
                    : x
                );
            Assert.That(
                string.Join("\n", actual),
                Is.EqualTo(expected),
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestStructConstructorOfParentOfTheName()
        {
            // (Nn.Window's constructor with Gtk.Window's struct, by its full
            // name, which the generated Nn.Window.ConstructProperties doesn't
            // hide: not a copy, and the generator writes its own)
            var diagnostics = Run(
                Usings
                    + """
                    namespace Nn
                    {
                        [GType]
                        partial class Window : GISharp.Lib.Gtk.Window
                        {
                            public Window(GISharp.Lib.Gtk.Window.ConstructProperties p) : this() { }
                        }
                    }
                    """
            );
            Assert.That(
                diagnostics.Where(x =>
                    x.StartsWith("CS", StringComparison.Ordinal)
                    || x.StartsWith("GI1102", StringComparison.Ordinal)
                ),
                Is.Empty,
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestInterfaceImplementationOfGenericAndOfParent()
        {
            // (a generic interface by its name in C#; D's override implements
            // IBar.P and IBaz.P by B's, which is B's GI1212, not D's: D
            // implements IQux.P, of no [GProperty], itself)
            var diagnostics = Run(
                Usings
                    + """
                    interface IG<T>
                    {
                        T P { get; set; }
                    }

                    [GType]
                    sealed partial class Gen : GISharp.Lib.GObject.Object, IG<int>
                    {
                        [GProperty]
                        public int P { get; set; }
                    }

                    [GType("Bar", IsProxyForUnmanagedType = true)]
                    interface IBar
                    {
                        [GProperty("bar-p")]
                        int Q { get; set; }
                    }

                    [GType("Baz", IsProxyForUnmanagedType = true)]
                    interface IBaz
                    {
                        [GProperty("baz-p")]
                        int Q { get; set; }
                    }

                    [GType("Qux", IsProxyForUnmanagedType = true)]
                    interface IQux
                    {
                        int Q { get; set; }
                    }

                    [GType]
                    partial class Base : GISharp.Lib.GObject.Object, IBar, IBaz
                    {
                        public virtual int Q { get; set; }
                    }

                    [GType]
                    sealed partial class Sub : Base, IQux
                    {
                        public override int Q { get; set; }
                    }
                    """
            );
            Assert.That(
                diagnostics.Where(x => x.StartsWith("GI1212", StringComparison.Ordinal)),
                Is.EquivalentTo(
                    new[]
                    {
                        "GI1212: 'P' is a GObject property, and it implements 'IG<int>.P', of an interface without [GType], which has no GObject property for GLib to override; implement 'IG<int>.P' explicitly, by a property without [GProperty] that gets or sets 'P'",
                        "GI1212: 'Q' implements 'IBar.Q' and 'IBaz.Q', the GObject properties of two interfaces, of which the runtime overrides one only; implement each of them explicitly",
                    }
                ),
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestPlainAndGTypeInterfaceProperty()
        {
            // (A's Enabled implements IPlain.Enabled too, GI1212; B
            // implements it explicitly, and GLib overrides IAction's)
            var diagnostics = Run(
                Usings
                    + """
                    interface IPlain
                    {
                        bool Enabled { get; }
                    }

                    [GType]
                    sealed partial class A : GISharp.Lib.GObject.Object, IPlain, GISharp.Lib.Gio.IAction
                    {
                        public bool Enabled => true;
                    }

                    [GType]
                    sealed partial class B : GISharp.Lib.GObject.Object, IPlain, GISharp.Lib.Gio.IAction
                    {
                        public bool Enabled => true;

                        bool IPlain.Enabled => Enabled;
                    }
                    """
            );
            Assert.That(
                Of(diagnostics, "GI1212", "GI1213"),
                Is.EqualTo(new[] { "Enabled: GI1212" }),
                string.Join("\n", diagnostics)
            );
            Assert.That(
                diagnostics.Count(x => x.Contains("'Enabled' is a GObject property")),
                Is.EqualTo(1)
            );
        }

        [Test]
        public void TestGeneratedParameterlessConstructor()
        {
            // (none is generated, as the parent has no constructor with
            // PropertyValues: the one that C# declares chains to Proxy(),
            // which wraps a handle)
            var diagnostics = Ids(
                Usings
                    + """
                    [GType("TestProxy", IsProxyForUnmanagedType = true)]
                    class Proxy : GISharp.Lib.GObject.Object
                    {
                        public Proxy() : base(IntPtr.Zero, Transfer.None) { }
                        public Proxy(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }

                    [GType]
                    sealed partial class Sub : Proxy
                    {
                    }
                    """
            );
            Assert.That(diagnostics, Is.EquivalentTo(new[] { "GI1102" }));
        }

        [Test]
        public void TestGenericProxyTypes()
        {
            // (without [GType] of their own: TypeExtensions gives them their
            // parent's, a proxy's)
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    sealed partial class A : GISharp.Lib.GObject.Object
                    {
                        [GProperty]
                        public GISharp.Lib.GLib.Strv<GISharp.Runtime.Utf8>? Names { get; set; }

                        [GProperty]
                        public GISharp.Lib.GLib.PtrArray<GISharp.Lib.GObject.Object>? Objects { get; set; }

                        [GSignal]
                        public event Action<
                            GISharp.Lib.GLib.Strv<GISharp.Runtime.Utf8>,
                            GISharp.Lib.GLib.HashTable<GISharp.Runtime.Utf8, GISharp.Runtime.Utf8>
                        >? Changed;

                        void Raise() => Changed?.Invoke(null!, null!);
                    }
                    """
            );
            Assert.That(
                Of(diagnostics, "GI1202", "GI1208"),
                Is.Empty,
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestDuplicateNameOfParentsProperty()
        {
            // (FindPropertyInfo() looks for the parent's name in the class too)
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    partial class A : GISharp.Lib.GObject.Object
                    {
                        [GProperty]
                        public int Foo { get; set; }
                    }

                    [GType]
                    sealed partial class B : A
                    {
                        [GProperty("foo")]
                        int X { get; set; }

                        [GProperty("foo")]
                        int Y { get; set; }
                    }
                    """
            );
            Assert.That(
                Of(diagnostics, "GI1205"),
                Is.EqualTo(new[] { "Y: GI1205" }),
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestOverrideWithoutGType()
        {
            // (of a parent whose [GType] has a name, which the runtime would
            // register again: GI1101 too)
            var diagnostics = Run(
                Usings
                    + """
                    [GType("TestNamedBase")]
                    partial class NamedBase : GISharp.Lib.GObject.Object
                    {
                        [GProperty]
                        public virtual int P { get; set; }
                    }

                    class Wrap : NamedBase
                    {
                        public override int P { get; set; }

                        public Wrap(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }
                    """
            );
            Assert.That(
                diagnostics.Where(x => !x.StartsWith("GI1220", StringComparison.Ordinal)),
                Is.EqualTo(
                    new[]
                    {
                        "GI1101: 'Wrap' has [GType] only by inheriting that of 'NamedBase': the runtime registers a class defined in C# only by its own [GType], with the code generated for it; add [GType] (and make it, and any class that it is nested in, partial)",
                    }
                ),
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestImplicitBaseOfAccessibleConstructor()
        {
            // (base() can't call the private one)
            var diagnostics = Run(
                Usings
                    + """
                    [GType("TestProxy", IsProxyForUnmanagedType = true)]
                    class A : GISharp.Lib.GObject.Object
                    {
                        private A() : base(IntPtr.Zero, Transfer.None) { }

                        protected A(PropertyValues? values = null) : base(values ?? PropertyValues.Empty) { }

                        public A(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }

                    // (by the constructor that the compiler declares: GI1001)
                    [GType]
                    sealed class B : A
                    {
                    }
                    """
            );
            Assert.That(
                Of(diagnostics, "GI1102"),
                Does.Not.Contain("B: GI1102"),
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestChainToOwnHandleConstructor()
        {
            // (from another constructor: it wraps a handle of an object of the
            // parent's GType, which Object(IntPtr, Transfer) refuses)
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    sealed partial class A : GISharp.Lib.GObject.Object
                    {
                        public A(int x) : this(IntPtr.Zero, Transfer.None) { }
                    }

                    [GType]
                    sealed partial class B : GISharp.Lib.GObject.Object
                    {
                        public B(int x) : this() { }
                    }
                    """
            );
            Assert.That(
                Of(diagnostics, "GI1102"),
                Is.EqualTo(new[] { "A: GI1102" }),
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestSignalNameOfOverride()
        {
            // (on the parent's [GSignal] only: the override's signal is the
            // parent's, which B doesn't register again)
            var diagnostics = TestGTypeClassGenerator
                .RunWithRules(
                    Usings
                        + """
                        [GType]
                        partial class A : GISharp.Lib.GObject.Object
                        {
                            [GSignal("bad.name")]
                            public virtual event Action? Sig;

                            protected void Raise() => Sig?.Invoke();
                        }

                        [GType]
                        sealed partial class B : A
                        {
                            public override event Action? Sig;

                            void RaiseB() => Sig?.Invoke();
                        }
                        """
                )
                .Diagnostics.Where(x => x.Id == "GI1207")
                .ToArray();
            Assert.That(
                diagnostics.Select(x => x.Location.SourceSpan.Start).Distinct().Count(),
                Is.EqualTo(1),
                string.Join(Environment.NewLine, diagnostics.Select(x => x.ToString()))
            );
        }

        [Test]
        public void TestVirtualMethodWithoutMarshal()
        {
            // (the class init installs an override, or an implementation of
            // an interface's virtual method, by the marshal class of its
            // [GVirtualMethod]: of none, GLib never calls it)
            var diagnostics = Run(
                Usings
                    + """
                    [GType("TestProxyVirtual", IsProxyForUnmanagedType = true)]
                    class B : Object, IFoo
                    {
                        public B(IntPtr handle, Transfer ownership) : base(handle, ownership) { }

                        protected B(PropertyValues values) : base(values) { }

                        [GVirtualMethod(typeof(Action))]
                        protected virtual void DoWithout() { }

                        [GVirtualMethod(typeof(Action), Marshal = typeof(object))]
                        protected virtual void DoWith() { }

                        public virtual void Plain() { }

                        void IFoo.DoFoo() { }

                        void IFoo.DoFooWith() { }
                    }

                    [GType("TestIFoo", IsProxyForUnmanagedType = true)]
                    interface IFoo
                    {
                        [GVirtualMethod(typeof(Action))]
                        void DoFoo();

                        [GVirtualMethod(typeof(Action), Marshal = typeof(object))]
                        void DoFooWith();
                    }

                    [GType]
                    sealed partial class C : B, IFoo
                    {
                        protected override void DoWithout() { }

                        protected override void DoWith() { }

                        public override void Plain() { }

                        void IFoo.DoFoo() { }

                        void IFoo.DoFooWith() { }
                    }

                    // (it overrides none of them itself)
                    [GType]
                    sealed partial class D : B { }
                    """
            );
            Assert.That(
                diagnostics.Where(x => x.StartsWith("GI1110", StringComparison.Ordinal)),
                Is.EquivalentTo(
                    new[]
                    {
                        "GI1110: 'C' overrides 'B.DoWithout', whose [GVirtualMethod] has no Marshal, so the class init doesn't install it and GLib never calls it: the binding of 'B' needs to be generated again",
                        "GI1110: 'C' implements 'IFoo.DoFoo', whose [GVirtualMethod] has no Marshal, so the class init doesn't install it and GLib never calls it: the binding of 'IFoo' needs to be generated again",
                    }
                ),
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestVirtualMethodWithoutMarshalOnce()
        {
            // (a method that overrides a virtual method without a marshal
            // class and implements interfaces' is reported once)
            var diagnostics = Run(
                Usings
                    + """
                    [GType("TestProxyVirtualOnce", IsProxyForUnmanagedType = true)]
                    class B : Object
                    {
                        public B(IntPtr handle, Transfer ownership) : base(handle, ownership) { }

                        protected B(PropertyValues values) : base(values) { }

                        [GVirtualMethod(typeof(Action))]
                        public virtual void DoBoth() { }
                    }

                    [GType("TestIBar", IsProxyForUnmanagedType = true)]
                    interface IBar
                    {
                        [GVirtualMethod(typeof(Action))]
                        void DoBoth();
                    }

                    [GType("TestIBaz", IsProxyForUnmanagedType = true)]
                    interface IBaz
                    {
                        [GVirtualMethod(typeof(Action))]
                        void DoBoth();
                    }

                    [GType]
                    sealed partial class C : B, IBar, IBaz
                    {
                        public override void DoBoth() { }
                    }
                    """
            );
            Assert.That(
                diagnostics.Where(x => x.StartsWith("GI1110", StringComparison.Ordinal)),
                Is.EqualTo(
                    new[]
                    {
                        "GI1110: 'C' overrides 'B.DoBoth', whose [GVirtualMethod] has no Marshal, so the class init doesn't install it and GLib never calls it: the binding of 'B' needs to be generated again",
                    }
                ),
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestSignalNameOfOverrideOfOverride()
        {
            // (C's signal is A's, which A registers, not B's: C doesn't
            // register it again)
            var diagnostics = TestGTypeClassGenerator
                .RunWithRules(
                    Usings
                        + """
                        [GType]
                        partial class A : GISharp.Lib.GObject.Object
                        {
                            [GSignal("bad.name")]
                            public virtual event Action? Sig;

                            protected void Raise() => Sig?.Invoke();
                        }

                        [GType]
                        partial class B : A
                        {
                            [GSignal("other")]
                            public override event Action? Sig;

                            protected void RaiseB() => Sig?.Invoke();
                        }

                        [GType]
                        sealed partial class C : B
                        {
                            [GSignal("bad.name")]
                            public override event Action? Sig;

                            void RaiseC() => Sig?.Invoke();
                        }
                        """
                )
                .Diagnostics.Where(x => x.Id is "GI1207" or "GI1210")
                .ToArray();
            Assert.That(
                diagnostics.Select(x => (x.Id, x.Location.SourceSpan.Start)).Distinct().Count(),
                Is.EqualTo(1),
                string.Join(Environment.NewLine, diagnostics.Select(x => x.ToString()))
            );
        }

        [Test]
        public void TestSignalOfOverrideOfPlainEvent()
        {
            // (B registers the signal of its override, with [GSignal], of an
            // event without it: its name is checked)
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    partial class A : GISharp.Lib.GObject.Object
                    {
                        public virtual event Action? Sig;

                        protected void Raise() => Sig?.Invoke();
                    }

                    [GType]
                    sealed partial class B : A
                    {
                        [GSignal("bad.name")]
                        public override event Action? Sig;

                        void RaiseB() => Sig?.Invoke();
                    }

                    // (of an event with [GSignal]: with a name of its own,
                    // C registers it too)
                    [GType]
                    partial class C : GISharp.Lib.GObject.Object
                    {
                        [GSignal("good-name")]
                        public virtual event Action? Sig;

                        protected void Raise() => Sig?.Invoke();
                    }

                    [GType]
                    sealed partial class D : C
                    {
                        [GSignal("bad,name")]
                        public override event Action? Sig;

                        void RaiseD() => Sig?.Invoke();
                    }
                    """
            );
            Assert.That(
                Of(diagnostics, "GI1207"),
                Is.EquivalentTo(new[] { "bad.name: GI1207", "bad,name: GI1207" }),
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestDuplicateSignalNameOfParentsStaticEvent()
        {
            // (GetEvents() registers it too)
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    partial class A : GISharp.Lib.GObject.Object
                    {
                        [GSignal("changed")]
                        public static event Action? Changed;

                        static void Raise() => Changed?.Invoke();
                    }

                    [GType]
                    sealed partial class B : A
                    {
                        [GSignal("changed")]
                        public event Action? Modified;

                        void RaiseB() => Modified?.Invoke();
                    }
                    """
            );
            Assert.That(
                Of(diagnostics, "GI1210"),
                Is.EqualTo(new[] { "Modified: GI1210" }),
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestConstructInitializerOfDefaultValue()
        {
            // (GLib sets the same: an initializer for a non-nullable property,
            // as GI1006 asks)
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    partial class A : GISharp.Lib.GObject.Object
                    {
                        [GProperty(Construct = GPropertyConstruct.Yes), DefaultValue("x")]
                        public virtual string Name { get; set; } = "x";

                        [GProperty(Construct = GPropertyConstruct.Yes), DefaultValue("x")]
                        public string Other { get; set; } = "y";

                        [GProperty(Construct = GPropertyConstruct.Yes), DefaultValue(5L)]
                        public long Number { get; set; } = 5L;

                        [GProperty(Construct = GPropertyConstruct.Yes), DefaultValue(-1)]
                        public int Negative { get; set; } = -1;

                        // (as the property's type: not the same value)
                        [GProperty(Construct = GPropertyConstruct.Yes), DefaultValue(0.1)]
                        public double Half { get; set; } = 0.1f;

                        // (as the property's type: the same value)
                        [GProperty(Construct = GPropertyConstruct.Yes), DefaultValue(2.0)]
                        public double Two { get; set; } = 2;
                    }

                    [GType]
                    sealed partial class B : A
                    {
                        [GProperty]
                        public override string Name { get; set; } = "x";
                    }
                    """
            );
            Assert.That(
                Of(diagnostics, "GI1204", "GI1006"),
                Is.EquivalentTo(new[] { "Other: GI1204", "Half: GI1204" }),
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestPlainInterfaceOfOverride()
        {
            // (B's override implements IPlain.Bar, which B implements; D's
            // implements what C implements, which is C's GI1212, not D's)
            var diagnostics = Run(
                Usings
                    + """
                    interface IPlain
                    {
                        [GProperty]
                        int Bar { get; }
                    }

                    [GType]
                    partial class A : GISharp.Lib.GObject.Object
                    {
                        [GProperty]
                        public virtual int Bar { get; set; }
                    }

                    [GType]
                    sealed partial class B : A, IPlain
                    {
                        public override int Bar { get; set; }
                    }

                    interface IPlain2
                    {
                        int Baz { get; }
                    }

                    [GType]
                    partial class C : GISharp.Lib.GObject.Object, IPlain2
                    {
                        [GProperty]
                        public virtual int Baz { get; set; }
                    }

                    [GType]
                    sealed partial class D : C
                    {
                        public override int Baz { get; set; }
                    }
                    """
            );
            Assert.That(
                Of(diagnostics, "GI1212", "GI1213"),
                Is.EquivalentTo(new[] { "Bar: GI1212", "Baz: GI1212" }),
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestProtectedConstructorWithoutOwnGType()
        {
            // (registered by the [GType] of Base, inherited; only a subclass
            // calls a protected constructor: Object(PropertyValues) creates a
            // Leaf)
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    partial class Base : GISharp.Lib.GObject.Object
                    {
                    }

                    class Mid : Base
                    {
                        protected Mid(PropertyValues values) : base(values) { }

                        public Mid(int x) : base(PropertyValues.Empty) { }

                        protected Mid(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }

                    [GType]
                    sealed partial class Leaf : Mid
                    {
                    }
                    """
            );
            Assert.That(
                Of(diagnostics, "GI1101"),
                Is.EqualTo(new[] { "Mid: GI1101" }),
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestConstructInitializerOfNamedConstant()
        {
            // (the same constant as [DefaultValue]'s)
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    sealed partial class A : GISharp.Lib.GObject.Object
                    {
                        const string DefaultName = "x";

                        [GProperty(Construct = GPropertyConstruct.Yes), DefaultValue(DefaultName)]
                        public string Name { get; set; } = DefaultName;

                        [GProperty(Construct = GPropertyConstruct.Yes), DefaultValue("")]
                        public string Empty { get; set; } = string.Empty;

                        [GProperty(Construct = GPropertyConstruct.Yes), DefaultValue("x")]
                        public string Other { get; set; } = string.Empty;
                    }
                    """
            );
            Assert.That(
                Of(diagnostics, "GI1204"),
                Is.EqualTo(new[] { "Other: GI1204" }),
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestConstructInitializerOfTypeDefault()
        {
            // (without [DefaultValue]: GLib sets the default of the type)
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    sealed partial class A : GISharp.Lib.GObject.Object
                    {
                        [GProperty(Construct = GPropertyConstruct.Yes)]
                        public int Zero { get; set; } = 0;

                        [GProperty(Construct = GPropertyConstruct.Yes)]
                        public bool False { get; set; } = false;

                        [GProperty(Construct = GPropertyConstruct.Yes)]
                        public string? Null { get; set; } = null;

                        [GProperty(Construct = GPropertyConstruct.Yes)]
                        public int One { get; set; } = 1;
                    }
                    """
            );
            Assert.That(
                Of(diagnostics, "GI1204"),
                Is.EqualTo(new[] { "One: GI1204" }),
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestConstructInitializerOfInterfaceProperty()
        {
            // (GLib copies the flags of a GType interface's property)
            var diagnostics = Run(
                Usings
                    + """
                    [GType("TestIface", IsProxyForUnmanagedType = true)]
                    interface IFoo
                    {
                        [GProperty("foo", Construct = GPropertyConstruct.Yes)]
                        int Foo { get; set; }
                    }

                    [GType]
                    sealed partial class A : GISharp.Lib.GObject.Object, IFoo
                    {
                        public int Foo { get; set; } = 5;
                    }
                    """
            );
            Assert.That(
                Of(diagnostics, "GI1204"),
                Is.EqualTo(new[] { "Foo: GI1204" }),
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestChainToProtectedConstructorWithoutOwnGType()
        {
            // (a public one creates an object of Mid by it, which
            // Object(PropertyValues) refuses)
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    partial class Base : GISharp.Lib.GObject.Object
                    {
                    }

                    class Mid : Base
                    {
                        public Mid() : this(0) { }

                        protected Mid(int x) : base() { }

                        public Mid(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }
                    """
            );
            Assert.That(
                Of(diagnostics, "GI1101"),
                Is.EqualTo(new[] { "Mid: GI1101" }),
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestConstructFlagsOfRoot()
        {
            // (of the class that registers the property: GLib overrides it,
            // with its flags, in the others, whatever their [GProperty])
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    partial class A : GISharp.Lib.GObject.Object
                    {
                        [GProperty("x", Construct = GPropertyConstruct.Yes)]
                        public virtual int X { get; set; }

                        [GProperty("y")]
                        public virtual int Y { get; set; }
                    }

                    [GType]
                    partial class B : A
                    {
                        [GProperty("x")]
                        public override int X { get; set; }

                        [GProperty("y", Construct = GPropertyConstruct.Yes)]
                        public override int Y { get; set; }
                    }

                    [GType]
                    sealed partial class C : B
                    {
                        public override int X { get; set; } = 5;

                        public override int Y { get; set; } = 5;
                    }
                    """
            );
            Assert.That(
                Of(diagnostics, "GI1204"),
                Is.EqualTo(new[] { "X: GI1204" }),
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestConstructInitializerOfConvertedDefaultValue()
        {
            // (of [DefaultValue(Type, string)], which converts the string at
            // run time: not known)
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    enum E
                    {
                        A,
                        B,
                    }

                    [GType]
                    sealed partial class A : GISharp.Lib.GObject.Object
                    {
                        [GProperty(Construct = GPropertyConstruct.Yes), DefaultValue(typeof(E), "B")]
                        public E P { get; set; } = E.B;
                    }
                    """
            );
            Assert.That(Of(diagnostics, "GI1204"), Is.Empty, string.Join("\n", diagnostics));
        }

        [Test]
        public void TestConstructInitializerOfDefaultValueOfAnotherType()
        {
            // (ObjectClass can't unbox it as the property's type: not of an
            // initializer)
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    enum E
                    {
                        A,
                        B,
                    }

                    [GType]
                    sealed partial class A : GISharp.Lib.GObject.Object
                    {
                        [GProperty(Construct = GPropertyConstruct.Yes), DefaultValue(5)]
                        public long L { get; set; } = 5;

                        [GProperty(Construct = GPropertyConstruct.Yes), DefaultValue(E.B)]
                        public E P { get; set; } = E.A;
                    }
                    """
            );
            Assert.That(
                Of(diagnostics, "GI1204"),
                Is.EqualTo(new[] { "P: GI1204" }),
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestArrayDefaultValue()
        {
            // (no crash)
            var diagnostics = Ids(
                Usings
                    + """
                    [GType]
                    sealed partial class A : GISharp.Lib.GObject.Object
                    {
                        [GProperty(Construct = GPropertyConstruct.Yes), DefaultValue(new int[] { 1 })]
                        public int P { get; set; } = 1;
                    }
                    """
            );
            Assert.That(diagnostics, Does.Not.Contain("AD0001").And.Not.Contain("GI1204"));
        }

        [Test]
        public void TestConstructInitializerOfOverriddenInterfaceProperty()
        {
            // (an override of the parent's implementation of a GType
            // interface's construct property: GetInterfaceMap() has it)
            var diagnostics = Run(
                Usings
                    + """
                    [GType("TestIface", IsProxyForUnmanagedType = true)]
                    interface IFoo
                    {
                        [GProperty("foo", Construct = GPropertyConstruct.Yes)]
                        int Foo { get; set; }
                    }

                    [GType]
                    partial class A : GISharp.Lib.GObject.Object, IFoo
                    {
                        public virtual int Foo { get; set; }
                    }

                    [GType]
                    sealed partial class B : A
                    {
                        public override int Foo { get; set; } = 5;
                    }
                    """
            );
            Assert.That(
                Of(diagnostics, "GI1204"),
                Is.EqualTo(new[] { "Foo: GI1204" }),
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestChainThroughSeveralConstructorsWithoutOwnGType()
        {
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    partial class Base : GISharp.Lib.GObject.Object
                    {
                    }

                    class Sub : Base
                    {
                        public Sub() : this(1) { }

                        protected Sub(int x) : this("s") { }

                        protected Sub(string s) : base() { }

                        public Sub(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }
                    """
            );
            Assert.That(
                Of(diagnostics, "GI1101"),
                Is.EqualTo(new[] { "Sub: GI1101" }),
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestConstructInitializerOfNonConstantDefault()
        {
            // (default(T) and IntPtr.Zero, the default of the type)
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    sealed partial class A : GISharp.Lib.GObject.Object
                    {
                        [GProperty(Construct = GPropertyConstruct.Yes)]
                        public IntPtr P { get; set; } = IntPtr.Zero;

                        [GProperty(Construct = GPropertyConstruct.Yes)]
                        public CLong L { get; set; } = default;
                    }
                    """
            );
            Assert.That(Of(diagnostics, "GI1204"), Is.Empty, string.Join("\n", diagnostics));
        }
    }
}
