// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace GISharp.ApiList;

/// <summary>
/// Lists the public API of the libraries, as C# signatures.
/// </summary>
public static class ApiList
{
    /// <summary>
    /// Writes the lists to the folder that is the argument.
    /// </summary>
    public static int Main(string[] args)
    {
        if (args.Length != 1 || !Directory.Exists(args[0]))
        {
            Console.Error.WriteLine("usage: dotnet run --project tools/ApiList doc/api");
            return 1;
        }
        foreach (var (name, text) in GetLists())
        {
            File.WriteAllText(Path.Combine(args[0], name), text);
        }
        return 0;
    }

    /// <summary>
    /// Gets the name and the content of the file of each library.
    /// </summary>
    public static IEnumerable<(string Name, string Text)> GetLists()
    {
        var platform = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Where(x => !Path.GetFileName(x).StartsWith("GISharp.", StringComparison.Ordinal));
        var libraries = Directory
            .GetFiles(AppContext.BaseDirectory, "GISharp.*.dll")
            .Where(x =>
                Path.GetFileName(x) == "GISharp.Runtime.dll"
                || Path.GetFileName(x).StartsWith("GISharp.Lib.", StringComparison.Ordinal)
            )
            .Order(StringComparer.Ordinal)
            .Select(x => MetadataReference.CreateFromFile(x))
            .ToArray();
        var compilation = CSharpCompilation.Create(
            "ApiList",
            references: platform.Select(x => MetadataReference.CreateFromFile(x)).Concat(libraries)
        );
        var assemblies = libraries
            .Select(x => (IAssemblySymbol)compilation.GetAssemblyOrModuleSymbol(x)!)
            .ToArray();
        var writer = new Writer(assemblies);
        return assemblies.Select(x => ($"{x.Name}.txt", writer.GetList(x)));
    }

    sealed class Writer(IAssemblySymbol[] assemblies)
    {
        // (of a use of a type)
        static readonly SymbolDisplayFormat typeFormat = new(
            typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypes,
            genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters,
            miscellaneousOptions: miscellaneousOptions
        );

        static readonly SymbolDisplayFormat declarationFormat = new(
            typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameOnly,
            genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters
                | SymbolDisplayGenericsOptions.IncludeTypeConstraints
                | SymbolDisplayGenericsOptions.IncludeVariance,
            miscellaneousOptions: miscellaneousOptions
        );

        static readonly SymbolDisplayFormat delegateFormat = new(
            typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypes,
            genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters
                | SymbolDisplayGenericsOptions.IncludeTypeConstraints
                | SymbolDisplayGenericsOptions.IncludeVariance,
            delegateStyle: SymbolDisplayDelegateStyle.NameAndSignature,
            parameterOptions: SymbolDisplayParameterOptions.IncludeType
                | SymbolDisplayParameterOptions.IncludeName
                | SymbolDisplayParameterOptions.IncludeParamsRefOut
                | SymbolDisplayParameterOptions.IncludeDefaultValue,
            miscellaneousOptions: miscellaneousOptions
        );

        static readonly SymbolDisplayFormat memberFormat = new(
            typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypes,
            genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters
                | SymbolDisplayGenericsOptions.IncludeTypeConstraints,
            memberOptions: SymbolDisplayMemberOptions.IncludeAccessibility
                | SymbolDisplayMemberOptions.IncludeModifiers
                | SymbolDisplayMemberOptions.IncludeType
                | SymbolDisplayMemberOptions.IncludeRef
                | SymbolDisplayMemberOptions.IncludeParameters
                | SymbolDisplayMemberOptions.IncludeConstantValue,
            delegateStyle: SymbolDisplayDelegateStyle.NameAndSignature,
            extensionMethodStyle: SymbolDisplayExtensionMethodStyle.StaticMethod,
            parameterOptions: SymbolDisplayParameterOptions.IncludeType
                | SymbolDisplayParameterOptions.IncludeName
                | SymbolDisplayParameterOptions.IncludeParamsRefOut
                | SymbolDisplayParameterOptions.IncludeExtensionThis
                | SymbolDisplayParameterOptions.IncludeDefaultValue,
            propertyStyle: SymbolDisplayPropertyStyle.ShowReadWriteDescriptor,
            kindOptions: SymbolDisplayKindOptions.None,
            miscellaneousOptions: miscellaneousOptions
        );

        const SymbolDisplayMiscellaneousOptions miscellaneousOptions =
            SymbolDisplayMiscellaneousOptions.UseSpecialTypes
            | SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier
            | SymbolDisplayMiscellaneousOptions.EscapeKeywordIdentifiers
            | SymbolDisplayMiscellaneousOptions.AllowDefaultLiteral;

        // the names that a type of the libraries has: a type of .NET with the
        // same name is written with its namespace
        readonly HashSet<string> names = assemblies
            .SelectMany(x => GetTypes(x.GlobalNamespace))
            .Select(x => x.Name)
            .ToHashSet();

        public string GetList(IAssemblySymbol assembly)
        {
            var text = new StringBuilder();
            text.Append($"// The public API of {assembly.Name}, as C# signatures (generated by\n");
            text.Append(
                "// tools/ApiList). A type of another GISharp.Lib namespace is written with\n"
            );
            text.Append(
                "// the last part of it, e.g. Gio.IFile. Not listed are overrides, inherited\n"
            );
            text.Append(
                "// members (see the base type and the interfaces, whose extension methods\n"
            );
            text.Append(
                "// are in the static class without the I), what is hidden from completion,\n"
            );
            text.Append("// and what only the bindings themselves use. A virtual member of an\n");
            text.Append(
                "// interface has an implementation; the setter of a property takes null\n"
            );
            text.Append("// if it has [AllowNull], and doesn't if it has [DisallowNull].\n");
            foreach (
                var types in GetTypes(assembly.GlobalNamespace)
                    .GroupBy(x => x.ContainingNamespace.ToDisplayString())
                    .OrderBy(x => x.Key, StringComparer.Ordinal)
            )
            {
                text.Append($"\nnamespace {types.Key}\n");
                foreach (
                    var type in types
                        .OrderBy(x => x.Name, StringComparer.Ordinal)
                        .ThenBy(x => x.Arity)
                )
                {
                    AddType(text, type, "");
                }
            }
            return text.ToString();
        }

        static IEnumerable<INamedTypeSymbol> GetTypes(INamespaceSymbol @namespace) =>
            @namespace
                .GetNamespaceMembers()
                .SelectMany(GetTypes)
                .Concat(@namespace.GetTypeMembers().Where(IsVisible));

        static bool IsVisible(ISymbol symbol) =>
            symbol.DeclaredAccessibility
                is Accessibility.Public
                    or Accessibility.Protected
                    or Accessibility.ProtectedOrInternal
            && !symbol
                .GetAttributes()
                .Any(x =>
                    x.AttributeClass?.Name == "EditorBrowsableAttribute"
                    && x.ConstructorArguments is [{ Value: 1 }] // (Never)
                );

        void AddType(StringBuilder text, INamedTypeSymbol type, string indent)
        {
            var ns = type.ContainingNamespace;
            if (type.TypeKind == TypeKind.Extension)
            {
                // (extension(Type name) { members })
                text.Append('\n').Append(indent).Append("extension(");
                text.Append(Show(type.ExtensionParameter!.Type, typeFormat, ns));
                text.Append(' ').Append(type.ExtensionParameter.Name).Append(")\n");
                AddMembers(text, type, indent);
                return;
            }
            if (IsInternal(type))
            {
                return;
            }
            text.Append('\n');
            AddObsolete(text, type, indent);
            if (
                type.TypeKind == TypeKind.Enum
                && type.GetAttributes().Any(x => x.AttributeClass?.Name == "FlagsAttribute")
            )
            {
                text.Append(indent).Append("[Flags]\n");
            }
            text.Append(indent).Append(GetAccessibility(type));
            if (type.TypeKind == TypeKind.Delegate)
            {
                text.Append("delegate ")
                    .Append(Show(type, delegateFormat, ns, isDeclaration: true))
                    .Append('\n');
                return;
            }
            var kind = type.TypeKind switch
            {
                TypeKind.Class => type.IsStatic ? "static class "
                : type.IsAbstract ? "abstract class "
                : type.IsSealed ? "sealed class "
                : "class ",
                TypeKind.Struct => (type.IsReadOnly ? "readonly " : "")
                    + (type.IsRefLikeType ? "ref " : "")
                    + "struct ",
                TypeKind.Interface => "interface ",
                TypeKind.Enum => "enum ",
                _ => throw new NotSupportedException($"{type}: {type.TypeKind}"),
            };
            // (with the constraints of the type parameters last)
            var name = Show(type, declarationFormat, ns, isDeclaration: true);
            var where = name.IndexOf(" where ", StringComparison.Ordinal);
            var constraints = where < 0 ? "" : name[where..];
            text.Append(kind).Append(where < 0 ? name : name[..where]);
            IEnumerable<ITypeSymbol> bases = GetInterfaces(type);
            if (type.EnumUnderlyingType is { SpecialType: not SpecialType.System_Int32 } underlying)
            {
                bases = [underlying];
            }
            else if (type.TypeKind == TypeKind.Enum)
            {
                bases = [];
            }
            else if (type.BaseType is { SpecialType: SpecialType.None } baseType)
            {
                bases = bases.Prepend(baseType);
            }
            if (bases.Any())
            {
                text.Append(" : ").AppendJoin(", ", bases.Select(x => Show(x, typeFormat, ns)));
            }
            text.Append(constraints).Append('\n');

            AddMembers(text, type, indent);
        }

        void AddMembers(StringBuilder text, INamedTypeSymbol type, string indent)
        {
            var ns = type.ContainingNamespace;
            var members = type.GetMembers().Where(IsListed);
            if (type.TypeKind == TypeKind.Enum)
            {
                foreach (var field in members.OfType<IFieldSymbol>())
                {
                    AddObsolete(text, field, indent + "    ");
                    text.Append($"{indent}    {field.Name} = {field.ConstantValue}\n");
                }
                return;
            }
            foreach (
                var member in members
                    .Where(x =>
                        x is IFieldSymbol or IPropertySymbol or IEventSymbol
                        || x
                            is IMethodSymbol
                            {
                                MethodKind: MethodKind.Ordinary
                                    or MethodKind.Constructor
                                    or MethodKind.UserDefinedOperator
                                    or MethodKind.Conversion
                            }
                    )
                    .OrderBy(GetOrder)
                    .ThenBy(x => x.Name, StringComparer.Ordinal)
                    .ThenBy(x => x.ToDisplayString(), StringComparer.Ordinal)
            )
            {
                AddObsolete(text, member, indent + "    ");
                text.Append(indent).Append("    ").Append(ShowMember(member, ns)).Append('\n');
            }
            foreach (
                var nested in type.GetTypeMembers()
                    .Where(IsListed)
                    .OrderBy(x => x.Name, StringComparer.Ordinal)
            )
            {
                AddType(text, nested, indent + "    ");
            }
        }

        // (the format leaves out the keyword of an event, the modifiers of a member
        // of an interface and what a setter takes)
        string ShowMember(ISymbol member, INamespaceSymbol current)
        {
            var text = Show(member, memberFormat, current);
            if (member is IEventSymbol { Type: var type })
            {
                var name = Show(type, typeFormat, current);
                var i = text.IndexOf(name, StringComparison.Ordinal);
                text = text.Insert(i, "event ");
            }
            if (member.ContainingType.TypeKind == TypeKind.Interface)
            {
                text =
                    (member.IsStatic ? "static " : "")
                    + (
                        member.IsStatic && member.IsAbstract ? "abstract "
                        : member.IsVirtual ? "virtual "
                        : ""
                    )
                    + text;
            }
            // (the metadata has them at the parameter of the setter)
            var attributes = (member as IPropertySymbol)
                ?.SetMethod?.Parameters[^1]
                .GetAttributes()
                .Select(x => x.AttributeClass?.Name)
                .Where(x => x is "AllowNullAttribute" or "DisallowNullAttribute")
                .Select(x => $"[{x![..^"Attribute".Length]}] ");
            return string.Concat(attributes ?? []) + text;
        }

        // (the metadata has all: without those of the base type and of the others)
        static IEnumerable<INamedTypeSymbol> GetInterfaces(INamedTypeSymbol type)
        {
            var interfaces = type
                .Interfaces.Where(x => IsVisible(x) && x.Name != "IOpaque")
                .ToArray();
            return interfaces.Where(x =>
                type.BaseType?.AllInterfaces.Contains(x, SymbolEqualityComparer.Default) != true
                && !interfaces.Any(y => y.AllInterfaces.Contains(x, SymbolEqualityComparer.Default))
            );
        }

        // the class or interface struct of a GObject type without members to
        // use, and the marshallers of a callback
        static bool IsInternal(INamedTypeSymbol type)
        {
            if (type.IsStatic)
            {
                return !type.GetMembers().Any(IsListed)
                    || (
                        type.Name.EndsWith("Marshal", StringComparison.Ordinal)
                        && type.ContainingNamespace.GetTypeMembers(type.Name[..^"Marshal".Length])
                            is [{ TypeKind: TypeKind.Delegate }]
                    );
            }
            for (var x = type.BaseType; x is not null; x = x.BaseType)
            {
                if (x.Name is "TypeClass" or "TypeInterface")
                {
                    return !type.GetMembers().Any(IsListed);
                }
            }
            return false;
        }

        static bool IsListed(ISymbol member) =>
            IsVisible(member)
            && !member.IsImplicitlyDeclared
            && !member.IsOverride
            && member.Name != "UnmanagedStruct"
            // (what the compiler adds to a record)
            && member.Name is not ("<Clone>$" or "PrintMembers" or "EqualityContract")
            && !(
                member.ContainingType.IsSealed
                && !member.ContainingType.IsStatic
                && member.DeclaredAccessibility != Accessibility.Public
            )
            // (what an extension property is compiled to)
            && !(
                member.ContainingType.IsStatic
                && (
                    member.Name.StartsWith("get_", StringComparison.Ordinal)
                    || member.Name.StartsWith("set_", StringComparison.Ordinal)
                )
            );

        static int GetOrder(ISymbol member) =>
            member switch
            {
                IFieldSymbol => 0,
                IMethodSymbol { MethodKind: MethodKind.Constructor } => 1,
                IPropertySymbol => 2,
                IEventSymbol => 3,
                IMethodSymbol { MethodKind: MethodKind.Ordinary } => 4,
                _ => 5,
            };

        static string GetAccessibility(ISymbol symbol) =>
            symbol.DeclaredAccessibility == Accessibility.Public ? "public " : "protected ";

        static void AddObsolete(StringBuilder text, ISymbol symbol, string indent)
        {
            var attribute = symbol
                .GetAttributes()
                .FirstOrDefault(x => x.AttributeClass?.Name == "ObsoleteAttribute");
            if (attribute is not null)
            {
                // (the message often names what to use instead)
                var message = attribute.ConstructorArguments is [{ Value: string value }, ..]
                    ? $"({SymbolDisplay.FormatLiteral(string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)), quote: true)})"
                    : "";
                text.Append(indent).Append("[Obsolete").Append(message).Append("]\n");
            }
        }

        // the signature, with a namespace where a name alone could be another
        // type: a part of it for one of the libraries
        string Show(
            ISymbol symbol,
            SymbolDisplayFormat format,
            INamespaceSymbol current,
            bool isDeclaration = false
        )
        {
            var text = new StringBuilder();
            foreach (var part in symbol.ToDisplayParts(format))
            {
                if (
                    part is
                    {
                        Kind: SymbolDisplayPartKind.EnumMemberName,
                        Symbol.ContainingType: { } enumType
                    }
                )
                {
                    // (of a default value)
                    text.Append(Show(enumType, typeFormat, current)).Append('.');
                }
                if (
                    part.Symbol is INamedTypeSymbol { ContainingType: null } type
                    && part.Kind != SymbolDisplayPartKind.Keyword
                    && !(isDeclaration && SymbolEqualityComparer.Default.Equals(type, symbol))
                    && !SymbolEqualityComparer.Default.Equals(type.ContainingNamespace, current)
                )
                {
                    var ns = type.ContainingNamespace.ToDisplayString();
                    if (ns.StartsWith("GISharp.Lib.", StringComparison.Ordinal))
                    {
                        text.Append(ns["GISharp.Lib.".Length..]).Append('.');
                    }
                    else if (ns == "GISharp.Runtime")
                    {
                        // (of another library: only if this one has the name too)
                        text.Append(current.GetTypeMembers(type.Name).IsEmpty ? "" : "Runtime.");
                    }
                    else if (
                        !ns.StartsWith("GISharp.", StringComparison.Ordinal)
                        && names.Contains(type.Name)
                    )
                    {
                        text.Append(ns).Append('.');
                    }
                }
                text.Append(part.ToString());
            }
            return text.ToString();
        }
    }
}
