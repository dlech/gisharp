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
                            public int A { get; set; }

                            [GProperty("b_name")]
                            public string? B { get; init; }

                            [GSignal("my-signal")]
                            public event Action<int, string>? MySignal;

                            [GSignal]
                            public event Func<bool>? Other;

                            public C(int a) : base(PropertyValues.Empty)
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

                    // (registered by the [GType] of I, inherited)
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
                Is.EquivalentTo(new[] { "A", "B", "D", "E", "F", "G", "K", "L" }),
                string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestWrongBaseConstructor()
        {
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
                        public B() : base(true) { }
                    }

                    // (by the ConstructProperties of a GLib class, which
                    // chains to base(PropertyValues))
                    [GType]
                    sealed partial class E : GISharp.Lib.Gio.SimpleActionGroup
                    {
                        public E(int x) : base(new ConstructProperties()) { }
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
                diagnostics
                    .Where(x => x.StartsWith("GI1102", StringComparison.Ordinal))
                    .Select(x => x.Split('\'')[3]),
                Is.EquivalentTo(
                    new[]
                    {
                        "GISharp.Lib.GObject.Object.Object()",
                        "GISharp.Lib.GObject.Object.Object()",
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
        // test after this one)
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
                    partial class Parent : Object
                    {
                        public Parent() : base(PropertyValues.Empty) { }

                        protected Parent(PropertyValues values) : base(values) { }

                        public Parent(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }

                    [GType]
                    sealed partial class Cls : {{parent}}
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
        // only a subclass calls the constructor), and why.
        //
        // (Parent2's constructor for a handle has optional parameters, so an
        // implicit constructor chains to it. Only the GI1102 of a constructor
        // that wraps a handle is skipped of a class that can't be registered
        // by its type arguments: the one of a constructor that chains to a
        // parent's that creates an object isn't, as before.)
        //
        // | class                                       | chains to                               | GI1102               | why |
        // |---------------------------------------------|-----------------------------------------|----------------------|-----|
        // | [GType], not partial, no constructors       | Parent2's (IntPtr = 0, Transfer = None) | wraps                | the compiler's constructor calls it |
        // | [GType], partial, no constructors           | Parent2's (IntPtr = 0, Transfer = None) | wraps                | the generator's constructor calls it (declare one, to base(PropertyValues)) |
        // | [GType], a primary constructor              | Parent2's (IntPtr = 0, Transfer = None) | wraps                | the compiler's constructor calls it |
        // | [GType], abstract, public (int)             | Parent's base(IntPtr.Zero, ...)         | wraps                | of a class with [GType], whatever its access |
        // | [GType], generic Cls<T, U>, (int)           | Parent's base(IntPtr.Zero, ...)         | none                 | its GType name has a ',': it can't be registered, and GLib makes no proxies of it |
        // | [GType("TestNamedG2")], Cls<T, U>, (int)    | Parent's base(IntPtr.Zero, ...)         | wraps                | registered by its own name |
        // | [GType], of G<int, int>, (int)              | G's base(IntPtr.Zero, ...)              | none                 | its parent can't be registered, as above, nor it |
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
        // | [GType], (int) without an initializer       | Parent2's (IntPtr = 0, Transfer = None) | wraps                | its implicit base() calls it |
        // | inherited, (int) without an initializer     | Parent2's (IntPtr = 0, Transfer = None) | wraps, add [GType]   | the same; public, of a sealed class |
        // | [GType], a primary constructor (IntPtr)     | Parent(handle, Transfer.None)           | wraps                | once, of the primary constructor |
        // | [GType], generic Cls<T>, (int)              | Parent's base(IntPtr.Zero, ...)         | wraps                | registered as Cls<int> etc. |
        // | inherited, private protected (int)          | Parent's base(IntPtr.Zero, ...)         | wraps                | only a subclass calls it |
        // | inherited, sealed, protected (int)          | Parent's base(IntPtr.Zero, ...)         | wraps, add [GType]   | a sealed class has no subclasses: the class calls it (CS0628) |
        // | inherited, of Mid, inherited, (int)         | Parent's base(IntPtr.Zero, ...)         | wraps, add [GType]   | registered by Parent's [GType], as Mid |
        // | [GType], of G1<int[,]>, (int)               | G1's base(IntPtr.Zero, ...)             | none                 | its parent's GType name has a ',', of its type argument |
        // | inherited, of G1<int[,]>, (int)             | G1's base(IntPtr.Zero, ...)             | none                 | the same |
        // | [GType], of Mid without [GType] of Named    | Mid's base(IntPtr.Zero, ...)            | wraps                | GI1109 of Mid, which adding [GType] to Mid fixes |
        // | inherited, protected (int), by public this()| Parent's base(IntPtr.Zero, ...)         | wraps                | its callers aren't followed: GI1101 of the public one, once it chains to base(PropertyValues) |
        // | inherited, internal (int)                   | Parent's base(IntPtr.Zero, ...)         | wraps, add [GType]   | the assembly calls it |
        // | inherited, not sealed, no constructors      | Parent2's (IntPtr = 0, Transfer = None) | wraps, add [GType]   | the compiler's constructor is public, of a class that isn't abstract |
        // | [GType], (int)                              | this(), to (IntPtr = 0, Transfer = None)| wraps                | its own constructor for a handle, with default values |
        // | [GType], of Mid without [GType], of a named G of H<int, int> | Mid's base(IntPtr.Zero, ...) | none | H<int, int> can't be registered, which adding [GType] to Mid doesn't fix |
        // | [GType], of Mid<int, int> without [GType], of Named | Mid's base(IntPtr.Zero, ...) | wraps | GI1109 of Mid, which a named [GType] on Mid fixes, as of NamedTwoArguments |
        // | [GType("Te,st")], (int)                     | Parent's base(IntPtr.Zero, ...)         | wraps                | a name given by [GType] that isn't valid gets GI1103, and renaming it fixes that |
        // | inherited, of G1<int*[]>, (int)             | G1's base(IntPtr.Zero, ...)             | none                 | its parent's GType name has a '*', of its type argument |
        // | inherited, of G1<delegate*<void>[]>, (int)  | G1's base(IntPtr.Zero, ...)             | none                 | its parent's GType name has a '(', of its type argument |
        // | inherited, (int), without a constructor for a handle | Parent's base(IntPtr.Zero, ...) | wraps, add [GType]  | the message says to declare one |
        // | [GType], partial constructor (int)          | Parent's base(IntPtr.Zero, ...)         | wraps                | once, of its implementation |
        // | [GType], generic Cls<T, U>, (int)           | Cancellable's base()                    | creates              | as before: only the GI1102 of one that wraps a handle is skipped |
        // | [GType], generic Cls<T, U>, none            | Parent2's (IntPtr = 0, Transfer = None) | none                 | its GType name has a ',' |
        // | inherited, nested in Outer<T, U>, (int)     | Parent's base(IntPtr.Zero, ...)         | none                 | the same |
        // | [GType], nested in Outer<T>, (int)          | Parent's base(IntPtr.Zero, ...)         | wraps                | registered as Outer<int>+Cls etc. |
        // | inherited, of G<int, int>, (int)            | G's base(IntPtr.Zero, ...)              | none                 | its parent can't be registered |
        // | [GType], (int)                              | Parent3's base(IntPtr.Zero, ..., 0)     | wraps, of Parent3's  | none of Cls: a constructor of a parent defined in C# is taken to create an object; Parent3's (IntPtr, Transfer, int) gets it |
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
                partial class Parent10 : Object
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
                partial class Parent12 : Object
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
                "wraps, add [GType]",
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
                "wraps, add [GType]",
            ],
            ["InheritedImplicit", "sealed class Cls : Parent2 { }", "wraps, add [GType]"],
            ["InheritedAbstractImplicit", "abstract class Cls : Parent2 { }", "wraps"],
            [
                "InheritedPrimary",
                "sealed class Cls(IntPtr handle) : Parent(handle, Transfer.None) { }",
                "wraps, add [GType]",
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
                "wraps",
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
                "wraps",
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
                "wraps, add [GType]",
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
            ["PartialImplicit", "[GType] sealed partial class Cls : Parent2 { }", "wraps"],
            [
                "AbstractPublic",
                """
                [GType]
                abstract partial class Cls : Parent
                {
                    public Cls(int x) : base(IntPtr.Zero, Transfer.None) { }

                    public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }
                """,
                "wraps",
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

                    public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }
                """,
                null,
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
                "wraps",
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
                "wraps",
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
                "wraps, add [GType]",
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
                "wraps, add [GType]",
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
                "wraps",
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

                    public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }
                """,
                "wraps",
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
                "wraps, add [GType]",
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
                "wraps",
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
                "wraps, add [GType]",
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
                "wraps, add [GType]",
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

                    public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }
                """,
                null,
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
                "wraps",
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
                "wraps, add [GType]",
            ],
            [
                "PartialConstructor",
                """
                [GType]
                sealed partial class Cls : Parent
                {
                    public partial Cls(int x);

                    public partial Cls(int x) : base(IntPtr.Zero, Transfer.None) { }

                    public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }
                """,
                "wraps",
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

                    public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }
                """,
                "wraps",
            ],
            [
                "InheritedNotSealedImplicit",
                """
                class Cls : Parent2 { }
                """,
                "wraps, add [GType]",
            ],
            [
                "OwnHandleWithDefaults",
                """
                [GType]
                sealed partial class Cls : Parent
                {
                    public Cls(int x) : this() { }

                    public Cls(IntPtr handle = 0, Transfer ownership = Transfer.None)
                        : base(handle, ownership) { }
                }
                """,
                "wraps",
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

                    public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }
                """,
                "wraps",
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
                "wraps, add [GType]",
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
                    partial class Parent : Object
                    {
                        protected Parent(PropertyValues values) : base(values) { }

                        public Parent(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }

                    [GType]
                    partial class Parent2 : Object
                    {
                        protected Parent2(PropertyValues values) : base(values) { }

                        public Parent2(IntPtr handle = 0, Transfer ownership = Transfer.None)
                            : base(handle, ownership) { }
                    }

                    [GType("TestImplicitNamed")]
                    partial class Named : Object
                    {
                        protected Named(PropertyValues values) : base(values) { }

                        public Named(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }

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
                        : !x.Contains("which wraps a handle", StringComparison.Ordinal) ? x
                        : x.Contains("or add [GType]", StringComparison.Ordinal)
                            ? "wraps, add [GType]"
                        : x.Contains("or chain to base(PropertyValues)", StringComparison.Ordinal)
                            ? "wraps"
                        : x
                    ),
                Is.EqualTo(expected is null ? [] : new[] { expected }),
                row + "\n" + string.Join("\n", diagnostics)
            );
        }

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
        // handle has default values, Parent3's of ownership only; Named
        // has a named [GType].)
        //
        // | class    | chains to                                        | GI1102 | why |
        // |----------|--------------------------------------------------|--------|-----|
        // | [GType]  | Cancellable's base(handle, ownership)            | none   | wraps the handle |
        // | [GType]  | Parent's base(handle, ownership)                 | none   | the same |
        // | [GType]  | this(handle, ownership, 0), to base(handle, ...) | wraps  | the same, by another constructor, which gets GI1102 of its own: its callers aren't followed |
        // | [GType]  | Cancellable's base(IntPtr.Zero, ownership)       | none   | the arguments aren't followed |
        // | [GType]  | base(PropertyValues.Empty)                       | handle | creates another object |
        // | [GType]  | base(new SimpleActionGroup.ConstructProperties())| handle | the same |
        // | [GType]  | Parent's base()                                  | handle | the same, by Parent's base(PropertyValues) |
        // | [GType]  | Cancellable's base()                             | handle | g_cancellable_new(): another object |
        // | [GType]  | Cancellable's base(), implicitly                 | handle | the same |
        // | [GType]  | Parent's base(), implicitly                      | handle | the same as Parent's base() |
        // | [GType]  | Parent2's (IntPtr = 0, ...), implicitly          | handle | passes no handle: wraps none |
        // | [GType]  | Parent2's (IntPtr = 0, ...), by base()           | handle | the same |
        // | [GType]  | this(1), to base(PropertyValues.Empty)           | handle | creates another object |
        // | [GType], abstract | base(PropertyValues.Empty)              | handle | a subclass's proxy is made by it too |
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
        // | [GType]  | Parent3's base(handle), ownership by default     | none   | passes its handle; the ownership isn't checked, as the values of the arguments aren't (as Transfer.None) |
        // | [GType]  | this(new ConstructProperties()), generated       | handle | creates another object, by one in another tree |
        // | [GType], not sealed | this(PropertyValues.Empty), generated | handle | the same |
        // | [GType]  | this(1), to Parent2's base()                     | wraps, handle | of Cls(int), whose base() passes no handle, and of the constructor for a handle, which wraps none by it |
        // | [GType]  | this(1), to this(1, 2), to base(PropertyValues.Empty) | handle | creates another object |
        // | [GType]  | this(1), to Cls(int) { }, to Parent()            | handle | the same |
        // | [GType]  | base(), expression-bodied                        | handle | the same as Parent's base() |
        // | [GType], partial constructor | Parent's base()              | handle | once, of its implementation |
        // | [GType]  | this(1), to a partial Cls(int) : base()          | handle | creates another object, as Parent(): its implementation chains to it |
        // | [GType]  | Parent4's base(handle, ownership, 0)             | wraps  | of Parent4's, which takes a handle and more, taken to wrap it, as by this() |
        // | inherited | this(1), to a primary Cls(int) : Parent(PropertyValues.Empty) | handle | creates another object (and GI1101 of the primary constructor) |
        // | [GType]  | this(1), to a primary Cls(int) : Parent(PropertyValues.Empty) | handle | the same |
        // | [GType]  | this(handle, ownership, 0), to a primary (IntPtr, Transfer, int) : Parent(h, o) | wraps | of the primary constructor, as by this() to an explicit one |
        // | [GType]  | base(PropertyValues.Empty), of Parent5 without an accessible one for a handle | none | none can wrap one: base(handle, ownership) doesn't compile |
        // | inherited | this(1), to protected Cls(int) : base(PropertyValues.Empty) | handle | GI1102 instead of GI1101 of before |
        // | inherited, primary | Parent()                               | handle | the same |
        // | inherited | Parent6's base(), Parent6's for a handle private  | none   | GI1101 as before: none can wrap one, and Object(PropertyValues) refuses it |
        // | inherited, primary | Parent6's (), implicitly               | none   | the same |
        // | [GType]  | Parent7's base(handle, ownership, 0), which chains to base(PropertyValues) | handle | followed: creates another object |
        // | inherited | the same                                        | handle | the same |
        // | [GType]  | this(1), to a primary Cls(int) : Parent, implicitly | handle | creates another object, as Parent() |
        // | [GType]  | this(handle, ownership, 0), to Cls(IntPtr, Transfer, int) : Parent4's base(handle, ownership, x) | wraps | of Cls(IntPtr, Transfer, int); Parent4's wraps the handle, as directly |
        // | [GType]  | this(1), to Cls(int) : base(PropertyValues.Empty), of Parent5 | none | as by base(PropertyValues.Empty): none can wrap one |
        // | inherited | this(1), to protected Cls(int) : base(), of Parent6 | none | GI1101 as before, of the this() |
        // | [GType]  | this(1), to a primary Cls(int) : Parent8, implicitly, to Parent8's public (int = 0, ...) | handle | creates another object: Parent8's private (IntPtr = 0, Transfer = None, int = 0) isn't called |
        // | [GType]  | this(1), to Cls(int) : base(), to Parent9's (IntPtr = 0, Transfer = None, int = 0) | handle | passes no handle: wraps none (Parent9's gets GI1102 of its own) |
        // | [GType]  | this(1), to a primary Cls(int) : Parent9, implicitly | handle | the same |
        // | [GType], primary | Parent10's (IntPtr = 0, Transfer = None), implicitly, not its (params int[]) | handle | passes no handle; the message names the one that C# calls |
        // | [GType]  | the same, by an implicit base()                  | handle | the same |
        // | [GType]  | this(ownership: ownership, x: 1), to Cls(IntPtr = 0, Transfer = None, int = 0) : base(handle, ownership) | handle, wraps | passes no handle at the first step (and Cls(IntPtr, Transfer, int) gets GI1102 of its own) |
        // | [GType]  | Parent11's base(handle, ownership, 0), which chains by this() to Parent11's (IntPtr = 0, Transfer = None) | handle, wraps | passes no handle: wraps none (and Parent11's gets GI1102 of its own) |
        // | [GType]  | Parent14's base(handle, ownership), to its (IntPtr, Transfer, int = 0) that creates an object, its only one that takes a handle, not partial | none | none of the parent's wraps a handle: base(handle, ownership) can't (of a partial one, the generator declares the one for a handle, which base(handle, ownership) calls) |
        // | [GType]  | base(PropertyValues.Empty), of Parent15, whose only one that takes a handle is (IntPtr, Transfer, int = 0), which wraps it, not partial | handle, wraps | base(handle, ownership) calls that one (which gets GI1102 of its own) |
        // | [GType]  | base(PropertyValues.Empty), of Parent17, whose only one that takes a handle is (IntPtr, Transfer, int), which wraps it, not partial | handle, wraps | base(handle, ownership, 0) wraps it, which the message names, as base(handle, ownership) doesn't compile (and Parent17's gets GI1102 of its own) |
        // | [GType]  | Parent16's base(handle, ownership, 1), which chains to base(PropertyValues), Parent16 in another file | handle | followed in any file: creates another object |
        // | [GType]  | this(1), to Cls(int) : base(PropertyValues.Empty), in another file of the partial class | handle | the same |
        // | [GType]  | this(own: ownership, x: 1), to a primary Cls(IntPtr = 0, Transfer = None, int = 0) : Parent(ptr, own) | handle, wraps | passes no handle; the message says to chain to the primary constructor with its handle, which wraps it (and gets GI1102 of its own) |
        // | [GType], primary | Parent21's (params int[]), implicitly, not its (int = 0, params int[]) declared first | handle | creates another object; the message names the one that C# calls, of no default values |
        // | [GType]  | this(handle, ownership, 0), to Cls(IntPtr, Transfer, int) : base(PropertyValues.Empty) | handle | its own that takes a handle and more creates another object |
        // | [GType]  | base(PropertyValues.Empty), of Parent22, whose constructor for a handle the generator declares | handle | as of one declared |
        // | [GType]  | Parent22's base(handle, ownership), the generator's | none | wraps the handle |
        // | [GType]  | base(PropertyValues.Empty), of Parent23, whose only one that takes a handle is (IntPtr, Transfer, params object[]), which wraps it, not partial | handle, wraps | base(handle, ownership) calls it, which the message says (and Parent23's gets GI1102 of its own) |
        // | [GType]  | Parent24's base(handle, ownership, 1), which chains by this() to Parent24's for a handle | wraps | wraps the handle (Parent24's gets GI1102 of its own) |
        // | inherited, abstract | base(PropertyValues.Empty), protected   | handle | a subclass's proxy is made by it too |
        // | [GType], primary, on another part than the parent | Parent's (), implicitly | handle | creates another object |
        //
        // (Of a class with a primary constructor that isn't the one for a
        // handle, which every other constructor must call, the message says
        // to declare none, not only to chain to base(handle, ownership).)
        // | [GType], sealed, private | Parent's base()                  | handle | GLib doesn't call it (Object.GetInstance() calls a public one only), and C# calls of it wrap no handle either |
        // | [GType], private, of a nested subclass | Parent's base()    | handle | the nested subclass's, which GLib calls, chains to it |
        // | [GType], not sealed, protected | Parent's base()            | handle | a subclass's, which GLib calls, chains to it |
        // (of a row, the source of another file follows this line)
        const string AnotherFile = "// (another file)\n";

        static readonly object?[][] wrongBaseConstructorOfHandleConstructor =
        [
            [
                "ParentOfGLib",
                """
                [GType]
                sealed partial class Cls : Gio.Cancellable
                {
                    public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }
                """,
                null,
            ],
            [
                "ParentDefinedInCSharp",
                """
                [GType]
                sealed partial class Cls : Parent
                {
                    public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }
                """,
                null,
            ],
            [
                "OwnWrapping",
                """
                [GType]
                sealed partial class Cls : Gio.Cancellable
                {
                    Cls(IntPtr handle, Transfer ownership, int x) : base(handle, ownership) { }

                    public Cls(IntPtr handle, Transfer ownership) : this(handle, ownership, 0) { }
                }
                """,
                "wraps",
            ],
            [
                "OtherHandle",
                """
                [GType]
                sealed partial class Cls : Gio.Cancellable
                {
                    public Cls(IntPtr handle, Transfer ownership) : base(IntPtr.Zero, ownership) { }
                }
                """,
                null,
            ],
            [
                "Values",
                """
                [GType]
                sealed partial class Cls : Gio.Cancellable
                {
                    public Cls(IntPtr handle, Transfer ownership) : base(PropertyValues.Empty) { }
                }
                """,
                "handle",
            ],
            [
                "ConstructProperties",
                """
                [GType]
                sealed partial class Cls : Gio.SimpleActionGroup
                {
                    public Cls(IntPtr handle, Transfer ownership) : base(new Gio.SimpleActionGroup.ConstructProperties()) { }
                }
                """,
                "handle",
            ],
            [
                "ParentDefinedInCSharpCreating",
                """
                [GType]
                sealed partial class Cls : Parent
                {
                    public Cls(IntPtr handle, Transfer ownership) : base() { }
                }
                """,
                "handle",
            ],
            [
                "ParentOfGLibCreating",
                """
                [GType]
                sealed partial class Cls : Gio.Cancellable
                {
                    public Cls(IntPtr handle, Transfer ownership) : base() { }
                }
                """,
                "handle",
            ],
            [
                "ParentOfGLibImplicit",
                """
                [GType]
                sealed partial class Cls : Gio.Cancellable
                {
                    public Cls(IntPtr handle, Transfer ownership) { }
                }
                """,
                "handle",
            ],
            [
                "ParentDefinedInCSharpImplicit",
                """
                [GType]
                sealed partial class Cls : Parent
                {
                    public Cls(IntPtr handle, Transfer ownership) { }
                }
                """,
                "handle",
            ],
            [
                "HandleWithDefaultsImplicit",
                """
                [GType]
                sealed partial class Cls : Parent2
                {
                    public Cls(IntPtr handle, Transfer ownership) { }
                }
                """,
                "handle",
            ],
            [
                "HandleWithDefaults",
                """
                [GType]
                sealed partial class Cls : Parent2
                {
                    public Cls(IntPtr handle, Transfer ownership) : base() { }
                }
                """,
                "handle",
            ],
            [
                "OwnCreating",
                """
                [GType]
                sealed partial class Cls : Gio.Cancellable
                {
                    Cls(int x) : base(PropertyValues.Empty) { }

                    public Cls(IntPtr handle, Transfer ownership) : this(1) { }
                }
                """,
                "handle",
            ],
            [
                "Abstract",
                """
                [GType]
                abstract partial class Cls : Parent
                {
                    public Cls(IntPtr handle, Transfer ownership) : base(PropertyValues.Empty) { }
                }
                """,
                "handle",
            ],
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
                "handle",
            ],
            [
                "InheritedParentCreating",
                """
                sealed class Cls : Parent
                {
                    public Cls(IntPtr handle, Transfer ownership) : base() { }
                }
                """,
                "handle",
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
                "handle",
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
                "handle",
            ],
            [
                "OwnershipByDefault",
                """
                [GType]
                sealed partial class Cls : Parent3
                {
                    public Cls(IntPtr handle, Transfer ownership) : base(handle) { }
                }
                """,
                null,
            ],
            [
                "ThisToGenerated",
                """
                [GType]
                sealed partial class Cls : Parent
                {
                    public Cls(IntPtr handle, Transfer ownership) : this(new ConstructProperties()) { }
                }
                """,
                "handle",
            ],
            [
                "ThisToGeneratedValues",
                """
                [GType]
                partial class Cls : Parent
                {
                    public Cls(IntPtr handle, Transfer ownership) : this(PropertyValues.Empty) { }
                }
                """,
                "handle",
            ],
            [
                "ThisToBaseWithoutHandle",
                """
                [GType]
                sealed partial class Cls : Parent2
                {
                    Cls(int x) : base() { }

                    public Cls(IntPtr handle, Transfer ownership) : this(1) { }
                }
                """,
                "wraps, handle",
            ],
            [
                "TwoSteps",
                """
                [GType]
                sealed partial class Cls : Parent
                {
                    Cls(int x, int y) : base(PropertyValues.Empty) { }

                    Cls(int x) : this(x, 2) { }

                    public Cls(IntPtr handle, Transfer ownership) : this(1) { }
                }
                """,
                "handle",
            ],
            [
                "ThisToImplicitBase",
                """
                [GType]
                sealed partial class Cls : Parent
                {
                    Cls(int x) { }

                    public Cls(IntPtr handle, Transfer ownership) : this(1) { }
                }
                """,
                "handle",
            ],
            [
                "ExpressionBodied",
                """
                [GType]
                sealed partial class Cls : Parent
                {
                    public int X;

                    public Cls(IntPtr handle, Transfer ownership) : base() => X = 1;
                }
                """,
                "handle",
            ],
            [
                "PartialConstructor",
                """
                [GType]
                sealed partial class Cls : Parent
                {
                    public partial Cls(IntPtr handle, Transfer ownership);

                    public partial Cls(IntPtr handle, Transfer ownership) : base() { }
                }
                """,
                "handle",
            ],
            [
                "ThisToPartial",
                """
                [GType]
                sealed partial class Cls : Parent
                {
                    partial Cls(int x);

                    partial Cls(int x) : base() { }

                    public Cls(IntPtr handle, Transfer ownership) : this(1) { }
                }
                """,
                "handle",
            ],
            [
                "ParentHandleAndMore",
                """
                [GType]
                partial class Parent4 : Object
                {
                    protected Parent4(PropertyValues values) : base(values) { }

                    public Parent4(IntPtr handle, Transfer ownership) : base(handle, ownership) { }

                    protected Parent4(IntPtr handle, Transfer ownership, int x) : base(handle, ownership) { }
                }

                [GType]
                sealed partial class Cls : Parent4
                {
                    public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership, 0) { }
                }
                """,
                "wraps",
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
                "handle",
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
                "ParentWithoutHandle",
                """
                [GType]
                partial class Parent5 : Object
                {
                    protected Parent5(PropertyValues values) : base(values) { }

                    private Parent5(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }

                [GType]
                sealed partial class Cls : Parent5
                {
                    public Cls(IntPtr handle, Transfer ownership) : base(PropertyValues.Empty) { }
                }
                """,
                null,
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
                "handle",
            ],
            [
                "InheritedPrimaryExplicit",
                """
                sealed class Cls(IntPtr ptr, Transfer own) : Parent()
                {
                    public bool Owned => ptr != IntPtr.Zero && own == Transfer.Full;
                }
                """,
                "handle",
            ],
            [
                "InheritedParentWithoutHandle",
                """
                [GType]
                partial class Parent6 : Object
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
                partial class Parent6 : Object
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
                "ParentHandleAndMoreCreating",
                """
                [GType]
                partial class Parent7 : Object
                {
                    protected Parent7(PropertyValues values) : base(values) { }

                    public Parent7(IntPtr handle, Transfer ownership) : base(handle, ownership) { }

                    protected Parent7(IntPtr handle, Transfer ownership, int x) : base(PropertyValues.Empty) { }
                }

                [GType]
                sealed partial class Cls : Parent7
                {
                    public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership, 0) { }
                }
                """,
                "handle",
            ],
            [
                "InheritedParentHandleAndMoreCreating",
                """
                [GType]
                partial class Parent7 : Object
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
                "handle",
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
                "ThisToHandleAndMore",
                """
                [GType]
                partial class Parent4 : Object
                {
                    protected Parent4(PropertyValues values) : base(values) { }

                    public Parent4(IntPtr handle, Transfer ownership) : base(handle, ownership) { }

                    protected Parent4(IntPtr handle, Transfer ownership, int x) : base(handle, ownership) { }
                }

                [GType]
                sealed partial class Cls : Parent4
                {
                    Cls(IntPtr handle, Transfer ownership, int x) : base(handle, ownership, x) { }

                    public Cls(IntPtr handle, Transfer ownership) : this(handle, ownership, 0) { }
                }
                """,
                "wraps",
            ],
            [
                "ThisParentWithoutHandle",
                """
                [GType]
                partial class Parent5 : Object
                {
                    protected Parent5(PropertyValues values) : base(values) { }

                    private Parent5(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }

                [GType]
                sealed partial class Cls : Parent5
                {
                    Cls(int x) : base(PropertyValues.Empty) { }

                    public Cls(IntPtr handle, Transfer ownership) : this(1) { }
                }
                """,
                null,
            ],
            [
                "InheritedThisParentWithoutHandle",
                """
                [GType]
                partial class Parent6 : Object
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
                partial class Parent8 : Object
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
                "ThisToBaseWithoutHandleAndMore",
                """
                [GType]
                partial class Parent9 : Object
                {
                    protected Parent9(IntPtr handle = 0, Transfer ownership = Transfer.None, int z = 0)
                        : base(handle, ownership) { }

                    protected Parent9(PropertyValues values) : base(values) { }

                    public Parent9(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }

                [GType]
                sealed partial class Cls : Parent9
                {
                    Cls(int x) : base() { }

                    public Cls(IntPtr handle, Transfer ownership) : this(1) { }
                }
                """,
                "handle",
            ],
            [
                "ThisToPrimaryWithoutHandleAndMore",
                """
                [GType]
                partial class Parent9 : Object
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
                partial class Parent10 : Object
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
                "ImplicitParamsLast",
                """
                [GType]
                partial class Parent10 : Object
                {
                    public Parent10(params int[] a) : base(PropertyValues.Empty) { }

                    public Parent10(IntPtr handle = 0, Transfer ownership = Transfer.None)
                        : base(handle, ownership) { }

                    protected Parent10(PropertyValues values) : base(values) { }
                }

                [GType]
                sealed partial class Cls : Parent10
                {
                    public Cls(IntPtr handle, Transfer ownership) { }
                }
                """,
                "handle",
            ],
            [
                "ThisDefaultHandle",
                """
                [GType]
                sealed partial class Cls : Parent
                {
                    public Cls(IntPtr handle, Transfer ownership) : this(ownership: ownership, x: 1) { }

                    Cls(IntPtr handle = 0, Transfer ownership = Transfer.None, int x = 0)
                        : base(handle, ownership) { }
                }
                """,
                "handle, wraps",
            ],
            [
                "ParentThisDefaultHandle",
                """
                [GType]
                partial class Parent11 : Object
                {
                    protected Parent11(PropertyValues values) : base(values) { }

                    public Parent11(IntPtr handle = 0, Transfer ownership = Transfer.None)
                        : base(handle, ownership) { }

                    protected Parent11(IntPtr handle, Transfer ownership, int x) : this() { }
                }

                [GType]
                sealed partial class Cls : Parent11
                {
                    public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership, 0) { }
                }
                """,
                "handle, wraps",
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
                "ParentInAnotherFile",
                """
                [GType]
                sealed partial class Cls : Parent16
                {
                    public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership, 1) { }
                }

                // (another file)
                [GType]
                partial class Parent16 : Object
                {
                    protected Parent16(PropertyValues values) : base(values) { }

                    public Parent16(IntPtr handle, Transfer ownership) : base(handle, ownership) { }

                    public Parent16(IntPtr handle, Transfer ownership, int x)
                        : base(PropertyValues.Empty) { }
                }
                """,
                "handle",
            ],
            [
                "ThisToAnotherFile",
                """
                [GType]
                sealed partial class Cls : Parent
                {
                    public Cls(IntPtr handle, Transfer ownership) : this(1) { }
                }

                // (another file)
                partial class Cls
                {
                    Cls(int x) : base(PropertyValues.Empty) { }
                }
                """,
                "handle",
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
                partial class Parent21 : Object
                {
                    public Parent21(int x = 0, params int[] a) : base(PropertyValues.Empty) { }

                    public Parent21(params int[] a) : base(PropertyValues.Empty) { }

                    protected Parent21(PropertyValues values) : base(values) { }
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
                "ThisToOwnHandleAndMoreCreating",
                """
                [GType]
                sealed partial class Cls : Parent
                {
                    Cls(IntPtr handle, Transfer ownership, int x) : base(PropertyValues.Empty) { }

                    public Cls(IntPtr handle, Transfer ownership) : this(handle, ownership, 0) { }
                }
                """,
                "handle",
            ],
            [
                "GeneratedParentHandle",
                """
                [GType]
                partial class Parent22 : Object
                {
                    protected Parent22(PropertyValues values) : base(values) { }
                }

                [GType]
                sealed partial class Cls : Parent22
                {
                    public Cls(IntPtr handle, Transfer ownership) : base(PropertyValues.Empty) { }
                }
                """,
                "handle",
            ],
            [
                "GeneratedParentHandleWrapping",
                """
                [GType]
                partial class Parent22 : Object
                {
                    protected Parent22(PropertyValues values) : base(values) { }
                }

                [GType]
                sealed partial class Cls : Parent22
                {
                    public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }
                """,
                null,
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
                "ParentHandleAndMoreThis",
                """
                [GType("TestHandleParent24")]
                class Parent24 : Object
                {
                    protected Parent24(PropertyValues values) : base(values) { }

                    public Parent24(IntPtr handle, Transfer ownership) : base(handle, ownership) { }

                    public Parent24(IntPtr handle, Transfer ownership, int x)
                        : this(handle, ownership) { }
                }

                [GType]
                sealed partial class Cls : Parent24
                {
                    public Cls(IntPtr handle, Transfer ownership) : base(handle, ownership, 1) { }
                }
                """,
                "wraps",
            ],
            [
                "InheritedAbstract",
                """
                abstract class Cls : Parent
                {
                    protected Cls(IntPtr handle, Transfer ownership) : base(PropertyValues.Empty) { }
                }
                """,
                "handle",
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
            [
                "SealedPrivate",
                """
                [GType]
                sealed partial class Cls : Parent
                {
                    private Cls(IntPtr handle, Transfer ownership) : base() { }
                }
                """,
                "handle",
            ],
            [
                "NestedSubclassPrivate",
                """
                [GType]
                partial class Cls : Parent
                {
                    private Cls(IntPtr handle, Transfer ownership) : base() { }

                    [GType]
                    public sealed partial class Inner : Cls
                    {
                        public Inner(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }
                }
                """,
                "handle",
            ],
            [
                "NotSealedProtected",
                """
                [GType]
                partial class Cls : Parent
                {
                    protected Cls(IntPtr handle, Transfer ownership) : base() { }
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
                    partial class Parent : Object
                    {
                        public Parent() : base(PropertyValues.Empty) { }

                        protected Parent(PropertyValues values) : base(values) { }

                        public Parent(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }

                    [GType]
                    partial class Parent2 : Object
                    {
                        protected Parent2(PropertyValues values) : base(values) { }

                        public Parent2(IntPtr handle = 0, Transfer ownership = Transfer.None)
                            : base(handle, ownership) { }
                    }

                    [GType]
                    partial class Parent3 : Object
                    {
                        protected Parent3(PropertyValues values) : base(values) { }

                        public Parent3(IntPtr handle, Transfer ownership = Transfer.None)
                            : base(handle, ownership) { }
                    }

                    [GType("TestHandleNamed")]
                    partial class Named : Object
                    {
                        public Named() : base(PropertyValues.Empty) { }

                        protected Named(PropertyValues values) : base(values) { }

                        public Named(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }

                    """
                    + cls.Split(AnotherFile)[0],
                [
                    .. cls.Split(AnotherFile)
                        .Skip(1)
                        .Select(x => Usings + "using Object = GISharp.Lib.GObject.Object;\n\n" + x),
                ]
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
                        is "InheritedOwnCreating"
                            or "UnderNamed"
                            or "InheritedThisToPrimary"
                            or "InheritedParentWithoutHandle"
                            or "InheritedPrimaryParentWithoutHandle"
                            or "InheritedThisParentWithoutHandle"
                        ? 1
                        : 0
                ),
                row
            );
            // (and GI1102 of Parent8's and Parent9's constructors that take a
            // handle and more and wrap it, as of any constructor but the one
            // for a handle: Parent8's, private, that
            // ThisToPrimaryInaccessibleParent's primary constructor can't
            // call, and Parent9's, protected, to which Cls(int) passes no handle)
            static bool OfParent(string x) =>
                x.StartsWith("GI1102: This constructor of 'Parent8'", StringComparison.Ordinal)
                || x.StartsWith("GI1102: This constructor of 'Parent9'", StringComparison.Ordinal);
            Assert.That(
                diagnostics.Count(OfParent),
                Is.EqualTo(
                    row
                        is "ThisToPrimaryInaccessibleParent"
                            or "ThisToBaseWithoutHandleAndMore"
                            or "ThisToPrimaryWithoutHandleAndMore"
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
            if (row is "PrimaryParamsLast" or "ImplicitParamsLast")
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
                    partial class Parent : Object
                    {
                        protected Parent(PropertyValues values) : base(values) { }

                        public Parent(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }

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
        // implements IFooImplementation, with virtual M(). The runtime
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

                        public override void M() { }
                    }

                    [GType("TestProxyB2", IsProxyForUnmanagedType = true)]
                    class B2 : Object, IFoo
                    {
                        public B2(IntPtr handle, Transfer ownership) : base(handle, ownership) { }

                        public void M() { }

                        public int P => 0;
                    }

                    [GType("TestProxyB3", IsProxyForUnmanagedType = true)]
                    abstract class B3 : Object, IFoo
                    {
                        protected B3(IntPtr handle, Transfer ownership) : base(handle, ownership) { }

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
                        "GI1107: 'DoConstructed' should call base.DoConstructed(): GLib needs the parent's implementation",
                        "GI1107: 'DoDispose' should call base.DoDispose(): GLib needs the parent's implementation",
                    }
                )
            );
        }

        // GI1107 of an override of DoConstructed(), DoDispose() or
        // DoFinalize() (the virtual methods of Object whose overrides must
        // chain up), by how it calls the parent's, in a class registered in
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
        // | L : M<int>, M<T> abstract override, no [GType]      | can't call (L), of M<int> | the same, of a generic parent (registered by none: a proxy-like parent with a handle constructor) |
        // | M abstract override DoDispose(), alone              | none                      | no body: its overrides are checked |
        // | L : M, M new virtual DoDispose(); L overrides       | none                      | not Object's DoDispose() |
        // | DoDispatchPropertiesChanged() { }                   | none                      | not one of the three |
        // | not registered (a proxy class)                      | none                      | GLib doesn't call its overrides |
        // | class without [GType] of a registered parent        | should call               | registered in C#, by its parent's [GType] |
        // | [GType] class of a proxy parent (SimpleActionGroup) | should call               | the parent's is GLib's own |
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
                "abstract class M<T> : Object { protected M(IntPtr handle, Transfer ownership) : base(handle, ownership) { } protected abstract override void DoDispose(); } [GType] sealed partial class L : M<int> { protected override void DoDispose() { } }",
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
                new[] { "A.DoDispose: should" },
            ],
            [
                "ProxyParent",
                "[GType] sealed partial class A : GISharp.Lib.Gio.SimpleActionGroup { protected override void DoDispose() { } }",
                new[] { "A.DoDispose: should" },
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
                        == $"'{name}' should call base.{name}(): GLib needs the parent's implementation"
                    )
                    {
                        return $"{type}.{name}: should";
                    }
                    var abstracting = message.Split('\'')[3];
                    Assert.That(
                        message,
                        Is.EqualTo(
                            $"'{name}' cannot call base.{name}(), which '{abstracting}' makes abstract: GLib needs the implementation of {name}() that '{abstracting}' overrides"
                        ),
                        row
                    );
                    return $"{type}.{name}: can't, {abstracting}";
                })
                .ToArray();
            Assert.That(actual, Is.EquivalentTo(expected), row);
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
        // | [lib::GType] partial class B, class K : B with [GProperty] P, static Q | GI1101 K, GI1211 Q | K is registered by B's [GType], which is B's own (no GI1109); GI1101 of K's implicit constructor, as of any parent with [GType] |
        // | [GType] class A, [lib::GProperty] static S, [lib::GSignal] internal event | GI1211 S, GI1206 E | the same as of [GProperty] and [GSignal] |
        // | class C : lib::GISharp.Lib.GObject.Object, [GProperty] static Q | GI1101 C | the same as of a subclass of Object (ObjectReal) |
        // | [GType] class C : lib::GISharp.Lib.GObject.Object, [GProperty] static Q | GI1003 C, GI1102 C, GI1211 Q | registered as a subclass of Object (no GI1109), whose constructors the lib::Object lacks |
        // | class C : Object, [GProperty] static Q                         | GI1101 C | (ObjectReal) |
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
                    "GI1101: 'K' is a subclass of Object without [GType] of its own, which a class defined in C# needs, for its constructors and its [GProperty] and [GSignal] members; add [GType]",
                    "GI1211: 'Q' has [GProperty], but it is static or an indexer, which GLib can't get or set",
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
                    "GI1211: 'S' has [GProperty], but it is static or an indexer, which GLib can't get or set",
                    "GI1206: The event 'E' has [GSignal], but it is not a public field-like instance event (with no add and remove accessors), which GLib's signal calls",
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
                    "GI1003: Not all constructors of 'C' are generated, as its parent 'Object' lacks an accessible constructor for a handle, which the one for an object that GLib creates calls, and one for PropertyValues, which the ones with PropertyValues and with ConstructProperties call",
                    "GI1102: This constructor of 'C' chains to 'GISharp.Lib.GObject.Object.Object()', which creates an object of the parent's GType (or none); chain to base(PropertyValues), as base(PropertyValues.Empty), or to another constructor of 'C'",
                    "GI1211: 'Q' has [GProperty], but it is static or an indexer, which GLib can't get or set",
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
                new[] { "E", "Sub" },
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
                    if (message.Contains("when it loads", StringComparison.Ordinal))
                    {
                        Assert.That(
                            message,
                            Is.EqualTo(
                                $"The GType name '{args[1]}' of '{args[3]}' is the name of a type that GLib registers when it loads: GLib registers a name only once"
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
                        "GI1201: 'Internal' has [GProperty], but it is not registered: only public properties and explicit implementations of the properties of an interface are",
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
        // | string, Utf8, Filename, ByteString    | String    | no     |
        // | IntPtr, nint                          | Pointer   | no     |
        // | GType                                 | GType     | no     |
        // | Variant                               | Variant   | no     |
        // | Object, its subclass with [GType]     | Object    | no     |
        // | a subclass by a parent's [GType]      | Object    | no     |
        // | a proxy's subclass of Boxed (also a   | Boxed     | no     |
        // | generic one, e.g. Array<T>)           |           |        |
        // | a proxy struct (e.g. Value)           | Boxed     | no     |
        // | a generic type without [GType] of a   | the proxy's | no   |
        // | proxy (e.g. Strv<T>, of Object)       |           |        |
        // | [GType] enum of int or uint, a proxy  | Enum      | no     |
        // | the same, with [Flags]                | Flags     | no     |
        // | [GType] enum of long                  | none      | yes    |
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
            ["ByteString", "ByteString?", false],
            ["IntPtr", "IntPtr", false],
            ["NInt", "nint", false],
            ["GType", "GType", false],
            ["Variant", "GISharp.Lib.GLib.Variant?", false],
            ["Object", "GISharp.Lib.GObject.Object?", false],
            ["Own", "C?", false],
            ["Inherited", "Sub?", false],
            ["ProxyObject", "GISharp.Lib.Gio.Cancellable?", false],
            ["ProxyBoxed", "GISharp.Lib.GLib.Bytes?", false],
            ["ProxyStruct", "Value", false],
            ["GenericOfProxy", "GISharp.Lib.GLib.Strv<Utf8>?", false],
            ["GenericProxyBoxed", "GISharp.Lib.GLib.Array<int>?", false],
            ["GenericOfObject", "Gen<int>?", false],
            ["Enum", "MyEnum", false],
            ["EnumUInt", "MyUInt", false],
            ["Flags", "MyFlags", false],
            ["ProxyEnum", "GISharp.Lib.Gio.FileType", false],
            ["ProxyFlags", "GISharp.Lib.Gio.ApplicationFlags", false],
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
        // | of CLong, CULong, Variant  | none, or null                    | no               |
        // |                            | any constant (of no such type)   | yes, its type    |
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
            [
                "CLongOfInt",
                "System.Runtime.InteropServices.CLong",
                "DefaultValue(1)",
                "type int System.Runtime.InteropServices.CLong",
            ],
            [
                "CLongOfEnum",
                "System.Runtime.InteropServices.CLong",
                "DefaultValue(E.A)",
                "type Ns.E System.Runtime.InteropServices.CLong",
            ],
            [
                "CULongOfType",
                "System.Runtime.InteropServices.CULong",
                "DefaultValue(typeof(int))",
                "type System.Type System.Runtime.InteropServices.CULong",
            ],
            ["VariantOfNull", "GISharp.Lib.GLib.Variant?", "DefaultValue(null)", null!],
            [
                "VariantOfString",
                "GISharp.Lib.GLib.Variant?",
                "DefaultValue(\"x\")",
                "type string GISharp.Lib.GLib.Variant",
            ],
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
                    "GI1214: The default value of the property 'P', {0}, is not a value of the enum '{1}': GLib makes no property of it; give the property [DefaultValue] of a value of '{1}'",
                ["flags"] =
                    "GI1214: The default value of the property 'P', {0}, has bits that no value of the flags '{1}' has: GLib makes no property of it",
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

                        [GProperty("X")]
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

        [Test]
        public void TestPropertyKind()
        {
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    sealed partial class A : GISharp.Lib.GObject.Object
                    {
                        [GProperty]
                        public static int Static { get; set; }

                        [GProperty]
                        public int this[int i] => i;

                        // (FindPropertyInfo() gets the instance properties)
                        [GProperty("static")]
                        public int NotStatic { get; set; }
                    }
                    """
            );
            Assert.That(
                Of(diagnostics, "GI1211"),
                Is.EquivalentTo(new[] { "Static: GI1211", "this[]: GI1211" }),
                string.Join("\n", diagnostics)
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
                        // (an override: registered again)
                        public override event Action? Virtual;

                        void Raise() => Virtual?.Invoke();
                    }
                    """
            );
            Assert.That(
                Of(diagnostics, "GI1210"),
                Is.EquivalentTo(new[] { "MyNotify: GI1210", "Second: GI1210", "Virtual: GI1210" }),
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
            // (only from the class's own constructor for a handle: another
            // one would wrap a handle of an object of the parent's GType)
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
                    abstract partial class Base : Object
                    {
                        protected Base(PropertyValues values) : base(values) { }

                        public Base(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }

                    class GB<T> : Base
                    {
                        public GB(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }

                    class GGB<T> : GB<T>
                    {
                        public GGB(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }

                    [GType("TestNamed2")]
                    partial class Named2 : Object
                    {
                        protected Named2(PropertyValues values) : base(values) { }

                        public Named2(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }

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
            // (the runtime registers it by its parent's [GType], inherited)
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
            Assert.That(diagnostics, Is.Empty, string.Join("\n", diagnostics));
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
            // (registered by the [GType] of Base, inherited, with its
            // [GProperty]; abstract: Object(PropertyValues) creates a Leaf)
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
                        public Leaf() : base(PropertyValues.Empty) { }
                    }
                    """
            );
            Assert.That(diagnostics, Is.Empty, string.Join("\n", diagnostics));
        }

        [Test]
        public void TestOverrideName()
        {
            // (its own [GProperty] wins: GLib overrides the property by it)
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    partial class A : GISharp.Lib.GObject.Object
                    {
                        [GProperty("my-value")]
                        public virtual int MyValue { get; set; }

                        [GProperty("other")]
                        public virtual int Other { get; set; }
                    }

                    [GType]
                    sealed partial class B : A, GISharp.Lib.Gio.IAction
                    {
                        [GProperty]
                        public override int MyValue { get; set; }

                        [GProperty("other")]
                        public override int Other { get; set; }

                        [GProperty]
                        public bool Enabled => true;
                    }
                    """
            );
            Assert.That(
                diagnostics
                    .Where(x => x.StartsWith("GI1213", StringComparison.Ordinal))
                    .Select(x =>
                        x.Split('\'')[1] + ": " + x.Split('\'')[3] + " " + x.Split('\'')[7]
                    ),
                Is.EquivalentTo(new[] { "MyValue: MyValue my-value", "Enabled: Enabled enabled" }),
                string.Join("\n", diagnostics)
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

                    // (by another name)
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
                Is.EqualTo(new[] { "Enabled: GI1213" }),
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
            // (that the generator declares as C# would, for a class whose
            // other constructors it doesn't generate: GI1003)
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
            Assert.That(diagnostics, Does.Contain("GI1003").And.Contain("GI1102"));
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
                        [GProperty("Foo")]
                        int X { get; set; }

                        [GProperty("Foo")]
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
            // (FindPropertyInfo() finds the override by the object's type)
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
            Assert.That(Of(diagnostics, "GI1101"), Is.Empty, string.Join("\n", diagnostics));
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
            // (on the override, not again on the parent's [GSignal])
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
                Is.EqualTo(2),
                string.Join(Environment.NewLine, diagnostics.Select(x => x.ToString()))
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
                        public Leaf() : base(PropertyValues.Empty) { }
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
        public void TestChainToOwnHandleConstructorWithoutOwnGType()
        {
            // (Object(IntPtr, Transfer) checks a class's own [GType] only, so
            // it would make a proxy of Wrap for an object of another GType:
            // GLib makes the proxies of Wrap, registered by Base's [GType],
            // by its constructor for a handle, as of a class with its own)
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    partial class Base : GISharp.Lib.GObject.Object
                    {
                    }

                    class Wrap : Base
                    {
                        public Wrap(int x) : this(IntPtr.Zero, Transfer.None) { }

                        public Wrap(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }
                    """
            );
            Assert.That(
                Of(diagnostics, "GI1102"),
                Is.EqualTo(new[] { "Wrap: GI1102" }),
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
        public void TestChainToProtectedHandleWrapper()
        {
            // (which wraps a handle: no object is created)
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    partial class Base : GISharp.Lib.GObject.Object
                    {
                    }

                    class Thru : Base
                    {
                        public Thru(IntPtr handle, Transfer ownership) : base(handle, ownership) { }

                        protected Thru(IntPtr handle) : this(handle, Transfer.None) { }

                        public Thru() : this(IntPtr.Zero) { }
                    }
                    """
            );
            Assert.That(Of(diagnostics, "GI1101"), Is.Empty, string.Join("\n", diagnostics));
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

        [Test]
        public void TestParameterlessConstructorBody()
        {
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    sealed partial class Block : GISharp.Lib.GObject.Object
                    {
                        public int X { get; set; }

                        public Block() : base(PropertyValues.Empty)
                        {
                            X = 1;
                        }
                    }

                    [GType]
                    sealed partial class Expression : GISharp.Lib.GObject.Object
                    {
                        public int X { get; set; }

                        public Expression() : base(PropertyValues.Empty) => X = 1;
                    }

                    [GType]
                    abstract partial class Abstract : GISharp.Lib.GObject.Object
                    {
                        public int X { get; set; }

                        protected Abstract() : base(PropertyValues.Empty)
                        {
                            X = 1;
                        }
                    }

                    // (it can be called without arguments)
                    [GType]
                    partial class Optional : GISharp.Lib.GObject.Object
                    {
                        public int X { get; set; }

                        public Optional(int x = 1) : base(PropertyValues.Empty)
                        {
                            X = x;
                        }
                    }

                    [GType]
                    partial class Params : GISharp.Lib.GObject.Object
                    {
                        public int X { get; set; }

                        public Params(params int[] x) : base(PropertyValues.Empty)
                        {
                            X = x.Length;
                        }
                    }

                    // (the default value is on the declaration)
                    [GType]
                    partial class PartialOptional : GISharp.Lib.GObject.Object
                    {
                        public int X { get; set; }

                        public partial PartialOptional(int x = 1);

                        public partial PartialOptional(int x) : base(PropertyValues.Empty)
                        {
                            X = x;
                        }
                    }

                    // (without [GType] of its own, but only a subclass calls
                    // it, so it gets no GI1101; the subclass's constructors
                    // chain to the one with PropertyValues)
                    abstract class Mid : Abstract
                    {
                        protected Mid()
                        {
                            X = 2;
                        }

                        protected Mid(PropertyValues values) : base(values) { }

                        public Mid(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }

                    [GType]
                    sealed partial class Leaf : Mid
                    {
                    }

                    // (the one with PropertyValues of a sealed class: GLib
                    // doesn't run it)
                    [GType]
                    sealed partial class SealedValues : GISharp.Lib.GObject.Object
                    {
                        public int X { get; set; }

                        public SealedValues(PropertyValues? values = null)
                            : base(values ?? PropertyValues.Empty)
                        {
                            X = 1;
                        }
                    }

                    // (and of a class that isn't sealed, that only a subclass
                    // calls: GLib skips it too)
                    [GType]
                    partial class Values : GISharp.Lib.GObject.Object
                    {
                        public int X { get; set; }

                        protected Values(PropertyValues? values = null)
                            : base(values ?? PropertyValues.Empty)
                        {
                            X = 1;
                        }
                    }

                    // (generic, with GI1005: GLib creates an object of a
                    // subclass by the one for a handle)
                    [GType]
                    partial class Generic<T> : GISharp.Lib.GObject.Object
                    {
                        public int X { get; set; }

                        public Generic() : base(PropertyValues.Empty)
                        {
                            X = 1;
                        }

                        protected Generic(PropertyValues values) : base(values) { }

                        public Generic(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }

                    [GType]
                    sealed partial class OfGeneric : Generic<int>
                    {
                    }

                    // (generic, with a protected constructor for a handle: a
                    // subclass's constructor for a handle calls it)
                    [GType]
                    partial class ProtectedHandleGeneric<T> : GISharp.Lib.GObject.Object
                    {
                        public int X { get; set; }

                        public ProtectedHandleGeneric() : base(PropertyValues.Empty)
                        {
                            X = 1;
                        }

                        protected ProtectedHandleGeneric(IntPtr handle, Transfer ownership)
                            : base(handle, ownership) { }
                    }

                    // (nested in a generic class)
                    partial class Outer<T>
                    {
                        [GType]
                        public partial class Inner : GISharp.Lib.GObject.Object
                        {
                            public int X { get; set; }

                            public Inner() : base(PropertyValues.Empty)
                            {
                                X = 1;
                            }

                            public Inner(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                        }
                    }

                    [GType]
                    sealed partial class Labeled : GISharp.Lib.GObject.Object
                    {
                        public int X { get; set; }

                        public Labeled() : base(PropertyValues.Empty)
                        {
                            L:
                            X = 1;
                        }
                    }
                    """
            );
            Assert.That(
                Of(diagnostics, "GI1110"),
                Is.EquivalentTo(
                    new[]
                    {
                        "Block: GI1110",
                        "Expression: GI1110",
                        "Abstract: GI1110",
                        "Optional: GI1110",
                        "Params: GI1110",
                        "PartialOptional: GI1110",
                        "Mid: GI1110",
                        "SealedValues: GI1110",
                        "Labeled: GI1110",
                        "Generic: GI1110",
                        "Inner: GI1110",
                        "ProtectedHandleGeneric: GI1110",
                        "Values: GI1110",
                    }
                ),
                string.Join("\n", diagnostics)
            );
        }

        // GI1110 by whether the runtime can register the class's GType (and
        // those of its parents, which TypeExtensions.Register() registers
        // first): by the name that GetGTypeName() gives it, its
        // Type.ToString() unless [GType] has one, which
        // GType.AssertGTypeName() rejects with a comma, as of two type
        // arguments or more; and a parent without [GType] must inherit one
        // without a name, or be a generic class (or nested in one) of a
        // proxy, which the runtime maps to the proxy's GType. Each row: the
        // class 'Cls',
        // with a constructor that can be called without arguments that does
        // work, and a public one for a handle (which GLib calls for an
        // object that it creates, also of a generic class); then whether
        // GI1110 is expected, and why.
        //
        // | GType named by         | type arguments       | parent                  | GI1110 | why |
        // |------------------------|----------------------|-------------------------|--------|-----|
        // | own [GType]            | none                 | Object                  | yes    | registered as "Test-Cls" |
        // | own [GType], not valid | none                 | Object                  | no     | "Test-Clä" is rejected (GI1103) |
        // | own [GType("TestCls")] | none                 | Object                  | yes    | registered by the name |
        // | own [GType("a b")]     | none                 | Object                  | no     | the name is rejected (GI1103) |
        // | own [GType]            | Cls<T>               | Object                  | yes    | "Test-Cls--of--1System-Int32", of Cls<int> |
        // | own [GType]            | Outer<T>.Cls         | Object                  | yes    | "Test-Outer--of--1+ClsSystem-Int32", of Outer<int> |
        // | own [GType]            | Cls<T, U>            | Object                  | no     | "Test-Cls--of--2System-Int32,System-Int32": a comma, of any type arguments |
        // | own [GType]            | Outer<T>.Cls<U>      | Object                  | no     | "Test-Outer--of--1+Cls--of--1System-Int32,System-Int32" |
        // | own [GType]            | Outer<T, U>.Cls      | Object                  | no     | a comma too |
        // | own [GType("TestCls")] | Cls<T, U>            | Object                  | yes    | its first type arguments are registered by the name (others fail) |
        // | inherited (abstract)   | none                 | Base                    | yes    | registered as "Test-Cls", by its own Type.ToString() |
        // | inherited (abstract)   | Cls<T>               | Base                    | yes    | as of its own [GType] |
        // | inherited (abstract)   | Cls<T, U>            | Base                    | no     | as of its own [GType]: a comma |
        // | own [GType]            | none                 | G<int>                  | yes    | the parent is registered first, as "Test-G--of--1System-Int32" |
        // | own [GType]            | none                 | G2<int, string>         | no     | the parent's name has a comma |
        // | own [GType]            | none                 | G<Dictionary<int, int>> | no     | the parent's name has a comma, of its type argument's |
        // | own [GType]            | none                 | G<int[,]>               | no     | the parent's name has a comma: "...System-Int32," |
        // | own [GType]            | none                 | Named ([GType("a b")])  | no     | the parent's name is rejected |
        // | own [GType]            | none                 | N2<int, string> (named) | yes    | the parent is registered by its name |
        // | own [GType]            | none                 | P<int, int> (inherited) | no     | the parent's name, of its Type.ToString(), has a comma |
        // | own [GType]            | none                 | G<int*[]>               | no     | the parent's name: "...System-Int32*--Array--" |
        // | own [GType]            | none                 | G<delegate*<void>[]>    | no     | the parent's name: "...System-Void()--Array--" |
        // | own [GType]            | none                 | G<(int, int)>           | no     | the parent's name, of ValueTuple`2, has a comma |
        // | own [GType]            | none                 | G<int?>                 | yes    | "Test-G--of--1System-Nullable--of--1System-Int32" |
        // | own [GType]            | Cls<T>               | G<T>                    | yes    | the parent of Cls<int> is G<int> |
        // | own [GType]            | none                 | MidNamed : Named2 ([GType("TestNamed2")]) | no | MidNamed inherits the name, registered already (GI1109) |
        // | own [GType]            | none                 | MidProxy : InitiallyUnowned | no | MidProxy has no GType of its own (GI1109) |
        // | own [GType]            | none                 | MidProxyG<int> : InitiallyUnowned | yes | a generic class without [GType] of a proxy is mapped to its GType |
        // | own [GType]            | none                 | Outer<int>.MidNested : InitiallyUnowned | yes | the same, of a class nested in a generic one |
        // | own [GType]            | none                 | GM<int> : MidProxy      | no     | the runtime finds no GType of MidProxy, the generic class's parent |
        //
        // (registering the GType may fail by other reasons, which other rules
        // report: e.g. a name of GLib's, GI1104, or an interface defined in
        // C#, GI1108)
        //
        // (the other dimensions: the body, the accessibility of the
        // constructors, sealed and abstract, are those of the tests above)
        static readonly object[][] parameterlessConstructorByGTypeName =
        [
            ["OwnNoArguments", "[GType] partial class Cls : Object { BODY }", true],
            ["OwnNameNotValid", "[GType] partial class Clä : Object { BODY }", false],
            ["OwnNamed", "[GType(\"TestCls\")] partial class Cls : Object { BODY }", true],
            ["OwnNamedNotValid", "[GType(\"a b\")] partial class Cls : Object { BODY }", false],
            ["OwnOneArgument", "[GType] partial class Cls<T> : Object { BODY }", true],
            [
                "OwnInGenericClass",
                "partial class Outer<T> { [GType] public partial class Cls : Object { BODY } }",
                true,
            ],
            ["OwnTwoArguments", "[GType] partial class Cls<T, U> : Object { BODY }", false],
            [
                "OwnGenericInGenericClass",
                "partial class Outer<T> { [GType] public partial class Cls<U> : Object { BODY } }",
                false,
            ],
            [
                "OwnInClassWithTwoArguments",
                "partial class Outer<T, U> { [GType] public partial class Cls : Object { BODY } }",
                false,
            ],
            [
                "OwnNamedTwoArguments",
                "[GType(\"TestCls\")] partial class Cls<T, U> : Object { BODY }",
                true,
            ],
            ["InheritedNoArguments", "abstract class Cls : Base { ABSTRACT }", true],
            ["InheritedOneArgument", "abstract class Cls<T> : Base { ABSTRACT }", true],
            ["InheritedTwoArguments", "abstract class Cls<T, U> : Base { ABSTRACT }", false],
            ["ParentOneArgument", "[GType] partial class Cls : G<int> { BODY }", true],
            ["ParentTwoArguments", "[GType] partial class Cls : G2<int, string> { BODY }", false],
            [
                "ParentArgumentWithTwoArguments",
                "[GType] partial class Cls : G<System.Collections.Generic.Dictionary<int, int>> { BODY }",
                false,
            ],
            ["ParentArgumentArray", "[GType] partial class Cls : G<int[,]> { BODY }", false],
            ["ParentNameNotValid", "[GType] partial class Cls : Named { BODY }", false],
            [
                "ParentNamedTwoArguments",
                "[GType] partial class Cls : N2<int, string> { BODY }",
                true,
            ],
            [
                "ParentInheritedTwoArguments",
                "[GType] partial class Cls : P<int, int> { BODY }",
                false,
            ],
            [
                "ParentArgumentPointer",
                "[GType] unsafe partial class Cls : G<int*[]> { BODY }",
                false,
            ],
            [
                "ParentArgumentFunctionPointer",
                "[GType] unsafe partial class Cls : G<delegate*<void>[]> { BODY }",
                false,
            ],
            ["ParentArgumentTuple", "[GType] partial class Cls : G<(int, int)> { BODY }", false],
            ["ParentArgumentNullable", "[GType] partial class Cls : G<int?> { BODY }", true],
            ["ParentOfTypeParameter", "[GType] partial class Cls<T> : G<T> { BODY }", true],
            ["ParentWithoutGTypeOfNamed", "[GType] partial class Cls : MidNamed { BODY }", false],
            ["ParentWithoutGTypeOfProxy", "[GType] partial class Cls : MidProxy { BODY }", false],
            [
                "ParentGenericWithoutGTypeOfProxy",
                "[GType] partial class Cls : MidProxyG<int> { BODY }",
                true,
            ],
            [
                "ParentNestedInGenericWithoutGTypeOfProxy",
                "[GType] partial class Cls : Outer2<int>.MidNested { BODY }",
                true,
            ],
            [
                "ParentGenericWithoutGTypeOfNotProxy",
                "[GType] partial class Cls : GM<int> { BODY }",
                false,
            ],
        ];

        [TestCaseSource(nameof(parameterlessConstructorByGTypeName))]
        public void TestParameterlessConstructorByGTypeName(string row, string cls, bool expected)
        {
            const string parents = """
                [GType]
                partial class G<T> : Object
                {
                    protected G(PropertyValues values) : base(values) { }

                    public G(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }

                [GType]
                partial class G2<T, U> : Object
                {
                    protected G2(PropertyValues values) : base(values) { }

                    public G2(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }

                [GType("TestN2")]
                partial class N2<T, U> : Object
                {
                    protected N2(PropertyValues values) : base(values) { }

                    public N2(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }

                [GType("a b")]
                partial class Named : Object
                {
                    protected Named(PropertyValues values) : base(values) { }

                    public Named(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }

                [GType]
                abstract partial class Base : Object
                {
                    protected Base(PropertyValues values) : base(values) { }

                    public Base(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }

                [GType("TestNamed2")]
                partial class Named2 : Object
                {
                    protected Named2(PropertyValues values) : base(values) { }

                    public Named2(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }

                class MidNamed : Named2
                {
                    protected MidNamed(PropertyValues values) : base(values) { }

                    public MidNamed(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }

                class MidProxy : InitiallyUnowned
                {
                    protected MidProxy(PropertyValues values) : base(values) { }

                    public MidProxy(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }

                class MidProxyG<T> : InitiallyUnowned
                {
                    protected MidProxyG(PropertyValues values) : base(values) { }

                    public MidProxyG(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }

                class Outer2<T>
                {
                    public class MidNested : InitiallyUnowned
                    {
                        protected MidNested(PropertyValues values) : base(values) { }

                        public MidNested(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }
                }

                class GM<T> : MidProxy
                {
                    protected GM(PropertyValues values) : base(values) { }

                    public GM(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }

                abstract class P<T, U> : Base
                {
                    protected P(PropertyValues values) : base(values) { }

                    public P(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }
                """;
            var name = cls.Contains("Clä", StringComparison.Ordinal) ? "Clä" : "Cls";
            var body = $$"""
                public int X { get; set; }

                public {{name}}() : base(PropertyValues.Empty)
                {
                    X = 1;
                }

                public {{name}}(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                """;
            var source = cls.Replace("BODY", body, StringComparison.Ordinal)
                .Replace(
                    "ABSTRACT",
                    body.Replace(
                        $"public {name}()",
                        $"protected {name}()",
                        StringComparison.Ordinal
                    ),
                    StringComparison.Ordinal
                );
            var diagnostics = Run(
                Usings
                    + "using Object = GISharp.Lib.GObject.Object;\n"
                    + "namespace Test {\n"
                    + parents
                    + "\n"
                    + source
                    + "\n}\n"
            );
            // (of source that compiles, but for unsafe code, of a pointer,
            // which the test's compilation doesn't allow)
            Assert.That(
                diagnostics.Where(x =>
                    x.StartsWith("CS", StringComparison.Ordinal)
                    && !x.StartsWith("CS0227:", StringComparison.Ordinal)
                ),
                Is.Empty,
                row
            );
            Assert.That(
                Of(diagnostics, "GI1110"),
                Is.EqualTo(expected ? new[] { $"{name}: GI1110" } : []),
                row + "\n" + string.Join("\n", diagnostics)
            );
        }

        [Test]
        public void TestParameterlessConstructorWithoutBody()
        {
            // (empty, chaining only, with parameters, a proxy, static, the
            // generated one, and a class without [GType] of its own: GI1101)
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    sealed partial class Empty : GISharp.Lib.GObject.Object
                    {
                        public Empty() : base(PropertyValues.Empty) { }
                    }

                    [GType]
                    sealed partial class NoEffect : GISharp.Lib.GObject.Object
                    {
                        public NoEffect() : base(PropertyValues.Empty)
                        {
                            ;
                            { }
                            int unused;
                            static void F() { }
                            L:
                            ;
                            return;
                        }
                    }


                    [GType]
                    abstract partial class Abstract : GISharp.Lib.GObject.Object
                    {
                    }

                    sealed class Inherited : Abstract
                    {
                        public int X { get; set; }

                        public Inherited()
                        {
                            X = 2;
                        }
                    }

                    [GType]
                    sealed partial class Chained : GISharp.Lib.GObject.Object
                    {
                        public Chained() : this(1) { }

                        public Chained(int x) : base(PropertyValues.Empty)
                        {
                            X = x;
                        }

                        public int X { get; set; }

                        static Chained()
                        {
                            System.Console.WriteLine();
                        }
                    }

                    [GType]
                    sealed partial class Generated : GISharp.Lib.GObject.Object
                    {
                    }

                    // (generic and sealed, with an internal constructor for a
                    // handle: GLib can't call it, and there is no subclass)
                    [GType]
                    sealed partial class SealedInternalGeneric<T> : GISharp.Lib.GObject.Object
                    {
                        public int X { get; set; }

                        public SealedInternalGeneric() : base(PropertyValues.Empty)
                        {
                            X = 1;
                        }

                        internal SealedInternalGeneric(IntPtr handle, Transfer ownership)
                            : base(handle, ownership) { }
                    }

                    // (generic, with a private constructor for a handle: GLib
                    // can't call it, nor can a subclass)
                    [GType]
                    partial class PrivateHandleGeneric<T> : GISharp.Lib.GObject.Object
                    {
                        public int X { get; set; }

                        public PrivateHandleGeneric() : base(PropertyValues.Empty)
                        {
                            X = 1;
                        }

                        private PrivateHandleGeneric(IntPtr handle, Transfer ownership)
                            : base(handle, ownership) { }
                    }

                    // (generic, without a constructor for a handle: GLib
                    // creates no object of it, or of a subclass)
                    [GType]
                    partial class NoHandleGeneric<T> : GISharp.Lib.GObject.Object
                    {
                        public int X { get; set; }

                        public NoHandleGeneric() : base(PropertyValues.Empty)
                        {
                            X = 1;
                        }
                    }

                    [GType("TestProxyWithBody", IsProxyForUnmanagedType = true)]
                    class Proxy : GISharp.Lib.GObject.Object
                    {
                        public int X { get; set; }

                        public Proxy() : base(PropertyValues.Empty)
                        {
                            X = 1;
                        }

                        public Proxy(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                    }
                    """
            );
            Assert.That(Of(diagnostics, "GI1110"), Is.Empty, string.Join("\n", diagnostics));
        }
    }
}
