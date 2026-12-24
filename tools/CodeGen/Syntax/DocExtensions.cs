// SPDX-License-Identifier: MIT
// Copyright (c) 2018-2021 David Lechner <david@lechnology.com>

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using GISharp.CodeGen.Gir;
using Microsoft.CodeAnalysis;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace GISharp.CodeGen.Syntax
{
    public static class DocExtensions
    {
        static readonly System.Xml.Linq.XNamespace gs = Globals.GISharpNamespace;
        static readonly System.Xml.Linq.XNamespace gi = Globals.CoreNamespace;
        static readonly System.Xml.Linq.XNamespace c = Globals.CNamespace;
        static readonly System.Xml.Linq.XNamespace glib = Globals.GLibNamespace;

        /// <summary>
        /// Gets the documentation comment trivia list for this item.
        /// </summary>
        /// <param name="doc">The GIR doc node</param>
        /// <param name="extraFixups">When <c>true</c>, will fix up some gtk-doc
        /// elements, like %NULL -> <c>null</c></param>
        /// <param name="codeNamespace">The namespace of the generated code that
        /// has the docs, which crefs are relative to, or <c>null</c> for the one
        /// of <paramref name="doc"/>. It is another one for e.g. an inherited
        /// property in the ConstructProperties of a class.</param>
        /// <returns>The documentation comment trivia list.</returns>
        public static SyntaxTriviaList GetDocCommentTrivia(
            this Doc doc,
            bool extraFixups = true,
            Namespace codeNamespace = null
        )
        {
            if (doc is null)
            {
                return default;
            }

            var ns = (Namespace)doc.Ancestors.Single(x => x is Namespace);
            codeNamespace ??= ns;

            var builder = new StringBuilder();
            string line;

            var defaultValueText = GetDefaultValueText(doc);
            var docText = defaultValueText == "" ? doc.Text : doc.Text.TrimEnd() + defaultValueText;
            using (var reader = new StringReader(docText))
            {
                if (doc.ParentNode is ReturnValue)
                {
                    builder.AppendLine("/// <returns>");
                    while ((line = reader.ReadLine()) is not null)
                    {
                        builder.AppendFormat("/// {0}", new XText(line));
                        builder.AppendLine();
                    }
                    builder.AppendLine("/// </returns>");
                }
                else if (doc.ParentNode is GIArg arg)
                {
                    builder.AppendFormat(
                        "/// <param name=\"{0}\">",
                        arg.ManagedName.Replace("@", "")
                    );
                    builder.AppendLine();
                    while ((line = reader.ReadLine()) is not null)
                    {
                        builder.AppendFormat("/// {0}", new XText(line));
                        builder.AppendLine();
                    }
                    builder.AppendLine("/// </param>");
                }
                else
                {
                    builder.AppendLine("/// <summary>");
                    while ((line = reader.ReadLine()) is not null)
                    {
                        // summary is only the first paragraph
                        if (string.IsNullOrWhiteSpace(line))
                        {
                            break;
                        }
                        builder.AppendFormat("/// {0}", new XText(line));
                        builder.AppendLine();
                    }
                    builder.AppendLine("/// </summary>");
                    if (line is not null)
                    {
                        // if there are more lines, they go in the remarks
                        builder.AppendLine("/// <remarks>");
                        builder.AppendLine("/// <para>");
                        while ((line = reader.ReadLine()) is not null)
                        {
                            if (string.IsNullOrEmpty(line))
                            {
                                builder.AppendLine("/// </para>");
                                builder.AppendLine("/// <para>");
                            }
                            else
                            {
                                builder.AppendFormat("/// {0}", new XText(line));
                                builder.AppendLine();
                            }
                        }
                        builder.AppendLine("/// </para>");
                        builder.AppendLine("/// </remarks>");
                    }
                }
            }

            if (extraFixups)
            {
                // first, since the parameter references below would take
                // the "@" in these links for a parameter
                ConvertGiDocgenLinks(builder, ns, codeNamespace);

                var qualifier = GetQualifier(ns, codeNamespace);
                var text = builder.ToString();

                builder.Replace("%NULL", "<c>null</c>");
                builder.Replace("%TRUE", "<c>true</c>");
                builder.Replace("%FALSE", "<c>false</c>");

                foreach (var prefix in ns.CIdentifierPrefixes)
                {
                    var constants = Regex.Matches(text, @$"%{prefix.ToUpperInvariant()}_\w+");
                    foreach (Match c in constants.OrderByDescending(x => x.Value.Length))
                    {
                        var member = TryResolve(() =>
                            (GIBase)ns.FindNodeByCIdentifier(c.Value[1..])
                        );
                        if (member is null || member.IsNotGenerated())
                        {
                            continue;
                        }
                        var parent = (GIBase)member.ParentNode;
                        builder.Replace(
                            c.Value,
                            $"<see cref=\"{qualifier}{parent.ManagedName}.{member.ManagedName}\"/>"
                        );
                    }

                    var typeRefs = Regex.Matches(text, "#" + prefix + @"\w+");
                    foreach (Match t in typeRefs.OrderByDescending(x => x.Value.Length))
                    {
                        var type = ns.AllTypes.SingleOrDefault(x =>
                            ((x as GIRegisteredType)?.CType ?? (x as Callback)?.CType)
                            == t.Value[1..]
                        );
                        if (type is null || type.IsNotGenerated())
                        {
                            continue;
                        }
                        builder.Replace(t.Value, $"<see cref=\"{qualifier}{type.ManagedName}\"/>");
                    }
                }

                // anything that starts with an "@" is probably a paramref
                var paramRefs = Regex.Matches(text, @"(?<!\[[a-z]+)@\w+");
                foreach (Match p in paramRefs.OrderByDescending(x => x.Value.Length))
                {
                    var callable = doc.Ancestors.OfType<GICallable>().SingleOrDefault();
                    var isPropertyDoc = false;
                    if (callable is null)
                    {
                        var property = doc.Ancestors.OfType<ManagedProperty>().SingleOrDefault();
                        if (property is not null)
                        {
                            callable = property.Getter;
                            isPropertyDoc = true;
                        }
                    }
                    if (callable is not null)
                    {
                        // if this is an instance parameter, replace it with "this
                        // instance" (also the receiver of an extension property, but
                        // not of an extension method, where it is a parameter)
                        var instanceParam = callable.Parameters.InstanceParameter;
                        if (
                            instanceParam?.GirName == p.Value[1..]
                            && (isPropertyDoc || !(callable is Method m && m.IsExtensionMethod))
                        )
                        {
                            // "the @file" is "this instance" (not "the this instance")
                            var replaced = Regex.Replace(
                                builder.ToString(),
                                $@"\b([Tt]he|[Aa]n?)\s+{Regex.Escape(p.Value)}\b",
                                x => char.IsUpper(x.Value[0]) ? "This instance" : "this instance"
                            );
                            builder.Clear().Append(replaced);
                            builder.Replace(p.Value, "this instance");
                            continue;
                        }

                        // if this is an error parameter, cref GError exception instead
                        var errorParam = callable.Parameters.ErrorParameter;
                        if (errorParam?.GirName == p.Value[1..])
                        {
                            builder.Replace(
                                p.Value,
                                "<see cref=\"GISharp.Lib.GLib.Error.Exception\"/>"
                            );
                            continue;
                        }

                        // if this is an array length parameter (the name of
                        // the array without @, which would be replaced as a
                        // parameter, e.g. @string)
                        if (
                            callable
                                .Parameters.Where(x =>
                                    x.Type is Array { LengthIndex: >= 0 } array
                                        && callable
                                            .Parameters.RegularParameters.ElementAt(
                                                array.LengthIndex
                                            )
                                            .GirName == p.Value[1..]
                                    // (or of a string, see gs:utf8-length)
                                    || x.IsUtf8StringWithLength && x.Utf8LengthName == p.Value[1..]
                                )
                                .FirstOrDefault()
                            is GIArg arrayArg
                        )
                        {
                            builder.Replace(
                                p.Value,
                                $"the length of <paramref name=\"{arrayArg.ManagedName.Replace("@", "")}\"/>"
                            );
                            continue;
                        }

                        // this is a regular parameter
                        if (
                            callable.Parameters.SingleOrDefault(x => x.GirName == p.Value[1..])
                            is GIArg arg
                        )
                        {
                            // (not one that the managed member has not, e.g. the
                            // user data of a callback, but the receiver of an
                            // extension method, which is one)
                            builder.Replace(
                                p.Value,
                                callable.ManagedParameters.Any(x => x.GirName == arg.GirName)
                                    ? $"<paramref name=\"{arg.ManagedName.Replace("@", "")}\"/>"
                                    : $"<c>{arg.ManagedName.Replace("@", "")}</c>"
                            );
                            continue;
                        }
                    }

                    if (doc.ParentNode is GIRegisteredType declaringType)
                    {
                        if (
                            declaringType.Fields.SingleOrDefault(x => x.GirName == p.Value[1..])
                                is Field field
                            && !field.IsNotGenerated()
                        )
                        {
                            // plain structs and unions have the fields as private
                            // members (camelCase), the others have them in
                            // UnmanagedStruct, e.g. GtkTreeIter
                            var fieldCref = declaringType
                                is Union
                                    or Record { IsDisguised: false, IsGTypeStructFor: null }
                                ? field.ManagedName.ToCamelCase()
                                : $"UnmanagedStruct.{field.ManagedName}";
                            builder.Replace(p.Value, $"<see cref=\"{fieldCref}\"/>");
                            continue;
                        }

                        // virtual methods are declared in the GType struct for a type
                        if (
                            declaringType.GTypeStruct is not null
                            && declaringType.ParentNode is Namespace @namespace
                        )
                        {
                            var gtype =
                                @namespace.Records.Single(x =>
                                    x is GIRegisteredType t
                                    && t.GirName == declaringType.GTypeStruct
                                ) as GIRegisteredType;
                            if (
                                gtype.Fields.SingleOrDefault(x => x.GirName == p.Value[1..])
                                    is Field gtypeField
                                && !gtypeField.IsNotGenerated()
                                // (the cref is to the virtual method)
                                && !declaringType
                                    .Element.Elements(gi + "virtual-method")
                                    .Any(x =>
                                        x.Attribute("name")?.Value == p.Value[1..]
                                        && x.IsNotGenerated()
                                    )
                            )
                            {
                                builder.Replace(
                                    p.Value,
                                    $"<see cref=\"Do{gtypeField.ManagedName}\"/>"
                                );
                                continue;
                            }
                        }

                        builder.Replace(p.Value, $"<c>{p.Value[1..].ToCamelCase()}</c>");
                        continue;
                    }

                    // not sure what this is. probably a reference to a parameter
                    // elsewhere. just use code formatting for now
                    builder.Replace(p.Value, $"<c>{p.Value[1..].ToCamelCase()}</c>");
                }

                // find all references to functions/methods in this namespace
                // These references look like "prefix_name()"
                foreach (var prefix in ns.CSymbolPrefixes)
                {
                    var functions = Regex.Matches(text, prefix + @"_\w+(?=\(\))");

                    foreach (var f in functions.Cast<Match>())
                    {
                        var callable = TryResolve(() =>
                            (GICallable)ns.FindNodeByCIdentifier(f.Value)
                        );
                        if (callable is null)
                        {
                            continue;
                        }
                        if (callable.ParentNode is not GIBase parent)
                        {
                            continue;
                        }
                        var cref = TryResolve(() => GetCallableCref(callable, codeNamespace));
                        if (cref is null)
                        {
                            continue;
                        }
                        builder.Replace($"{f.Value}()", $"<see cref=\"{cref}\"/>");
                    }
                }
            }

            ReplaceDefaultValue(builder, doc, codeNamespace);

            var trivia = ParseLeadingTrivia(builder.ToString());
            return trivia;
        }

        // what crefs to types of a namespace start with, in the code of another
        static string GetQualifier(Namespace ns, Namespace codeNamespace) =>
            ns.Name == codeNamespace.Name ? "" : $"{ns.Name}.";

        /// <summary>
        /// Resolves something that docs refer to, or gets <c>null</c> if it
        /// can't be resolved (e.g. a callable with a type that can't be),
        /// since the member of the docs must not fail to generate for that
        /// (it would then be marked as failed for good, see
        /// GIBaseExtensions.LogException).
        /// </summary>
        static T TryResolve<T>(System.Func<T> resolve)
            where T : class
        {
            try
            {
                return resolve();
            }
            // (any exception, e.g. also NotSupportedException for a type
            // that is not supported)
#pragma warning disable CA1031 // Do not catch general exception types
            catch (System.Exception)
#pragma warning restore CA1031
            {
                return null;
            }
        }

        /// <summary>
        /// Gets the cref of the managed member of a callable (qualified with
        /// its namespace if it is not <paramref name="codeNamespace"/>), or
        /// <c>null</c> if it has none.
        /// </summary>
        static string GetCallableCref(GICallable callable, Namespace codeNamespace)
        {
            if (callable.ParentNode is not GIBase parent || callable.IsNotGenerated())
            {
                return null;
            }
            var qualifier = GetQualifier(callable.Namespace, codeNamespace);
            // pinvoke-only callables have no managed member, and private
            // members of other assemblies can't be referred to
            var isAccessor =
                callable.Element.Attribute(gs + "property-getter-for") is not null
                || callable.Element.Attribute(gs + "property-setter-for") is not null;
            if (
                callable.Element.Attribute(gs + "pinvoke-only")?.Value == "1"
                || (
                    qualifier != ""
                    && callable.Element.Attribute(gs + "access-modifiers")?.Value == "private"
                    && !isAccessor
                )
            )
            {
                return null;
            }
            var method = callable.ManagedName;
            if (callable is Constructor)
            {
                // constructors are special
                method = parent.GetDeclarationName();
            }
            // getters and setters of properties are private:
            // refer to the property
            var propertyName = callable.Element.Attribute(gs + "property-getter-for")?.Value
                ?? callable.Element.Attribute(gs + "property-setter-for")?.Value;
            if (propertyName is not null)
            {
                if (
                    parent
                        .Element.Elements(gs + "managed-property")
                        .Any(x =>
                            x.Attribute(gs + "managed-name")?.Value == propertyName
                            && x.IsNotGenerated()
                        )
                )
                {
                    return null;
                }
                // (extension properties are members of their
                // extension block)
                var receiver = callable is Method { IsExtensionMethod: true } extensionMethod
                    ? $"extension({extensionMethod.Parameters.InstanceParameter.GetSpecializedManagedType()})."
                    : "";
                return $"{qualifier}{parent.GetDeclarationName(staticClass: true)}.{receiver}{propertyName}";
            }
            static string getManagedType(GIArg arg)
            {
                var type = arg.GetSpecializedManagedType();

                var result = type.ToString();
                // (a struct that can be NULL is a nullable value)
                if (arg.IsNullableValueTypePointer())
                {
                    result = $"System.Nullable{{{result}}}";
                }

                // see rules at https://docs.microsoft.com/en-us/dotnet/csharp/language-reference/language-specification/documentation-comments#id-string-format
                // Roslyn compiler doesn't seem to follow these rules
                if (arg.Direction == "out" && !arg.IsCallerAllocatesBuffer())
                {
                    result = "out " + result;
                }
                if (arg.Direction == "inout")
                {
                    result = "ref " + result;
                }
                if (arg.Direction == "in" && arg.IsByRefValueType())
                {
                    if (arg.IsConstPointer())
                    {
                        result = "in " + result;
                    }
                    else
                    {
                        result = "ref " + result;
                    }
                }
                // fix generics
                result = result.Replace("<", "{").Replace(">", "}");
                return result;
            }
            // include parameter types so we don't get conflicts with overloads
            var parameters = callable.ManagedParameters.RegularParameters.Cast<GIArg>();
            // extension methods need instance parameter
            if (callable is Method m && m.IsExtensionMethod)
            {
                parameters = parameters.Prepend(callable.ManagedParameters.ThisParameter);
            }
            method += $"({string.Join(",", parameters.Select(x => getManagedType(x)))})";
            // static functions of interfaces are members of the
            // interface, its methods of its static class
            var owner = parent.GetDeclarationName(
                staticClass: !(parent is Interface && callable is Function)
            );
            return $"{qualifier}{owner}.{method}";
        }

        // e.g. [method@Gio.File.get_path], [property@Gio.Application:application-id]
        static readonly Regex giDocgenLink = new(@"\[(?<kind>[a-z]+)@(?<target>[\w.:#-]+)\]?");

        /// <summary>
        /// Converts the links of gi-docgen in GIR docs to crefs, or to code
        /// text where the linked item has no managed member.
        /// </summary>
        internal static void ConvertGiDocgenLinks(
            StringBuilder builder,
            Namespace ns,
            Namespace codeNamespace = null
        )
        {
            var text = builder.ToString();
            var converted = giDocgenLink.Replace(text, m =>
            {
                var target = m.Groups["target"].Value.Split('#')[0];
                var cref = ResolveGiDocgenLink(
                    m.Groups["kind"].Value,
                    target,
                    ns,
                    codeNamespace ?? ns
                );
                return cref is null ? $"<c>{target}</c>" : $"<see cref=\"{cref}\"/>";
            });
            builder.Clear().Append(converted);
        }

        /// <summary>
        /// Gets the cref of the item of a gi-docgen link in docs of the
        /// namespace <paramref name="current"/>, or <c>null</c>.
        /// </summary>
        static string ResolveGiDocgenLink(
            string kind,
            string target,
            Namespace current,
            Namespace codeNamespace
        )
        {
            // links without namespace are to the current one
            if (kind != "id")
            {
                var first = target.Split('.', ':')[0];
                if (GetNamespace(first, current) is null)
                {
                    target = $"{current.Name}.{target}";
                }
            }
            try
            {
                switch (kind)
                {
                    case "enum":
                    case "flags":
                    case "error":
                    {
                        // Namespace.Type or Namespace.Type.MEMBER
                        var parts = target.Split('.');
                        var type = ResolveGiDocgenType(target, current);
                        if (parts.Length < 3)
                        {
                            return GetTypeCref(type, codeNamespace);
                        }
                        // by name, else by C identifier, since fixups may
                        // rename members (e.g. LogLevelFlags.FLAG_FATAL is
                        // "fatal")
                        var members = type?.Element.Elements(gi + "member").ToList() ?? [];
                        var member = members.FirstOrDefault(x =>
                            string.Equals(
                                x.Attribute("name")?.Value,
                                parts[2],
                                System.StringComparison.OrdinalIgnoreCase
                            )
                        )
                            ?? members.FirstOrDefault(x =>
                                x.Attribute(c + "identifier")?.Value is string identifier
                                && identifier.EndsWith(
                                    $"_{parts[2]}",
                                    System.StringComparison.OrdinalIgnoreCase
                                )
                            );
                        var memberName = member?.Attribute(gs + "managed-name")?.Value;
                        return memberName is null || member.IsNotGenerated()
                            ? null
                            : $"{GetTypeCref(type, codeNamespace)}.{memberName}";
                    }
                    case "signal":
                    {
                        // Namespace.Type::name, the event
                        var parts = target.Split("::");
                        var type = ResolveGiDocgenType(parts[0], current);
                        var signal = type
                            ?.Element.Elements(glib + "signal")
                            .FirstOrDefault(x => x.Attribute("name")?.Value == parts[^1]);
                        var eventName = signal?.Attribute(gs + "managed-name")?.Value;
                        return parts.Length != 2 || eventName is null || signal.IsNotGenerated()
                            ? null
                            : $"{GetTypeCref(type, codeNamespace)}.{eventName}";
                    }
                    case "class":
                    case "iface":
                    case "struct":
                    case "callback":
                    case "type":
                    case "alias":
                    case "boxed":
                        return GetTypeCref(ResolveGiDocgenType(target, current), codeNamespace);
                    case "method":
                    case "ctor":
                    case "func":
                    {
                        // Namespace.Type.name or Namespace.name
                        var parts = target.Split('.');
                        var ns = GetNamespace(parts[0], current);
                        if (ns is null || parts.Length < 2 || parts.Length > 3)
                        {
                            return null;
                        }
                        var name = parts[^1];
                        if (parts.Length == 3)
                        {
                            var type = ResolveGiDocgenType($"{parts[0]}.{parts[1]}", current);
                            var typePrefix = type?.Element.Attribute(c + "symbol-prefix")?.Value;
                            if (typePrefix is null)
                            {
                                return null;
                            }
                            name = $"{typePrefix}_{name}";
                        }
                        // (a namespace may have several symbol prefixes, e.g.
                        // "g" and "gio")
                        return ns
                            .CSymbolPrefixes.Select(x =>
                                GetCallableCrefByCIdentifier(ns, $"{x}_{name}", codeNamespace)
                            )
                            .FirstOrDefault(x => x is not null);
                    }
                    case "id":
                        return GetCallableCrefByCIdentifier(current, target, codeNamespace);
                    case "property":
                    {
                        // Namespace.Type:name
                        var parts = target.Split(':');
                        var type = ResolveGiDocgenType(parts[0], current);
                        if (type is null || parts.Length != 2)
                        {
                            return null;
                        }
                        // the property of its getter (whatever its name)
                        // if merged with it, else its own
                        var property = type.Element.Elements(gs + "managed-property")
                            .SingleOrDefault(x =>
                                x.Attribute(gs + "gobject-property")?.Value == parts[1]
                            )
                            ?? type.Element.Elements(gi + "property")
                                .SingleOrDefault(x => x.Attribute("name")?.Value == parts[1]);
                        var managedName = property?.Attribute(gs + "managed-name")?.Value;
                        if (managedName is null || property.IsNotGenerated())
                        {
                            return null;
                        }
                        if (type is Interface && property.Name == gs + "managed-property")
                        {
                            // an extension property of the static class of the
                            // interface (e.g. IEditable.Alignment of
                            // gtk_editable_get_alignment())
                            var qualifier = GetQualifier(type.Namespace, codeNamespace);
                            var staticClass = type.GetDeclarationName(staticClass: true);
                            return $"{qualifier}{staticClass}.extension({GetTypeCref(type, codeNamespace)}).{managedName}";
                        }
                        return $"{GetTypeCref(type, codeNamespace)}.{managedName}";
                    }
                    case "const":
                    {
                        // Namespace.NAME
                        var parts = target.Split('.');
                        var ns = GetNamespace(parts[0], current);
                        if (ns is null || parts.Length != 2)
                        {
                            return null;
                        }
                        var constant = ns
                            .CSymbolPrefixes.Select(x =>
                                ns.FindNodeByCIdentifier($"{x.ToUpperInvariant()}_{parts[1]}")
                            )
                            .FirstOrDefault(x => x is not null);
                        return GetConstantCref(constant as GIBase, codeNamespace);
                    }
                    default:
                        // e.g. signals and virtual methods
                        return null;
                }
            }
            // (any exception, e.g. also NotSupportedException for a parameter
            // of a linked method, which is not generated then: the docs of the
            // type must not fail it)
#pragma warning disable CA1031 // Do not catch general exception types
            catch (System.Exception)
#pragma warning restore CA1031
            {
                return null;
            }
        }

        /// <summary>
        /// Gets the cref of a constant (a member of the type that it was
        /// moved to by the fixup), or <c>null</c>.
        /// </summary>
        static string GetConstantCref(GIBase constant, Namespace codeNamespace)
        {
            if (constant is not { ParentNode: GIBase parent } || constant.IsNotGenerated())
            {
                return null;
            }
            var qualifier = GetQualifier(constant.Namespace, codeNamespace);
            return $"{qualifier}{parent.GetDeclarationName()}.{constant.ManagedName}";
        }

        /// <summary>
        /// Gets a namespace by name: the current one (that is being
        /// generated) or one of a loaded dependency.
        /// </summary>
        static Namespace GetNamespace(string name, Namespace current) =>
            name == current.Name ? current : TypeResolver.GetNamespace(name);

        static GIBase ResolveGiDocgenType(string target, Namespace current)
        {
            // Namespace.Type (or Type of the current namespace)
            var parts = target.Split('.');
            var ns = parts.Length == 1 ? current : GetNamespace(parts[0], current);
            var name = parts.Length == 1 ? parts[0] : parts[1];
            return ns?.AllTypes.SingleOrDefault(x => x.GirName == name);
        }

        static string GetTypeCref(GIBase type, Namespace codeNamespace)
        {
            if (type is null || type.IsNotGenerated())
            {
                return null;
            }
            var qualifier = GetQualifier(type.Namespace, codeNamespace);
            return $"{qualifier}{type.GetDeclarationName()}";
        }

        static string GetCallableCrefByCIdentifier(
            Namespace ns,
            string identifier,
            Namespace codeNamespace
        ) =>
            ns.FindNodeByCIdentifier(identifier) is GICallable callable
                ? GetCallableCref(callable, codeNamespace)
                : null;

        /// <summary>
        /// Gets a paragraph about the default value of a GObject property (as
        /// GIR doc markup, converted with the rest of the text), or "".
        /// </summary>
        static string GetDefaultValueText(Doc doc)
        {
            var property = doc.ParentNode switch
            {
                Property p => p,
                ManagedProperty m => m.GObjectProperty,
                _ => null,
            };
            var value = property?.Element.Attribute("default-value")?.Value;
            if (value is null)
            {
                return "";
            }
            var ns = property.Namespace;
            var typeName = property.Element.Element(gi + "type")?.Attribute("name")?.Value;
            if (typeName is "utf8" or "filename" && value == "NULL")
            {
                return "";
            }
            if (GetDefaultValueXml(property, ns) is not null)
            {
                // not GIR markup, so it is put in the docs after they are
                // converted (see DefaultValuePlaceholder)
                return $"\n\nThe default value is {DefaultValuePlaceholder}.";
            }
            if (string.IsNullOrWhiteSpace(value))
            {
                return "";
            }
            var values = value.Split('|').Select(x => x.Trim()).ToList();
            var invariant = System.Globalization.CultureInfo.InvariantCulture;
            bool isInteger(string x, out bool isZero)
            {
                isZero = false;
                if (
                    long.TryParse(
                        x,
                        System.Globalization.NumberStyles.Integer,
                        invariant,
                        out var l
                    )
                )
                {
                    isZero = l == 0;
                    return true;
                }
                return ulong.TryParse(
                    x,
                    System.Globalization.NumberStyles.Integer,
                    invariant,
                    out _
                );
            }
            bool isDouble(string x, out double number) =>
                double.TryParse(x, System.Globalization.NumberStyles.Float, invariant, out number);
            // not when it is the default of the C# type (null, false, 0 or an
            // enum value of 0), which goes without saying
            bool isZero(string x) =>
                x is "NULL" or "FALSE"
                || (isInteger(x, out var zero) ? zero : isDouble(x, out var number) && number == 0)
                || ns.FindNodeByCIdentifier(x)?.Element.Attribute("value")?.Value == "0";
            if (values.All(isZero))
            {
                return "";
            }
            var parts = values.Select(x =>
                x switch
                {
                    // e.g. %TRUE, %G_BINDING_SYNC_CREATE
                    _ when Regex.IsMatch(x, "^[A-Z][A-Z0-9_]*$") => $"%{x}",
                    // as is, since a double could lose precision (e.g. G_MAXINT64)
                    _ when isInteger(x, out _) => x,
                    // e.g. 0.500000
                    _ when isDouble(x, out var number) => number.ToString(invariant),
                    _ => x,
                }
            );
            return $"\n\nThe default value is {string.Join(" | ", parts)}.";
        }

        /// <summary>
        /// Stands in for the default value of a property in the docs until
        /// they are converted, which pass it through unchanged.
        /// </summary>
        const string DefaultValuePlaceholder = "GISHARP_DEFAULT_VALUE";

        /// <summary>
        /// Replaces <see cref="DefaultValuePlaceholder"/> with
        /// <see cref="GetDefaultValueXml"/>.
        /// </summary>
        static void ReplaceDefaultValue(StringBuilder builder, Doc doc, Namespace codeNamespace)
        {
            var property = doc.ParentNode switch
            {
                Property p => p,
                ManagedProperty m => m.GObjectProperty,
                _ => null,
            };
            if (property is not null && GetDefaultValueXml(property, codeNamespace) is string xml)
            {
                builder.Replace(DefaultValuePlaceholder, xml);
            }
        }

        // the limits of the integer types, with the C# constants for them (the
        // GIR has the values of e.g. G_MAXINT, which are hard to recognize)
        static readonly Dictionary<string, (string Type, string Min, string Max)> integerLimits =
            new()
            {
                ["gint8"] = ("sbyte", "-128", "127"),
                ["guint8"] = ("byte", "0", "255"),
                ["guchar"] = ("byte", "0", "255"),
                ["gshort"] = ("short", "-32768", "32767"),
                ["gint16"] = ("short", "-32768", "32767"),
                ["gushort"] = ("ushort", "0", "65535"),
                ["guint16"] = ("ushort", "0", "65535"),
                ["gint"] = ("int", "-2147483648", "2147483647"),
                ["gint32"] = ("int", "-2147483648", "2147483647"),
                ["guint"] = ("uint", "0", "4294967295"),
                ["guint32"] = ("uint", "0", "4294967295"),
                ["gint64"] = ("long", "-9223372036854775808", "9223372036854775807"),
                ["guint64"] = ("ulong", "0", "18446744073709551615"),
            };

        /// <summary>
        /// Gets the default value of a property as doc comment XML, for the
        /// values that are not GIR markup: strings (as C# literals) and the
        /// limits of numeric types (as C# constants, e.g. int.MaxValue), or
        /// <c>null</c> for other values.
        /// </summary>
        static string GetDefaultValueXml(Property property, Namespace codeNamespace)
        {
            var value = property.Element.Attribute("default-value")?.Value;
            var typeName = property.Element.Element(gi + "type")?.Attribute("name")?.Value;
            if (value is null)
            {
                return null;
            }
            if (typeName is "utf8" or "filename")
            {
                return value == "NULL"
                    ? null
                    : $"<c>{new XText(ToCSharpLiteral(CUnescape(value)))}</c>";
            }
            string constant(string type, string name) => $"<see cref=\"{type}.{name}\"/>";
            if (integerLimits.TryGetValue(typeName ?? "", out var limits))
            {
                // the minimum of an unsigned type is 0, the C# default
                var limit =
                    value == limits.Max ? "MaxValue"
                    : value == limits.Min && limits.Min != "0" ? "MinValue"
                    : null;
                if (limit is null)
                {
                    return null;
                }
                // a limit is often a special value with a constant of its own
                // in the API (e.g. GTK_INVALID_LIST_POSITION), which says what
                // it means, unless that constant is the limit itself (e.g.
                // G_MAXUINT32)
                var ns = property.Namespace;
                var constants = ns
                    .Element.Descendants(gi + "constant")
                    .Where(x =>
                        x.Attribute("value")?.Value == value
                        && x.Element(gi + "type")?.Attribute("name")?.Value == typeName
                        && !Regex.IsMatch(x.Attribute("name")?.Value ?? "", "^(MAX|MIN)[A-Z0-9]*$")
                    )
                    .ToList();
                if (
                    constants.Count == 1
                    // not a private one, in the docs of public API
                    && !(
                        constants[0].Attribute(gs + "access-modifiers")?.Value.Contains("private")
                        ?? false
                    )
                    && constants[0].Attribute((XNamespace)Globals.CNamespace + "type")?.Value
                        is string cType
                )
                {
                    GirNode node;
                    try
                    {
                        node = ns.FindNodeByCIdentifier(cType);
                    }
                    catch (System.InvalidOperationException)
                    {
                        // more than one with that C identifier
                        node = null;
                    }
                    if (GetConstantCref(node as GIBase, codeNamespace) is string cref)
                    {
                        return $"<see cref=\"{cref}\"/>";
                    }
                }
                return constant(limits.Type, limit);
            }
            if (
                typeName is "gdouble" or "gfloat"
                && double.TryParse(
                    value,
                    System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out var number
                )
            )
            {
                var (type, max) =
                    typeName == "gdouble"
                        ? ("double", double.MaxValue)
                        : ("float", (double)float.MaxValue);
                return number == max ? constant(type, "MaxValue")
                    : number == -max ? constant(type, "MinValue")
                    : null;
            }
            return null;
        }

        /// <summary>
        /// Undoes g_strescape(), which the GIR uses for the default values of
        /// string properties (e.g. "\n", and octal escapes for non-ASCII bytes).
        /// </summary>
        internal static string CUnescape(string value)
        {
            var bytes = new List<byte>();
            for (var i = 0; i < value.Length; i++)
            {
                if (value[i] != '\\' || i + 1 == value.Length)
                {
                    // up to the next escape (whole, so as not to split a
                    // surrogate pair)
                    var end = value.IndexOf('\\', i + 1);
                    if (end < 0 || end + 1 == value.Length)
                    {
                        end = value.Length;
                    }
                    bytes.AddRange(Encoding.UTF8.GetBytes(value[i..end]));
                    i = end - 1;
                    continue;
                }
                var c = value[++i];
                if (c is >= '0' and <= '7')
                {
                    var octal = 0;
                    var digits = 0;
                    while (digits < 3 && i < value.Length && value[i] is >= '0' and <= '7')
                    {
                        octal = octal * 8 + (value[i++] - '0');
                        digits++;
                    }
                    i--;
                    bytes.Add((byte)octal);
                    continue;
                }
                bytes.Add(
                    c switch
                    {
                        'b' => (byte)'\b',
                        'f' => (byte)'\f',
                        'n' => (byte)'\n',
                        'r' => (byte)'\r',
                        't' => (byte)'\t',
                        'v' => (byte)'\v',
                        _ => (byte)c,
                    }
                );
            }
            return Encoding.UTF8.GetString(bytes.ToArray());
        }

        /// <summary>
        /// Gets a C# string literal for a string.
        /// </summary>
        internal static string ToCSharpLiteral(string value)
        {
            var builder = new StringBuilder("\"");
            foreach (var c in value)
            {
                builder.Append(
                    c switch
                    {
                        '"' => "\\\"",
                        '\\' => "\\\\",
                        '\n' => "\\n",
                        '\r' => "\\r",
                        '\t' => "\\t",
                        // also the line and paragraph separators, which would
                        // end a line (e.g. of a doc comment)
                        _ when char.IsControl(c) || c is (char)0x2028 or (char)0x2029 =>
                            $"\\u{(int)c:X4}",
                        _ => c.ToString(),
                    }
                );
            }
            return builder.Append('"').ToString();
        }
    }
}
