using System;
using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using GISharp.Analyzers;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Testing;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Testing;
using NUnit.Framework;
using static Microsoft.CodeAnalysis.DiagnosticSeverity;
using Verify = Microsoft.CodeAnalysis.CSharp.Testing.CSharpAnalyzerVerifier<
    GISharp.Analyzers.RefStructNullability,
    Microsoft.CodeAnalysis.Testing.DefaultVerifier
>;

namespace GISharp.Test.Analyzers
{
    public class Tests
    {
        static string SourceDirectory([CallerFilePath] string? path = null)
        {
            return Path.GetDirectoryName(path)!;
        }

        static string NugetConfig =>
            Path.GetFullPath(Path.Combine(SourceDirectory(), "..", "nuget.config"));

        static readonly ReferenceAssemblies refAsm = new ReferenceAssemblies(
            "net11.0",
            new PackageIdentity("Microsoft.NETCore.App.Ref", "11.0.0"),
            Path.Combine("ref", "net11.0")
        )
            .AddPackages(ImmutableArray.Create(new PackageIdentity("GISharp.Runtime", "1.0.0")))
            .WithNuGetConfigFilePath(NugetConfig);

        // the parameter names of GI0001 of the source, and its errors (and
        // the analyzer's exceptions, AD0001)
        static (string[] Names, string[] Errors) Run(
            string source,
            NullableContextOptions nullable = NullableContextOptions.Enable
        )
        {
            // (the framework and GISharp, which this project references)
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
                .Split(Path.PathSeparator)
                .Select(x => MetadataReference.CreateFromFile(x));
            var compilation = CSharpCompilation.Create(
                "Test",
                [CSharpSyntaxTree.ParseText(source)],
                references,
                new CSharpCompilationOptions(
                    OutputKind.DynamicallyLinkedLibrary,
                    nullableContextOptions: nullable,
                    allowUnsafe: true
                )
            );
            var diagnostics = compilation
                .WithAnalyzers([new RefStructNullability()])
                .GetAllDiagnosticsAsync()
                .GetAwaiter()
                .GetResult();
            return (
                [
                    .. diagnostics
                        .Where(x => x.Id == "GI0001")
                        .Select(x => x.GetMessage(CultureInfo.InvariantCulture).Split('\'')[1]),
                ],
                [
                    .. diagnostics
                        .Where(x => x.Severity == DiagnosticSeverity.Error || x.Id == "AD0001")
                        .Select(x => x.ToString()),
                ]
            );
        }

        // GI0001 of an argument of a ref struct parameter with [DisallowNull]
        // (here Span<byte> s of M(), UnownedUtf8 s of U(), ReadOnlySpan<byte>
        // s of RO(), ReadOnlySpan<char> s of MS(), and r of MR(), MR1(), MR2(),
        // MN(), MC() and MG<U>(), of ref structs R0, R1, R2, RN, RC and
        // RG<U>), by the
        // argument:
        // whether the ref struct it gives may hold no reference, as default
        // does. (Not a row: U(null), which doesn't compile, as null converts
        // to both string and Utf8.)
        //
        // | argument                          | GI0001 | why |
        // |-----------------------------------|--------|-----|
        // | default                           | s      | no reference |
        // | default(Span<byte>)               | s      | the same |
        // | (default)                         | s      | the same, in parentheses |
        // | default!                          | none   | suppressed |
        // | null                              | s      | of the null array (Span's conversion of an array) |
        // | (null)                            | s      | the same, in parentheses |
        // | null!                             | none   | suppressed |
        // | (byte[]?)null                     | s      | the same, cast |
        // | (Span<byte>)null                  | s      | the same, cast to Span |
        // | (Span<byte>)null!                 | none   | suppressed |
        // | b, byte[]? null                   | s      | a reference that nullable analysis finds may be null |
        // | b!                                | none   | suppressed |
        // | (b!)                              | none   | the same, in parentheses |
        // | p, byte[]?, checked for null      | none   | nullable analysis finds it isn't null |
        // | new byte[1]                       | none   | not null |
        // | G(), returning a byte[]? null     | s      | a reference that may be null, by its declaration |
        // | a?[0], a byte[]?[]?               | s      | the same, of ?. |
        // | t, a string? null, to MS()        | s      | the same, of string's conversion to ReadOnlySpan<char> |
        // | u, a U? (unconstrained), to MG()  | r      | the same, of a type parameter's value, by RG<U>'s operator |
        // | i, an int? null, to MN()          | r      | the same, of a Nullable<int>, by RN's operator |
        // | default(int?), to MN()            | r      | the same |
        // | default(int), to MN()             | none   | 0, converted to int?, isn't null |
        // | new int(), to MN()                | none   | the same |
        // | i ?? default(int), to MN()        | none   | the same |
        // | c ? 1 : default, to MN()          | none   | the same |
        // | default(int), to MG<object>()     | none   | the same, boxed |
        // | b, null, #nullable disable in F() | s      | nullable analysis still runs in F(), and finds it null |
        // | u, Utf8? null, to U()             | s      | the same, of Utf8's conversion |
        // | new Utf8("x"), to U()             | none   | not null |
        // | c ? new byte[1] : null            | s      | a branch is null |
        // | c ? default : x                   | s      | the same, of Span<byte> |
        // | c ? x : c ? x : default           | s      | the same, nested |
        // | c ? x : x                         | none   | neither branch is |
        // | true ? default : x                | s      | the branch that the constant condition takes is |
        // | false ? default : x               | none   | it isn't |
        // | true ? new byte[1] : null         | none   | the same, of a reference (by nullable analysis) |
        // | c ? default! : x                  | none   | the branch is suppressed |
        // | (c ? default : x)!                | none   | the conditional is suppressed |
        // | c switch { true => default, ... } | s      | an arm is default |
        // | c switch { true => x, _ => x }    | none   | no arm is |
        // | b ?? default(Span<byte>), b null  | s      | the right of ?? is default |
        // | b ?? new Span<byte>()             | s      | the same |
        // | b ?? new byte[1]                  | none   | neither side is |
        // | []                                | s      | an empty collection expression: no reference |
        // | [1]                               | none   | a collection with an element |
        // | [], to MC(), of RC's builder      | none   | the builder's value isn't followed |
        // | new Span<byte>()                  | s      | no constructor: default |
        // | new Span<byte>() { }              | s      | the same, with an empty initializer |
        // | new()                             | s      | the same, target-typed |
        // | new R0(), to MR()                 | none   | R0's own constructor without parameters |
        // | new R1(), to MR1()                | r      | default: new() binds to none of R1's constructors, R1(int a = 0) |
        // | new Span<byte>(new byte[1])       | none   | of an array |
        // | new Span<byte>(b), b null         | none   | a constructor's arguments aren't followed (false negative: it gives default) |
        // | b.AsSpan(), b null                | none   | a method's result isn't followed (false negative: it gives default) |
        // | Span<byte>.Empty                  | none   | nor a property's (false negative: it is default) |
        // | v = default, v a Span<byte>       | none   | nor an assignment's (false negative) |
        // | default(Span<byte>) with { }      | none   | nor with's (false negative) |
        // | default(Span<byte>), to RO()      | s      | ReadOnlySpan's conversion of Span keeps it |
        // | default(ArraySegment<byte>)       | s      | the same, of Span's conversion of ArraySegment |
        // | new ArraySegment<byte>()          | s      | the same |
        // | new S1(), S1's operator to Span   | none   | an operator of a value (not Span's) isn't followed |
        // | default(S1)                       | none   | the same |
        // | (K?)null, K's operator to Span    | s      | an operator of a null reference: assumed to give none, as Span's and Utf8's |
        // | stackalloc byte[1]                | none   | a reference |
        // | stackalloc byte[0]                | s      | no reference, as [] |
        // | stackalloc byte[(byte)0]          | s      | the same, of a byte |
        // | stackalloc byte[] { }             | s      | the same, without elements |
        // | stackalloc byte[0], to MR2()      | none   | by R2's operator, of a value: not followed, as S1's |
        // | stackalloc byte[n]                | none   | a length that isn't constant isn't followed |
        // | x, a parameter                    | none   | a ref struct's variable: nullable analysis doesn't follow it |
        // | v, a local of default             | none   | the same |
        static readonly object?[][] byArgument =
        [
            ["Default", "M(default);", "s"],
            ["DefaultOfType", "M(default(Span<byte>));", "s"],
            ["DefaultInParentheses", "M((default));", "s"],
            ["DefaultSuppressed", "M(default!);", null],
            ["Null", "M(null);", "s"],
            ["NullInParentheses", "M((null));", "s"],
            ["NullSuppressed", "M(null!);", null],
            ["NullCast", "M((byte[]?)null);", "s"],
            ["NullCastToSpan", "M((Span<byte>)null);", "s"],
            ["NullCastToSpanSuppressed", "M((Span<byte>)null!);", null],
            ["MaybeNull", "byte[]? b = null; M(b);", "s"],
            ["MaybeNullSuppressed", "byte[]? b = null; M(b!);", null],
            ["MaybeNullSuppressedInParentheses", "byte[]? b = null; M((b!));", null],
            ["Checked", "if (p is null) { return; } M(p);", null],
            ["NotNull", "M(new byte[1]);", null],
            ["MethodResult", "M(G());", "s"],
            ["ConditionalAccess", "M(a?[0]);", "s"],
            ["StringToReadOnlySpan", "string? t = null; MS(t);", "s"],
            ["TypeParameter", "static void L<U>(U? u) => MG<U>(u);", "r"],
            ["NullableValue", "int? i = null; MN(i);", "r"],
            ["NullableDefault", "MN(default(int?));", "r"],
            ["IntDefault", "MN(default(int));", null],
            ["NewInt", "MN(new int());", null],
            ["IntCoalesce", "int? i = null; MN(i ?? default(int));", null],
            ["IntConditional", "MN(c ? 1 : default);", null],
            ["IntBoxed", "MG<object>(default(int));", null],
            [
                "NullableDisabled",
                "\n#nullable disable\nbyte[] b = null; M(b);\n#nullable restore\n",
                "s",
            ],
            ["Utf8MaybeNull", "Utf8? u = null; U(u);", "s"],
            ["Utf8NotNull", "U(new Utf8(\"x\"));", null],
            ["ConditionalNull", "M(c ? new byte[1] : null);", "s"],
            ["ConditionalDefault", "M(c ? default : x);", "s"],
            ["ConditionalNested", "M(c ? x : c ? x : default);", "s"],
            ["ConditionalNotNull", "M(c ? x : x);", null],
            ["ConditionalConstantTaken", "M(true ? default : x);", "s"],
            ["ConditionalConstantNotTaken", "M(false ? default : x);", null],
            ["ConditionalConstantReference", "M(true ? new byte[1] : null);", null],
            ["ConditionalBranchSuppressed", "M(c ? default! : x);", null],
            ["ConditionalSuppressed", "M((c ? default : x)!);", null],
            ["SwitchDefault", "M(c switch { true => default, _ => x });", "s"],
            ["SwitchNotNull", "M(c switch { true => x, _ => x });", null],
            ["CoalesceDefault", "byte[]? b = null; M(b ?? default(Span<byte>));", "s"],
            ["CoalesceNewSpan", "byte[]? b = null; M(b ?? new Span<byte>());", "s"],
            ["CoalesceNotNull", "byte[]? b = null; M(b ?? new byte[1]);", null],
            ["EmptyCollection", "M([]);", "s"],
            ["Collection", "M([1]);", null],
            ["EmptyCollectionOfBuilder", "MC([]);", null],
            ["NewSpan", "M(new Span<byte>());", "s"],
            ["NewSpanEmptyInitializer", "M(new Span<byte>() { });", "s"],
            ["NewTargetTyped", "M(new());", "s"],
            ["NewOwnConstructor", "MR(new R0());", null],
            ["NewOptionalConstructor", "MR1(new R1());", "r"],
            ["NewSpanOfArray", "M(new Span<byte>(new byte[1]));", null],
            ["NewSpanOfNull", "byte[]? b = null; M(new Span<byte>(b));", null],
            ["AsSpanOfNull", "byte[]? b = null; M(b.AsSpan());", null],
            ["Empty", "M(Span<byte>.Empty);", null],
            ["Assignment", "Span<byte> v; M(v = default);", null],
            ["With", "M(default(Span<byte>) with { });", null],
            ["ReadOnlySpanOfDefault", "RO(default(Span<byte>));", "s"],
            ["ArraySegmentDefault", "M(default(ArraySegment<byte>));", "s"],
            ["NewArraySegment", "M(new ArraySegment<byte>());", "s"],
            ["OperatorOfValue", "M(new S1());", null],
            ["OperatorOfDefaultValue", "M(default(S1));", null],
            ["OperatorOfNull", "M((K?)null);", "s"],
            ["StackAlloc", "M(stackalloc byte[1]);", null],
            ["StackAllocEmpty", "M(stackalloc byte[0]);", "s"],
            ["StackAllocEmptyOfByte", "M(stackalloc byte[(byte)0]);", "s"],
            ["StackAllocNoElements", "M(stackalloc byte[] { });", "s"],
            ["StackAllocOperator", "MR2(stackalloc byte[0]);", null],
            ["StackAllocOfLength", "M(stackalloc byte[n]);", null],
            ["Parameter", "M(x);", null],
            ["LocalOfDefault", "Span<byte> v = default; M(v);", null],
        ];

        [TestCaseSource(nameof(byArgument))]
        public void TestByArgument(string row, string body, string? expected)
        {
            var (names, errors) = Run(
                $$"""
                using System;
                using System.Diagnostics.CodeAnalysis;
                using System.Runtime.CompilerServices;
                using GISharp.Runtime;

                ref struct R0
                {
                    public Span<byte> S;

                    public R0() => S = new byte[1];
                }

                [CollectionBuilder(typeof(RB), nameof(RB.Create))]
                ref struct RC
                {
                    public Span<byte> S;

                    public Span<byte>.Enumerator GetEnumerator() => S.GetEnumerator();
                }

                static class RB
                {
                    public static RC Create(ReadOnlySpan<byte> items) => new() { S = new byte[1] };
                }

                ref struct R1
                {
                    public Span<byte> S;

                    public R1(int a = 0) => S = new byte[1];
                }

                ref struct R2
                {
                    public Span<byte> S;

                    public static implicit operator R2(Span<byte> s) => new() { S = new byte[1] };
                }

                ref struct RN
                {
                    public static implicit operator RN(int? i) => default;
                }

                ref struct RG<T>
                {
                    public static implicit operator RG<T>(T? t) => default;
                }

                struct S1
                {
                    public static implicit operator Span<byte>(S1 s) => new byte[1];
                }

                class K
                {
                    public static implicit operator Span<byte>(K? k) => new byte[1];
                }

                static class T
                {
                    static void M([DisallowNull] Span<byte> s) { }

                    static void U([DisallowNull] UnownedUtf8 s) { }

                    static void RO([DisallowNull] ReadOnlySpan<byte> s) { }

                    static void MR([DisallowNull] R0 r) { }

                    static void MC([DisallowNull] RC r) { }

                    static void MR1([DisallowNull] R1 r) { }

                    static void MR2([DisallowNull] R2 r) { }

                    static void MN([DisallowNull] RN r) { }

                    static void MG<U>([DisallowNull] RG<U> r) { }

                    static void MS([DisallowNull] ReadOnlySpan<char> s) { }

                    static byte[]? G() => null;

                    static void F(bool c, Span<byte> x, byte[]? p, int n, byte[]?[]? a)
                    {
                        {{body}}
                    }
                }
                """
            );
            Assert.That(errors, Is.Empty, row);
            Assert.That(names, Is.EqualTo(expected is null ? [] : new[] { expected }), row);
        }

        // (of stackalloc of a length that doesn't compile, as in an editor:
        // no exception of the analyzer)
        [TestCase("1e30")]
        [TestCase("ulong.MaxValue")]
        [TestCase("\"x\"")]
        public void TestStackAllocOfInvalidLength(string length)
        {
            var (_, errors) = Run(
                $$"""
                using System;
                using System.Diagnostics.CodeAnalysis;

                static class T
                {
                    static void M([DisallowNull] Span<byte> s) { }

                    static void F() => M(stackalloc byte[{{length}}]);
                }
                """
            );
            Assert.That(errors, Is.Not.Empty);
            Assert.That(errors, Has.None.Contains("AD0001"));
        }

        // GI0001 by the argument, in a method F() where nullable analysis
        // doesn't run: of nullable disabled (or annotations only) for the
        // whole compilation, or #nullable disable before F() (where the
        // compilation enables it). (Of #nullable disable inside F(), it
        // runs: a row of the table above.)
        //
        // | argument                          | nullable              | GI0001 | why |
        // |-----------------------------------|-----------------------|--------|-----|
        // | b, byte[] null                    | disable               | none   | no nullable analysis to find b null |
        // | b, byte[] null                    | annotations           | none   | the same |
        // | b, byte[] null                    | #nullable disable, F  | none   | the same |
        // | null                              | disable               | s      | of the literal, not of nullable analysis |
        // | null                              | #nullable disable, F  | s      | the same |
        // | c ? new byte[1] : null            | disable               | none   | a conditional of a reference: by nullable analysis only (false negative) |
        // | b ?? null, b byte[] null          | disable               | s      | the right of ?? is the literal |
        // | default                           | disable               | s      | the same |
        static readonly object?[][] byArgumentNullableDisabled =
        [
            [
                "NullReference",
                "byte[] b = null; M(b);",
                NullableContextOptions.Disable,
                false,
                null,
            ],
            [
                "NullReferenceAnnotations",
                "byte[] b = null; M(b);",
                NullableContextOptions.Annotations,
                false,
                null,
            ],
            [
                "NullReferenceMethod",
                "byte[] b = null; M(b);",
                NullableContextOptions.Enable,
                true,
                null,
            ],
            ["Null", "M(null);", NullableContextOptions.Disable, false, "s"],
            ["NullMethod", "M(null);", NullableContextOptions.Enable, true, "s"],
            [
                "ConditionalNull",
                "bool c = new Random().Next() > 0; M(c ? new byte[1] : null);",
                NullableContextOptions.Disable,
                false,
                null,
            ],
            [
                "CoalesceNull",
                "byte[] b = null; M(b ?? null);",
                NullableContextOptions.Disable,
                false,
                "s",
            ],
            ["Default", "M(default);", NullableContextOptions.Disable, false, "s"],
        ];

        [TestCaseSource(nameof(byArgumentNullableDisabled))]
        public void TestByArgumentNullableDisabled(
            string row,
            string body,
            NullableContextOptions nullable,
            bool directive,
            string? expected
        )
        {
            var disable = directive ? "#nullable disable" : "";
            var restore = directive ? "#nullable restore" : "";
            var (names, errors) = Run(
                $$"""
                using System;
                using System.Diagnostics.CodeAnalysis;

                static class T
                {
                    static void M([DisallowNull] Span<byte> s) { }

                {{disable}}
                    static void F()
                    {
                        {{body}}
                    }
                {{restore}}
                }
                """,
                nullable
            );
            Assert.That(errors, Is.Empty, row);
            Assert.That(names, Is.EqualTo(expected is null ? [] : new[] { expected }), row);
        }

        // GI0001 by the call of the argument b, a byte[]? that may be null
        // (a local that is null, or a parameter), of a parameter s (a
        // Span<byte>, with [DisallowNull] but where the row says).
        //
        // | call                              | GI0001 | why |
        // |-----------------------------------|--------|-----|
        // | M(b), a method                    | s      | |
        // | M(s: b), named                    | s      | the same, by its name |
        // | "x".E(b), an extension method     | s      | the same, an argument after the receiver |
        // | default(Span<byte>).X()           | s      | the same, of the receiver (default, not b) |
        // | v.X(), v a local of default       | none   | a ref struct's variable isn't followed |
        // | b.X()                             | s      | of the receiver b, by the conversion of an array to Span |
        // | b?.X()                            | none   | ?. calls it of b that isn't null |
        // | EB.XB(default(Span<byte>))        | s      | an extension block's member, called as a static method |
        // | default(Span<byte>).XB()          | none   | its receiver: not an argument, not checked |
        // | "x".XB2(b), of an extension block | s      | an argument after its receiver |
        // | EI.MI(default), an in parameter   | s      | the same, of in |
        // | class CD(byte[]? b) : CB(b)       | s      | the same, of a primary constructor's base |
        // | default(RO2) + default(Span)      | none   | an operator's parameter: not an argument, not checked |
        // | o.P = default, a setter           | none   | a property's value: not an argument, not checked |
        // | d(b), a delegate                  | s      | the same, of Invoke() |
        // | L(b), a local function            | s      | the same |
        // | new C(b), a constructor           | s      | the same, of a class |
        // | C o = new(b)                      | s      | the same, target-typed |
        // | new R(b), of a ref struct         | s      | the same, of a struct |
        // | : this(b)                         | s      | the same, of a constructor initializer |
        // | : base(b)                         | s      | the same |
        // | _ = o[b], an indexer              | s      | the same, of the getter |
        // | o[b] = 0                          | s      | the same, of the setter |
        // | o[b] += 1                         | s      | the same, once |
        // | new C(...) { [b] = 1 }            | s      | the same, of an object initializer |
        // | new Coll { b }                    | s      | the same, of Add() of a collection initializer |
        // | O(), s = default omitted          | none   | no explicit argument: the parameter's own default |
        // | Coll k = [b]                      | none   | the compiler's Add() of a collection expression: no argument operation, not checked (false negative) |
        // | var (q, r) = default(Span<byte>)  | none   | the same, of Deconstruct() (false negative) |
        // | N(b), without [DisallowNull]      | none   | null is allowed |
        // | P(), params Span<byte>            | none   | no explicit argument (the compiler's empty span isn't checked) |
        // | I(null), [DisallowNull] int?      | none   | not a ref struct (the compiler warns, CS8607) |
        const string ExtensionBlock =
            "static class EB { extension([DisallowNull] Span<byte> s) { public void XB() { } } }";

        static readonly object?[][] byCall =
        [
            ["Method", "", "M(b);", "s"],
            ["Named", "", "M(s: b);", "s"],
            ["Extension", "", "\"x\".E(b);", "s"],
            ["Receiver", "", "default(Span<byte>).X();", "s"],
            ["ReceiverVariable", "", "Span<byte> v = default; v.X();", null],
            ["ReceiverConversion", "", "b.X();", "s"],
            ["ExtensionBlockStatic", ExtensionBlock, "EB.XB(default(Span<byte>));", "s"],
            ["ExtensionBlockReceiver", ExtensionBlock, "default(Span<byte>).XB();", null],
            ["ReceiverConditionalAccess", "", "b?.X();", null],
            [
                "ExtensionBlockArgument",
                "static class EB2 { extension(string x) { public void XB2([DisallowNull] Span<byte> s) { } } }",
                "\"x\".XB2(b);",
                "s",
            ],
            [
                "InParameter",
                "static class EI { public static void MI([DisallowNull] in Span<byte> s) { } }",
                "EI.MI(default);",
                "s",
            ],
            [
                "PrimaryConstructorBase",
                "class CB([DisallowNull] Span<byte> s); class CD(byte[]? b) : CB(b);",
                "",
                "s",
            ],
            [
                "OperatorParameter",
                "ref struct RO2 { public static RO2 operator +(RO2 a, [DisallowNull] Span<byte> s) => a; }",
                "_ = default(RO2) + default(Span<byte>);",
                null,
            ],
            [
                "Setter",
                "ref struct P1 { [DisallowNull] public Span<byte> P { get => default; set { } } }",
                "var o = new P1(); o.P = default;",
                null,
            ],
            ["Delegate", "", "D d = M; d(b);", "s"],
            ["LocalFunction", "", "L(b); static void L([DisallowNull] Span<byte> s) { }", "s"],
            ["Constructor", "", "_ = new C(b);", "s"],
            ["ConstructorTargetTyped", "", "C o = new(b);", "s"],
            ["RefStructConstructor", "", "_ = new R(b);", "s"],
            [
                "ThisInitializer",
                "class C3 { public C3([DisallowNull] Span<byte> s) { } C3(byte[]? b, int x) : this(b) { } }",
                "",
                "s",
            ],
            ["BaseInitializer", "class C2 : C { C2(byte[]? b) : base(b) { } }", "", "s"],
            ["IndexerGet", "", "_ = new C(new byte[1])[b];", "s"],
            ["IndexerSet", "", "var o = new C(new byte[1]); o[b] = 0;", "s"],
            ["IndexerCompound", "", "var o = new C(new byte[1]); o[b] += 1;", "s"],
            ["IndexerInitializer", "", "_ = new C(new byte[1]) { [b] = 1 };", "s"],
            ["CollectionInitializer", "", "_ = new Coll { b };", "s"],
            ["OptionalOmitted", "", "O();", null],
            ["CollectionExpressionAdd", "", "Coll k = [b];", null],
            [
                "Deconstruct",
                "static class ED { public static void Deconstruct([DisallowNull] this Span<byte> s, out int a, out int b) { a = b = 0; } }",
                "var (q, r) = default(Span<byte>);",
                null,
            ],
            ["NotDisallowNull", "", "N(b);", null],
            ["ParamsEmpty", "", "P();", null],
            ["NotRefStruct", "", "I(null);", null],
        ];

        [TestCaseSource(nameof(byCall))]
        public void TestByCall(string row, string declarations, string body, string? expected)
        {
            var (names, errors) = Run(
                $$"""
                using System;
                using System.Collections;
                using System.Diagnostics.CodeAnalysis;

                delegate void D([DisallowNull] Span<byte> s);

                {{declarations}}

                class C
                {
                    public C([DisallowNull] Span<byte> s) { }

                    public int this[[DisallowNull] Span<byte> s]
                    {
                        get => 0;
                        set { }
                    }
                }

                ref struct R
                {
                    public R([DisallowNull] Span<byte> s) { }
                }

                class Coll : IEnumerable
                {
                    public void Add([DisallowNull] Span<byte> s) { }

                    public IEnumerator GetEnumerator() => throw new NotImplementedException();
                }

                static class T
                {
                    static void M([DisallowNull] Span<byte> s) { }

                    static void E(this string x, [DisallowNull] Span<byte> s) { }

                    static void X([DisallowNull] this Span<byte> s) { }

                    static void O([DisallowNull] Span<byte> s = default) { }

                    static void N(Span<byte> s) { }

                    static void P([DisallowNull] params Span<byte> s) { }

                    static void I([DisallowNull] int? i) { }

                    static void F()
                    {
                        byte[]? b = null;
                        {{body}}
                    }
                }
                """
            );
            Assert.That(errors, Is.Empty, row);
            Assert.That(names, Is.EqualTo(expected is null ? [] : new[] { expected }), row);
        }

        [Test]
        public async Task Test0()
        {
            const string testCode =
                @"
#nullable enable
using System;
using System.Diagnostics.CodeAnalysis;

public static class Test
{
    public static void M1([DisallowNull] Span<byte> s)
    {
    }

    public static void M2()
    {
        byte[] b1 = null;
        byte[] b2 = new byte[] { 0 };

        M1(default); // warn
        M1(default(Span<byte>)); // warn
        M1(b1); // warn
        M1(b2); // ok
    }
}
";
            var expected1 = Verify
                .Diagnostic("GI0001")
                .WithLocation(17, 12)
                .WithSeverity(Warning)
                .WithArguments("s");
            var expected2 = Verify
                .Diagnostic("GI0001")
                .WithLocation(18, 12)
                .WithSeverity(Warning)
                .WithArguments("s");
            var expected3 = Verify
                .Diagnostic("GI0001")
                .WithLocation(19, 12)
                .WithSeverity(Warning)
                .WithArguments("s");
            await Verify.VerifyAnalyzerAsync(testCode, expected1, expected2, expected3);
        }

        [Test]
        public async Task Test1()
        {
            const string testCode =
                @"
#nullable enable
using System.Diagnostics.CodeAnalysis;
using GISharp.Runtime;

public static class Test
{
    public static void M1([DisallowNull] UnownedUtf8 s)
    {
    }

    public static void M2()
    {
        var s1 = default(Utf8);
        var s2 = new Utf8(""test"");

        M1(default); // warn
        M1(default(UnownedUtf8)); // warn
        M1(s1); // warn
        M1(s2); // ok
    }
}
";
            var expected1 = Verify
                .Diagnostic("GI0001")
                .WithLocation(17, 12)
                .WithSeverity(Warning)
                .WithArguments("s");
            var expected2 = Verify
                .Diagnostic("GI0001")
                .WithLocation(18, 12)
                .WithSeverity(Warning)
                .WithArguments("s");
            var expected3 = Verify
                .Diagnostic("GI0001")
                .WithLocation(19, 12)
                .WithSeverity(Warning)
                .WithArguments("s");
            await new CSharpAnalyzerTest<GISharp.Analyzers.RefStructNullability, DefaultVerifier>
            {
                TestCode = testCode,
                ExpectedDiagnostics = { expected1, expected2, expected3 },
                ReferenceAssemblies = refAsm,
            }.RunAsync();
        }

        [Test]
        public async Task TestParamsAndExtension()
        {
            // (more arguments than parameters, of a params array, and an
            // argument after the receiver of an extension method)
            const string testCode =
                @"
#nullable enable
using System;
using System.Diagnostics.CodeAnalysis;

public static class Test
{
    public static void M1(this string x, [DisallowNull] Span<byte> s)
    {
    }

    public static void M3(int a, params int[] rest)
    {
    }

    public static void M2()
    {
        M3(1, 2, 3, 4); // ok
        ""x"".M1(default); // warn
    }
}
";
            var expected = Verify
                .Diagnostic("GI0001")
                .WithLocation(19, 16)
                .WithSeverity(Warning)
                .WithArguments("s");
            await Verify.VerifyAnalyzerAsync(testCode, expected);
        }
    }
}
