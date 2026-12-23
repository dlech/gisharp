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
        static readonly object MapLock = typeof(GISharp.Lib.GObject.TypeExtensions)
            .GetField(
                "mapLock",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static
            )!
            .GetValue(null)!;

        // (a thread of a test that deadlocked keeps it: the tests after it
        // fail, as they would wait for it without a limit)
        static void EnterMapLock() =>
            Assert.That(
                System.Threading.Monitor.TryEnter(MapLock, System.TimeSpan.FromSeconds(10)),
                "mapLock is held by another thread"
            );

        [SetUp]
        public void CheckMapLock()
        {
            EnterMapLock();
            System.Threading.Monitor.Exit(MapLock);
        }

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

        // (of a language version)
        internal static (string Source, Diagnostic[] Diagnostics) RunWithRules(
            string source,
            LanguageVersion version
        ) => Run(source, false, version, [], rules: true, []);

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
        ) => MetadataReference.CreateFromImage(LibraryImage(source, name, more));

        // (its image, e.g. to load)
        internal static byte[] LibraryImage(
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
            return image.ToArray();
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

        // the registration of an enum with [GType] (its values, names and
        // nicks, by its GType name, by which the runtime finds them, so that
        // NativeAOT needs no reflection, and the generated code needn't name
        // the enum, which can be private or file-local):
        //
        // | enum                                         | registration |
        // |----------------------------------------------|--------------|
        // | public, of a name                            | of its values, names as nicks |
        // | [Flags]                                      | isFlags true |
        // | of uint, of a value over int.MaxValue        | its bits as an int |
        // | [GEnumMember("n", "k")], [GEnumMember(nick:)] | that name, nick |
        // | private, nested in a class that isn't partial | by its runtime name (Ns-Outer+Inner) |
        // | file-local, of a name                        | by the name |
        // | a proxy (IsProxyForUnmanagedType)            | none (its library registers it) |
        // | of byte (GI1105)                             | none |
        // | in a generic type (GI1113)                   | none |
        // | of a name that isn't valid (GI1103)          | none |
        // | file-local, of no name (GI1103)              | none |
        [TestCase(
            "public enum E { A, B = 5 }",
            "\"TestGenEnum\",false,newint[]{0,5},newstring[]{\"A\",\"B\"},newstring[]{\"A\",\"B\"}"
        )]
        [TestCase(
            "[System.Flags] public enum E { None = 0, X = 1, Y = 2 }",
            "\"TestGenEnum\",true,newint[]{0,1,2}"
        )]
        [TestCase("public enum E : uint { A = 0xFFFFFFFF }", "newint[]{-1}")]
        // (by the unsigned value, else by declaration, as GetEnumValues(),
        // which the runtime used before, of up to 16 values: GLib's lookups
        // take the first of a value)
        [TestCase(
            "public enum E { Z = 3, A = 1, Alias = 1, M = -1 }",
            "newint[]{1,1,3,-1},newstring[]{\"A\",\"Alias\",\"Z\",\"M\"}"
        )]
        [TestCase(
            "public enum E { [GEnumMember(\"n\", \"k\")] A, [GEnumMember(nick: \"m\")] B }",
            "newstring[]{\"n\",\"B\"},newstring[]{\"k\",\"m\"}"
        )]
        public void TestEnumRegistration(string declaration, string expected)
        {
            var (source, diagnostics) = RunWithRules(
                "using GISharp.Runtime;\nnamespace Ns { [GType(\"TestGenEnum\")] "
                    + declaration
                    + " }"
            );
            Assert.That(diagnostics, Is.Empty);
            Assert.That(
                Strip(source),
                Does.Contain(".Module,\"TestGenEnum\"").And.Contain(expected)
            );
        }

        // (of no name in [GType], by the name that the runtime gives it, as
        // of a private enum nested in a class that isn't partial, which the
        // generated code can't name)
        [Test]
        public void TestEnumRegistrationOfRuntimeName()
        {
            var (source, diagnostics) = RunWithRules(
                "using GISharp.Runtime;\nnamespace Ns { public class Outer { [GType] private enum Inner { A } static Inner Use() => Inner.A; } }"
            );
            Assert.That(diagnostics, Is.Empty);
            Assert.That(Strip(source), Does.Contain(".Module,\"Ns-Outer+Inner\",false"));
        }

        [Test]
        public void TestEnumRegistrationOfFileLocal()
        {
            var (source, diagnostics) = RunWithRules(
                "",
                "using GISharp.Runtime;\n[GType(\"TestGenFileEnum\")] file enum E { A }"
            );
            Assert.That(diagnostics, Is.Empty);
            Assert.That(Strip(source), Does.Contain(".Module,\"TestGenFileEnum\",false"));
        }

        // (two file-local enums of a name, in two files: each its own, not a
        // hint name twice, CS8785, which drops all the generated code)
        [Test]
        public void TestEnumRegistrationOfFileLocalOfOneName()
        {
            var (source, diagnostics) = RunWithRules(
                "",
                "using GISharp.Runtime;\n[GType(\"TestGenFileOne\")] file enum E { A }",
                "using GISharp.Runtime;\n[GType(\"TestGenFileTwo\")] file enum E { B }"
            );
            Assert.That(diagnostics, Is.Empty);
            Assert.That(Strip(source), Does.Contain("\"TestGenFileOne\",false"));
            Assert.That(Strip(source), Does.Contain("\"TestGenFileTwo\",false"));
        }

        // (of a library of enums only, none of whose code has run, so CoreCLR
        // hasn't run its module initializer; and of two of one GType name in
        // two assemblies, each its own values, as GI1104 is of one
        // compilation only)
        [Test]
        public void TestEnumRegistrationOfLibraryOfEnumsOnly()
        {
            var one = System.Reflection.Assembly.Load(
                LibraryImage(
                    "using GISharp.Runtime;\nnamespace L { [GType(\"TestGenEnumOnly\")] public enum E { A, B } }",
                    "TestGenEnumOnly1"
                )
            );
            var type = one.GetType("L.E")!;
            var gtype = GISharp.Lib.GObject.TypeExtensions.ToGType(type);
            Assert.That(gtype.Name, Is.EqualTo("TestGenEnumOnly"));

            var two = System.Reflection.Assembly.Load(
                LibraryImage(
                    "using GISharp.Runtime;\nnamespace L { [GType(\"TestGenEnumOnly2\")] public enum E { C = 7 } }",
                    "TestGenEnumOnly2"
                )
            );
            var three = System.Reflection.Assembly.Load(
                LibraryImage(
                    "using GISharp.Runtime;\nnamespace L { [GType(\"TestGenEnumOnly2\")] public enum E { D = 9 } }",
                    "TestGenEnumOnly3"
                )
            );
            // (the module initializer of three first)
            System.Runtime.CompilerServices.RuntimeHelpers.RunModuleConstructor(
                three.ManifestModule.ModuleHandle
            );
            var twoGType = GISharp.Lib.GObject.TypeExtensions.ToGType(two.GetType("L.E")!);
            using var enumClass = (GISharp.Lib.GObject.EnumClass)
                GISharp.Lib.GObject.TypeClass.Get(twoGType);
            Assert.That(GISharp.Lib.GObject.Enum.TryGetValue(enumClass, 7, out _), Is.True);
            Assert.That(GISharp.Lib.GObject.Enum.TryGetValue(enumClass, 9, out _), Is.False);
        }

        // (the registrations of an assembly, of its enums and its signal
        // handler delegate types, don't keep a collectible
        // AssemblyLoadContext of it from unloading)
        [Test]
        public void TestRegistrationOfCollectibleAssembly()
        {
            var context = LoadCollectible();
            for (var i = 0; i < 20 && context.IsAlive; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
            Assert.That(context.IsAlive, Is.False);
        }

        [System.Runtime.CompilerServices.MethodImpl(
            System.Runtime.CompilerServices.MethodImplOptions.NoInlining
        )]
        static WeakReference LoadCollectible()
        {
            var context = new System.Runtime.Loader.AssemblyLoadContext(
                "TestGenCollectible",
                isCollectible: true
            );
            using var image = new MemoryStream(
                LibraryImage(
                    """
                    using GISharp.Runtime;
                    namespace L
                    {
                        [GType("TestGenCollectible")]
                        public enum E { A }

                        public delegate void H();

                        public static class C
                        {
                            [System.Runtime.CompilerServices.ModuleInitializer]
                            internal static void Init() =>
                                GMarshal.AddSignalCallback(typeof(H), (System.IntPtr)1);
                        }
                    }
                    """,
                    "TestGenCollectible"
                )
            );
            var assembly = context.LoadFromStream(image);
            System.Runtime.CompilerServices.RuntimeHelpers.RunModuleConstructor(
                assembly.ManifestModule.ModuleHandle
            );
            context.Unload();
            return new WeakReference(context);
        }

        // (the module initializer of the enum's assembly, which FromType()
        // runs, takes mapLock on another thread: FromType() runs it before
        // taking mapLock, else each waits for the other)
        [Test]
        public void TestEnumRegistrationOfModuleInitializerOnAnotherThread()
        {
            var assembly = System.Reflection.Assembly.Load(
                LibraryImage(
                    """
                    using GISharp.Runtime;
                    namespace L
                    {
                        [GType("TestGenDeadlock")]
                        public enum E { A }

                        public static class C
                        {
                            [System.Runtime.CompilerServices.ModuleInitializer]
                            internal static void Init()
                            {
                                System.AppDomain.CurrentDomain.SetData("TestGenDeadlockStarted", true);
                                System.Threading.Thread.Sleep(300);
                                GISharp.Lib.GObject.TypeExtensions.ToGType(typeof(string));
                            }

                            public static void Touch() { }
                        }
                    }
                    """,
                    "TestGenDeadlock"
                )
            );
            var touch = new System.Threading.Thread(() =>
                assembly.GetType("L.C")!.GetMethod("Touch")!.Invoke(null, null)
            )
            {
                IsBackground = true,
            };
            touch.Start();
            while (AppDomain.CurrentDomain.GetData("TestGenDeadlockStarted") is null)
            {
                System.Threading.Thread.Sleep(1);
            }
            var type = assembly.GetType("L.E")!;
            var gtype = default(GISharp.Runtime.GType);
            var toGType = new System.Threading.Thread(() =>
                gtype = GISharp.Lib.GObject.TypeExtensions.ToGType(type)
            )
            {
                IsBackground = true,
            };
            toGType.Start();
            Assert.That(toGType.Join(10000), Is.True, "deadlock");
            Assert.That(touch.Join(10000), Is.True, "deadlock");
            Assert.That(gtype.Name, Is.EqualTo("TestGenDeadlock"));
        }

        // (of an enum of another assembly, whose module initializer takes
        // mapLock on another thread, that the class init of a class needs,
        // which runs under mapLock: FromType() runs the module initializers
        // of the types that the class init needs before it takes mapLock,
        // else each waits for the other)
        // (and of a class whose module's code hasn't run, whose
        // registration FromType() gets by running its module initializer,
        // before it takes mapLock; when it has, its module initializer,
        // compiled, ran that of the enum's module)
        [TestCase(true, "A")]
        [TestCase(false, "B")]
        public void TestClassRegistrationOfModuleInitializerOnAnotherThread(
            bool classModuleRan,
            string suffix
        )
        {
            var enumImage = LibraryImage(
                $$"""
                using GISharp.Runtime;
                namespace L
                {
                    [GType("TestGenClassDeadlockE{{suffix}}")]
                    public enum E { A, B }

                    public static class C
                    {
                        [System.Runtime.CompilerServices.ModuleInitializer]
                        internal static void Init()
                        {
                            System.AppDomain.CurrentDomain.SetData("TestGenClassDeadlockStarted{{suffix}}", true);
                            System.Threading.Thread.Sleep(300);
                            GISharp.Lib.GObject.TypeExtensions.ToGType(typeof(string));
                        }

                        public static void Touch() { }
                    }
                }
                """,
                "TestGenClassDeadlockE" + suffix
            );
            // (in one context, where the class's assembly finds the enum's)
            var context = new System.Runtime.Loader.AssemblyLoadContext(
                "TestGenClassDeadlock" + suffix
            );
            var enumAssembly = context.LoadFromStream(new MemoryStream(enumImage));
            var classAssembly = context.LoadFromStream(
                new MemoryStream(
                    LibraryImage(
                        $$"""
                        using GISharp.Lib.GObject;
                        using GISharp.Runtime;
                        namespace M
                        {
                            [GType("TestGenClassDeadlockX{{suffix}}")]
                            public sealed partial class X : Object
                            {
                                [GProperty("level")]
                                public partial L.E Level { get; set; }
                            }
                        }
                        """,
                        "TestGenClassDeadlockX" + suffix,
                        MetadataReference.CreateFromImage(enumImage)
                    )
                )
            );
            if (classModuleRan)
            {
                System.Runtime.CompilerServices.RuntimeHelpers.RunModuleConstructor(
                    classAssembly.ManifestModule.ModuleHandle
                );
            }
            var touch = new System.Threading.Thread(() =>
                enumAssembly.GetType("L.C")!.GetMethod("Touch")!.Invoke(null, null)
            )
            {
                IsBackground = true,
            };
            touch.Start();
            while (AppDomain.CurrentDomain.GetData("TestGenClassDeadlockStarted" + suffix) is null)
            {
                System.Threading.Thread.Sleep(1);
            }
            var type = classAssembly.GetType("M.X")!;
            var gtype = default(GISharp.Runtime.GType);
            var error = default(Exception);
            var toGType = new System.Threading.Thread(() =>
            {
                try
                {
                    gtype = GISharp.Lib.GObject.TypeExtensions.ToGType(type);
                }
                catch (Exception ex)
                {
                    error = ex;
                }
            })
            {
                IsBackground = true,
            };
            toGType.Start();
            Assert.That(toGType.Join(10000), Is.True, "deadlock");
            Assert.That(touch.Join(10000), Is.True, "deadlock");
            Assert.That(error, Is.Null);
            Assert.That(gtype.Name, Is.EqualTo("TestGenClassDeadlockX" + suffix));
            using var objectClass = (GISharp.Lib.GObject.ObjectClass)
                GISharp.Lib.GObject.TypeClass.Get(gtype);
            Assert.That(
                objectClass.FindProperty("level")!.ValueType.Name,
                Is.EqualTo("TestGenClassDeadlockE" + suffix)
            );
        }

        // (on the thread that holds mapLock, e.g. code that a class init
        // runs, of an enum whose module's code hasn't run: its module
        // initializer runs there, as there is no other way to get it)
        [Test]
        public void TestEnumRegistrationUnderMapLock()
        {
            var assembly = System.Reflection.Assembly.Load(
                LibraryImage(
                    "using GISharp.Runtime;\nnamespace L { [GType(\"TestGenUnderLock\")] public enum E { A } }",
                    "TestGenUnderLock"
                )
            );
            EnterMapLock();
            try
            {
                var gtype = GISharp.Lib.GObject.TypeExtensions.ToGType(assembly.GetType("L.E")!);
                Assert.That(gtype.Name, Is.EqualTo("TestGenUnderLock"));
            }
            finally
            {
                System.Threading.Monitor.Exit(MapLock);
            }
        }

        [TestCase("[GType(\"TestGenProxy\", IsProxyForUnmanagedType = true)] public enum E { A }")]
        [TestCase("[GType(\"TestGenByte\")] public enum E : byte { A }")]
        [TestCase("public static class G<T> { [GType(\"TestGenGeneric\")] public enum E { A } }")]
        [TestCase("[GType(\"x\")] public enum E { A }")]
        public void TestNoEnumRegistration(string declaration)
        {
            var (source, _) = RunWithRules(
                "using GISharp.Runtime;\nnamespace Ns { " + declaration + " }"
            );
            Assert.That(source, Does.Not.Contain("AddManagedEnum"));
        }

        [Test]
        public void TestNoEnumRegistrationOfFileLocalWithoutName()
        {
            var (source, _) = RunWithRules("", "using GISharp.Runtime;\n[GType] file enum E { A }");
            Assert.That(source, Does.Not.Contain("AddManagedEnum"));
        }

        // (GLib's set and get of a property that the code can't use: of an
        // init accessor, obsolete as an error, experimental, by an
        // UnsafeAccessor of the accessor)
        // (the names of the managed properties of its GObject properties, for
        // PropertyChanged, by the module initializer)
        [Test]
        public void TestPropertyNames()
        {
            var (source, diagnostics) = Run(
                """
                using GISharp.Lib.GObject;
                using GISharp.Runtime;

                [GType]
                sealed partial class C : Object
                {
                    [GProperty("lvl")]
                    public partial int Level { get; set; }

                    [GProperty("on")]
                    public partial bool On { get; set; }
                }
                """
            );
            Assert.That(diagnostics, Is.Empty);
            Assert.That(
                Strip(source),
                Does.Contain(
                    Strip(
                        "global::GISharp.Lib.GObject.ObjectClass.AddPropertyNames(typeof(global::C), new string[] { \"lvl\", \"on\" }, new string[] { \"Level\", \"On\" });"
                    )
                )
            );
        }

        // (of each closed type of a generic container of its properties and
        // signals, its factory, once; not of a type that isn't one)
        [Test]
        public void TestGenericFactories()
        {
            var (source, diagnostics) = Run(
                """
                using System;
                using GISharp.Lib.GLib;
                using GISharp.Lib.GObject;
                using GISharp.Runtime;

                [GType]
                sealed partial class C : GISharp.Lib.GObject.Object
                {
                    [GProperty("names")]
                    public partial Strv<Utf8>? Names { get; set; }

                    [GProperty("count")]
                    public partial int Count { get; set; }

                    [GSignal]
                    public event Action<PtrArray<Utf8>, Strv<Utf8>>? Got;

                    [GSignal]
                    public event System.Func<HashTable<Utf8, PtrArray<Variant>>>? Ask;
                }
                """
            );
            Assert.That(diagnostics, Is.Empty);
            var stripped = Strip(source);
            foreach (
                var type in new[]
                {
                    "global::GISharp.Lib.GLib.Strv<global::GISharp.Runtime.Utf8>",
                    "global::GISharp.Lib.GLib.PtrArray<global::GISharp.Runtime.Utf8>",
                    "global::GISharp.Lib.GLib.PtrArray<global::GISharp.Lib.GLib.Variant>",
                    "global::GISharp.Lib.GLib.HashTable<global::GISharp.Runtime.Utf8, global::GISharp.Lib.GLib.PtrArray<global::GISharp.Lib.GLib.Variant>>",
                }
            )
            {
                var line = Strip(
                    $"global::GISharp.Runtime.Opaque.AddFactory(typeof({type}), static (handle, ownership) => new {type}(handle, ownership));"
                );
                Assert.That(stripped, Does.Contain(line));
                Assert.That(stripped.Split(line).Length, Is.EqualTo(2), type);
            }
            Assert.That(stripped.Split("AddFactory(").Length, Is.EqualTo(5));
        }

        [Test]
        public void TestDispatchByUnsafeAccessor()
        {
            var (source, diagnostics) = RunWithRules(
                """
                using System;
                using System.Diagnostics.CodeAnalysis;
                using GISharp.Lib.GObject;
                using GISharp.Runtime;

                namespace Test
                {

                    [GType]
                    sealed partial class C : GISharp.Lib.GObject.Object
                    {
                        [GProperty("init", Construct = GPropertyConstruct.Only)]
                        public partial int Init { get; init; }

                        [GProperty("old"), Obsolete("no", true)]
                        public partial int Old { get; set; }

                        [GProperty("new"), Experimental("TEST001")]
                        public partial int New { get; set; }

                    }
                }
                """
            );
            Assert.That(diagnostics.Where(x => x.Id != "GI1001"), Is.Empty);
            var stripped = Strip(source);
            Assert.That(stripped, Does.Contain("case\"init\":__Set_"));
            Assert.That(stripped, Does.Contain("Name=\"set_Init\")]privatestaticexternvoid__Set_"));
            Assert.That(stripped, Does.Contain("Name=\"set_Old\")]"));
            Assert.That(stripped, Does.Contain("Name=\"get_Old\")]privatestaticexternint__Get_"));
            Assert.That(stripped, Does.Contain("Name=\"set_New\")]"));
        }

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
            // (sealed: the constructors take the values to the parent's, as
            // there is none with PropertyValues; public, also with the one
            // that it declares, which calls it)
            Assert.That(
                s,
                Does.Contain(
                    Strip(
                        "public Counter(ConstructProperties properties) : base(properties.GetValues())"
                    )
                )
            );
            Assert.That(s, Does.Not.Contain(Strip("protected Counter(")));
            Assert.That(
                s,
                Does.Contain(
                    Strip(
                        "public Counter() : base(global::GISharp.Lib.GObject.Object.PropertyValues.Empty)"
                    )
                )
            );
            Assert.That(
                s,
                Does.Contain(
                    Strip(
                        "public int @Start { init => __values = global::GISharp.Lib.GObject.Object.PropertyValues.With(__values, \"start\", value); }"
                    )
                )
            );
            // (the name of the C# property, as the runtime registers it)
            Assert.That(s, Does.Contain(Strip("With(__values, \"label\", value)")));
            // (it has no member, but its name is the runtime's by reflection)
            Assert.That(s, Does.Not.Contain(Strip("With(__values, \"hidden\"")));
            Assert.That(s, Does.Contain(Strip("case \"hidden\": return false;")));
            Assert.That(
                s,
                Does.Contain(Strip("case \"start\": this.@Start = value.Get<int>(); return true;"))
            );
            Assert.That(
                s,
                Does.Contain(Strip("case \"label\": value.Set(this.@Label); return true;"))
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

                static class Use
                {
                    static Plain New() => new Plain();
                }
                """
            );
            Assert.That(diagnostics, Is.Empty);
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

                // (an error even with a constructor for a handle: the runtime
                // registers a class defined in C# by its generated code only)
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
            // set: by an UnsafeAccessor of its own init accessor, not by the
            // parent's code)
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
            Assert.That(set, Does.Contain(Strip("case \"count\": __Set_")));
            Assert.That(
                b,
                Does.Contain(Strip("Name = \"set_Count\")] private static extern void __Set_"))
                    .And.Contain(Strip("(global::B obj, int value);"))
            );
            Assert.That(b, Does.Contain(Strip("case \"count\": value.Set(this.@Count);")));
        }

        [Test]
        public void TestObsoleteAndExperimental()
        {
            // (the code doesn't use one that it can't: by an UnsafeAccessor of
            // its accessors; its member of ConstructProperties has the same
            // attributes)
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
                Assert.That(s, Does.Contain(Strip($"case \"{name}\": __Set_")), name);
                Assert.That(s, Does.Contain(Strip($"case \"{name}\": value.Set(__Get_")), name);
            }
            Assert.That(s, Does.Contain(Strip("case \"old\": this.@Old = value.Get<int>();")));
        }

        [Test]
        public void TestPrimaryConstructorAbstract()
        {
            // (an error too: a subclass gets no constructor for a handle,
            // so GLib can't create an object of it; none of C is generated,
            // as P has none for it to call)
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
                Is.EquivalentTo(new[] { ("GI1004", DiagnosticSeverity.Error) })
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
            // PropertyValues: no constructors are generated, as C# declares
            // the one without parameters)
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
                Is.EquivalentTo(new[] { ("GI1001", "Base") })
            );
            var s = Strip(source);
            Assert.That(s, Does.Not.Contain(Strip("Child(global::System.IntPtr handle")));
            Assert.That(s, Does.Not.Contain(Strip("Child(ConstructProperties")));
            Assert.That(s, Does.Not.Contain(Strip("Child() :")));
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
            // (its own, which are not generated, as the parent's are private:
            // none, of a parent that is not partial)
            var (source, diagnostics) = Run(
                """
                using System;
                using GISharp.Lib.GObject;
                using GISharp.Runtime;
                using Object = GISharp.Lib.GObject.Object;

                #pragma warning disable GI1001
                [GType]
                class PBase : Object
                {
                    private PBase(IntPtr h, Transfer o) : base(h, o) { }
                    private PBase(PropertyValues p) : base(p) { }
                    public PBase() : this(PropertyValues.Empty) { }
                }
                #pragma warning restore GI1001

                [GType]
                sealed partial class PChild : PBase
                {
                }
                """
            );
            Assert.That(
                diagnostics,
                Is.Empty,
                string.Join("\n", diagnostics.Select(x => x.ToString()))
            );
            Assert.That(Strip(source), Does.Not.Contain(Strip("PChild(")));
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

                    public D(ConstructProperties p) : this() { }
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
            // (an error: the runtime registers a class defined in C# only by
            // its generated code)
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
            Assert.That(
                diagnostics.Select(x => x.Severity),
                Is.All.EqualTo(DiagnosticSeverity.Error)
            );
            Assert.That(source, Is.Empty);
        }

        [Test]
        public void TestTypeNamedVar()
        {
            // (the generated code declares no variable with var, which a
            // type named var would be)
            var (_, diagnostics) = Run(
                """
                using System;
                using System.ComponentModel;
                using GISharp.Runtime;

                public partial class @var { }

                [GType]
                sealed partial class C : GISharp.Lib.GObject.Object, GISharp.Lib.Gio.IActionImplementation
                {
                    [GProperty("number"), DefaultValue(3)]
                    public int Number { get; set; }

                    [GSignal("happened")]
                    public event Func<int, string>? Happened;

                    public string Raise() => Happened?.Invoke(1) ?? "";

                    protected override void DoConstructed() => base.DoConstructed();

                    bool GISharp.Lib.Gio.IAction.Enabled => true;
                    string? GISharp.Lib.Gio.IAction.Name => "c";
                    GISharp.Lib.GLib.VariantType? GISharp.Lib.Gio.IAction.ParameterType => null;
                    GISharp.Lib.GLib.Variant? GISharp.Lib.Gio.IAction.State => null;
                    GISharp.Lib.GLib.VariantType? GISharp.Lib.Gio.IAction.StateType => null;
                    void GISharp.Lib.Gio.IActionImplementation.DoActivate(GISharp.Lib.GLib.Variant? parameter) { }
                    void GISharp.Lib.Gio.IActionImplementation.DoChangeState(GISharp.Lib.GLib.Variant value) { }
                    bool GISharp.Lib.Gio.IActionImplementation.DoGetEnabled() => true;
                    GISharp.Runtime.UnownedUtf8 GISharp.Lib.Gio.IActionImplementation.DoGetName() => default;
                    GISharp.Lib.GLib.VariantType? GISharp.Lib.Gio.IActionImplementation.DoGetParameterType() => null;
                    GISharp.Lib.GLib.Variant GISharp.Lib.Gio.IActionImplementation.DoGetState() => null!;
                    GISharp.Lib.GLib.Variant? GISharp.Lib.Gio.IActionImplementation.DoGetStateHint() => null;
                    GISharp.Lib.GLib.VariantType? GISharp.Lib.Gio.IActionImplementation.DoGetStateType() => null;
                }
                """
            );
            Assert.That(
                diagnostics.Where(x => x.Severity == DiagnosticSeverity.Error),
                Is.Empty,
                string.Join("\n", diagnostics.Select(x => x.ToString()))
            );
        }

        [Test]
        public void TestGenericParent()
        {
            // (an error too: of a generic parent without a constructor that
            // the generated ones can call)
            var (_, diagnostics) = Run(
                """
                using System;
                using GISharp.Runtime;

                class G<T> : GISharp.Lib.GObject.Object
                {
                    public G(IntPtr handle, Transfer ownership) : base(handle, ownership) { }
                }

                [GType]
                sealed partial class S : G<int>
                {
                }
                """
            );
            Assert.That(
                diagnostics
                    .Where(x => x.Id.StartsWith("GI", StringComparison.Ordinal))
                    .Select(x => (x.Id, x.Severity)),
                Is.EquivalentTo(new[] { ("GI1005", DiagnosticSeverity.Error) }),
                string.Join("\n", diagnostics.Select(x => x.ToString()))
            );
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
            // (one with the parent's struct, by its name: its own is
            // generated, which the struct binds to here)
            var (source, diagnostics) = Run(
                """
                using GISharp.Lib.Gio;
                using GISharp.Runtime;

                [GType]
                partial class C : Application
                {
                    [GProperty("level")]
                    public int Level { get; set; }

                    public C(Application.ConstructProperties properties) : this(properties.GetValues()) { }

                    static C New() => new C(new ConstructProperties { ApplicationId = "c", Level = 1 });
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
                Does.Contain(
                    Strip("public C(ConstructProperties properties) : this(properties.GetValues())")
                )
            );
        }

        [Test]
        public void TestNoParentConstructorParameterless()
        {
            // (none is generated, as the parent has no constructor with
            // PropertyValues: the one without parameters that C# declares)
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
            Assert.That(diagnostics.Select(x => x.Id), Is.EquivalentTo(new[] { "GI1001" }));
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
                }
                """
            );
            // (but of the generated ones, which leave it null: one that GLib
            // creates has none)
            Assert.That(
                diagnostics.Select(x =>
                    (x.Id, x.GetMessage(CultureInfo.InvariantCulture).Split('\'')[1])
                ),
                Is.EquivalentTo(new[] { ("GI1006", "label") }),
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
                    public G(int x, global::G.ConstructProperties p) : this(p) { }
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
            // (an abstract class's own calls it: protected; of a class that
            // isn't abstract, public, with the one with PropertyValues, which
            // is not one to make it with)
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
                Does.Contain(Strip("protected Shape(ConstructProperties properties)"))
            );
            Assert.That(
                Strip(source),
                Does.Contain(
                    Strip("public V(ConstructProperties properties) : this(properties.GetValues())")
                )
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

        // (of CLong and CULong, whose ParamSpec's range is of nint: not a
        // type or member of that name in the class)
        [TestCase("class nint { } class nuint { }", "")]
        [TestCase("", "public static int nint; public static uint nuint;")]
        public void TestCLongRangeNames(string types, string members)
        {
            var (source, diagnostics) = Run(
                $$"""
                using System.Runtime.InteropServices;
                using GISharp.Runtime;

                namespace N
                {
                    {{types}}

                    [GType]
                    public sealed partial class A : GISharp.Lib.GObject.Object
                    {
                        {{members}}

                        [GProperty("l")]
                        public CLong L { get; set; }

                        [GProperty("u")]
                        public CULong U { get; set; }
                    }
                }
                """
            );
            Assert.That(
                diagnostics.Where(x => x.Severity >= DiagnosticSeverity.Warning),
                Is.Empty,
                string.Join("\n", diagnostics.Select(x => x.ToString()))
            );
            Assert.That(source, Does.Contain("ParamSpecLong"));
        }

        // GI1007 of a class with [GType] of C# 8 or earlier, of which no code
        // is generated, with the analyzers: the only diagnostic, as its fix
        // (C# 9) decides the constructors (which GI1102 checks), but of a
        // generic class, of which no version generates code (GI1005).
        //
        // | class (C# 8)                               | diagnostics |
        // |--------------------------------------------|-------------|
        // | empty                                      | GI1007 |
        // | with a [GProperty]                         | GI1007 |
        // | Cls() : base(PropertyValues.Empty)         | GI1007 (GI1102 as of C# 9: the generator writes Cls()) |
        // | Cls() : base() (Object())                  | GI1007 |
        // | generic                                    | GI1005 GI1102, as of C# 9 (GI1102 next to GI1005 is a duplicate of its own) |
        // | not partial                                | GI1007 (GI1001 as of C# 9) |
        // | a [GProperty], overrides DoSetProperty     | GI1007 (GI1111 as of C# 9) |
        [TestCase("partial class Cls : Object { }", "GI1007")]
        [TestCase(
            "partial class Cls : Object { [GProperty] public int P { get; set; } }",
            "GI1007"
        )]
        [TestCase(
            "partial class Cls : Object { public Cls() : base(PropertyValues.Empty) { } }",
            "GI1007"
        )]
        [TestCase("partial class Cls : Object { public Cls() : base() { } }", "GI1007")]
        [TestCase("partial class Cls<T> : Object { }", "GI1005 GI1102")]
        [TestCase("class Cls : Object { }", "GI1007")]
        [TestCase(
            "partial class Cls : Object { [GProperty] public int P { get; set; } protected override void DoSetProperty(uint propertyId, in GISharp.Lib.GObject.Value value, GISharp.Lib.GObject.ParamSpec pspec) { } }",
            "GI1007"
        )]
        public void TestOldLanguageVersionWithRules(string declaration, string expected)
        {
            var (_, diagnostics) = Run(
                $$"""
                using GISharp.Runtime;
                using Object = GISharp.Lib.GObject.Object;

                namespace N
                {
                    [GType]
                    public {{declaration}}
                }
                """,
                false,
                LanguageVersion.CSharp8,
                [],
                rules: true
            );
            Assert.That(
                diagnostics.Select(x => x.Id).Order(),
                Is.EqualTo(expected.Split(' ')),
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
            // (an error: the class builds, but can't be registered, e.g. new
            // A() throws ArgumentException)
            Assert.That(diagnostics[0].Severity, Is.EqualTo(DiagnosticSeverity.Error));
            Assert.That(
                diagnostics[0].GetMessage(System.Globalization.CultureInfo.InvariantCulture),
                Is.EqualTo(
                    "The members of 'A' are not generated, so the runtime can't register it as a GType: they need C# 9 or later (init accessors): set <LangVersion> in the project to 9 or later"
                )
            );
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
            // (a parent without a struct, and a member by its name, private:
            // no new)
            var (_, diagnostics) = Run(
                """
                using System;
                using GISharp.Lib.GObject;
                using GISharp.Runtime;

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
                diagnostics,
                Is.Empty,
                string.Join("\n", diagnostics.Select(x => x.ToString()))
            );
        }

        [Test]
        public void TestDisallowNullOwnConstructorAndPrivateParentStruct()
        {
            // ([DisallowNull], which GLib may set to null; a parent's struct
            // that it can't access, as none)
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
        public void TestClassInit()
        {
            // the class init, from the model, which a module initializer
            // registers: the ParamSpec of a property, with its default value,
            // a signal, and the override of a virtual method of a binding, by
            // the marshal class of its [GVirtualMethod]
            var (source, diagnostics) = Run(
                """
                using System;
                using System.ComponentModel;
                using GISharp.Runtime;

                [GType]
                sealed partial class C : GISharp.Lib.GObject.Object
                {
                    [GProperty("number"), DefaultValue(3)]
                    public int Number { get; set; }

                    [GSignal("happened")]
                    public event Action<int>? Happened;

                    public void Raise() => Happened?.Invoke(1);

                    protected override void DoConstructed() => base.DoConstructed();
                }
                """
            );
            Assert.That(
                diagnostics,
                Is.Empty,
                string.Join("\n", diagnostics.Select(x => x.ToString()))
            );
            Assert.That(
                source,
                Does.Contain("[global::System.Runtime.CompilerServices.ModuleInitializer]")
            );
            Assert.That(source, Does.Contain("ObjectClass.AddManagedClass("));
            Assert.That(
                source,
                Does.Contain(
                    "new global::GISharp.Lib.GObject.ParamSpecInt(\"number\", \"number\", \"number\", int.MinValue, int.MaxValue, (int)(3), "
                )
            );
            Assert.That(source, Does.Contain("ObjectClass.NewManagedSignal("));
            Assert.That(source, Does.Contain("\"happened\""));
            Assert.That(source, Does.Match(@"\.\w+Marshal\.Override\(class_\);"));
        }

        [Test]
        public void TestModuleInitializerOfNestedClass()
        {
            // (the module initializer, in the outermost type, can register a
            // class that only the type it is nested in can use, an obsolete
            // one (as an error) and an experimental one)
            var (source, diagnostics) = Run(
                """
                using System;
                using System.Diagnostics.CodeAnalysis;
                using GISharp.Runtime;

                partial class Outer
                {
                    private partial class Mid
                    {
                        [GType]
                        private sealed partial class Private : GISharp.Lib.GObject.Object { }

                        [GType]
                        protected sealed partial class Protected : GISharp.Lib.GObject.Object { }
                    }

                    [Obsolete("x", true), GType]
                    sealed partial class Gone : GISharp.Lib.GObject.Object { }

                    [Experimental("EXPX1"), GType]
                    sealed partial class Fresh : GISharp.Lib.GObject.Object { }

                    [Obsolete("x", true)]
                    partial class GoneOuter
                    {
                        [GType]
                        public sealed partial class Inner : GISharp.Lib.GObject.Object { }
                    }
                }
                """
            );
            Assert.That(
                diagnostics,
                Is.Empty,
                string.Join("\n", diagnostics.Select(x => x.ToString()))
            );
            Assert.That(
                System.Text.RegularExpressions.Regex.Count(
                    source,
                    @"\[global::System\.Runtime\.CompilerServices\.ModuleInitializer\]"
                ),
                Is.EqualTo(5)
            );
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
        // with P without. A GObject property that implements a plain
        // interface's property is GI1212, so the order of the interfaces
        // decides nothing: a class implements IQux.P explicitly, by a
        // property without [GProperty].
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
        // | D : IQux, IBar, P, explicit IQux.P that gets P   | bar-p      | P implements IBar.P only |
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
                "PlainForwarding",
                "[GType] sealed partial class D : Object, IQux, IBar { public int P { get; set; } int IQux.P { get => P; set => P = value; } }",
                new[] { "bar-p" },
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
