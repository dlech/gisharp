// SPDX-License-Identifier: MIT

using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace GISharp.CodeGen.Syntax
{
    static class GTypeRegistryExtensions
    {
        const string GTypeAttribute = "GISharp.Runtime.GTypeAttribute";

        /// <summary>
        /// Gets a GTypeRegistry.Register() statement for each type in the
        /// compilation unit that has a GTypeAttribute.
        /// </summary>
        public static IEnumerable<string> GetGTypeRegistrations(this CompilationUnitSyntax unit)
        {
            foreach (var ns in unit.Members.OfType<BaseNamespaceDeclarationSyntax>())
            {
                var types = ns.Members.OfType<BaseTypeDeclarationSyntax>().ToList();
                foreach (var type in types)
                {
                    var attribute = type
                        .AttributeLists.SelectMany(x => x.Attributes)
                        .FirstOrDefault(x => x.Name.ToString() == GTypeAttribute);
                    if (
                        attribute?.ArgumentList?.Arguments.FirstOrDefault()?.Expression
                        is not LiteralExpressionSyntax nameLiteral
                    )
                    {
                        continue;
                    }
                    if (type is TypeDeclarationSyntax { TypeParameterList: not null })
                    {
                        continue;
                    }

                    var name = nameLiteral.Token.ValueText;
                    var typeName = $"{ns.Name}.{type.Identifier.ValueText}";

                    // the _GType field is in the type, or for enums, in the
                    // Extensions (or for error domains, Domain) class next to it
                    var holderNames =
                        type is EnumDeclarationSyntax
                            ? new[]
                            {
                                $"{type.Identifier.ValueText}Extensions",
                                $"{type.Identifier.ValueText}Domain",
                            }
                            : new[] { type.Identifier.ValueText };
                    var holder = types
                        .OfType<TypeDeclarationSyntax>()
                        .Where(t => holderNames.Contains(t.Identifier.ValueText))
                        .FirstOrDefault(DeclaresGType);
                    var getGType = holder is null
                        ? "null"
                        : $"static () => {ns.Name}.{holder.Identifier.ValueText}._GType";

                    var factory =
                        HasProxyConstructor(type)
                            ? $"static (handle, ownership) => new {typeName}(handle, ownership)"
                        : HasNestedProxy(type)
                            ? $"static (handle, ownership) => new {typeName}.Proxy(handle, ownership)"
                        : "null";

                    yield return $"GISharp.Runtime.GTypeRegistry.Register(\"{name}\", typeof({typeName}), {getGType}, {factory});";

                    if (
                        type is TypeDeclarationSyntax declaration
                        && declaration
                            .Members.OfType<MethodDeclarationSyntax>()
                            .Any(m =>
                                m.Identifier.ValueText
                                == SignalExtensions.RegisterSignalCallbacks(
                                    type.Identifier.ValueText
                                )
                            )
                    )
                    {
                        yield return $"{typeName}.{SignalExtensions.RegisterSignalCallbacks(type.Identifier.ValueText)}();";
                    }
                }
            }
        }

        // the class of an interface or an abstract class for objects whose
        // class has no managed type
        static bool HasNestedProxy(BaseTypeDeclarationSyntax type) =>
            type is TypeDeclarationSyntax declaration
            && (
                declaration is InterfaceDeclarationSyntax
                || declaration.Modifiers.Any(SyntaxKind.AbstractKeyword)
            )
            && declaration
                .Members.OfType<ClassDeclarationSyntax>()
                .Any(c => c.Identifier.ValueText == "Proxy");

        static bool DeclaresGType(TypeDeclarationSyntax type) =>
            type
                .Members.OfType<FieldDeclarationSyntax>()
                .Any(f => f.Declaration.Variables.Any(v => v.Identifier.ValueText == "_GType"));

        // a public (IntPtr handle, Transfer ownership) constructor of a
        // non-abstract class
        static bool HasProxyConstructor(BaseTypeDeclarationSyntax type) =>
            type is ClassDeclarationSyntax @class
            && !@class.Modifiers.Any(SyntaxKind.AbstractKeyword)
            && !@class.Modifiers.Any(SyntaxKind.StaticKeyword)
            && @class
                .Members.OfType<ConstructorDeclarationSyntax>()
                .Any(c =>
                    c.Modifiers.Any(SyntaxKind.PublicKeyword)
                    && c.ParameterList.Parameters.Count == 2
                    && c.ParameterList.Parameters[0].Type?.ToString() == "System.IntPtr"
                    && c.ParameterList.Parameters[1].Type?.ToString() == "GISharp.Runtime.Transfer"
                );
    }
}
