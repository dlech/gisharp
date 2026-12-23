// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace GISharp.Analyzers
{
    /// <summary>
    /// Generates the members that every class defined in C# with
    /// <c>[GType]</c> (a subclass of GObject.Object) needs: the constructor
    /// for an object that GLib creates, the <c>ConstructProperties</c> of the
    /// class and the constructors that take it, and the code that GLib's
    /// <c>set_property</c> and <c>get_property</c> of the class call.
    /// </summary>
    /// <remarks>
    /// The class, and any class that it is nested in, must be
    /// <c>partial</c>. The constructors are always generated: the one for a
    /// handle, the one without parameters, the one with ConstructProperties
    /// and (of a class that is not sealed) the one with PropertyValues, so
    /// the class can't declare them (CS0111); any other constructor chains
    /// with <c>this(…)</c> to one of them (GI1102).
    /// </remarks>
    [Generator(LanguageNames.CSharp)]
    public sealed class GTypeClassGenerator : IIncrementalGenerator
    {
        const string ObsoleteAttribute = "System.ObsoleteAttribute";
        const string ExperimentalAttribute =
            "System.Diagnostics.CodeAnalysis.ExperimentalAttribute";
        const string Global = "global::";
        const string PropertyValues = "global::GISharp.Lib.GObject.Object.PropertyValues";
        const string Never =
            "[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]";

        internal static readonly DiagnosticDescriptor NotPartial = new(
            "GI1001",
            "A class defined in C# with [GType] must be partial",
            "The class '{0}' (and any class that it is nested in) must be partial, and not file-local, so that the source generator can generate its code for GLib",
            "Usage",
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor PrimaryConstructor = new(
            "GI1004",
            "A class defined in C# with [GType] must not have a primary constructor",
            "The class '{0}' has a primary constructor, which every other constructor must call, so no constructors are generated for it: neither the one for an object that GLib creates (as GtkBuilder does), nor those that take its ConstructProperties",
            "Usage",
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor Generic = new(
            "GI1005",
            "A class defined in C# with [GType] must not be generic",
            "The class '{0}' is generic, or nested in a generic class: no code is generated for it, and the runtime registers a class defined in C# only by its generated code",
            "Usage",
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        // (GI1005 of a subclass of a generic class, which declares its own
        // constructors, or lacks them)
        internal static readonly DiagnosticDescriptor GenericParent = new(
            "GI1005",
            "A class defined in C# with [GType] must not be generic",
            "The parent '{1}' of '{0}' is generic, or nested in a generic class, and lacks an accessible constructor for a handle or one with PropertyValues, which the generated constructors of '{0}' call: none are generated",
            "Usage",
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor PartialNotInitialized = new(
            "GI1006",
            "A member of a class defined in C# with [GType] that can't be null should be initialized where it is declared",
            "'{1}' of '{0}' is partial with no [DefaultValue] of a value, so it is null until it is set (as in an object that GLib creates): give it [DefaultValue(…)] of a value, or make it nullable",
            "Usage",
            DiagnosticSeverity.Warning,
            isEnabledByDefault: true
        );

        // (of one whose ParamSpec isn't its own: an override of a property
        // that isn't a generated partial of source, or an implementation of
        // an interface's property)
        internal static readonly DiagnosticDescriptor PartialNotInitializedNotOwner = new(
            "GI1006",
            "A member of a class defined in C# with [GType] that can't be null should be initialized where it is declared",
            "'{1}' of '{0}' is partial and can't be null, but it is null until it is set (as in an object that GLib creates), and its ParamSpec, of a default value, is that of '{2}', not its own: {3}",
            "Usage",
            DiagnosticSeverity.Warning,
            isEnabledByDefault: true
        );

        // (of a type of no constants: an object, boxed type, Variant)
        internal static readonly DiagnosticDescriptor PartialNotInitializedNoConstant = new(
            "GI1006",
            "A member of a class defined in C# with [GType] that can't be null should be initialized where it is declared",
            "'{1}' of '{0}' is partial and can't be null, but it is null until it is set (as in an object that GLib creates), and no [DefaultValue] of its type exists: make it nullable",
            "Usage",
            DiagnosticSeverity.Warning,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor NotInitialized = new(
            "GI1006",
            "A member of a class defined in C# with [GType] that can't be null should be initialized where it is declared",
            "'{1}' of '{0}' is not initialized where it is declared: the generated constructors (as the one for an object that GLib creates) leave it null; initialize it there, or make it nullable",
            "Usage",
            DiagnosticSeverity.Warning,
            isEnabledByDefault: true
        );

        internal static readonly DiagnosticDescriptor LanguageVersionTooLow = new(
            "GI1007",
            "A class defined in C# with [GType] needs C# 9 or later",
            "The members of '{0}' are not generated, so the runtime can't register it as a GType: they need C# 9 or later (init accessors): set <LangVersion> in the project to 9 or later",
            "Usage",
            DiagnosticSeverity.Error,
            isEnabledByDefault: true
        );

        static readonly SymbolDisplayFormat typeFormat =
            SymbolDisplayFormat.FullyQualifiedFormat.AddMiscellaneousOptions(
                SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier
            );

        public void Initialize(IncrementalGeneratorInitializationContext context)
        {
            var classes = context.SyntaxProvider.ForAttributeWithMetadataName(
                GTypeModel.GTypeAttribute,
                static (node, _) => node is ClassDeclarationSyntax,
                static (ctx, _) => Generate((INamedTypeSymbol)ctx.TargetSymbol, null)
            );
            context.RegisterSourceOutput(classes, static (spc, result) =>
            {
                if (result?.Source is not null)
                {
                    spc.AddSource(result.HintName, result.Source);
                }
            });
            var enums = context.SyntaxProvider.ForAttributeWithMetadataName(
                GTypeModel.GTypeAttribute,
                static (node, _) => node is EnumDeclarationSyntax,
                static (ctx, _) => GenerateEnum((INamedTypeSymbol)ctx.TargetSymbol)
            );
            context.RegisterSourceOutput(enums, static (spc, result) =>
            {
                if (result?.Source is not null)
                {
                    spc.AddSource(result.HintName, result.Source);
                }
            });
        }

        // the registration of an enum with [GType] that the runtime
        // registers (not of a proxy, whose library registers it; of int or
        // uint, GI1105; not in a generic type, GI1113; of a valid GType name,
        // GI1103): its values, names and nicks, by its GType name, by which
        // the runtime finds them (as the generated code can't name a private
        // or file-local enum), as it did by reflection, which NativeAOT can
        // break
        static Result? GenerateEnum(INamedTypeSymbol type)
        {
            if (
                GTypeModel.AttributeOf(type, GTypeModel.GTypeAttribute) is not { } attribute
                || GTypeModel.IsProxy(attribute)
                || type.EnumUnderlyingType?.SpecialType
                    is not (SpecialType.System_Int32 or SpecialType.System_UInt32)
                || GTypeModel.GTypeName(type, attribute) is not string name
                || !GTypeRulesAnalyzer.IsValidGTypeName(name)
                || InGenericType(type)
            )
            {
                return null;
            }
            static bool InGenericType(INamedTypeSymbol t)
            {
                for (var c = t.ContainingType; c is not null; c = c.ContainingType)
                {
                    if (c.IsGenericType)
                    {
                        return true;
                    }
                }
                return false;
            }
            var isFlags = GTypeModel.AttributeOf(type, "System.FlagsAttribute") is not null;
            var values = new List<string>();
            var names = new List<string>();
            var nicks = new List<string>();
            // (by the unsigned value, else by declaration, as the reflection
            // that the runtime used before, GetEnumValues(), of up to 16
            // values (of more, its sort of equal values isn't stable); GLib's
            // lookups take the first of a value, e.g. of an alias)
            var fields = type.GetMembers()
                .OfType<IFieldSymbol>()
                .Where(x => x.HasConstantValue)
                .Select(x =>
                    (
                        Field: x,
                        Value: x.ConstantValue switch
                        {
                            uint u => unchecked((int)u),
                            var v => System.Convert.ToInt32(v, CultureInfo.InvariantCulture),
                        }
                    )
                )
                .OrderBy(x => unchecked((uint)x.Value));
            foreach (var (field, value) in fields)
            {
                values.Add(value.ToString(CultureInfo.InvariantCulture));
                var member = GTypeModel.AttributeOf(field, "GISharp.Runtime.GEnumMemberAttribute");
                string? Argument(int i) =>
                    member is { } m && m.ConstructorArguments.Length > i
                        ? m.ConstructorArguments[i].Value as string
                        : null;
                names.Add(Literal(Argument(0) ?? field.Name));
                nicks.Add(Literal(Argument(1) ?? field.Name));
            }
            var display = type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            // (unique: of a file-local type, or one in a file-local type, of
            // its file too, as two files can each have one of the name)
            var fileLocal = false;
            for (var t = type; t is not null; t = t.ContainingType)
            {
                fileLocal |= t.IsFileLocal;
            }
            var key = fileLocal
                ? display + "|" + type.Locations.FirstOrDefault()?.SourceTree?.FilePath
                : display;
            var hash = Hash(key);
            var source = $$"""
                // <auto-generated/>
                #nullable enable

                // (the values of {{display.Replace(Global, "")}}, by its GType name)
                {{Never}}
                internal static class __GISharpEnum_{{hash:x8}}
                {
                    [global::System.Runtime.CompilerServices.ModuleInitializer]
                    internal static void __ModuleInit() =>
                        global::GISharp.Lib.GObject.TypeExtensions.AddManagedEnum(
                            typeof(__GISharpEnum_{{hash:x8}}).Module,
                            {{Literal(name)}},
                            {{(isFlags ? "true" : "false")}},
                            new int[] { {{string.Join(", ", values)}} },
                            new string[] { {{string.Join(", ", names)}} },
                            new string[] { {{string.Join(", ", nicks)}} }
                        );
                }

                """;
            return new Result
            {
                HintName = HintName(type).Replace(".GType.g.cs", $".{hash:x8}.GType.g.cs"),
                Source = source,
            };
        }

        // (equatable, with no symbols or syntax, so the pipeline caches it)
        sealed class Result : System.IEquatable<Result>
        {
            public string HintName = "";
            public string? Source;

            public bool Equals(Result? other) =>
                other is not null && HintName == other.HintName && Source == other.Source;

            public override bool Equals(object? obj) => Equals(obj as Result);

            public override int GetHashCode() =>
                HintName.GetHashCode() ^ (Source?.GetHashCode() ?? 0);
        }

        // the diagnostics of a class, for GTypeClassAnalyzer (of the
        // compilation with the generated code)
        internal static void Analyze(
            INamedTypeSymbol type,
            List<Diagnostic> diagnostics,
            GeneratedCode? code
        )
        {
            Generate(type, diagnostics);
            if (code is not null)
            {
                AddNotInitialized(type, diagnostics, code);
            }
        }

        // the generated code of a compilation without its suppression of
        // CS8618 and CS9264, in one copy of the compilation (made once, for
        // all of its classes: the compiler binds each part of it once)
        internal sealed class GeneratedCode
        {
            readonly System.Lazy<(Compilation, Dictionary<SyntaxTree, SyntaxTree>)> copy;

            public GeneratedCode(Compilation compilation)
            {
                copy = new(() =>
                {
                    var trees = new Dictionary<SyntaxTree, SyntaxTree>();
                    foreach (var tree in compilation.SyntaxTrees)
                    {
                        if (
                            tree.FilePath.EndsWith(".GType.g.cs", System.StringComparison.Ordinal)
                            && WithoutSuppression(tree) is { } changed
                        )
                        {
                            trees.Add(tree, changed);
                        }
                    }
                    var copy = compilation
                        .RemoveSyntaxTrees(trees.Keys)
                        .AddSyntaxTrees(trees.Values);
                    return (copy, trees);
                });
            }

            // the semantic model of the generated code without its
            // suppression, by its hint name
            public SemanticModel? GetSemanticModel(string hintName)
            {
                var (compilation, trees) = copy.Value;
                foreach (var pair in trees)
                {
                    var path = pair.Key.FilePath;
                    if (
                        path == hintName
                        || path.EndsWith("/" + hintName, System.StringComparison.Ordinal)
                        || path.EndsWith("\\" + hintName, System.StringComparison.Ordinal)
                    )
                    {
                        return compilation.GetSemanticModel(pair.Value);
                    }
                }
                return null;
            }

            static SyntaxTree? WithoutSuppression(SyntaxTree tree)
            {
                var text = tree.GetText();
                var pragma = text.Lines.FirstOrDefault(x =>
                    x.ToString()
                        .StartsWith("#pragma warning disable ", System.StringComparison.Ordinal)
                );
                if (pragma.Text is null)
                {
                    return null;
                }
                return tree.WithChangedText(
                    text.WithChanges(
                        new TextChange(
                            new TextSpan(pragma.EndIncludingLineBreak, 0),
                            "#pragma warning restore CS8618, CS9264\n"
                        )
                    )
                );
            }
        }

        // GI1006: the members that the generated constructors leave null,
        // as the compiler reports them (CS8618, CS9264, e.g. not of a
        // property whose getter handles a field that is null), in the
        // generated code without its suppression of them
        static void AddNotInitialized(
            INamedTypeSymbol type,
            List<Diagnostic> diagnostics,
            GeneratedCode code
        )
        {
            if (!GTypeModel.IsDefinedInCSharp(type) || !GTypeModel.IsObject(type))
            {
                return;
            }
            // (the members that it may be, not initialized where declared)
            var candidates = NotInitializedMembers(type, required: false).ToList();
            if (candidates.Count == 0)
            {
                return;
            }
            var model = code.GetSemanticModel(HintName(type));
            if (model is null)
            {
                return;
            }
            var root = model.SyntaxTree.GetRoot();
            var reported = new HashSet<string>();
            foreach (var diagnostic in model.GetDiagnostics())
            {
                if (diagnostic.Id is not ("CS8618" or "CS9264"))
                {
                    continue;
                }
                // (the member's name, the first that the message quotes)
                var message = diagnostic.GetMessage(CultureInfo.InvariantCulture);
                var start = message.IndexOf('\'');
                var end = start < 0 ? -1 : message.IndexOf('\'', start + 1);
                if (end < 0)
                {
                    continue;
                }
                var memberName = message.Substring(start + 1, end - start - 1);
                foreach (var (member, location) in candidates)
                {
                    // (of a generated partial property, by its field)
                    var partial =
                        member is IPropertySymbol { IsPartialDefinition: true } property
                        && memberName == PartialField(property);
                    if ((member.Name == memberName || partial) && reported.Add(member.Name))
                    {
                        // (of one whose ParamSpec isn't its own, the property
                        // whose it is, and what it overrides or implements)
                        var notOwn = partial ? NotOwnParamSpec((IPropertySymbol)member) : null;
                        diagnostics.Add(
                            Diagnostic.Create(
                                !partial ? NotInitialized
                                    : notOwn is not null ? PartialNotInitializedNotOwner
                                    : GTypeModel.ParamKindOf(((IPropertySymbol)member).Type)
                                    is ParamKind.String
                                        ? PartialNotInitialized
                                    : PartialNotInitializedNoConstant,
                                location,
                                type.Name,
                                member.Name,
                                notOwn?.Owner.ToDisplayString(
                                    SymbolDisplayFormat.MinimallyQualifiedFormat.WithMemberOptions(
                                        SymbolDisplayMemberOptions.IncludeContainingType
                                    )
                                ),
                                notOwn is null
                                    ? null
                                    : NotOwnFix(
                                        (IPropertySymbol)member,
                                        notOwn.Value.Owner,
                                        notOwn.Value.Base
                                    )
                            )
                        );
                    }
                }
            }
        }

        // (hint names are compared ignoring case: by the hash of the name)
        static string HintName(INamedTypeSymbol type) =>
            type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)
                .Replace(Global, "")
                .Replace("@", "")
                .Replace('<', '_')
                .Replace('>', '_')
            + $".{Hash(type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)):x8}"
            + ".GType.g.cs";

        // the generated code of the class, or (with diagnostics) its
        // diagnostics only
        static Result? Generate(INamedTypeSymbol type, List<Diagnostic>? diagnostics)
        {
            if (GTypeModel.Of(type) is not { IsInherited: false } model)
            {
                return null;
            }
            var result = new Result { HintName = HintName(type) };

            // (first: no language version generates code for it)
            if (IsGeneric(type))
            {
                diagnostics?.Add(
                    Diagnostic.Create(Generic, type.Locations.FirstOrDefault(), type.Name)
                );
                return null;
            }

            if (IsBelowCSharp9(type))
            {
                diagnostics?.Add(
                    Diagnostic.Create(
                        LanguageVersionTooLow,
                        type.Locations.FirstOrDefault(),
                        type.Name
                    )
                );
                return null;
            }

            // (every other constructor must call its primary constructor:
            // none is generated; also with GI1001, which partial doesn't fix)
            var primary = HasPrimaryConstructor(type);
            if (primary)
            {
                // (also for an abstract class: without its generated
                // constructors, a subclass has none to chain to)
                diagnostics?.Add(
                    Diagnostic.Create(
                        PrimaryConstructor,
                        type.Locations.FirstOrDefault(),
                        type.Name
                    )
                );
            }
            if (!IsPartial(type))
            {
                // (the runtime registers a class defined in C# by its
                // generated code only)
                diagnostics?.Add(
                    Diagnostic.Create(NotPartial, type.Locations.FirstOrDefault(), type.Name)
                );
                return null;
            }

            // (a member of its own by the name, not the generated struct)
            var hasOwnStruct = HasOwnStruct(type);
            var generateConstructors = GeneratesConstructors(type);
            if (!primary && !generateConstructors && IsGeneric(type.BaseType!))
            {
                diagnostics?.Add(
                    Diagnostic.Create(
                        GenericParent,
                        type.Locations.FirstOrDefault(),
                        type.Name,
                        type.BaseType!.Name
                    )
                );
            }
            // (GI1006: by AddNotInitialized(), of the generated code; of a
            // required member, which the compiler doesn't report, here)
            if (generateConstructors)
            {
                foreach (var (member, location) in NotInitializedMembers(type, required: true))
                {
                    diagnostics?.Add(
                        Diagnostic.Create(NotInitialized, location, type.Name, member.Name)
                    );
                }
            }
            if (diagnostics is not null)
            {
                return null;
            }

            var properties = GetGProperties(model.Properties);

            var name = Escape(type.Name);
            var sb = new StringBuilder();
            // (the diagnostic IDs of the obsolete and experimental members that
            // the generated code uses: not a use of them)
            var ids = new SortedSet<string>(System.StringComparer.Ordinal)
            {
                "CS0612",
                "CS0618",
                "CS8601",
                "CS8618",
                "CS9264",
            };
            for (var t = type.BaseType; t is not null; t = t.BaseType)
            {
                AddIds(t, ids);
            }
            foreach (
                var constructor in type.BaseType!.InstanceConstructors.Concat(
                    type.InstanceConstructors
                )
            )
            {
                foreach (var attribute in constructor.GetAttributes())
                {
                    AddId(attribute, ids);
                }
            }
            var ns = type.ContainingNamespace;
            if (ns is { IsGlobalNamespace: false })
            {
                sb.Append("namespace ")
                    .AppendLine(string.Join(".", Namespaces(ns).Select(x => Escape(x.Name))));
                sb.AppendLine("{");
            }
            var containing = new List<INamedTypeSymbol>();
            for (var t = type.ContainingType; t is not null; t = t.ContainingType)
            {
                containing.Insert(0, t);
            }
            // (the module initializer, in the outermost type, calls the class's
            // registration through each type that it is nested in, which can
            // use the next, e.g. a private class; in an obsolete context, if
            // one of them is obsolete, and without the diagnostics of an
            // experimental one)
            AddIds(type, ids);
            var hash = Hash(type.ToDisplayString(typeofFormat));
            var obsolete = UsedTypes(type)
                .Any(t =>
                    t.GetAttributes()
                        .Any(x => x.AttributeClass?.ToDisplayString() == ObsoleteAttribute)
                )
                ? "[global::System.Obsolete]\n"
                : "";
            for (var i = 0; i < containing.Count; i++)
            {
                var t = containing[i];
                sb.Append("partial ").Append(Keyword(t)).Append(' ').AppendLine(Escape(t.Name));
                sb.AppendLine("{");
                var next = i + 1 < containing.Count ? Escape(containing[i + 1].Name) : name;
                var entry =
                    i == 0 ? "[global::System.Runtime.CompilerServices.ModuleInitializer]\n" : "";
                sb.AppendLine(
                    $$"""
                    {{Never}}
                    {{obsolete}}{{entry}}internal static void __ModuleInit_{{hash:x8}}() => {{next}}.__ModuleInit_{{hash:x8}}();

                    """
                );
            }
            sb.Append("partial class ").AppendLine(name);
            sb.AppendLine("{");
            AppendModuleInitializer(
                sb,
                type,
                model,
                properties,
                generateConstructors,
                containing.Count == 0
            );

            if (generateConstructors && !DeclaresConstructor(type, IsHandleConstructor))
            {
                sb.AppendLine(
                    $$"""
                    /// <summary>
                    /// For an object that GLib creates (e.g. GtkBuilder, or
                    /// g_object_new()): for internal runtime use only.
                    /// </summary>
                    {{Never}}
                    public {{name}}(global::System.IntPtr handle, global::GISharp.Runtime.Transfer ownership) : base(handle, ownership)
                    {
                    }

                    """
                );
            }
            if (generateConstructors)
            {
                if (!type.IsAbstract && HasRequiredMembers(type))
                {
                    sb.AppendLine(
                        $$"""
                        /// <summary>
                        /// The constructor for a handle, which sets no required
                        /// member: for the runtime only.
                        /// </summary>
                        {{Never}}
                        [global::System.Runtime.CompilerServices.UnsafeAccessor(global::System.Runtime.CompilerServices.UnsafeAccessorKind.Constructor)]
                        internal static extern {{type.ToDisplayString(typeofFormat)}} __New_{{Hash(
                            type.ToDisplayString(typeofFormat)
                        ):x8}}(global::System.IntPtr handle, global::GISharp.Runtime.Transfer ownership);

                        """
                    );
                }
            }

            if (!hasOwnStruct)
            {
                AppendConstructProperties(sb, type, properties, ids);
            }

            // (a sealed class has no subclass to call one with PropertyValues)
            var chain = type.IsSealed ? "base" : "this";
            if (
                generateConstructors
                && !type.IsSealed
                && !DeclaresConstructor(type, IsValuesConstructor)
            )
            {
                sb.AppendLine(
                    $$"""
                    /// <summary>
                    /// Creates a new object of this class with properties.
                    /// </summary>
                    /// <param name="properties">
                    /// the values of the properties that were set
                    /// </param>
                    {{Never}}
                    protected {{name}}({{PropertyValues}} properties) : base(properties)
                    {
                    }

                    """
                );
            }
            // (of an abstract class: for its own constructors, and for those
            // of its subclasses)
            var access = type.IsAbstract ? "protected" : "public";
            if (
                generateConstructors
                && !hasOwnStruct
                && !DeclaresConstructor(type, IsStructConstructor)
            )
            {
                var structAccess =
                    (
                        HasOverloadResolutionPriority(type)
                            ? "[global::System.Runtime.CompilerServices.OverloadResolutionPriority(1)]\n"
                            : ""
                    ) + access;
                sb.AppendLine(
                    $$"""
                    /// <summary>
                    /// Creates a new <see cref="{{name}}"/> with
                    /// <paramref name="properties"/> (g_object_new()).
                    /// </summary>
                    /// <param name="properties">
                    /// the properties, by the members that are set
                    /// </param>
                    {{structAccess}} {{name}}(ConstructProperties properties) : {{chain}}(properties.GetValues())
                    {
                    }

                    """
                );
            }
            if (generateConstructors && !DeclaresConstructor(type, x => x.Parameters.Length == 0))
            {
                sb.AppendLine(
                    $$"""
                    /// <summary>
                    /// Creates a new <see cref="{{name}}"/> (g_object_new()).
                    /// </summary>
                    {{access}} {{name}}() : {{chain}}({{PropertyValues}}.Empty)
                    {
                    }

                    """
                );
            }

            if (HasOverloadResolutionPriority(type))
            {
                AppendPartialProperties(sb, type, properties);
            }
            AppendDispatch(sb, type, properties);
            AppendClassInit(sb, type, model, properties, ids);

            sb.AppendLine("}");
            foreach (var _ in containing)
            {
                sb.AppendLine("}");
            }
            if (ns is { IsGlobalNamespace: false })
            {
                sb.AppendLine("}");
            }
            var header = new StringBuilder();
            header.AppendLine("// <auto-generated/> by GISharp.Analyzers.GTypeClassGenerator");
            header.AppendLine("#nullable enable");
            header.Append("#pragma warning disable ").AppendLine(string.Join(", ", ids));
            result.Source = header.Append(sb).ToString();
            return result;
        }

        const string GObject = "global::GISharp.Lib.GObject.";
        const string ToGType = "global::GISharp.Lib.GObject.TypeExtensions.ToGType";

        // (typeof() of a type: without the annotation of a nullable reference
        // type, which typeof() can't have)
        static readonly SymbolDisplayFormat typeofFormat = SymbolDisplayFormat.FullyQualifiedFormat;

        // (of the class, or a parent)
        static bool HasRequiredMembers(INamedTypeSymbol type)
        {
            for (INamedTypeSymbol? t = type; t is not null; t = t.BaseType)
            {
                if (
                    t.GetMembers()
                        .Any(x =>
                            x
                                is IPropertySymbol { IsRequired: true }
                                    or IFieldSymbol { IsRequired: true }
                        )
                )
                {
                    return true;
                }
            }
            return false;
        }

        // registers the class in GTypeRegistry when the assembly is loaded:
        // its GType name, its GType, which registers it with GLib by its
        // generated class init when the runtime first needs it, and (of a
        // class that isn't abstract) its factory for an object that GLib
        // creates
        static void AppendModuleInitializer(
            StringBuilder sb,
            INamedTypeSymbol type,
            GTypeModel model,
            List<GPropertyModel> properties,
            bool generateConstructors,
            bool isEntry
        )
        {
            var typeName = type.ToDisplayString(typeofFormat);
            var hash = Hash(typeName);
            // (else, called by the types that it is nested in)
            var entry = isEntry
                ? "[global::System.Runtime.CompilerServices.ModuleInitializer]\n"
                : "";
            // (of a class with a required member, its own or a parent's, by
            // its constructor for a handle, which sets none: as an object
            // creation can't, CS9035)
            var factory =
                !generateConstructors || type.IsAbstract ? "null"
                : HasRequiredMembers(type)
                    ? $"static (handle, ownership) => {typeName}.__New_{hash:x8}(handle, ownership)"
                : $"static (handle, ownership) => new {typeName}(handle, ownership)";
            // (the types whose GTypes its class init needs: the runtime runs
            // their module initializers before it registers the class)
            var types = ClassInitTypes(type, model, properties);
            var classInitTypes =
                types.Count == 0
                    ? ""
                    : $", new global::System.Type[] {{ {string.Join(", ", types.Select(x => $"typeof({x})"))} }}";
            sb.AppendLine(
                $$"""
                {{Never}}
                {{entry}}internal static void __ModuleInit_{{hash:x8}}()
                {
                    global::GISharp.Lib.GObject.ObjectClass.AddManagedClass(
                        {{Literal(model.Name!)}},
                        typeof({{typeName}}),
                        static () => {{typeName}}.__RegisterGType_{{hash:x8}}(),
                        {{factory}}{{classInitTypes}}
                    );
                """
            );
            // (the names of the managed properties of its GObject properties,
            // for PropertyChanged: of an explicit implementation, of the
            // interface property)
            if (properties.Count > 0)
            {
                sb.AppendLine(
                    $$"""
                    global::GISharp.Lib.GObject.ObjectClass.AddPropertyNames(
                        typeof({{typeName}}),
                        new string[] { {{string.Join(", ", properties.Select(p => Literal(p.Name)))}} },
                        new string[] { {{string.Join(
                        ", ",
                        properties.Select(p =>
                            Literal(
                                p.Symbol.ExplicitInterfaceImplementations.FirstOrDefault()?.Name
                                    ?? p.Symbol.Name
                            )
                        )
                    )}} }
                    );
                    """
                );
            }
            // (of each closed type of a generic container, e.g.
            // PtrArray<Utf8>, of its properties and signals, its factory:
            // the runtime wraps a handle in one by it, not by reflection,
            // which NativeAOT can break)
            foreach (var container in GetGenericContainers(model, properties))
            {
                var containerName = container.ToDisplayString(typeofFormat);
                sb.AppendLine(
                    $"global::GISharp.Runtime.Opaque.AddFactory(typeof({containerName}), static (handle, ownership) => new {containerName}(handle, ownership));"
                );
            }
            sb.AppendLine("}");
            sb.AppendLine();
        }

        // the types whose GTypes the class init of a class needs, which it
        // gets under the runtime's lock, once each, in order: of its
        // properties that it installs, of the return values and parameters of
        // its signals, and its interfaces (the runtime runs their module
        // initializers before it takes the lock, as a module initializer on
        // another thread can wait for it)
        static List<string> ClassInitTypes(
            INamedTypeSymbol type,
            GTypeModel model,
            List<GPropertyModel> properties
        )
        {
            var types = new List<string>();
            void Add(ITypeSymbol t)
            {
                var name = t.ToDisplayString(typeofFormat);
                if (!types.Contains(name))
                {
                    types.Add(name);
                }
            }
            foreach (var p in properties)
            {
                if (
                    p.IsRegistered
                    && p.Kind is not null
                    && p.Overridden is null
                    && !p.ImplementsInterfaceGProperty
                )
                {
                    Add(p.Symbol.Type);
                }
            }
            foreach (var signal in model.Signals)
            {
                if (
                    GTypeRulesAnalyzer.IsSignalShape(signal, default)
                    && signal.Symbol.Type is INamedTypeSymbol { DelegateInvokeMethod: { } invoke }
                    && signal.InvalidTypes.Length == 0
                )
                {
                    foreach (var x in invoke.Parameters)
                    {
                        Add(x.Type);
                    }
                    if (!invoke.ReturnsVoid)
                    {
                        Add(invoke.ReturnType);
                    }
                }
            }
            foreach (var (@interface, _) in InterfacesToAdd(type, out _))
            {
                Add(@interface);
            }
            return types;
        }

        // the closed types of generic containers (an Opaque with a public
        // constructor of a handle, e.g. PtrArray<Utf8>) of the types of the
        // properties and of the signals' return values and parameters, and of
        // their type arguments, once each, in order
        static IEnumerable<INamedTypeSymbol> GetGenericContainers(
            GTypeModel model,
            List<GPropertyModel> properties
        )
        {
            var types = properties
                .Select(p => p.Symbol.Type)
                .Concat(
                    model.Signals.SelectMany(s =>
                        s.Symbol.Type is INamedTypeSymbol { DelegateInvokeMethod: { } invoke }
                            ? invoke.Parameters.Select(x => x.Type).Prepend(invoke.ReturnType)
                            : []
                    )
                );
            var found = new List<INamedTypeSymbol>();
            void Visit(ITypeSymbol type)
            {
                if (
                    type
                    is not INamedTypeSymbol
                    {
                        IsGenericType: true,
                        IsUnboundGenericType: false
                    } named
                )
                {
                    return;
                }
                foreach (var argument in named.TypeArguments)
                {
                    Visit(argument);
                }
                if (
                    !found.Contains(named, SymbolEqualityComparer.Default)
                    && IsGenericContainer(named)
                )
                {
                    found.Add(named);
                }
            }
            foreach (var type in types)
            {
                Visit(type);
            }
            return found;
        }

        static bool IsGenericContainer(INamedTypeSymbol type)
        {
            if (type.TypeArguments.Any(ContainsTypeParameter))
            {
                return false;
            }
            var isOpaque = false;
            for (var t = type.BaseType; t is not null; t = t.BaseType)
            {
                if (t.ToDisplayString() == "GISharp.Runtime.Opaque")
                {
                    isOpaque = true;
                    break;
                }
            }
            return isOpaque
                && type.InstanceConstructors.Any(c =>
                    c.DeclaredAccessibility == Accessibility.Public
                    && c.Parameters.Length == 2
                    && c.Parameters[0].Type.SpecialType == SpecialType.System_IntPtr
                    && c.Parameters[1].Type.ToDisplayString() == "GISharp.Runtime.Transfer"
                );
        }

        static bool ContainsTypeParameter(ITypeSymbol type) =>
            type switch
            {
                ITypeParameterSymbol => true,
                INamedTypeSymbol named => named.TypeArguments.Any(ContainsTypeParameter),
                IArrayTypeSymbol array => ContainsTypeParameter(array.ElementType),
                _ => false,
            };

        // the code that registers the class with GLib (__RegisterGType_*()),
        // and its class init and interface init, from the model: what
        // the runtime did by reflection before
        static void AppendClassInit(
            StringBuilder sb,
            INamedTypeSymbol type,
            GTypeModel model,
            List<GPropertyModel> properties,
            ISet<string> ids
        )
        {
            var typeName = type.ToDisplayString(typeofFormat);
            // (by its name, which hides no parent's)
            var hash = Hash(typeName);
            var interfaces = InterfacesToAdd(type, out var missing);
            sb.AppendLine(
                $$"""

                /// <summary>
                /// Registers the class with GLib: for the runtime only.
                /// </summary>
                {{Never}}
                internal static global::GISharp.Runtime.GType __RegisterGType_{{hash:x8}}()
                {
                """
            );
            if (missing is not null)
            {
                // (as TypeExtensions.Register() threw)
                ids.Add("CS0162");
                sb.AppendLine(
                    $"throw new global::System.ArgumentException({Literal(missing)}, \"type\");"
                );
            }
            sb.AppendLine(
                $$"""
                global::GISharp.Runtime.GType gtype = {{GObject}}ObjectClass.RegisterManaged(
                    {{Literal(model.Name!)}},
                    {{ToGType}}(typeof({{type.BaseType!.ToDisplayString(typeofFormat)}})),
                    __ClassInit{{(type.IsAbstract ? $", {GObject}TypeFlags.Abstract" : "")}}
                );
                """
            );
            for (var i = 0; i < interfaces.Count; i++)
            {
                sb.AppendLine(
                    $"{GObject}ObjectClass.AddManagedInterface(typeof({typeName}), gtype, {ToGType}(typeof({interfaces[i].Interface.ToDisplayString(typeofFormat)})), __InterfaceInit{i});"
                );
            }
            sb.AppendLine("return gtype;");
            sb.AppendLine("}");
            sb.AppendLine();

            sb.AppendLine("static void __ClassInit(global::System.IntPtr class_)");
            sb.AppendLine("{");
            var id = 0;
            foreach (var p in properties)
            {
                if (!p.IsRegistered || p.Kind is null)
                {
                    // (GI1201, GI1202)
                    continue;
                }
                id++;
                if (p.Overridden is not null || p.ImplementsInterfaceGProperty)
                {
                    // (GLib overrides it by its name, with its ParamSpec)
                    sb.AppendLine(
                        $"{GObject}ObjectClass.OverrideManagedProperty(class_, {id}, {Literal(p.Name)});"
                    );
                    continue;
                }
                AddIds(p.Symbol.Type, ids);
                if (DefaultValueError(p) is string error)
                {
                    // (GLib makes no ParamSpec of it: the class fails)
                    ids.Add("CS0162");
                    sb.AppendLine(
                        $"throw new global::GISharp.Runtime.GTypeException({Literal(error)});"
                    );
                    continue;
                }
                sb.AppendLine(
                    $"{GObject}ObjectClass.InstallManagedProperty(class_, {id}, {ParamSpecOf(p)});"
                );
            }
            // (field-like events, of which C# reports CS0067 if nothing uses
            // them)
            var uninstalled = new List<IEventSymbol>();
            foreach (var signal in model.Signals)
            {
                var @event = signal.Symbol;
                if (
                    !GTypeRulesAnalyzer.IsSignalShape(signal, default)
                    || @event.Type is not INamedTypeSymbol { DelegateInvokeMethod: { } invoke }
                    || signal.InvalidTypes.Length > 0
                )
                {
                    // (GI1206, GI1208)
                    // (a field-like event: not abstract, nor extern, nor
                    // partial, whose other part has accessors, which C#
                    // reads only by += and -=, CS0079)
                    if (
                        !@event.IsAbstract
                        && !@event.IsExtern
                        && @event.DeclaringSyntaxReferences.All(x =>
                            x.GetSyntax()
                                is VariableDeclaratorSyntax
                                {
                                    Parent.Parent: EventFieldDeclarationSyntax declaration,
                                }
                            && !declaration.Modifiers.Any(m => m.ValueText == "partial")
                        )
                    )
                    {
                        uninstalled.Add(@event);
                    }
                    continue;
                }
                AddIds(@event.Type, ids);
                sb.AppendLine(SignalOf(signal, invoke, typeName));
            }
            // (GI1216, GI1218: a field-like event that overrides or hides an
            // event of a signal, which nothing raises)
            foreach (var @event in type.GetMembers().OfType<IEventSymbol>())
            {
                if (
                    GTypeRulesAnalyzer.IsFieldLike(@event, default)
                    && GTypeRulesAnalyzer.ReplacedSignalOf(@event, default) is not null
                    && !model.Signals.Any(x =>
                        SymbolEqualityComparer.Default.Equals(x.Symbol, @event)
                    )
                )
                {
                    uninstalled.Add(@event);
                }
            }
            foreach (var method in type.GetMembers().OfType<IMethodSymbol>())
            {
                if (!method.IsOverride || method.IsStatic)
                {
                    continue;
                }
                var root = method;
                while (root.OverriddenMethod is IMethodSymbol overridden)
                {
                    root = overridden;
                }
                if (VirtualMethodMarshal(root) is string marshal)
                {
                    sb.AppendLine($"{marshal}.Override(class_);");
                }
            }
            sb.AppendLine("}");

            if (uninstalled.Count > 0)
            {
                // (the events of the signals that GI1206 or GI1208 rejects,
                // which the class init doesn't install: used here, so that
                // their errors are their only diagnostics, without CS0067)
                sb.AppendLine();
                sb.AppendLine("void __UseUninstalledSignals()");
                sb.AppendLine("{");
                foreach (var @event in uninstalled)
                {
                    // (not "_ =", which is a member of the class named _, if any)
                    sb.AppendLine($"global::System.GC.KeepAlive(@{@event.Name});");
                }
                sb.AppendLine("}");
            }

            for (var i = 0; i < interfaces.Count; i++)
            {
                sb.AppendLine();
                sb.AppendLine($"static void __InterfaceInit{i}(global::System.IntPtr iface)");
                sb.AppendLine("{");
                foreach (var marshal in interfaces[i].Marshals)
                {
                    sb.AppendLine($"{marshal}.Override(iface);");
                }
                sb.AppendLine("}");
            }
        }

        // the marshal class of a virtual method of a binding (the Marshal of
        // its [GVirtualMethod]), or null
        static string? VirtualMethodMarshal(IMethodSymbol method) =>
            method
                .GetAttributes()
                .FirstOrDefault(x =>
                    x.AttributeClass?.ToDisplayString() == "GISharp.Runtime.GVirtualMethodAttribute"
                )
                ?.NamedArguments.FirstOrDefault(x => x.Key == "Marshal")
                .Value.Value
                is ITypeSymbol marshal
                ? marshal.ToDisplayString(typeofFormat)
                : null;

        // the GType interfaces that the class adds (as TypeExtensions.Register()
        // did): not those that it gets from its parent only, which GLib copies
        // from the parent's class; the prerequisites of an interface first
        // (an interface has more interfaces than its prerequisites); with the
        // marshal classes of the virtual methods of each, of the interface and
        // its implementation interface
        static List<(INamedTypeSymbol Interface, List<string> Marshals)> InterfacesToAdd(
            INamedTypeSymbol type,
            out string? missing
        )
        {
            missing = null;
            var list = new List<(INamedTypeSymbol, List<string>)>();
            foreach (var iface in type.AllInterfaces.OrderBy(x => x.AllInterfaces.Length))
            {
                if (GTypeModel.AttributeOf(iface, GTypeModel.GTypeAttribute) is null)
                {
                    continue;
                }
                var implementation =
                    GTypeModel
                        .AttributeOf(iface, "GISharp.Runtime.GInterfaceImplementationAttribute")
                        ?.ConstructorArguments.FirstOrDefault()
                        .Value as INamedTypeSymbol;
                if (
                    implementation is not null
                    && !type.AllInterfaces.Contains(implementation, SymbolEqualityComparer.Default)
                )
                {
                    if (!IsInherited(type, iface, null))
                    {
                        // (GI1106: the message of TypeExtensions.Register())
                        missing ??=
                            $"Type {ClrName(type)} implements {ClrName(iface)} but not {ClrName(implementation)}";
                    }
                    implementation = null;
                }
                if (IsInherited(type, iface, implementation))
                {
                    continue;
                }
                var marshals = new List<string>();
                foreach (
                    var declaring in implementation is null
                        ? new[] { iface }
                        : new[] { iface, implementation }
                )
                {
                    foreach (var method in declaring.GetMembers().OfType<IMethodSymbol>())
                    {
                        if (VirtualMethodMarshal(method) is string marshal)
                        {
                            marshals.Add(marshal);
                        }
                    }
                }
                list.Add((iface, marshals));
            }
            return list;
        }

        // the class gets the interface from its parent only: it implements
        // neither the interface nor its implementation interface itself
        static bool IsInherited(
            INamedTypeSymbol type,
            INamedTypeSymbol iface,
            INamedTypeSymbol? implementation
        )
        {
            if (
                type.BaseType is not INamedTypeSymbol parent
                || !parent.AllInterfaces.Contains(iface, SymbolEqualityComparer.Default)
            )
            {
                return false;
            }
            return !ImplementsItself(iface)
                && !(implementation is not null && ImplementsItself(implementation));

            // (a member of the interface whose implementation the class
            // declares; not one that it re-abstracts)
            bool ImplementsItself(INamedTypeSymbol i) =>
                i.GetMembers()
                    .Where(x => x is IMethodSymbol or IPropertySymbol or IEventSymbol)
                    .Any(x =>
                        type.FindImplementationForInterfaceMember(x) is ISymbol target
                        && SymbolEqualityComparer.Default.Equals(target.ContainingType, type)
                    );
        }

        // the name of a type as Type.FullName has it (of a nested type, after
        // a '+')
        static string ClrName(ITypeSymbol type)
        {
            if (type is IArrayTypeSymbol array)
            {
                return ClrName(array.ElementType) + "[]";
            }
            var names = new List<string>();
            for (var t = type as INamedTypeSymbol; t is not null; t = t.ContainingType)
            {
                names.Insert(0, t.MetadataName);
            }
            if (names.Count == 0)
            {
                return type.ToDisplayString();
            }
            var ns = type.ContainingNamespace is { IsGlobalNamespace: false } n
                ? n.ToDisplayString() + "."
                : "";
            return ns + string.Join("+", names);
        }

        // the error of the default value of a property, which the class
        // init throws, with its message, or null:
        // a [DefaultValue] not of the property's type (GI1214), and of an
        // enum, a value that isn't one of it, of flags, bits that none of
        // them has (not of the ParamSpecs without a default value: of a
        // pointer, GType, boxed type or object)
        static string? DefaultValueError(GPropertyModel p)
        {
            var expected = p.Kind switch
            {
                ParamKind.Boolean => "System.Boolean",
                ParamKind.Char => "System.SByte",
                ParamKind.UChar => "System.Byte",
                ParamKind.Int => "System.Int32",
                ParamKind.UInt => "System.UInt32",
                // (not of CLong, CULong and Variant, of no constants, whose
                // ParamSpec's default value the runtime gives always: GI1215)
                ParamKind.Int64 => "System.Int64",
                ParamKind.UInt64 => "System.UInt64",
                ParamKind.Float => "System.Single",
                ParamKind.Double => "System.Double",
                ParamKind.String => "System.String",
                ParamKind.Enum or ParamKind.Flags => ClrName(p.Symbol.Type),
                _ => null,
            };
            if (expected is null)
            {
                return null;
            }
            var property = $"{ClrName(p.Symbol.ContainingType)}.{p.Symbol.Name}";
            var attribute = GTypeModel.AttributeOf(
                p.Symbol,
                "System.ComponentModel.DefaultValueAttribute"
            );
            var argument = attribute is { ConstructorArguments.Length: 1 }
                ? attribute.ConstructorArguments[0]
                : default;
            var value =
                argument.Kind is not TypedConstantKind.Error and not TypedConstantKind.Array
                && !argument.IsNull
                    ? argument.Value
                    : null;
            if (value is not null && argument.Type is ITypeSymbol valueType)
            {
                var actual = ClrName(valueType);
                if (actual != expected)
                {
                    return $"The [DefaultValue] of the property {property} is a {actual}, not a {expected}: the default value of a property must be of its type";
                }
            }
            if (value is float.NaN or double.NaN)
            {
                return $"The [DefaultValue] of the property {property} is NaN, which is in no range: GLib makes no property of it";
            }
            // (GI1224)
            if (
                p.Range is { IsValid: true } range
                && p.Kind is ParamKind kind
                && !range.Contains(value, kind)
            )
            {
                return $"The default value of the property {property}, {System.Convert.ToString(value ?? 0, CultureInfo.InvariantCulture)}, is outside its [Range]: GLib makes no property of it";
            }
            if (p.Symbol.Type is not INamedTypeSymbol { TypeKind: TypeKind.Enum } enumType)
            {
                return null;
            }
            var values = enumType
                .GetMembers()
                .OfType<IFieldSymbol>()
                .Where(x => x.HasConstantValue)
                .Select(x => System.Convert.ToInt64(x.ConstantValue, CultureInfo.InvariantCulture))
                .ToList();
            var number = System.Convert.ToInt64(value ?? 0, CultureInfo.InvariantCulture);
            if (p.Kind == ParamKind.Enum && !values.Contains(number))
            {
                return $"The default value of the property {property}, {number}, is not a value of the enum {expected}: GLib makes no property of it";
            }
            if (p.Kind == ParamKind.Flags && value is not null)
            {
                var mask = 0u;
                foreach (var x in values)
                {
                    mask |= unchecked((uint)x);
                }
                if ((unchecked((uint)number) & ~mask) != 0)
                {
                    return $"The default value of the property {property}, {number}, has bits that no value of the flags {expected} has: GLib makes no property of it";
                }
            }
            return null;
        }

        // the ParamSpec of a property
        static string ParamSpecOf(GPropertyModel p)
        {
            var property = p.Symbol;
            var name = Literal(p.Name);
            var nick = AttributeArgument(property, "System.ComponentModel.DisplayNameAttribute")
                is string n
                ? Literal(n)
                : name;
            var blurb = AttributeArgument(property, "System.ComponentModel.DescriptionAttribute")
                is string b
                ? Literal(b)
                : nick;
            var flags = new List<string>();
            if (property.GetMethod is not null)
            {
                flags.Add("Readable");
            }
            if (property.SetMethod is not null)
            {
                flags.Add("Writable");
                switch (GPropertyModel.ConstructOf(p.Attribute))
                {
                    case 1:
                        flags.Add("Construct");
                        break;
                    case 2:
                        flags.Add("ConstructOnly");
                        break;
                }
            }
            // (GLib doesn't notify of a property that C# sets: the C# code
            // does, as of one that C sets)
            flags.Add("ExplicitNotify");
            // (of infinite bounds, GLib's validation refuses NaN only, which
            // it clamps to NaN, unequal to itself: GObject sets it too; of a
            // [Range], GLib clamps a value outside it)
            var range = p.Range is { IsValid: true } r ? r : null;
            if (p.Kind is ParamKind.Float or ParamKind.Double || range is not null)
            {
                flags.Add("LaxValidation");
            }
            if (
                property
                    .GetAttributes()
                    .Any(x => x.AttributeClass?.ToDisplayString() == ObsoleteAttribute)
            )
            {
                flags.Add("Deprecated");
            }
            var flagsExpression = string.Join(
                " | ",
                flags.Select(x => GObject + "ParamFlags." + x)
            );
            var head = $"{name}, {nick}, {blurb}";
            var type = property.Type.ToDisplayString(typeofFormat);
            var gtype = $"{ToGType}(typeof({type}))";
            var spec = GObject + "ParamSpec";
            const string windows = "global::System.OperatingSystem.IsWindows()";
            string Number(string t, string min, string max) =>
                range is null
                    ? $"new {spec}{t}({head}, {min}, {max}, {DefaultOf(p, NumberType(t))}, {flagsExpression})"
                    : $"new {spec}{t}({head}, {PropertyRange.Literal(range.Minimum, p.Kind!.Value)}, {PropertyRange.Literal(range.Maximum, p.Kind!.Value)}, {DefaultOf(p, NumberType(t))}, {flagsExpression})";
            return p.Kind switch
            {
                ParamKind.GType =>
                    $"new {spec}GType({head}, global::GISharp.Runtime.GType.None, {flagsExpression})",
                ParamKind.Boolean =>
                    $"new {spec}Boolean({head}, {DefaultOf(p, "bool")}, {flagsExpression})",
                ParamKind.Boxed => $"new {spec}Boxed({head}, {gtype}, {flagsExpression})",
                ParamKind.Char => Number("Char", "sbyte.MinValue", "sbyte.MaxValue"),
                ParamKind.UChar => Number("UChar", "byte.MinValue", "byte.MaxValue"),
                // (of any value of the C# property: GLib takes infinite bounds,
                // and NaN by LaxValidation)
                ParamKind.Double => Number(
                    "Double",
                    "double.NegativeInfinity",
                    "double.PositiveInfinity"
                ),
                ParamKind.Float => Number(
                    "Float",
                    "float.NegativeInfinity",
                    "float.PositiveInfinity"
                ),
                ParamKind.Int => Number("Int", "int.MinValue", "int.MaxValue"),
                ParamKind.UInt => Number("UInt", "uint.MinValue", "uint.MaxValue"),
                ParamKind.Int64 => Number("Int64", "long.MinValue", "long.MaxValue"),
                ParamKind.UInt64 => Number("UInt64", "ulong.MinValue", "ulong.MaxValue"),
                // (of C's long, G_MINLONG to G_MAXLONG, as CLong has it: 32
                // bits on Windows, else of a pointer; IntPtr, as nint is a
                // name of the user's, if any, in the class)
                ParamKind.Long =>
                    $"new {spec}Long({head}, new global::System.Runtime.InteropServices.CLong({windows} ? int.MinValue : global::System.IntPtr.MinValue), new global::System.Runtime.InteropServices.CLong({windows} ? int.MaxValue : global::System.IntPtr.MaxValue), default, {flagsExpression})",
                ParamKind.ULong =>
                    $"new {spec}ULong({head}, default, new global::System.Runtime.InteropServices.CULong({windows} ? uint.MaxValue : global::System.UIntPtr.MaxValue), default, {flagsExpression})",
                ParamKind.Enum =>
                    $"new {spec}Enum({head}, {gtype}, (global::System.Enum){DefaultOf(p, type)}, {flagsExpression})",
                ParamKind.Flags =>
                    $"new {spec}Flags({head}, {gtype}, (global::System.Enum){DefaultOf(p, type)}, {flagsExpression})",
                ParamKind.Object => $"new {spec}Object({head}, {gtype}, {flagsExpression})",
                ParamKind.Pointer => $"new {spec}Pointer({head}, {flagsExpression})",
                ParamKind.String =>
                    $"new {spec}String({head}, {DefaultOf(p, "string")}, {flagsExpression})",
                ParamKind.Variant =>
                    $"new {spec}Variant({head}, global::GISharp.Lib.GLib.VariantType.Any, null, {flagsExpression})",
                _ => throw new System.InvalidOperationException(p.Kind.ToString()),
            };
        }

        static string NumberType(string kind) =>
            kind switch
            {
                "Char" => "sbyte",
                "UChar" => "byte",
                "Double" => "double",
                "Float" => "float",
                "Int" => "int",
                "UInt" => "uint",
                "Int64" => "long",
                _ => "ulong",
            };

        // the first argument of an attribute of a symbol, if it is a string
        static string? AttributeArgument(ISymbol symbol, string attributeClass) =>
            GTypeModel
                .AttributeOf(symbol, attributeClass)
                ?.ConstructorArguments.FirstOrDefault()
                .Value as string;

        // the default value of a property as an expression of the type (its
        // [DefaultValue] of the property's type, as GI1214 has it, else the
        // type's default)
        static string DefaultOf(GPropertyModel p, string type, IPropertySymbol? of = null)
        {
            var fallback = type == "string" ? "null" : $"default({type})";
            var attribute = GTypeModel.AttributeOf(
                of ?? p.Symbol,
                "System.ComponentModel.DefaultValueAttribute"
            );
            if (attribute is not { ConstructorArguments.Length: 1 })
            {
                return fallback;
            }
            var argument = attribute.ConstructorArguments[0];
            if (argument.IsNull || argument.Kind == TypedConstantKind.Array)
            {
                return fallback;
            }
            // (of Utf8 and Filename, a string, which converts to them)
            if (
                argument.Value is string text
                && type != "string"
                && GTypeModel.ParamKindOf(p.Symbol.Type) is ParamKind.String
            )
            {
                return $"({type}){Literal(text)}";
            }
            var expected = p.Symbol.Type.WithNullableAnnotation(NullableAnnotation.NotAnnotated);
            var matches =
                argument.Kind == TypedConstantKind.Enum
                    ? SymbolEqualityComparer.Default.Equals(
                        argument.Type,
                        expected.OriginalDefinition
                    ) || SymbolEqualityComparer.Default.Equals(argument.Type, expected)
                    : argument.Type?.SpecialType is SpecialType t
                        && t != SpecialType.None
                        && (
                            t == expected.SpecialType
                            || type == "string" && t == SpecialType.System_String
                        );
            if (!matches)
            {
                // (GI1214)
                return fallback;
            }
            return argument.Value switch
            {
                string s => Literal(s),
                bool b => b ? "true" : "false",
                float f when float.IsNaN(f) => "float.NaN",
                float f when float.IsPositiveInfinity(f) => "float.PositiveInfinity",
                float f when float.IsNegativeInfinity(f) => "float.NegativeInfinity",
                double d when double.IsNaN(d) => "double.NaN",
                double d when double.IsPositiveInfinity(d) => "double.PositiveInfinity",
                double d when double.IsNegativeInfinity(d) => "double.NegativeInfinity",
                float f => $"({type})({f.ToString("R", CultureInfo.InvariantCulture)}F)",
                double d => $"({type})({d.ToString("R", CultureInfo.InvariantCulture)}D)",
                object o => $"({type})({System.Convert.ToString(o, CultureInfo.InvariantCulture)})",
                _ => fallback,
            };
        }

        // the registration of a signal: its class closure calls the event's
        // delegate, with the parameters read as declared
        static string SignalOf(GSignalModel signal, IMethodSymbol invoke, string typeName)
        {
            var attribute = signal.Attribute;
            bool Named(string key) =>
                attribute.NamedArguments.FirstOrDefault(x => x.Key == key).Value.Value is true;
            var when = attribute.NamedArguments.FirstOrDefault(x => x.Key == "When").Value.Value;
            var flags = new List<string>
            {
                // (without When, its default: EmissionStage.First)
                when switch
                {
                    null or 0 => "RunFirst",
                    2 => "RunCleanup",
                    _ => "RunLast",
                },
            };
            if (Named("IsNoRecurse"))
            {
                flags.Add("NoRecurse");
            }
            if (Named("IsDetailed"))
            {
                flags.Add("Detailed");
            }
            if (Named("IsAction"))
            {
                flags.Add("Action");
            }
            if (Named("IsNoHooks"))
            {
                flags.Add("NoHooks");
            }
            if (
                signal
                    .Symbol.GetAttributes()
                    .Any(x => x.AttributeClass?.ToDisplayString() == ObsoleteAttribute)
            )
            {
                flags.Add("Deprecated");
            }
            var parameters = invoke.Parameters;
            var arguments = string.Join(
                ", ",
                parameters.Select(
                    (x, i) =>
                        // (NULL of a boxed struct, e.g. emitted from C:
                        // default(T), as Value converts it)
                        x.Type
                            is { TypeKind: TypeKind.Struct, SpecialType: SpecialType.None }
                        && x.Type.OriginalDefinition.SpecialType != SpecialType.System_Nullable_T
                            ? $"({x.Type.ToDisplayString(typeFormat)})(p[{i + 1}] ?? default({x.Type.ToDisplayString(typeFormat)}))"
                            : $"({x.Type.ToDisplayString(typeFormat)})p[{i + 1}]!"
                )
            );
            var returnsVoid = invoke.ReturnsVoid;
            var noHandler = GObject + "ObjectClass.ManagedSignalNoReturnValue";
            var call = returnsVoid
                ? $"handler({arguments}); return null;"
                : $"return handler({arguments});";
            var types = string.Join(
                "",
                parameters.Select(x => $", typeof({x.Type.ToDisplayString(typeofFormat)})")
            );
            var gtypes =
                parameters.Length == 0
                    ? "global::System.Array.Empty<global::GISharp.Runtime.GType>()"
                    : "new[] { "
                        + string.Join(
                            ", ",
                            parameters.Select(x =>
                                $"{ToGType}(typeof({x.Type.ToDisplayString(typeofFormat)}))"
                            )
                        )
                        + " }";
            var returnGType = returnsVoid
                ? "global::GISharp.Runtime.GType.None"
                : $"{ToGType}(typeof({invoke.ReturnType.ToDisplayString(typeofFormat)}))";
            return $$"""
                {{GObject}}ObjectClass.NewManagedSignal(
                    class_,
                    {{Literal(signal.RawName)}},
                    {{string.Join(" | ", flags.Select(x => GObject + "SignalFlags." + x))}},
                    static p =>
                    {
                        // (the event has no handler: the signal is emitted
                        // all the same, e.g. from C)
                        if (((({{typeName}})p[0]!).@{{signal.Symbol.Name}}) is not { } handler)
                        {
                            return {{noHandler}};
                        }
                        {{call}}
                    },
                    new global::System.Type?[] { null{{types}} },
                    {{returnGType}},
                    {{gtypes}}
                );
                """;
        }

        // (one that implements a GType interface's property that GLib
        // can't set, e.g. GAction:name: by the interface's ParamSpec, which
        // GLib takes for it, GI1219 else)
        static bool IsUnsettableInterfaceProperty(GPropertyModel p) =>
            p is { ImplementsInterfaceGProperty: true, InterfaceProperty: { } iface }
            && !GPropertyModel.IsWritable(iface);

        static void AppendConstructProperties(
            StringBuilder sb,
            INamedTypeSymbol type,
            List<GPropertyModel> properties,
            ISet<string> ids
        )
        {
            // its own properties, and of its parents defined in C# (whose
            // ConstructProperties is generated too, but not visible here),
            // up to the nearest parent with a ConstructProperties, whose
            // members it copies
            var members = new List<string>();
            // (by C# name, and by GObject name: not a member of a parent for a
            // property that the class has, even read-only)
            var names = new HashSet<string>();
            var gnames = new HashSet<string>();
            var hides = false;
            foreach (var p in properties.Where(x => x.IsRegistered))
            {
                AddOwn(p);
            }
            for (var parent = type.BaseType; parent is not null; parent = parent.BaseType)
            {
                var parentStruct = parent
                    .GetTypeMembers("ConstructProperties")
                    .FirstOrDefault(x => x.TypeKind == TypeKind.Struct && CanAccess(x, type));
                if (parent.GetMembers("ConstructProperties").Any(x => CanAccess(x, type)))
                {
                    hides = true;
                }
                // (one of its own, which is not as generated: by the
                // properties of the parent, as of a parent without one)
                if (
                    parentStruct is not null
                    && parentStruct
                        .GetMembers("GetValues")
                        .OfType<IMethodSymbol>()
                        .Any(x => x.Parameters.Length == 0 && !x.IsStatic)
                )
                {
                    AddIds(parentStruct, ids);
                    var structName = parentStruct.ToDisplayString(
                        SymbolDisplayFormat.FullyQualifiedFormat
                    );
                    foreach (
                        var member in parentStruct
                            .GetMembers()
                            .OfType<IPropertySymbol>()
                            .Where(x =>
                                x.DeclaredAccessibility == Accessibility.Public
                                && x.SetMethod is { IsInitOnly: true }
                            )
                    )
                    {
                        var memberGName = StructMemberGPropertyName(member)
                            ?? GPropertyName(parent, member.Name);
                        if (
                            !names.Add(member.Name)
                            || memberGName is not null && !gnames.Add(memberGName)
                            || IsStructMemberName(member.Name)
                        )
                        {
                            continue;
                        }
                        var access = MemberAccess(member.Type, type);
                        if (access is null)
                        {
                            continue;
                        }
                        var memberType = member.Type.ToDisplayString(typeFormat);
                        AddIds(member.Type, ids);
                        members.Add(
                            $$"""
                            /// <inheritdoc cref="{{Cref(member)}}"/>
                            {{GPropertyAttributeOf(memberGName)}}{{Attributes(
                                member,
                                ids
                            )}}{{access}} {{New(member.Name)}}{{memberType}} @{{member.Name}} { init => __values = {{PropertyValues}}.With(__values, new {{structName}} { @{{member.Name}} = value }.GetValues()); }

                            """
                        );
                    }
                    break;
                }
                if (
                    GTypeModel.IsDefinedInCSharp(parent)
                    && IsPartial(parent)
                    && parent.GetMembers("ConstructProperties").Length == 0
                    && parent.Name != "ConstructProperties"
                    && !IsGeneric(parent)
                    && parentStruct is null
                )
                {
                    hides = true;
                }
                if (!GTypeModel.IsDefinedInCSharp(parent))
                {
                    // (e.g. GObject.Object, which has none)
                    continue;
                }
                foreach (
                    var p in GetGProperties(GPropertyModel.AllOf(parent)).Where(x => x.IsRegistered)
                )
                {
                    AddOwn(p);
                }
            }

            void AddOwn(GPropertyModel p)
            {
                // (an explicit implementation by the property of its
                // interface, which has the doc)
                var documented = p.Symbol.ExplicitInterfaceImplementations.FirstOrDefault()
                    ?? p.Symbol;
                var memberName = documented.Name;
                var isNew = names.Add(memberName);
                isNew &= gnames.Add(p.Name);
                if (
                    !isNew
                    || p.SetMethod is null
                    || IsUnsettableInterfaceProperty(p)
                    || IsStructMemberName(memberName)
                )
                {
                    return;
                }
                var access = MemberAccess(p.Symbol.Type, type);
                if (access is null)
                {
                    return;
                }
                var memberType = p.Symbol.Type.ToDisplayString(typeFormat);
                AddIds(p.Symbol.Type, ids);
                var gname = Literal(p.Name);
                members.Add(
                    $$"""
                    /// <inheritdoc cref="{{Cref(documented)}}"/>
                    {{GPropertyAttributeOf(p.Name)}}{{Attributes(
                        p.Symbol,
                        ids
                    )}}{{access}} {{New(memberName)}}{{memberType}} @{{memberName}} { init => __values = {{PropertyValues}}.With(__values, {{gname}}, value); }

                    """
                );
            }

            var modifiers = hides ? "public new" : "public";
            var of = type.IsAbstract
                ? $"a new object of a subclass of <see cref=\"{Escape(type.Name)}\"/>"
                : $"a new <see cref=\"{Escape(type.Name)}\"/>";
            sb.AppendLine(
                $$"""
                /// <summary>
                /// The properties of {{of}},
                /// which it is created with: construct-only properties, which can't
                /// be set later, and any other that can be set.
                /// </summary>
                {{modifiers}} struct ConstructProperties
                {
                """
            );
            if (members.Count > 0)
            {
                sb.AppendLine($"{PropertyValues}? __values;");
                sb.AppendLine();
            }
            foreach (var member in members)
            {
                sb.AppendLine(member);
            }
            var valuesExpression =
                members.Count > 0
                    ? $"__values ?? {PropertyValues}.Empty"
                    : $"{PropertyValues}.Empty";
            sb.AppendLine(
                $$"""
                /// <summary>
                /// Gets the values of the members that were set, for the
                /// constructors.
                /// </summary>
                {{Never}}
                public readonly {{PropertyValues}} GetValues() => {{valuesExpression}};
                }

                """
            );
        }

        static void AppendDispatch(
            StringBuilder sb,
            INamedTypeSymbol type,
            List<GPropertyModel> properties
        )
        {
            // (unless the class has its own)
            var own = type.GetMembers()
                .OfType<IMethodSymbol>()
                .Where(x =>
                    x.Parameters.Length == 2
                    && x.Parameters[0].Type.SpecialType == SpecialType.System_String
                    && x.Parameters[1].RefKind == RefKind.Ref
                )
                .Select(x => x.Name)
                .ToImmutableHashSet();
            var value = "ref global::GISharp.Lib.GObject.Value value";
            var typeName = type.ToDisplayString(typeofFormat);
            var hash = Hash(typeName);
            // (of an accessor that the code can't call, an init accessor, or
            // one of an obsolete as an error or experimental property: by an
            // UnsafeAccessor of it, which isn't a use of it, so that the
            // runtime needs no reflection, which NativeAOT can break; unless
            // the property's type can't be used either)
            var accessors = new StringBuilder();
            string Accessor(GPropertyModel p, IMethodSymbol accessor)
            {
                var propertyType = p.Symbol.Type.ToDisplayString(typeFormat);
                var method =
                    $"__{(accessor.MethodKind == MethodKind.PropertySet ? "Set" : "Get")}_{hash:x8}_{accessors.Length:x}";
                accessors.AppendLine(
                    $$"""
                    {{Never}}
                    [global::System.Runtime.CompilerServices.UnsafeAccessor(global::System.Runtime.CompilerServices.UnsafeAccessorKind.Method, Name = {{Literal(
                        accessor.MetadataName
                    )}})]
                    private static extern {{(
                        accessor.MethodKind == MethodKind.PropertySet ? "void" : propertyType
                    )}} {{method}}({{accessor.ContainingType.ToDisplayString(
                        typeofFormat
                    )}} obj{{(
                        accessor.MethodKind == MethodKind.PropertySet
                            ? $", {propertyType} value"
                            : ""
                    )}});

                    """
                );
                return method;
            }
            // a case for every property that the class registers: of one
            // that the code can't set or get, by an UnsafeAccessor (above),
            // else none, not by a property of its parent that it hides
            if (properties.Count > 0 && !own.Contains("TrySetGProperty"))
            {
                sb.AppendLine(
                    $$"""
                    /// <inheritdoc/>
                    {{Never}}
                    protected override bool TrySetGProperty(string name, {{value}})
                    {
                    switch (name)
                    {
                    """
                );
                foreach (var p in properties)
                {
                    if (!p.IsRegistered || p.SetMethod is null)
                    {
                        sb.AppendLine($"case {Literal(p.Name)}: return false;");
                        continue;
                    }
                    if (p.SetMethod.IsInitOnly || !CanUse(p, p.SetMethod))
                    {
                        sb.AppendLine(
                            CanUseType(p)
                                ? $$"""
                                case {{Literal(p.Name)}}:
                                {{Accessor(
                                    p,
                                    p.SetMethod
                                )}}(this, value.Get<{{p.Symbol.Type.ToDisplayString(
                                    typeFormat
                                )}}>());
                                return true;
                                """
                                : $"case {Literal(p.Name)}: return false;"
                        );
                        continue;
                    }
                    var propertyType = p.Symbol.Type.ToDisplayString(typeFormat);
                    sb.AppendLine(
                        $$"""
                        case {{Literal(p.Name)}}:
                        {{Access(p)}} = value.Get<{{propertyType}}>();
                        return true;
                        """
                    );
                }
                sb.AppendLine(
                    """
                    }
                    return base.TrySetGProperty(name, ref value);
                    }

                    """
                );
            }
            if (properties.Count > 0 && !own.Contains("TryGetGProperty"))
            {
                sb.AppendLine(
                    $$"""
                    /// <inheritdoc/>
                    {{Never}}
                    protected override bool TryGetGProperty(string name, {{value}})
                    {
                    switch (name)
                    {
                    """
                );
                foreach (var p in properties)
                {
                    if (!p.IsRegistered || p.GetMethod is null)
                    {
                        sb.AppendLine($"case {Literal(p.Name)}: return false;");
                        continue;
                    }
                    if (!CanUse(p, p.GetMethod))
                    {
                        sb.AppendLine(
                            CanUseType(p)
                                ? $$"""
                                case {{Literal(p.Name)}}:
                                value.Set({{Accessor(p, p.GetMethod)}}(this));
                                return true;
                                """
                                : $"case {Literal(p.Name)}: return false;"
                        );
                        continue;
                    }
                    sb.AppendLine(
                        $$"""
                        case {{Literal(p.Name)}}:
                        value.Set({{Access(p)}});
                        return true;
                        """
                    );
                }
                sb.AppendLine(
                    """
                    }
                    return base.TryGetGProperty(name, ref value);
                    }
                    """
                );
            }
            sb.Append(accessors);
        }

        // (the property's type, and the types that it is of, can be used:
        // none is obsolete as an error, or experimental)
        static bool CanUseType(GPropertyModel p) =>
            UsedTypes(p.Symbol.Type)
                .All(t =>
                {
                    for (ISymbol? s = t; s is not null; s = s.ContainingType)
                    {
                        foreach (var attribute in AttributesOf(s))
                        {
                            switch (attribute.AttributeClass?.ToDisplayString())
                            {
                                case ExperimentalAttribute:
                                    return false;
                                case ObsoleteAttribute
                                    when attribute.ConstructorArguments.Length > 1
                                        && attribute.ConstructorArguments[1].Value is true
                                        || attribute.NamedArguments.Any(x =>
                                            x.Key == "DiagnosticId"
                                        ):
                                    return false;
                            }
                        }
                    }
                    return true;
                });

        // the properties that the class init installs for the class, of its
        // properties with [GProperty]: its
        // instance ones, by the name that it registers (see
        // TryGetGPropertyName()), the registered ones first; not a second
        // of a name (the runtime throws)
        static List<GPropertyModel> GetGProperties(IEnumerable<GPropertyModel> all)
        {
            var names = new HashSet<string>();
            return all.Where(x => x.IsInstance && names.Add(x.Name))
                .OrderBy(x => x.IsRegistered ? 0 : 1)
                .ToList();
        }

        // the code that sets or gets the property (an explicit
        // implementation is accessed through its interface)
        static string Access(GPropertyModel p) =>
            p.Symbol.ExplicitInterfaceImplementations.Length > 0
                ? $"(({p.Symbol.ExplicitInterfaceImplementations[0].ContainingType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)})this).@{p.Symbol.ExplicitInterfaceImplementations[0].Name}"
                : $"this.@{p.Symbol.Name}";

        internal static bool CanAccess(ISymbol member, INamedTypeSymbol type) =>
            SymbolEqualityComparer.Default.Equals(member.ContainingType, type)
            || member.DeclaredAccessibility switch
            {
                Accessibility.Private => false,
                Accessibility.Internal or Accessibility.ProtectedAndInternal =>
                    SymbolEqualityComparer.Default.Equals(
                        member.ContainingAssembly,
                        type.ContainingAssembly
                    ) || member.ContainingAssembly.GivesAccessTo(type.ContainingAssembly),
                _ => true,
            };

        // the accessibility of a member of ConstructProperties with the type
        // (public, as the struct, unless the type is less accessible), or
        // null (a type that it can't have)
        static string? MemberAccess(ITypeSymbol memberType, INamedTypeSymbol type)
        {
            static int Rank(ISymbol symbol)
            {
                var rank = 4;
                for (var s = symbol; s is not null; s = s.ContainingType)
                {
                    rank = System.Math.Min(
                        rank,
                        s.DeclaredAccessibility switch
                        {
                            Accessibility.Public or Accessibility.NotApplicable => 4,
                            Accessibility.ProtectedOrInternal => 3,
                            Accessibility.Internal => 2,
                            Accessibility.Protected or Accessibility.ProtectedAndInternal => 1,
                            _ => 0,
                        }
                    );
                }
                return rank;
            }
            if (
                UsedTypes(memberType)
                    .Where(x => x.TypeKind != TypeKind.TypeParameter && Rank(x) < 4)
                    .Any(x =>
                        !SymbolEqualityComparer.Default.Equals(
                            x.ContainingAssembly,
                            type.ContainingAssembly
                        ) && !x.ContainingAssembly.GivesAccessTo(type.ContainingAssembly)
                    )
            )
            {
                return null;
            }
            var used = UsedTypes(memberType)
                .Where(x => x.TypeKind != TypeKind.TypeParameter)
                .ToList();
            if (used.Any(x => Rank(x) < 2 && !IsAccessibleWherever(x, type)))
            {
                return null;
            }
            var typeRank = used.Select(Rank).Where(x => x >= 2).DefaultIfEmpty(4).Min();
            return typeRank == 4 ? "public" : "internal";
        }

        // a type that is private or protected (or nested in one) is
        // accessible wherever a member of the struct of the class is: the
        // class is nested privately in the class that the type is private
        // in (or, for a protected one, also protected in it)
        static bool IsAccessibleWherever(ITypeSymbol x, INamedTypeSymbol type)
        {
            for (ISymbol s = x; s.ContainingType is { } scope; s = s.ContainingType)
            {
                var access = s.DeclaredAccessibility;
                if (
                    access
                    is not (
                        Accessibility.Private
                        or Accessibility.Protected
                        or Accessibility.ProtectedAndInternal
                    )
                )
                {
                    continue;
                }
                var within = false;
                for (var t = type; t.ContainingType is not null; t = t.ContainingType)
                {
                    if (SymbolEqualityComparer.Default.Equals(t, scope))
                    {
                        break;
                    }
                    var restricted =
                        t.DeclaredAccessibility == Accessibility.Private
                        || access != Accessibility.Private
                            && t.DeclaredAccessibility
                                is Accessibility.Protected
                                    or Accessibility.ProtectedAndInternal
                            && SymbolEqualityComparer.Default.Equals(t.ContainingType, scope);
                    if (restricted && Contains(scope, t))
                    {
                        within = true;
                        break;
                    }
                }
                if (!within)
                {
                    return false;
                }
            }
            return true;

            static bool Contains(INamedTypeSymbol scope, INamedTypeSymbol t)
            {
                for (var u = t.ContainingType; u is not null; u = u.ContainingType)
                {
                    if (SymbolEqualityComparer.Default.Equals(u, scope))
                    {
                        return true;
                    }
                }
                return false;
            }
        }

        // (a member of ValueType or object, which a member of the struct by
        // the name hides)
        static string New(string name) =>
            name
                is "Equals"
                    or "GetHashCode"
                    or "ToString"
                    or "GetType"
                    or "MemberwiseClone"
                    or "ReferenceEquals"
                ? "new "
                : "";

        // the [Obsolete] and [Experimental] of a property, for the member of
        // ConstructProperties that sets it (so its use is reported, as of the
        // property, and the member's code is not a use of them)
        static string Attributes(IPropertySymbol property, ISet<string> ids)
        {
            var sb = new StringBuilder();
            foreach (var attribute in property.GetAttributes())
            {
                var attributeClass = attribute.AttributeClass?.ToDisplayString();
                if (attributeClass is not (ObsoleteAttribute or ExperimentalAttribute))
                {
                    continue;
                }
                var arguments = attribute
                    .ConstructorArguments.Select(x => x.ToCSharpString())
                    .Concat(
                        attribute.NamedArguments.Select(x =>
                            $"{x.Key} = {x.Value.ToCSharpString()}"
                        )
                    );
                sb.Append($"[{Global}{attributeClass}({string.Join(", ", arguments)})] ");
                AddId(attribute, ids);
            }
            return sb.ToString();
        }

        // the diagnostic IDs of an obsolete or experimental type that the
        // generated code uses (and of the types that it is nested in)
        static void AddIds(ITypeSymbol type, ISet<string> ids)
        {
            foreach (var t in UsedTypes(type))
            {
                foreach (var attribute in AttributesOf(t))
                {
                    AddId(attribute, ids);
                }
            }
        }

        // the attributes of a symbol, and of its assembly and module (of a
        // type, not nested: of the types that it is nested in), which apply
        // to it, e.g. [assembly: Experimental]
        static IEnumerable<AttributeData> AttributesOf(ISymbol symbol)
        {
            var attributes = symbol.GetAttributes().AsEnumerable();
            if (symbol.ContainingType is null)
            {
                if (symbol.ContainingAssembly is { } assembly)
                {
                    attributes = attributes.Concat(assembly.GetAttributes());
                }
                if (symbol.ContainingModule is { } module)
                {
                    attributes = attributes.Concat(module.GetAttributes());
                }
            }
            return attributes;
        }

        // the type, the types that it is nested in, and its type arguments
        // and element types, which the code that uses it uses too
        static IEnumerable<ITypeSymbol> UsedTypes(ITypeSymbol type)
        {
            for (var t = type; t is not null; t = t.ContainingType)
            {
                yield return t;
                if (t is INamedTypeSymbol named)
                {
                    foreach (var x in named.TypeArguments.SelectMany(UsedTypes))
                    {
                        yield return x;
                    }
                }
            }
            var element = type switch
            {
                IArrayTypeSymbol array => array.ElementType,
                IPointerTypeSymbol pointer => pointer.PointedAtType,
                _ => null,
            };
            if (element is not null)
            {
                foreach (var x in UsedTypes(element))
                {
                    yield return x;
                }
            }
        }

        // the namespace and the ones that it is in, outermost first
        static IEnumerable<INamespaceSymbol> Namespaces(INamespaceSymbol ns)
        {
            var list = new List<INamespaceSymbol>();
            for (var n = ns; n is { IsGlobalNamespace: false }; n = n.ContainingNamespace)
            {
                list.Insert(0, n);
            }
            return list;
        }

        // (also a contextual keyword, e.g. extension, or record)
        static string Escape(string name) =>
            SyntaxFacts.GetKeywordKind(name) != SyntaxKind.None
            || SyntaxFacts.GetContextualKeywordKind(name) != SyntaxKind.None
                ? "@" + name
                : name;

        // the GObject name of the property of the class (or of a parent) with
        // the name, as the member of its ConstructProperties sets it
        internal static string? GPropertyName(INamedTypeSymbol type, string name)
        {
            for (var t = type; t is not null; t = t.BaseType)
            {
                foreach (var property in t.GetMembers(name).OfType<IPropertySymbol>())
                {
                    if (GTypeModel.GPropertyOf(property) is { } attribute)
                    {
                        return (
                            attribute.ConstructorArguments.FirstOrDefault().Value as string
                            ?? property.Name
                        ).Replace('_', '-');
                    }
                }
            }
            return null;
        }

        // the name of the property that a member of a ConstructProperties
        // sets, by its [GProperty], which CodeGen gives the members of a
        // binding's, and this generator those that it generates (as the
        // metadata has it only so: e.g. "xalign" of Alignment)
        internal static string? StructMemberGPropertyName(IPropertySymbol member) =>
            (
                GTypeModel.GPropertyOf(member)?.ConstructorArguments.FirstOrDefault().Value
                as string
            )?.Replace('_', '-');

        // [GProperty] of a member of a ConstructProperties, with the name of
        // the property that it sets (if known)
        static string GPropertyAttributeOf(string? name) =>
            name is null ? "" : $"[{Global}GISharp.Runtime.GProperty({Literal(name)})] ";

        // (a name of the struct's own)
        static bool IsStructMemberName(string name) =>
            name is "GetValues" or "__values" or "ConstructProperties";

        // (a class that this generator generates constructors for)
        static bool IsGeneratedFor(INamedTypeSymbol type) =>
            GTypeModel.IsDefinedInCSharp(type)
            && GTypeModel.IsObject(type)
            && !IsGeneric(type)
            && IsPartial(type)
            && !HasPrimaryConstructor(type);

        // (of C# 8 or earlier: no code is generated for it, GI1007)
        static bool IsBelowCSharp9(INamedTypeSymbol type) =>
            type.DeclaringSyntaxReferences.FirstOrDefault()?.SyntaxTree.Options
                is CSharpParseOptions { LanguageVersion: < LanguageVersion.CSharp9 };

        /// <summary>
        /// GI1007 is reported of the class (a class with [GType] of its own,
        /// not generic, of C# 8 or earlier): no code is generated for it
        /// until its language version is changed, which decides its
        /// constructors, so the analyzer checks none (GI1102) until then.
        /// </summary>
        internal static bool ReportsLanguageVersion(INamedTypeSymbol type) =>
            GTypeModel.Of(type) is { IsInherited: false }
            && !IsGeneric(type)
            && IsBelowCSharp9(type);

        /// <summary>
        /// The generator writes the constructors of the class: the one for a
        /// handle, the one without parameters, the one with
        /// ConstructProperties (unless it declares a member of the name) and
        /// the one with PropertyValues (unless it is sealed). Its parent has
        /// the constructors that they call: Object, a bound class and a class
        /// that they are generated for do; a generic class (GI1005) may not.
        /// </summary>
        internal static bool GeneratesConstructors(INamedTypeSymbol type) =>
            GTypeModel.Of(type) is { IsInherited: false }
            && IsGeneratedFor(type)
            && !IsBelowCSharp9(type)
            && HasConstructor(type.BaseType, type, handle: true)
            && HasConstructor(type.BaseType, type, handle: false);

        // the members that a constructor may have to initialize (that can't
        // be null), and that are not initialized where they are declared
        static IEnumerable<(ISymbol Member, Location Location)> NotInitializedMembers(
            INamedTypeSymbol type,
            bool required
        )
        {
            foreach (var @event in type.GetMembers().OfType<IEventSymbol>().Where(_ => !required))
            {
                if (
                    @event.IsStatic
                    || !@event.Type.IsReferenceType
                    || @event.NullableAnnotation != NullableAnnotation.NotAnnotated
                )
                {
                    continue;
                }
                var syntax = @event
                    .DeclaringSyntaxReferences.Select(x => x.GetSyntax())
                    .OfType<VariableDeclaratorSyntax>()
                    .FirstOrDefault();
                if (
                    syntax
                        is {
                            Initializer: null,
                            Parent.Parent: EventFieldDeclarationSyntax declaration,
                        }
                    && !declaration.Modifiers.Any(SyntaxKind.PartialKeyword)
                )
                {
                    yield return (@event, syntax.Identifier.GetLocation());
                }
            }
            // (a generated partial property, of no [DefaultValue] that it is
            // initialized to)
            foreach (var property in type.GetMembers().OfType<IPropertySymbol>())
            {
                if (
                    required
                    || property.IsStatic
                    || property.IsRequired
                    || !property.Type.IsReferenceType
                    || property.NullableAnnotation != NullableAnnotation.NotAnnotated
                    || !IsGeneratedPartial(property)
                    || GTypeModel.AttributeOf(property, GTypeModel.GPropertyAttribute) is null
                        && GPropertyModel.Of(property) is null
                    // (an override of a generated partial of source that can't
                    // be null, which has the GI1006 (or is initialized), of the
                    // same ParamSpec)
                    || property.OverriddenProperty is IPropertySymbol parent
                        && IsGeneratedPartial(parent)
                        && parent.Locations.Any(x => x.IsInSource)
                        && parent.NullableAnnotation == NullableAnnotation.NotAnnotated
                    // (of an override of a property that isn't a GObject
                    // property, GI1212, whose fix decides whether it is one)
                    || GPropertyModel.Of(property) is { ImplementsInterfaceGProperty: false }
                        && property.OverriddenProperty is IPropertySymbol overridden
                        && GPropertyModel.GObjectName(overridden) is null
                    // (of the [DefaultValue] of its ParamSpec's property, not of
                    // an implementation of an interface's property, whose
                    // [DefaultValue] has no effect (GI1213), and that the
                    // generator doesn't initialize it to)
                    || GPropertyModel.Of(property) is not { ImplementsInterfaceGProperty: true }
                        && ParamSpecOwner(property) is var owner
                        && GTypeModel.AttributeOf(
                            owner,
                            "System.ComponentModel.DefaultValueAttribute"
                        )
                            is AttributeData defaultValue
                        && GTypeModel.ParamKindOf(property.Type) is ParamKind.String
                        && (
                            // (a string, of a string: the one reference of a
                            // constant, that the generator initializes it to)
                            defaultValue.ConstructorArguments.Length == 1
                                && defaultValue.ConstructorArguments[0]
                                    is { Kind: not TypedConstantKind.Array, Value: string }
                            // (of one that isn't, GI1214 of the property of
                            // source that has it, whose fix first)
                            || owner.Locations.Any(x => x.IsInSource)
                                && (
                                    defaultValue.ConstructorArguments.Length != 1
                                    || defaultValue.ConstructorArguments[0]
                                        is { Kind: TypedConstantKind.Array }
                                            or { IsNull: false }
                                )
                        )
                )
                {
                    continue;
                }
                var syntax = property
                    .DeclaringSyntaxReferences.Select(x => x.GetSyntax())
                    .OfType<PropertyDeclarationSyntax>()
                    .FirstOrDefault();
                // (not of one with an initializer, CS8050, whose GI1221 says
                // what to initialize it to)
                if (syntax is { Initializer: null })
                {
                    yield return (property, syntax.Identifier.GetLocation());
                }
            }
            foreach (var field in type.GetMembers().OfType<IFieldSymbol>())
            {
                if (
                    field.IsStatic
                    || field.IsConst
                    || !field.Type.IsReferenceType
                    || field.NullableAnnotation != NullableAnnotation.NotAnnotated
                )
                {
                    continue;
                }
                if (field.AssociatedSymbol is IPropertySymbol property)
                {
                    // (an auto-property)
                    var syntax = property
                        .DeclaringSyntaxReferences.Select(x => x.GetSyntax())
                        .OfType<PropertyDeclarationSyntax>()
                        .FirstOrDefault();
                    if (property.IsRequired != required || syntax is not { Initializer: null })
                    {
                        continue;
                    }
                    yield return (property, syntax.Identifier.GetLocation());
                }
                else if (!field.IsImplicitlyDeclared && field.IsRequired == required)
                {
                    var syntax = field
                        .DeclaringSyntaxReferences.Select(x => x.GetSyntax())
                        .OfType<VariableDeclaratorSyntax>()
                        .FirstOrDefault();
                    if (syntax is not { Initializer: null })
                    {
                        continue;
                    }
                    yield return (field, syntax.Identifier.GetLocation());
                }
            }
        }

        // (FNV-1a: the same in every process)
        static uint Hash(string value)
        {
            var hash = 2166136261;
            foreach (var c in value)
            {
                hash = unchecked((hash ^ c) * 16777619u);
            }
            return hash;
        }

        // (a declaration in a file of this generator)
        internal static bool IsGenerated(SyntaxReference reference) =>
            reference.SyntaxTree.FilePath.EndsWith(".GType.g.cs", System.StringComparison.Ordinal);

        // (declared by this generator: the analyzer sees the compilation with
        // the generated code)
        internal static bool IsGeneratedHere(ISymbol symbol) =>
            symbol.DeclaringSyntaxReferences.Any(IsGenerated);

        // (a member of its own by the name ConstructProperties, not the
        // generated struct, for which the struct and the constructor with it
        // are not generated)
        internal static bool HasOwnStruct(INamedTypeSymbol type) =>
            type.GetMembers("ConstructProperties").Any(x => !IsGeneratedHere(x))
            || type.Name == "ConstructProperties";

        static void AddId(AttributeData attribute, ISet<string> ids)
        {
            var id = attribute.AttributeClass?.ToDisplayString() switch
            {
                ExperimentalAttribute => attribute.ConstructorArguments.FirstOrDefault().Value
                    as string,
                ObsoleteAttribute => attribute
                    .NamedArguments.FirstOrDefault(x => x.Key == "DiagnosticId")
                    .Value.Value as string,
                _ => null,
            };
            if (id is { Length: > 0 } && id.All(x => char.IsLetterOrDigit(x) || x == '_'))
            {
                ids.Add(id);
            }
        }

        // the code can use the property (and its accessor, and its type, and
        // the property of the interface that it implements explicitly): not
        // obsolete as an error, or with a diagnostic ID, or experimental
        static bool CanUse(GPropertyModel p, IMethodSymbol? accessor)
        {
            var symbols = new List<ISymbol?> { accessor };
            symbols.AddRange(UsedTypes(p.Symbol.Type));
            for (var x = p.Symbol; x is not null; x = x.OverriddenProperty)
            {
                symbols.Add(x);
                symbols.Add(
                    accessor?.MethodKind == MethodKind.PropertySet ? x.SetMethod : x.GetMethod
                );
            }
            foreach (var x in p.Symbol.ExplicitInterfaceImplementations)
            {
                symbols.Add(x);
                symbols.Add(
                    accessor?.MethodKind == MethodKind.PropertySet ? x.SetMethod : x.GetMethod
                );
                symbols.Add(x.ContainingType);
            }
            foreach (var symbol in symbols)
            {
                for (var s = symbol; s is not null; s = s.ContainingType)
                {
                    foreach (var attribute in AttributesOf(s))
                    {
                        switch (attribute.AttributeClass?.ToDisplayString())
                        {
                            case ExperimentalAttribute:
                                return false;
                            case ObsoleteAttribute:
                                if (
                                    attribute.ConstructorArguments.Length > 1
                                        && attribute.ConstructorArguments[1].Value is true
                                    || attribute.NamedArguments.Any(x => x.Key == "DiagnosticId")
                                )
                                {
                                    return false;
                                }
                                break;
                        }
                    }
                }
            }
            return true;
        }

        // the implementing part of each partial [GProperty] property that
        // the class declares without one: a field, initialized to its
        // [DefaultValue], and its accessors, whose set accessor emits notify
        // (Notify()) when the value changes (as the GObject property; and
        // GLib's sets, by TrySetGProperty(), call it)
        static void AppendPartialProperties(
            StringBuilder sb,
            INamedTypeSymbol type,
            List<GPropertyModel> properties
        )
        {
            foreach (var property in type.GetMembers().OfType<IPropertySymbol>())
            {
                if (
                    !property.IsPartialDefinition
                    || property.PartialImplementationPart is not null
                    || property.IsStatic
                    || property.IsIndexer
                    // (with [GProperty], or an override of one, which
                    // inherits it)
                    || GTypeModel.AttributeOf(property, GTypeModel.GPropertyAttribute) is null
                        && GPropertyModel.Of(property) is null
                    || property
                        .DeclaringSyntaxReferences.Select(x => x.GetSyntax())
                        .OfType<PropertyDeclarationSyntax>()
                        .FirstOrDefault()
                        is not { AccessorList: { } accessors } declaration
                )
                {
                    continue;
                }
                var model = properties.FirstOrDefault(x =>
                    SymbolEqualityComparer.Default.Equals(x.Symbol, property)
                );
                var propertyType = property.Type.ToDisplayString(typeFormat);
                var field = PartialField(property);
                // (of the [DefaultValue] of the property whose ParamSpec GLib
                // has, of an override, the parent's)
                var owner = ParamSpecOwner(property);
                var initializer = "";
                // (not of an implementation of an interface's property, whose
                // [DefaultValue] has no effect (GI1213))
                if (
                    model is not null
                    && !model.ImplementsInterfaceGProperty
                    && GTypeModel.AttributeOf(owner, "System.ComponentModel.DefaultValueAttribute")
                        is AttributeData defaultValue
                )
                {
                    var value = DefaultOf(model, propertyType, owner);
                    // (null! of [DefaultValue(null)], as GLib's; none of one
                    // that isn't of the type (GI1214, GI1215), so GI1006 of a
                    // reference left null)
                    initializer =
                        defaultValue.ConstructorArguments.Length == 1
                        && defaultValue.ConstructorArguments[0].IsNull
                            ? property.Type.IsReferenceType
                            && property.Type.NullableAnnotation == NullableAnnotation.NotAnnotated
                                ? ""
                                : " = " + value
                            : value
                            == (propertyType == "string" ? "null" : $"default({propertyType})")
                                ? ""
                                : " = " + value;
                }
                var notify = model is null ? "" : $" this.Notify({Literal(model.Name)});";
                // (to the [Range] of the ParamSpec, as GLib clamps a value
                // that it sets)
                var clamp = GPropertyModel.Of(owner)
                    is { Kind: ParamKind kind, Range.IsValid: true } ranged
                    ? $"global::System.Math.Clamp(value, {PropertyRange.Literal(ranged.Range!.Minimum, kind)}, {PropertyRange.Literal(ranged.Range!.Maximum, kind)})"
                    : null;
                // (not CS0649 of a get-only one, which only its default sets)
                sb.AppendLine(
                    $$"""
                    #pragma warning disable CS0649
                    [global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]
                    [global::System.Diagnostics.DebuggerBrowsable(global::System.Diagnostics.DebuggerBrowsableState.Never)]
                    private {{propertyType}} {{field}}{{initializer}};
                    #pragma warning restore CS0649
                    {{declaration.Modifiers}} {{propertyType}} @{{property.Name}}
                    {
                    """
                );
                foreach (var accessor in accessors.Accessors)
                {
                    var modifiers = accessor.Modifiers.Count == 0 ? "" : accessor.Modifiers + " ";
                    sb.AppendLine(
                        accessor.Kind() switch
                        {
                            SyntaxKind.GetAccessorDeclaration => $"{modifiers}get => this.{field};",
                            SyntaxKind.InitAccessorDeclaration =>
                                $"{modifiers}init => this.{field} = {clamp ?? "value"};",
                            _ =>
                                $"{modifiers}set {{ {(clamp is null ? "" : $"value = {clamp}; ")}var changed = !global::System.Collections.Generic.EqualityComparer<{propertyType}>.Default.Equals(this.{field}, value); this.{field} = value; if (changed) {{{notify} }} }}",
                        }
                    );
                }
                sb.AppendLine("}");
            }
        }

        // (the property whose ParamSpec GLib has: of an override, the one
        // that it overrides, that registers it)
        internal static IPropertySymbol ParamSpecOwner(IPropertySymbol property)
        {
            var owner = property;
            while (
                GPropertyModel.Of(owner) is { Original: { } original }
                && original.ContainingType.TypeKind != TypeKind.Interface
            )
            {
                owner = original;
            }
            return owner;
        }

        // (of a property whose ParamSpec isn't its own, the property whose
        // it is, and the one that it overrides or implements, of whose
        // nullability it is; null of its own)
        internal static (IPropertySymbol Owner, IPropertySymbol Base)? NotOwnParamSpec(
            IPropertySymbol property
        )
        {
            // (of an implementation of an interface's property, or an
            // override of one: the interface's, and what it overrides, if
            // it does, else the interface's)
            if (
                GPropertyModel.Of(property) is
                { ImplementsInterfaceGProperty: true, InterfaceProperty: { } implemented }
            )
            {
                return (implemented, property.OverriddenProperty ?? implemented);
            }
            var owner = ParamSpecOwner(property);
            return
                !SymbolEqualityComparer.Default.Equals(owner, property)
                && property.OverriddenProperty is IPropertySymbol overridden
                ? (owner, overridden)
                : null;
        }

        // (the fix of GI1006 of a property whose ParamSpec isn't its own, by
        // the properties that C# checks it against: what it overrides, and
        // of the class's own implementation of an interface's property, that
        // too. Of one that can't be null, implementing it, as nullable is
        // CS8764 or CS8766; of nullable ones, of a set or init accessor of
        // its own and theirs, making it nullable, as implementing it not
        // nullable is CS8765 or CS8767; else either)
        static string NotOwnFix(
            IPropertySymbol property,
            IPropertySymbol owner,
            IPropertySymbol @base
        )
        {
            var checkedAgainst = new List<IPropertySymbol> { @base };
            if (
                owner.ContainingType.TypeKind == TypeKind.Interface
                && !SymbolEqualityComparer.Default.Equals(owner, @base)
                && SymbolEqualityComparer.Default.Equals(
                    property.ContainingType.FindImplementationForInterfaceMember(owner),
                    property
                )
            )
            {
                checkedAgainst.Add(owner);
            }
            var implement =
                "implement it yourself, not as partial, of a field initialized to a value"
                + (
                    property.SetMethod is { IsInitOnly: false }
                        ? " (and a set accessor that calls Notify)"
                        : ""
                );
            return checkedAgainst.Any(x => x.NullableAnnotation == NullableAnnotation.NotAnnotated)
                    ? implement
                : property.SetMethod is not null && checkedAgainst.Any(x => x.SetMethod is not null)
                    ? "make it nullable"
                : "make it nullable, or " + implement;
        }

        // (the field of a generated partial property)
        internal static string PartialField(IPropertySymbol property) => "__gs_" + property.Name;

        // (a partial [GProperty] property whose implementing part the
        // generator writes, as AppendPartialProperties() does)
        internal static bool IsGeneratedPartial(IPropertySymbol property) =>
            property.IsPartialDefinition
            && (
                property.PartialImplementationPart is null
                || property.PartialImplementationPart.DeclaringSyntaxReferences.All(IsGenerated)
            );

        // (C# 13, which the project may not have)
        static bool HasOverloadResolutionPriority(INamedTypeSymbol type) =>
            type.DeclaringSyntaxReferences.FirstOrDefault()?.SyntaxTree.Options
                is not CSharpParseOptions { LanguageVersion: < LanguageVersion.CSharp13 };

        static bool HasPrimaryConstructor(INamedTypeSymbol type) =>
            type
                .DeclaringSyntaxReferences.Select(x => x.GetSyntax())
                .OfType<TypeDeclarationSyntax>()
                .Any(x => x.ParameterList is not null);

        // the class has a constructor (for a handle, or with PropertyValues)
        // that a generated one of its subclass can call: its own, or one that
        // is generated for it
        static bool HasConstructor(INamedTypeSymbol? type, INamedTypeSymbol from, bool handle)
        {
            if (type is null)
            {
                return false;
            }
            // (one that it declares, accessible or not, is not generated)
            var declared = type
                .InstanceConstructors.Where(x =>
                    handle ? IsHandleConstructor(x) : IsValuesConstructor(x)
                )
                .ToList();
            if (declared.Count > 0)
            {
                return declared.Any(x => IsAccessible(x, from));
            }
            if (!IsGeneratedFor(type))
            {
                return false;
            }
            // (public for a handle, protected with PropertyValues)
            return handle
                ? HasConstructor(type.BaseType, type, handle: true)
                : !type.IsSealed && HasConstructor(type.BaseType, type, handle: false);
        }

        // (by a subclass, which calls it as base())
        static bool IsAccessible(IMethodSymbol constructor, INamedTypeSymbol from) =>
            !constructor
                .GetAttributes()
                .Any(x =>
                    x.AttributeClass?.ToDisplayString() == ObsoleteAttribute
                    && x.ConstructorArguments.Length > 1
                    && x.ConstructorArguments[1].Value is true
                )
            && constructor.DeclaredAccessibility switch
            {
                Accessibility.Public
                or Accessibility.Protected
                or Accessibility.ProtectedOrInternal => true,
                Accessibility.Internal or Accessibility.ProtectedAndInternal =>
                    SymbolEqualityComparer.Default.Equals(
                        constructor.ContainingAssembly,
                        from.ContainingAssembly
                    ) || constructor.ContainingAssembly.GivesAccessTo(from.ContainingAssembly),
                _ => false,
            };

        // (the class, or a class that it is nested in)
        internal static bool IsGeneric(INamedTypeSymbol type)
        {
            for (var t = type; t is not null; t = t.ContainingType)
            {
                if (t.IsGenericType)
                {
                    return true;
                }
            }
            return false;
        }

        // the class and every class that it is nested in (declared in source)
        internal static bool IsPartial(INamedTypeSymbol type)
        {
            for (var t = type; t is not null; t = t.ContainingType)
            {
                // (the generated code is in another file)
                if (t.DeclaringSyntaxReferences.Length == 0 || t.IsFileLocal)
                {
                    return false;
                }
                var partial = t
                    .DeclaringSyntaxReferences.Select(x => x.GetSyntax())
                    .OfType<TypeDeclarationSyntax>()
                    .Any(x => x.Modifiers.Any(SyntaxKind.PartialKeyword));
                if (!partial)
                {
                    return false;
                }
            }
            return true;
        }

        internal static bool IsHandleConstructor(IMethodSymbol constructor) =>
            constructor.Parameters.Length == 2
            && constructor.Parameters[0].Type.SpecialType == SpecialType.System_IntPtr
            && constructor.Parameters[1].Type.ToDisplayString() == "GISharp.Runtime.Transfer";

        /// <summary>
        /// The class declares a constructor (not the generator) of the
        /// parameters of one that the generator writes, which it then
        /// doesn't (CS0111): GI1102 of it.
        /// </summary>
        internal static bool DeclaresConstructor(
            INamedTypeSymbol type,
            System.Func<IMethodSymbol, bool> parameters
        ) =>
            type.InstanceConstructors.Any(x =>
                !x.IsImplicitlyDeclared
                && x.DeclaringSyntaxReferences.Any(r => !IsGenerated(r))
                && IsByValue(x)
                && parameters(x)
            );

        // (by value, or in: C# overloads a constructor of ref or out
        // parameters with the generated one, which then calls it, CS1620,
        // without the generated one)
        internal static bool IsByValue(IMethodSymbol constructor) =>
            constructor.Parameters.All(x => x.RefKind is RefKind.None or RefKind.In);

        // (with the generated struct ConstructProperties: of the generator's
        // input, which doesn't have it, an error type, or another type of
        // that name, of a parent or the namespace, which the generated one
        // hides, by its name as written: ConstructProperties, C.Construct-
        // Properties of the class's name in it, or of the class's full name,
        // or the end of it, e.g. Outer.C or global::Ns.C; not of another
        // class of that name, e.g. GISharp.Lib.Gtk.Window.ConstructProperties
        // in a class Window)
        internal static bool IsStructConstructor(IMethodSymbol constructor) =>
            constructor.Parameters.Length == 1
            && constructor.Parameters[0].Type is { Name: "ConstructProperties" } p
            && (
                p.TypeKind == TypeKind.Error
                || SymbolEqualityComparer.Default.Equals(
                    p.ContainingType,
                    constructor.ContainingType
                )
                || constructor
                    .Parameters[0]
                    .DeclaringSyntaxReferences.Select(x => x.GetSyntax())
                    .OfType<ParameterSyntax>()
                    .Any(x =>
                        x.Type switch
                        {
                            IdentifierNameSyntax => true,
                            QualifiedNameSyntax q => NamesClass(q.Left, constructor.ContainingType),
                            _ => false,
                        }
                    )
            );

        // (the class itself: its name, in it; or its full name, or the end of
        // it, with any global::)
        static bool NamesClass(NameSyntax name, INamedTypeSymbol type)
        {
            if (name is IdentifierNameSyntax identifier)
            {
                return identifier.Identifier.ValueText == type.Name;
            }
            var written = name.ToString().Replace(" ", "");
            if (written.StartsWith("global::", System.StringComparison.Ordinal))
            {
                written = written.Substring("global::".Length);
            }
            var full = type.ToDisplayString();
            return full == written || full.EndsWith("." + written, System.StringComparison.Ordinal);
        }

        internal static bool IsValuesConstructor(IMethodSymbol constructor) =>
            constructor.Parameters.Length == 1 && IsPropertyValues(constructor.Parameters[0].Type);

        static bool IsPropertyValues(ITypeSymbol type) =>
            type.ToDisplayString().TrimEnd('?') == "GISharp.Lib.GObject.Object.PropertyValues";

        static string Keyword(INamedTypeSymbol type) =>
            type switch
            {
                { IsRecord: true, TypeKind: TypeKind.Struct } => "record struct",
                { IsRecord: true } => "record",
                { TypeKind: TypeKind.Struct } => "struct",
                { TypeKind: TypeKind.Interface } => "interface",
                _ => "class",
            };

        static string Cref(ISymbol symbol) =>
            Global
            + symbol
                .OriginalDefinition.ToDisplayString(SymbolDisplayFormat.CSharpErrorMessageFormat)
                .Replace('<', '{')
                .Replace('>', '}');

        static string Literal(string value) => SymbolDisplay.FormatLiteral(value, quote: true);
    }
}
