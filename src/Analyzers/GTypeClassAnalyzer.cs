// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;

namespace GISharp.Analyzers
{
    /// <summary>
    /// Reports the warnings of <see cref="GTypeClassGenerator"/> for a class
    /// defined in C# with <c>[GType]</c>: as an analyzer, at a location in
    /// the source, so that they can be suppressed there (e.g. with
    /// <c>#pragma warning disable</c>).
    /// </summary>
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class GTypeClassAnalyzer : DiagnosticAnalyzer
    {
        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        [
            GTypeClassGenerator.NotPartial,
            GTypeClassGenerator.HandleConstructorBody,
            GTypeClassGenerator.NoParentConstructor,
            GTypeClassGenerator.PrimaryConstructor,
            GTypeClassGenerator.Generic,
            GTypeClassGenerator.NotInitialized,
            GTypeClassGenerator.LanguageVersionTooLow,
        ];

        public override void Initialize(AnalysisContext context)
        {
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.EnableConcurrentExecution();
            context.RegisterCompilationStartAction(static start =>
            {
                // (one for the compilation, which its classes share)
                var code = new GTypeClassGenerator.GeneratedCode(start.Compilation);
                start.RegisterSymbolAction(
                    ctx =>
                    {
                        if (ctx.Symbol is not INamedTypeSymbol { TypeKind: TypeKind.Class } type)
                        {
                            return;
                        }
                        var diagnostics = new List<Diagnostic>();
                        GTypeClassGenerator.Analyze(type, diagnostics, code);
                        foreach (var diagnostic in diagnostics)
                        {
                            ctx.ReportDiagnostic(diagnostic);
                        }
                    },
                    SymbolKind.NamedType
                );
            });
        }
    }
}
