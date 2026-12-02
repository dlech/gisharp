using System.Collections.Immutable;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis.CSharp.Testing;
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
            // (more arguments than parameters, of a params array, and the
            // receiver of an extension method, which is not an argument)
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
