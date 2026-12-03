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
        // the diagnostics of the source (with the generated code), as
        // "ID: message"
        static string[] Run(string source) =>
            TestGTypeClassGenerator
                .RunWithRules(source)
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
                        "GI1212: 'IFoo.Bar' overrides or implements 'IFoo.Bar', which is not a GObject property (with [GProperty], of a parent or of an interface with [GType]): GLib overrides it by its name, and finds none",
                    }
                )
            );
        }

        [Test]
        public void TestPropertyType()
        {
            var diagnostics = Run(
                Usings
                    + """
                    [GType]
                    enum E { A }

                    enum NotRegistered { A }

                    [GType]
                    sealed partial class A : GISharp.Lib.GObject.Object
                    {
                        [GProperty] public bool A1 { get; set; }
                        [GProperty] public double A2 { get; set; }
                        [GProperty] public string A3 { get; set; } = "";
                        [GProperty] public Utf8? A4 { get; set; }
                        [GProperty] public E A5 { get; set; }
                        [GProperty] public GISharp.Lib.GObject.Object? A6 { get; set; }
                        [GProperty] public GISharp.Lib.GLib.Bytes? A7 { get; set; }
                        [GProperty] public GType A8 { get; set; }
                        [GProperty] public System.Runtime.InteropServices.CLong A9 { get; set; }
                        [GProperty] public A? A10 { get; set; }
                        [GProperty] public GISharp.Lib.GLib.Variant? A11 { get; set; }

                        [GProperty] public int? B1 { get; set; }
                        [GProperty] public short B2 { get; set; }
                        [GProperty] public NotRegistered B3 { get; set; }
                        [GProperty] public int[]? B4 { get; set; }
                        [GProperty] public char B5 { get; set; }

                        // (GInterface, GParam, or abstract Boxed or Enum: the
                        // runtime makes no ParamSpec for them)
                        [GProperty] public GISharp.Lib.Gio.IFile? B6 { get; set; }
                        [GProperty] public ParamSpec? B7 { get; set; }
                        [GProperty] public Boxed? B8 { get; set; }
                        [GProperty] public Enum? B9 { get; set; }
                    }
                    """
            );
            Assert.That(
                diagnostics
                    .Where(x => x.StartsWith("GI1202", StringComparison.Ordinal))
                    .Select(x => x.Split('\'')[3]),
                Is.EquivalentTo(new[] { "B1", "B2", "B3", "B4", "B5", "B6", "B7", "B8", "B9" }),
                string.Join("\n", diagnostics)
            );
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

        [Test]
        public void TestPlainAndGTypeInterfaceProperty()
        {
            // (GLib overrides the GType interface's, by its name)
            var diagnostics = Run(
                Usings
                    + """
                    interface IPlain
                    {
                        [GProperty("enabled")]
                        bool Enabled { get; }
                    }

                    [GType]
                    sealed partial class A : GISharp.Lib.GObject.Object, IPlain, GISharp.Lib.Gio.IAction
                    {
                        public bool Enabled => true;
                    }
                    """
            );
            Assert.That(
                Of(diagnostics, "GI1212", "GI1213"),
                Is.Empty,
                string.Join("\n", diagnostics)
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
            // (GLib overrides the parent's property, by its name)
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
                    """
            );
            Assert.That(
                Of(diagnostics, "GI1212", "GI1213"),
                Is.Empty,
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
            // (Object(IntPtr, Transfer) checks a class's own [GType] only)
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
            Assert.That(Of(diagnostics, "GI1102"), Is.Empty, string.Join("\n", diagnostics));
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
                    // subclass's calls it)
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
