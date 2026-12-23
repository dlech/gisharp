// SPDX-License-Identifier: MIT
// Copyright (c) 2015-2021 David Lechner <david@lechnology.com>

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using System.Xml.XPath;
using GISharp.Runtime;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.Logging;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace GISharp.CodeGen
{
    public static class Fixup
    {
        static readonly XNamespace gi = Globals.CoreNamespace;
        static readonly XNamespace c = Globals.CNamespace;
        static readonly XNamespace glib = Globals.GLibNamespace;
        static readonly XNamespace gs = Globals.GISharpNamespace;

        static XmlNamespaceManager _Manager;
        static XmlNamespaceManager Manager
        {
            get
            {
                if (_Manager is null)
                {
                    _Manager = new(new NameTable());
                    _Manager.AddNamespace(string.Empty, gi.NamespaceName);
                    // default namespace does not seem to work in XPathGetElement(s) extension methods
                    // so we add a named namespace for it too.
                    _Manager.AddNamespace("gi", gi.NamespaceName);
                    _Manager.AddNamespace("c", c.NamespaceName);
                    _Manager.AddNamespace("glib", glib.NamespaceName);
                    _Manager.AddNamespace("gs", gs.NamespaceName);
                }
                return _Manager;
            }
        }

        private static readonly ILogger logger = Globals.LoggerFactory.CreateLogger("Fixup");

        /// <summary>
        /// Creates a new gir-fixup/_default.yml file with an empty
        /// <c>!generate</c> allowlist (nothing is generated) and all top-level
        /// element names of the GIR file as comments to choose from.
        /// </summary>
        /// <param name="gir">The GIR XML document</param>
        /// <param name="writer">TextWriter where the YAML will be written</param>
        public static void GenerateFixupFile(this XDocument gir, TextWriter writer)
        {
            ArgumentNullException.ThrowIfNull(gir);

            ArgumentNullException.ThrowIfNull(writer);

            var names = gir.Element(gi + "repository")
                .Element(gi + "namespace")
                .Elements()
                .Where(e => !e.IsSkipped()) // these will be handled by ApplyBuiltinFixup()
                .Select(e => (e.Attribute("name") ?? e.Attribute(glib + "name"))?.Value)
                .Where(n => n is not null)
                .Distinct()
                .Order(StringComparer.OrdinalIgnoreCase);

            writer.WriteLine("# Top-level GIR elements to generate. Everything else is implicitly");
            writer.WriteLine(
                "# introspectable=\"0\", so new upstream API is not generated until it is"
            );
            writer.WriteLine("# added here. Uncomment names to generate them (and remove the []).");
            writer.WriteLine("- !generate");
            writer.WriteLine("  names: []");
            foreach (var name in names)
            {
                writer.WriteLine($"#    - {name}");
            }
        }

        /// <summary>
        /// Parses data from a gir-fixup/*.yml file
        /// </summary>
        /// <param name="yaml"/>YAML text data</param>
        public static Command[] Parse(TextReader reader)
        {
            ArgumentNullException.ThrowIfNull(reader);

            // we expect everything lower-case and hyphenated
            var hyphenator = HyphenatedNamingConvention.Instance;

            var builder = new DeserializerBuilder().WithNamingConvention(hyphenator);

            // Since each command has a unique type, we need to add a
            // type discriminator. This is done by adding a tag mapping
            // for each type that inherits from Command.
            var commandTypes = typeof(Fixup)
                .GetNestedTypes()
                .Where(t => t.BaseType == typeof(Command));
            foreach (var type in commandTypes)
            {
                var name = hyphenator.Apply(type.Name);
                builder.WithTagMapping("!" + name, type);
            }

            var deserializer = builder.Build();

            var commands = deserializer.Deserialize<Command[]>(reader);

            return commands;
        }

        /// <summary>
        /// Applies the fixup commands to the GIR XML.
        /// </summary>
        /// <returns>
        /// The number of fixups that didn't match anything (e.g. because the
        /// GIR changed). Each one is logged as a warning.
        /// </returns>
        public static int ApplyFixup(this XDocument document, IEnumerable<Command> commands)
        {
            ArgumentNullException.ThrowIfNull(document);

            ArgumentNullException.ThrowIfNull(commands);

            commands = commands.ToList();
            var misses = 0;

            // The allowlist is applied first so that it only depends on the
            // names in the original GIR file.
            var generateCommands = commands.OfType<Generate>().ToList();
            HashSet<string> generateNames = null;
            List<XElement> allowedElements = null;
            if (generateCommands.Count > 0)
            {
                // an empty list means "generate nothing"
                generateNames = generateCommands
                    .SelectMany(x => x.Names ?? [])
                    .ToHashSet(StringComparer.Ordinal);
                var ns = document.Element(gi + "repository").Element(gi + "namespace");
                var unused = new HashSet<string>(generateNames);
                allowedElements = [];
                foreach (var element in ns.Elements())
                {
                    // glib:boxed elements only have glib:name
                    var name = (
                        element.Attribute("name") ?? element.Attribute(glib + "name")
                    )?.Value;
                    if (name is null)
                    {
                        continue;
                    }
                    if (generateNames.Contains(name))
                    {
                        unused.Remove(name);
                        allowedElements.Add(element);
                        continue;
                    }
                    element.SetAttributeValue("introspectable", "0");
                }
                foreach (var name in unused.Order())
                {
                    logger.LogWarning("!generate: '{Name}' not found in GIR", name);
                    misses++;
                }
            }

            foreach (var command in commands)
            {
                switch (command)
                {
                    case Generate:
                        break;
                    case AddElement addElement:
                        var newElement = ParseElement(addElement.Xml);
                        var addParent = document.XPathSelectElement(addElement.Xpath, Manager);
                        if (addParent is null)
                        {
                            logger.LogWarning(
                                "Could not find element at '{XPath}'",
                                addElement.Xpath
                            );
                            misses++;
                            break;
                        }
                        addParent.Add(newElement);
                        break;
                    case SetAttribute setAttr:
                        var setAttrNameParts = setAttr.Name.Split(':');
                        var setAttrLocalName = setAttrNameParts[0];
                        var setAttrNamespace = XNamespace.None;
                        if (setAttrNameParts.Length > 1)
                        {
                            setAttrLocalName = setAttrNameParts[1];
                            setAttrNamespace = Manager.LookupNamespace(setAttrNameParts[0]);
                        }
                        var setAttrElements = document
                            .XPathSelectElements(setAttr.Xpath, Manager)
                            .ToList();
                        if (setAttrElements.Count == 0)
                        {
                            logger.LogWarning(
                                "Could not find any elements matching '{XPath}'",
                                setAttr.Xpath
                            );
                            misses++;
                            break;
                        }
                        foreach (var element in setAttrElements)
                        {
                            var attribute = element.Attribute(setAttrNamespace + setAttrLocalName);
                            if (setAttr.Value is null)
                            {
                                attribute?.Remove();
                            }
                            else
                            {
                                element.SetAttributeValue(
                                    setAttrNamespace + setAttrLocalName,
                                    setAttr.Value
                                );
                            }
                        }
                        break;
                    case ChangeAttribute changeAttr:
                        var changeAttrNameParts = changeAttr.Name.Split(':');
                        var changeAttrLocalName = changeAttrNameParts[0];
                        var changeAttrNamespace = XNamespace.None;
                        if (changeAttrNameParts.Length > 1)
                        {
                            changeAttrLocalName = changeAttrNameParts[1];
                            changeAttrNamespace = Manager.LookupNamespace(changeAttrNameParts[0]);
                        }
                        var changeAttrElements = document
                            .XPathSelectElements(changeAttr.Xpath, Manager)
                            .ToList();
                        if (changeAttrElements.Count == 0)
                        {
                            logger.LogWarning(
                                "Could not find any elements matching '{XPath}'",
                                changeAttr.Xpath
                            );
                            misses++;
                            break;
                        }
                        foreach (var element in changeAttrElements)
                        {
                            var attribute = element.Attribute(
                                changeAttrNamespace + changeAttrLocalName
                            );
                            var oldValue = attribute is null ? string.Empty : attribute.Value;
                            var newValue = string.IsNullOrEmpty(changeAttr.Regex)
                                ? changeAttr.Replace
                                : Regex.Replace(oldValue, changeAttr.Regex, changeAttr.Replace);
                            element.SetAttributeValue(
                                changeAttrNamespace + changeAttrLocalName,
                                newValue
                            );
                        }
                        break;
                    case ChangeElement changeElement:
                        var elementParts = changeElement.NewName.Split(':');
                        var elementLocalName = elementParts[0];
                        var elementNamespace = XNamespace.None;
                        if (elementParts.Length > 1)
                        {
                            elementLocalName = elementParts[1];
                            elementNamespace = Manager.LookupNamespace(elementParts[0]);
                        }
                        var elementsToChange = document
                            .XPathSelectElements(changeElement.Xpath, Manager)
                            .ToList();
                        if (elementsToChange.Count == 0)
                        {
                            logger.LogWarning(
                                "Could not find elements matching '{XPath}'",
                                changeElement.Xpath
                            );
                            misses++;
                            break;
                        }
                        foreach (var element in elementsToChange)
                        {
                            var oldName = element.Name;
                            element.Name = elementNamespace + elementLocalName;

                            // Turning the first parameter into the instance
                            // parameter shifts the indices that the remaining
                            // parameters use to refer to each other.
                            if (
                                oldName == gi + "parameter"
                                && element.Name == gi + "instance-parameter"
                                && !element.ElementsBeforeSelf().Any()
                            )
                            {
                                ShiftParameterIndices(element.Parent.Parent, -1);
                            }
                        }
                        break;
                    case MoveElement moveElement:
                        var moveElements = document
                            .XPathSelectElements(moveElement.Xpath, Manager)
                            .ToList();
                        if (moveElements.Count == 0)
                        {
                            logger.LogWarning(
                                "Could not find any elements matching '{XPath}'",
                                moveElement.Xpath
                            );
                            misses++;
                        }
                        var moveParent = document.XPathSelectElement(
                            moveElement.NewParentXpath,
                            Manager
                        );
                        if (moveParent is null)
                        {
                            logger.LogWarning(
                                "Could not find element at '{XPath}'",
                                moveElement.NewParentXpath
                            );
                            misses++;
                            break;
                        }
                        foreach (var element in moveElements)
                        {
                            element.Remove();
                            moveParent.Add(element);
                        }
                        break;
                    case RemoveElement removeElement:
                        var removeElements = document
                            .XPathSelectElements(removeElement.Xpath, Manager)
                            .ToList();
                        if (removeElements.Count == 0)
                        {
                            logger.LogWarning(
                                "Could not find any elements matching '{XPath}'",
                                removeElement.Xpath
                            );
                            misses++;
                        }
                        foreach (var element in removeElements)
                        {
                            element.Remove();
                        }
                        break;
                }
            }

            if (allowedElements is not null)
            {
                CheckFieldTypesAreGenerated(document, allowedElements);
            }
            return misses;
        }

        /// <summary>
        /// Tests if an element should be ignored/removed.
        /// </summary>
        /// <returns>
        /// <c>true</c> if the element is marked as "introspectable='0'",
        /// "moved-to" or "shadowed-by or if the element is a function/method
        /// with varargs or if the element is an alias that ends with _autoptr.
        /// </returns>
        static bool IsSkipped(this XElement element)
        {
            return !element.Attribute("introspectable").AsBool(true)
                || element.Attribute("moved-to") is not null
                || element.Attribute("shadowed-by") is not null
                || IsCallableWithVarArgs()
                || IsAutoptrAlias();

            bool IsCallableWithVarArgs()
            {
                var parameters = element.Element(gi + "parameters");
                if (parameters is null)
                {
                    return false;
                }
                foreach (var child in parameters.Elements(gi + "parameter"))
                {
                    if (child.Element(gi + "type")?.Attribute("name").AsString() == "va_list")
                    {
                        return true;
                    }
                    if (child.Element(gi + "varargs") is not null)
                    {
                        return true;
                    }
                }
                return false;
            }

            bool IsAutoptrAlias()
            {
                if (element.Name != gi + "alias")
                {
                    return false;
                }

                return element
                    .Attribute("name")
                    .AsString("")
                    .EndsWith("_autoptr", StringComparison.Ordinal);
            }
        }

        /// <summary>
        /// Warns when an allowed struct has a field whose type is not generated
        /// and that is stored in the struct itself (a callback or a struct by
        /// value). Such a struct can't be laid out and is not generated either.
        /// </summary>
        static void CheckFieldTypesAreGenerated(XDocument document, List<XElement> allowedElements)
        {
            var ns = document.Element(gi + "repository").Element(gi + "namespace");
            var notGenerated = ns.Elements()
                .Where(e => e.Attribute("introspectable").AsString() == "0")
                .Where(e => e.Attribute("name") is not null)
                .ToDictionary(e => e.Attribute("name").Value, e => e.Name == gi + "callback");

            // the elements from !generate (they may have been renamed or moved since)
            var missing = allowedElements
                .Where(e => e.Parent is not null)
                .Where(e => e.Attribute("introspectable").AsString() != "0")
                .SelectMany(e =>
                    e.Elements(gi + "field")
                        .Elements(gi + "type")
                        .Concat(
                            // fixed-size arrays are stored in the struct
                            e.Elements(gi + "field")
                                .Elements(gi + "array")
                                .Where(a => a.Attribute("fixed-size") is not null)
                                .Elements(gi + "type")
                        )
                        .Select(t =>
                            (
                                Owner: e.Attribute("name").Value,
                                Type: t.Attribute("name")?.Value,
                                IsPointer: t.Attribute(c + "type")?.Value.EndsWith('*') == true
                            )
                        )
                )
                .Where(x =>
                    x.Type is not null
                    && notGenerated.TryGetValue(x.Type, out var isCallback)
                    && (isCallback || !x.IsPointer)
                )
                .Select(x => (x.Owner, x.Type))
                .Distinct();
            foreach (var (owner, type) in missing)
            {
                logger.LogWarning(
                    "'{Type}' is used by fields of '{Owner}' but is not generated (add it to !generate or make it introspectable)",
                    type,
                    owner
                );
            }
        }

        /// <summary>
        /// Adjusts closure/destroy/length parameter indices of a callable.
        /// </summary>
        static void ShiftParameterIndices(XElement callable, int delta)
        {
            var attrs = callable
                .Elements(gi + "parameters")
                .Elements(gi + "parameter")
                .Concat(callable.Elements(gi + "return-value"))
                .SelectMany(p =>
                    p.Attributes("closure")
                        .Concat(p.Attributes("destroy"))
                        .Concat(p.Descendants(gi + "array").Attributes("length"))
                )
                .ToList();
            foreach (var attr in attrs)
            {
                if (!int.TryParse(attr.Value, out var index))
                {
                    continue;
                }
                if (index + delta < 0)
                {
                    // referred to the parameter that was removed from the list
                    attr.Remove();
                    continue;
                }
                attr.Value = (index + delta).ToString();
            }
        }

        /// <summary>
        /// Gets the file names from the namespace shared-library attribute.
        /// </summary>
        public static string[] GetSharedLibraries(this XDocument document)
        {
            var sharedLibrary = document
                .Element(gi + "repository")
                .Element(gi + "namespace")
                .Attribute("shared-library")
                .AsString();
            if (string.IsNullOrEmpty(sharedLibrary))
            {
                return [];
            }
            return sharedLibrary
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(Path.GetFileName)
                .ToArray();
        }

        /// <summary>
        /// Converts a platform-specific shared library file name to the
        /// platform-neutral name used in DllImport attributes, e.g.
        /// libgtk-4.so.1, libgtk-4.1.dylib and libgtk-4-1.dll all become "gtk-4".
        /// The runtime maps it back with GISharp.Runtime.NativeLibraryResolver.
        /// </summary>
        /// <remarks>
        /// macOS and Windows names are assumed to include the ABI version (as
        /// they do in GIR files), otherwise a trailing version number would be
        /// mistaken for it (e.g. libglib-2.0.dylib).
        /// </remarks>
        public static string LogicalLibraryName(string fileName)
        {
            var name = Path.GetFileName(fileName);
            if (name.StartsWith("lib", StringComparison.Ordinal))
            {
                name = name[3..];
            }

            var so = Regex.Match(name, @"\.so(\.|$)");
            if (so.Success)
            {
                // Linux: everything after .so is the ABI version
                return name[..so.Index];
            }

            if (name.EndsWith(".dylib", StringComparison.Ordinal))
            {
                // macOS: libglib-2.0.0.dylib -> glib-2.0
                return Regex.Replace(name[..^".dylib".Length], @"\.\d+$", "");
            }

            if (name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            {
                // Windows: libglib-2.0-0.dll -> glib-2.0
                return Regex.Replace(name[..^".dll".Length], @"-\d+$", "");
            }

            return name;
        }

        public static void ApplyBuiltinFixup(this XDocument document)
        {
            // Scrape the dll name from the shared-library attribute. When there
            // are multiple libraries (e.g. "libgobject-2.0.so.0,libglib-2.0.so.0"
            // or "libharfbuzz-gobject.so.0,libharfbuzz.so.0"), the last one is
            // the main library and the first one contains the *_get_type()
            // functions. Some GIR files (e.g. freetype2) have no library at all.
            var sharedLibraries = GetSharedLibraries(document);
            var dllName =
                sharedLibraries.Length > 0 ? LogicalLibraryName(sharedLibraries[^1]) : null;
            var typeDllName =
                sharedLibraries.Length > 0 ? LogicalLibraryName(sharedLibraries[0]) : null;

            // add the gs namespace prefix

            document.Root.SetAttributeValue(XNamespace.Xmlns + "gs", gs.NamespaceName);

            // copy glib:name attribute to name

            foreach (var element in document.Descendants(glib + "boxed"))
            {
                if (element.Attribute("name") is null)
                {
                    element.SetAttributeValue("name", element.Attribute(glib + "name").Value);
                }
            }

            // ensure that functions without parameters have an empty <parameters> element

            foreach (
                var element in document
                    .Descendants(gi + "function")
                    .Concat(document.Descendants(gi + "constructor"))
                    .Concat(document.Descendants(gi + "method"))
                    .Concat(document.Descendants(gi + "callback"))
                    .Concat(document.Descendants(glib + "signal"))
                    .Where(x => x.Element(gi + "parameters") is null)
            )
            {
                element.Add(new XElement(gi + "parameters"));
            }

            // all fields must be included for proper struct sizes

            foreach (
                var element in document
                    .Descendants(gi + "field")
                    .Where(x => !x.Attribute("introspectable").AsBool(true))
                    .ToList()
            )
            {
                element.SetAttributeValue("introspectable", "1");

                // replace non-introspectable callbacks with IntPtr
                if (element.Element(gi + "callback") is XElement callbackElement)
                {
                    callbackElement.Remove();
                    element.Add(
                        new XElement(
                            gi + "type",
                            new XAttribute("name", "gpointer"),
                            new XAttribute(c + "type", "gpointer")
                        )
                    );
                }
            }

            // combine bits under single field
            foreach (
                var element in document
                    .Descendants()
                    .Where(x => x.Elements(gi + "field").Any())
                    .ToList()
            )
            {
                var combinedElement = default(XElement);
                var size = 0;

                foreach (
                    var (fieldElement, i) in element
                        .Elements(gi + "field")
                        .Select((x, i) => (x, i))
                        .ToList()
                )
                {
                    var bitsAttr = fieldElement.Attribute("bits");
                    if (bitsAttr is null)
                    {
                        // we have reached the end
                        combinedElement = default;
                        continue;
                    }

                    if (combinedElement is null)
                    {
                        // this is the start of a new group of bits
                        var typeElement = fieldElement.Element(gi + "type");
                        // create a new field with a copy of the type
                        combinedElement = new XElement(
                            gi + "field",
                            new XAttribute("name", $"bits{i}"),
                            new XElement(typeElement)
                        );
                        fieldElement.AddBeforeSelf(combinedElement);
                        size =
                            typeElement.Attribute("name").Value == "guint"
                                ? 32
                                : throw new NotImplementedException();
                    }

                    // move the bits field so that it is a child of the combined element
                    fieldElement.Remove();
                    fieldElement.Name = gs + "bits";
                    combinedElement.Add(fieldElement);
                    size -= bitsAttr.AsInt();

                    // if we ran out of room for bits, it is time to start a new element
                    if (size == 0)
                    {
                        combinedElement = null;
                    }
                }
            }

            // split fixed array fields

            foreach (
                var element in document
                    .Descendants(gi + "field")
                    .Where(x =>
                        x.Element(gi + "array") is XElement a
                        && a.Attribute("fixed-size").AsInt() > 0
                        && !a.Element(gi + "type")
                            .Attribute(c + "type")
                            .AsString()
                            .IsAllowedInFixedSizeBuffers()
                    )
                    .ToList()
            )
            {
                var count = element.Element(gi + "array").Attribute("fixed-size").AsInt();

                IEnumerable<XElement> generate()
                {
                    for (int i = 0; i < count; i++)
                    {
                        var newElement = new XElement(element);
                        newElement
                            .Attribute("name")
                            .SetValue(newElement.Attribute("name").Value + i);
                        var array = newElement.Element(gi + "array");
                        var type = array.Element(gi + "type");
                        type.Remove();
                        array.Remove();
                        newElement.Add(type);
                        yield return newElement;
                    }
                }

                element.AddAfterSelf(generate().ToArray());
                element.Remove();
            }

            // flag records ending in "Private" as not introspectable

            foreach (
                var element in document
                    .Descendants(gi + "record")
                    // anonymous records (e.g. inside unions) have no name
                    .Where(x => x.Attribute("name")?.Value.EndsWith("Private") == true)
            )
            {
                if (element.Attribute("introspectable") is not null)
                {
                    continue;
                }
                element.SetAttributeValue("introspectable", "0");
            }

            // remove non-introspectable nodes

            var elementsToRemove = document
                .Descendants()
                .Where(d => d.Name != gi + "return-value" && d.Name != gi + "parameter")
                .Where(d => d.IsSkipped())
                .ToList();
            foreach (var element in elementsToRemove)
            {
                // (a signal of a class or an interface that is generated:
                // kept, as one that failed to generate, of which only an
                // event that can't be used is generated, with its name,
                // which GLib registers, for the analyzer, GI1210)
                if (
                    element.Name == glib + "signal"
                    && element.Parent is { } parent
                    && (parent.Name == gi + "class" || parent.Name == gi + "interface")
                    && !parent.AncestorsAndSelf().Any(x => x.IsSkipped())
                )
                {
                    element.SetAttributeValue(gs + "failed-to-generate", "1");
                    logger.LogWarning(
                        "The signal {XPath} isn't introspectable: its event can't be used",
                        element.GetXPath()
                    );
                    continue;
                }
                element.Remove();
            }

            // scrape version attribute from member doc

            foreach (var element in document.Descendants(gi + "member"))
            {
                if (element.Attribute("since") is not null)
                {
                    continue;
                }

                var docElement = element.Element(gi + "doc");
                if (docElement is null)
                {
                    continue;
                }

                var match = Regex.Match(
                    docElement.Value,
                    @"\n?\s*Since:?\s+(\d+\.\d+)\.?",
                    RegexOptions.Multiline
                );
                if (!match.Success)
                {
                    continue;
                }

                element.SetAttributeValue("version", match.Groups[1]);
                docElement.Value = docElement.Value.Replace(match.Value, "");
            }

            // scrape deprecated-version attribute from member doc

            foreach (var element in document.Descendants(gi + "member"))
            {
                if (element.Attribute("since") is not null)
                {
                    continue;
                }

                var docElement = element.Element(gi + "doc");
                if (docElement is null)
                {
                    continue;
                }

                var match = Regex.Match(
                    docElement.Value,
                    @"\n?\s*Deprecated since:?\s+(\d+\.\d+)[\.:]?",
                    RegexOptions.Multiline
                );
                if (!match.Success)
                {
                    continue;
                }

                element.SetAttributeValue("deprecated", "1");
                element.SetAttributeValue("deprecated-version", match.Groups[1]);
                docElement.Value = docElement.Value.Replace(match.Value, "");
            }

            // Fix up error quark functions

            // Some types have an "error_quark" function that needs to be moved
            // to the *Error enum.
            var errorQuarkFunctions = document
                .Descendants(gi + "function")
                .Where(x => x.Attribute("name").AsString() == "error_quark");
            foreach (var element in errorQuarkFunctions)
            {
                var errorDomain = element.Parent.Attribute("name").AsString() + "Error";
                var errorDomainElement = document
                    .Descendants(gi + "enumeration")
                    .SingleOrDefault(x => x.Attribute("name").AsString() == errorDomain);
                if (errorDomainElement is null)
                {
                    continue;
                }
                element.Remove();
                element.SetAttributeValue("name", "get_quark");
                errorDomainElement.Add(element);
            }

            // Other *Error types just have a quark function that need to have
            // the get_ prefix added.
            var quarkFunctions = document
                .Descendants(gi + "function")
                .Where(x => x.Attribute("name").AsString() == "quark");
            foreach (var element in quarkFunctions)
            {
                element.SetAttributeValue("name", "get_quark");
            }

            // add functions for GType getters

            var elementsWithGTypeGetter = document
                .Descendants()
                .Where(d => d.Attribute(glib + "get-type").AsString("intern") != "intern");
            foreach (var element in elementsWithGTypeGetter)
            {
                var functionElement = new XElement(
                    gi + "function",
                    new XAttribute("name", "get_g_type"),
                    new XAttribute(gs + "pinvoke-only", "1"),
                    new XAttribute(c + "identifier", element.Attribute(glib + "get-type").Value),
                    new XAttribute(gs + "access-modifiers", "private"),
                    new XElement(
                        gi + "return-value",
                        new XElement(
                            gi + "type",
                            new XAttribute("name", "GType"),
                            new XAttribute(c + "type", "GType")
                        )
                    ),
                    new XElement(gi + "parameters")
                );
                // e.g. GLib get_type functions are defined in GObject library
                if (typeDllName != dllName)
                {
                    functionElement.SetAttributeValue(gs + "dll-name", typeDllName);
                }
                element.Add(functionElement);
            }

            // strings with a length in bytes in another parameter (which a
            // fixup says with gs:utf8-length, since the GIR doesn't) are
            // arrays of UTF-8 bytes with a length, which don't have to be
            // NUL-terminated (and a string overload is generated); of a
            // callback, virtual method or signal, which managed code
            // implements, they are strings that are read with the length
            // (without the length parameter)

            // (the same on a virtual method and the callback of its field of
            // the class or interface struct, which are its two sides: the
            // override and its marshalling)
            foreach (var virtualMethod in document.Descendants(gi + "virtual-method").ToList())
            {
                var structName = virtualMethod.Parent.Attribute(glib + "type-struct").AsString();
                var callback = virtualMethod
                    .Parent.Parent.Elements(gi + "record")
                    .FirstOrDefault(x => x.Attribute("name").AsString() == structName)
                    ?.Elements(gi + "field")
                    .FirstOrDefault(x =>
                        x.Attribute("name").AsString() == virtualMethod.Attribute("name").AsString()
                    )
                    ?.Element(gi + "callback");
                if (callback is null)
                {
                    continue;
                }
                // (by position, since the names may differ, and the first
                // parameter of the callback is the instance)
                var methodParameters = virtualMethod
                    .Element(gi + "parameters")
                    ?.Elements(gi + "parameter")
                    .ToList()
                    ?? [];
                var callbackParameters = callback
                    .Element(gi + "parameters")
                    ?.Elements(gi + "parameter")
                    .ToList()
                    ?? [];
                if (callbackParameters.Count != methodParameters.Count + 1)
                {
                    if (
                        methodParameters
                            .Concat(callbackParameters)
                            .Any(x => x.Attribute(gs + "utf8-length") is not null)
                    )
                    {
                        throw new NotSupportedException(
                            $"gs:utf8-length of a virtual method whose field has other parameters: {virtualMethod}"
                        );
                    }
                    continue;
                }
                // the name of the parameter at the position of one of the other side
                static string Map(List<XElement> from, List<XElement> to, int offset, string name)
                {
                    var index = from.FindIndex(x => x.Attribute("name").AsString() == name);
                    return index < 0 || index + offset < 0 || index + offset >= to.Count
                        ? name
                        : to[index + offset].Attribute("name").AsString();
                }
                for (var index = 0; index < methodParameters.Count; index++)
                {
                    var p = methodParameters[index];
                    var q = callbackParameters[index + 1];
                    var a = p.Attribute(gs + "utf8-length").AsString();
                    var b = q.Attribute(gs + "utf8-length").AsString();
                    var aOfB = b is null ? null : Map(callbackParameters, methodParameters, -1, b);
                    var bOfA = a is null ? null : Map(methodParameters, callbackParameters, 1, a);
                    if (a is not null && b is not null && a != aOfB)
                    {
                        throw new NotSupportedException(
                            $"gs:utf8-length of a virtual method and of its field differ: {p}"
                        );
                    }
                    if (a is not null || b is not null)
                    {
                        p.SetAttributeValue(gs + "utf8-length", a ?? aOfB);
                        q.SetAttributeValue(gs + "utf8-length", b ?? bOfA);
                    }
                }
            }

            if (
                document
                    .Descendants()
                    .FirstOrDefault(x =>
                        x.Attribute(gs + "utf8-length") is not null && x.Name != gi + "parameter"
                    )
                is XElement misplaced
            )
            {
                throw new NotSupportedException($"gs:utf8-length is for a parameter: {misplaced}");
            }
            foreach (
                var element in document
                    .Descendants(gi + "parameter")
                    .Where(x => x.Attribute(gs + "utf8-length") is not null)
                    .ToList()
            )
            {
                var lengthName = element.Attribute(gs + "utf8-length").Value;
                var siblings = element.Parent.Elements(gi + "parameter").ToList();
                var lengthIndex = siblings.FindIndex(x =>
                    x.Attribute("name").AsString() == lengthName
                );
                var lengthElement = lengthIndex < 0 ? null : siblings[lengthIndex];
                var typeElement = element.Element(gi + "type");
                var callableName = element.Parent.Parent.Name;
                var isImplemented =
                    callableName == gi + "callback"
                    || callableName == gi + "virtual-method"
                    || callableName == glib + "signal";
                if (
                    // (not async, which pins memory, which would be NULL for
                    // an empty span)
                    !isImplemented
                        && callableName != gi + "function"
                        && callableName != gi + "method"
                        && callableName != gi + "constructor"
                    // (async: what may be async below, unless a fixup says
                    // with gs:async that it is not, e.g. a GAsyncReadyCallback
                    // of a function that is not async)
                    || element
                        .Parent.Parent.Attribute(gs + "async")
                        .AsBool(
                            siblings.Any(x =>
                                x.Element(gi + "type")?.Attribute(c + "type").AsString()
                                == "GAsyncReadyCallback"
                            )
                                || element.Parent.Parent.Attribute(glib + "finish-func") is not null
                                || element
                                    .Parent.Parent.Attribute("name")
                                    .AsString("")
                                    .EndsWith("_async", StringComparison.Ordinal)
                        )
                    || typeElement?.Attribute("name").AsString() != "utf8"
                    || element.Attribute("direction").AsString("in") != "in"
                    || element.Attribute("transfer-ownership").AsString("none") != "none"
                    || element.Attribute("nullable").AsBool()
                    // (a span can't have a default value, and the overload
                    // would be params string)
                    || new[] { element, lengthElement }.Any(x =>
                        x?.Attribute(gs + "default") is not null
                        || x?.Attribute(gs + "params") is not null
                    )
                    // (a length of one string, not of another or an array)
                    || siblings.Any(x =>
                        x != element
                        && (
                            x.Attribute(gs + "utf8-length").AsString() == lengthName
                            || x.Element(gi + "array")?.Attribute("length").AsString()
                                == lengthIndex.ToString(CultureInfo.InvariantCulture)
                        )
                    )
                    || lengthElement?.Attribute("direction").AsString("in") != "in"
                    || lengthElement.Element(gi + "type")?.Attribute("name").AsString()
                        is not ("gint" or "guint" or "gssize" or "gsize")
                )
                {
                    throw new NotSupportedException(
                        $"gs:utf8-length is for an in string (transfer none) that is not null and an in integer length of only that string in another parameter of a function, method or constructor that is not async, or of a callback, virtual method or signal: {element}"
                    );
                }
                if (isImplemented)
                {
                    // (a string, see EnumerateManagedParameters())
                    continue;
                }
                typeElement.ReplaceWith(
                    new XElement(
                        gi + "array",
                        new XAttribute("length", lengthIndex),
                        new XAttribute(
                            c + "type",
                            typeElement.Attribute(c + "type").AsString("const char*")
                        ),
                        new XElement(
                            gi + "type",
                            new XAttribute("name", "guint8"),
                            new XAttribute(c + "type", "guint8")
                        )
                    )
                );
            }

            // if arrays don't have a length or fixed-size, assume zero-terminated
            // (unless the GIR says that they are not, e.g. the buffer of
            // gdk_texture_download(), whose size is in other parameters)

            foreach (var element in document.Descendants(gi + "array"))
            {
                if (
                    element.Attribute("name") is null
                    && element.Attribute("length") is null
                    && element.Attribute("fixed-size") is null
                    && element.Attribute("zero-terminated") is null
                )
                {
                    element.SetAttributeValue("zero-terminated", "1");
                }
            }

            // add error parameters for anything that throws

            var elementsThatThrow = document
                .Descendants()
                .Where(d => d.Attribute("throws").AsBool());
            foreach (var element in elementsThatThrow)
            {
                // sometimes, bindings my contain an error parameter already
                if (element.Element(gi + "parameters")?.Element(gs + "error-parameter") is not null)
                {
                    continue;
                }

                var errorElement = new XElement(
                    gs + "error-parameter",
                    new XAttribute("name", "error"),
                    new XAttribute("direction", "inout"),
                    new XAttribute("transfer-ownership", "full"),
                    new XElement(gi + "doc", "return location for a #GError"),
                    new XElement(
                        gi + "type",
                        new XAttribute("name", "GLib.Error"),
                        new XAttribute(c + "type", "GError**")
                    )
                );
                if (element.Element(gi + "parameters") is null)
                {
                    element.Add(new XElement(gi + "parameters"));
                }
                element.Element(gi + "parameters").Add(errorElement);
            }

            // a parameter of a signal (which has no c:type) is const if the one
            // of its virtual method (the class handler) is (gs:const), e.g. the
            // start of GtkTextBuffer::apply-tag

            foreach (var signal in document.Descendants(glib + "signal"))
            {
                var name = signal.Attribute("name").AsString("").Replace('-', '_');
                var virtualMethod = signal
                    .Parent.Elements(gi + "virtual-method")
                    .FirstOrDefault(x => x.Attribute("name").AsString() == name);
                var signalParameters = signal
                    .Element(gi + "parameters")
                    ?.Elements(gi + "parameter")
                    .ToList()
                    ?? [];
                var methodParameters = virtualMethod
                    ?.Element(gi + "parameters")
                    ?.Elements(gi + "parameter")
                    .ToList()
                    ?? [];
                if (signalParameters.Count != methodParameters.Count)
                {
                    continue;
                }
                for (var i = 0; i < signalParameters.Count; i++)
                {
                    // (gs:const of the virtual method, by a fixup, else its c:type)
                    var isConst = methodParameters[i].Attribute(gs + "const") is { } methodConst
                        ? methodConst.AsBool()
                        : methodParameters[i]
                            .Element(gi + "type")
                            ?.Attribute(c + "type")
                            ?.Value.StartsWith("const ", StringComparison.Ordinal)
                            ?? false;
                    if (
                        // (not one that a fixup set)
                        signalParameters[i].Attribute(gs + "const")
                            is null
                        // (the same parameter, by its type)
                        && signalParameters[i].Element(gi + "type")?.Attribute("name").AsString()
                            == methodParameters[i]
                                .Element(gi + "type")
                                ?.Attribute("name")
                                .AsString()
                        && signalParameters[i].Element(gi + "type")?.Attribute(c + "type") is null
                        && isConst
                    )
                    {
                        signalParameters[i].SetAttributeValue(gs + "const", "1");
                    }
                }
            }

            // add instance parameter and user data parameter for signals

            foreach (var element in document.Descendants(glib + "signal"))
            {
                var parametersElement = element.Element(gi + "parameters");
                var declaringType = element.Parent.Attribute("name").AsString();
                parametersElement.AddFirst(
                    new XElement(
                        gi + "instance-parameter",
                        new XAttribute("name", declaringType.ToSnakeCase()),
                        new XAttribute("transfer-ownership", "none"),
                        new XElement(gi + "doc", "the instance on which the signal was invoked"),
                        new XElement(
                            gi + "type",
                            new XAttribute("name", declaringType),
                            new XAttribute(c + "name", "gpointer"),
                            new XAttribute(gs + "is-pointer", "1")
                        )
                    )
                );
                parametersElement.Add(
                    new XElement(
                        gi + "parameter",
                        new XAttribute("name", "user_data"),
                        new XAttribute("transfer-ownership", "none"),
                        new XAttribute(
                            "closure",
                            parametersElement.Elements(gi + "parameter").Count()
                        ),
                        new XElement(
                            gi + "type",
                            new XAttribute("name", "gpointer"),
                            new XAttribute(c + "name", "gpointer"),
                            new XAttribute(gs + "is-pointer", "1")
                        )
                    )
                );
            }

            // set a value for parameters without transfer-ownership attribute

            foreach (
                var element in document
                    .Descendants(gi + "return-value")
                    .Where(x => x.Attribute("transfer-ownership") is null)
            )
            {
                element.SetAttributeValue("transfer-ownership", "full");
            }

            foreach (
                var element in document
                    .Descendants(gi + "parameter")
                    .Concat(document.Descendants(gi + "instance-parameter"))
                    .Where(x => x.Attribute("transfer-ownership") is null)
            )
            {
                element.SetAttributeValue("transfer-ownership", "none");
            }

            // create dll-name attributes

            foreach (
                var element in document
                    .Descendants()
                    .Where(x =>
                        x.Element(gi + "parameters") is not null
                        || x.Element(gi + "return-value") is not null
                    )
            )
            {
                if (element.Attribute(gs + "dll-name") is not null)
                {
                    // don't overwrite value from fixup.yml
                    continue;
                }
                element.SetAttributeValue(gs + "dll-name", dllName);
            }

            // create managed-name attributes

            foreach (var element in document.Descendants())
            {
                if (element.Attribute(gs + "managed-name") is not null)
                {
                    continue;
                }

                if (element.Name == gi + "return-value")
                {
                    element.SetAttributeValue(gs + "managed-name", "ret");
                    continue;
                }

                if (element.Name == gi + "type" || element.Name == gi + "array")
                {
                    // type elements don't get gs:managed-name attribute
                    continue;
                }

                var attr = element.Attribute("name");
                if (attr is null)
                {
                    continue;
                }
                var name = attr.Value;

                // interfaces get an "I" prefix
                if (element.Name == gi + "interface")
                {
                    name = "I" + name;
                }

                // replace name by shadows if it exists (i.e. drop _full suffix)
                var shadows = element.Attribute("shadows");
                if (shadows is not null)
                {
                    name = shadows.Value;
                }

                // if method returns bool and does not throw and contains out parameters, add try_ prefix
                if (
                    element.Name == gi + "function"
                    || element.Name == gi + "method"
                    || element.Name == gi + "virtual-method"
                )
                {
                    var returnTypeElement = element
                        .Element(gi + "return-value")
                        ?.Element(gi + "type");
                    if (
                        returnTypeElement?.Attribute("name")?.Value == "gboolean"
                        && !element.Attribute("throws").AsBool()
                    )
                    {
                        var paramElements = element
                            .Element(gi + "parameters")
                            .Elements(gi + "parameter");
                        if (
                            paramElements.Any(x => x.Attribute("direction").AsString("in") == "out")
                        )
                        {
                            name = "try_" + name;
                        }
                    }
                }

                // virtual method names get an "Do" prefix because they usually
                // have the same name as the invoker method
                if (element.Name == gi + "virtual-method")
                {
                    name = "do_" + name;
                }

                // add "Signal" suffix to signals since signal names often
                // conflict with method names
                if (element.Name == glib + "signal")
                {
                    name += "_signal";
                }

                // check various conditions where we might want camelCase
                var camelCase = false;
                var accessModifier = element.Attribute(gs + "access-modifiers");
                if (
                    accessModifier is not null
                    && (element.Name == gi + "field" || element.Name == gi + "constant")
                )
                {
                    camelCase = accessModifier.Value.Contains("private");
                }
                if (
                    element.Name == gi + "parameter"
                    || element.Name == gi + "instance-parameter"
                    || element.Name == gs + "error-parameter"
                )
                {
                    camelCase = true;
                }

                if (!element.Attribute(gs + "keep-name").AsBool())
                {
                    name = camelCase ? name.ToCamelCase() : name.ToPascalCase();
                }

                // C# identifiers can't start with a digit (e.g. GTK_LICENSE_0BSD)
                if (name.Length > 0 && char.IsAsciiDigit(name[0]))
                {
                    name = "_" + name;
                }

                element.SetAttributeValue(gs + "managed-name", name);
            }

            // can't have async constructors

            foreach (
                var element in document
                    .Descendants(gi + "constructor")
                    .Where(x =>
                        x.Attribute("name")?.Value is string name
                        && (
                            name.EndsWith("_async")
                            || name.EndsWith("_finish")
                            || x.Attribute(glib + "finish-func") is not null
                        )
                    )
                    .ToList()
            )
            {
                element.Name = gi + "function";
            }

            // abstract classes can't be instantiated, so their constructors
            // (which return an instance of a subclass, e.g.
            // gdk_texture_new_from_bytes()) are static methods

            foreach (
                var element in document
                    .Descendants(gi + "constructor")
                    .Where(x =>
                        x.Parent.Name == gi + "class" && x.Parent.Attribute("abstract").AsBool()
                    )
                    .ToList()
            )
            {
                element.Name = gi + "function";
            }

            // flag async methods

            // (async functions have a glib:finish-func attribute, and usually
            // an "_async" suffix)
            foreach (
                var element in document
                    .Descendants(gi + "method")
                    .Concat(document.Descendants(gi + "function"))
                    .Where(x =>
                        x.Attribute("name").AsString("").EndsWith("_async")
                        || x.Attribute(glib + "finish-func") is not null
                    )
            )
            {
                if (!element.Attribute(gs + "async").AsBool(true))
                {
                    // fixup file can set gs:async="0" to skip this automatic fixup
                    continue;
                }

                if (element.Attribute(gs + "pinvoke-only").AsBool())
                {
                    // ignore these too
                    continue;
                }

                var callbackElement = element
                    .Element(gi + "parameters")
                    .Elements(gi + "parameter")
                    .SingleOrDefault(x =>
                        x.Element(gi + "type")?.Attribute(c + "type").AsString()
                        == "GAsyncReadyCallback"
                    );
                if (callbackElement is null)
                {
                    // this doesn't fit the code generator async pattern
                    continue;
                }

                // The finish function: as specified in the fixup file, or by
                // the GIR (by name or C identifier), or else by its name.
                var asyncMethodName = element.Attribute("name").Value;
                XElement FindFinish(string name) =>
                    name is null
                        ? null
                        : element
                            .Parent.Elements(gi + "function")
                            .Concat(element.Parent.Elements(gi + "method"))
                            .SingleOrDefault(x =>
                                x.Attribute("name").AsString() == name
                                || x.Attribute(c + "identifier").AsString() == name
                            );
                var finishMethodElement = FindFinish(element.Attribute(gs + "async-finish")?.Value)
                    ?? FindFinish(element.Attribute(glib + "finish-func")?.Value)
                    ?? FindFinish(asyncMethodName.Replace("_async", "_finish"));

                if (finishMethodElement is null)
                {
                    // (not async then: the generator needs the finish function)
                    logger.LogWarning("missing finish function for {XPath}", element.GetXPath());
                    continue;
                }

                element.SetAttributeValue(gs + "async", "1");

                finishMethodElement.Name = element.Name;
                finishMethodElement.SetAttributeValue(gs + "pinvoke-only", "1");
                finishMethodElement.SetAttributeValue(gs + "finish", "1");

                // e.g. gtk_file_dialog_open() is OpenAsync()
                var managedName = element.Attribute(gs + "managed-name").Value;
                if (!managedName.EndsWith("Async", StringComparison.Ordinal))
                {
                    element.SetAttributeValue(gs + "managed-name", managedName + "Async");
                }

                // set/replace "async-finish" with managed name
                element.SetAttributeValue(
                    gs + "async-finish",
                    finishMethodElement.Attribute(gs + "managed-name").Value
                );
            }

            // flag ref methods

            var elementsWithRefMethod = document
                .Descendants(gi + "method")
                .Where(d =>
                    d.Attribute("name").Value == "ref"
                    && !d.Element(gi + "parameters").Elements(gi + "parameter").Any()
                );
            foreach (var element in elementsWithRefMethod)
            {
                element.SetAttributeValue(gs + "special-func", "ref");
                element.SetAttributeValue(gs + "pinvoke-only", "1");

                // change record to glib:boxed
                if (
                    element
                        .Ancestors(gi + "record")
                        .SingleOrDefault(x => x.Attribute(glib + "type-name") is not null)
                    is XElement recordElement
                )
                {
                    recordElement.Name = glib + "boxed";
                }
            }

            // flag unref methods

            var elementsWithUnrefMethod = document
                .Descendants(gi + "method")
                .Where(d =>
                    d.Attribute("name").Value == "unref"
                    && !d.Element(gi + "parameters").Elements(gi + "parameter").Any()
                );
            foreach (var element in elementsWithUnrefMethod)
            {
                element.SetAttributeValue(gs + "special-func", "unref");
                element.SetAttributeValue(gs + "pinvoke-only", "1");
            }

            // flag copy methods

            var elementsWithCopyMethod = document
                .Descendants(gi + "method")
                .Where(d =>
                    d.Attribute("name").Value == "copy"
                    && !d.Element(gi + "parameters").Elements(gi + "parameter").Any()
                    && !d.Ancestors(gi + "class").Any()
                    // (of a reference counted type, e.g. GtkBitset, a new
                    // reference is taken by ref, and copy is a method like
                    // any other)
                    && !d
                        .Parent.Elements(gi + "method")
                        .Any(x => x.Attribute(gs + "special-func")?.Value == "ref")
                );
            foreach (var element in elementsWithCopyMethod)
            {
                element.SetAttributeValue(gs + "special-func", "copy");
                element.SetAttributeValue(gs + "pinvoke-only", "1");

                // change record to glib:boxed
                if (
                    element
                        .Ancestors(gi + "record")
                        .SingleOrDefault(x => x.Attribute(glib + "type-name") is not null)
                    is XElement recordElement
                )
                {
                    recordElement.Name = glib + "boxed";
                }
            }

            // an opaque record with a GType, but without copy, ref, free or
            // unref functions (e.g. GdkEventSequence, an identifier), is
            // boxed too (copied and freed by its GType), not a struct, whose
            // size is not known (not one with a free function but without a
            // copy function, e.g. GskRenderReplay, whose GType is a pointer
            // type, which a copy by its GType would not copy, so that its
            // free function would free one that it doesn't own)

            static bool hasLifetimeFunctions(XElement record) =>
                record
                    .Elements(gi + "method")
                    .Any(m => (string)m.Attribute("name") is "copy" or "ref" or "free" or "unref")
                || record.Attribute("copy-function") is not null
                || record.Attribute("free-function") is not null
                || record.Attribute(glib + "ref-func") is not null
                || record.Attribute(glib + "unref-func") is not null;

            foreach (
                var recordElement in document
                    .Descendants(gi + "record")
                    .Where(x =>
                        x.Attribute(glib + "type-name") is not null
                        && (
                            (string)x.Attribute("opaque") == "1"
                            || (string)x.Attribute("disguised") == "1"
                        )
                        && !hasLifetimeFunctions(x)
                    )
                    .ToList()
            )
            {
                recordElement.Name = glib + "boxed";
            }

            // flag free methods

            var elementsWithFreeMethod = document
                .Descendants(gi + "method")
                .Where(d =>
                    d.Attribute("name").Value == "free"
                    && !d.Element(gi + "parameters").Elements(gi + "parameter").Any()
                    && !d.Ancestors(gi + "class").Any()
                );
            foreach (var element in elementsWithFreeMethod)
            {
                element.SetAttributeValue(gs + "special-func", "free");
                element.SetAttributeValue(gs + "pinvoke-only", "1");
            }

            // the functions that the GIR names, where they are not named like
            // above (e.g. pango_attribute_destroy() is the free-function of
            // PangoAttribute)

            foreach (
                var (attribute, specialFunc) in new[]
                {
                    (XName.Get("copy-function"), "copy"),
                    (XName.Get("free-function"), "free"),
                    (glib + "ref-func", "ref"),
                    (glib + "unref-func", "unref"),
                }
            )
            {
                foreach (
                    var type in document
                        .Descendants()
                        .Where(x => x.Attribute(attribute) is not null)
                        .ToList()
                )
                {
                    var methods = type.Elements(gi + "method").ToList();
                    // (ref and copy are alike, as are unref and free)
                    var alike = specialFunc switch
                    {
                        "copy" or "ref" => new[] { "copy", "ref" },
                        _ => new[] { "free", "unref" },
                    };
                    if (methods.Any(x => alike.Contains(x.Attribute(gs + "special-func")?.Value)))
                    {
                        continue;
                    }
                    var method = methods.SingleOrDefault(x =>
                        x.Attribute(c + "identifier")?.Value == type.Attribute(attribute).Value
                        && !x.Element(gi + "parameters").Elements(gi + "parameter").Any()
                    );
                    if (method is null)
                    {
                        continue;
                    }
                    method.SetAttributeValue(gs + "special-func", specialFunc);
                    method.SetAttributeValue(gs + "pinvoke-only", "1");
                    // (like above)
                    if (
                        specialFunc is "copy" or "ref"
                        && type.Name == gi + "record"
                        && type.Attribute(glib + "type-name") is not null
                    )
                    {
                        type.Name = glib + "boxed";
                    }
                }
            }

            // flag compare methods

            var elementsWithCompareFunction = document
                .Descendants(gi + "method")
                .Where(d =>
                    d.Attribute("name").Value == "compare"
                    && d.Element(gi + "parameters").Elements(gi + "parameter").Count() == 1
                );
            foreach (var element in elementsWithCompareFunction)
            {
                element.SetAttributeValue(gs + "special-func", "compare");
                // convert to function
                element.Name = gi + "function";
                element.Element(gi + "parameters").Element(gi + "instance-parameter").Name =
                    gi + "parameter";
            }

            // flag hash methods

            foreach (
                var element in document
                    .Descendants(gi + "method")
                    .Where(d =>
                        d.Attribute("name").Value == "hash"
                        && !d.Element(gi + "parameters").Elements(gi + "parameter").Any()
                        && d.Element(gi + "return-value")
                            ?.Element(gi + "type")
                            ?.Attribute("name")
                            ?.Value == "guint"
                    )
            )
            {
                if (!element.Attribute(gs + "hash").AsBool(true))
                {
                    continue;
                }

                element.SetAttributeValue(gs + "hash", 1);

                // change stuff to override built-in .NET method
                element.SetAttributeValue(gs + "managed-name", "GetHashCode");
                element
                    .Element(gi + "return-value")
                    .Element(gi + "type")
                    .SetAttributeValue(gs + "managed-name", typeof(int));
            }

            // flag equal methods

            foreach (
                var element in document
                    .Descendants(gi + "method")
                    .Where(d =>
                        d.Attribute("name").Value == "equal"
                        && d.Element(gi + "parameters").Elements(gi + "parameter").Count() == 1
                        && d.Element(gi + "return-value")
                            ?.Element(gi + "type")
                            ?.Attribute("name")
                            ?.Value == "gboolean"
                    )
            )
            {
                if (!element.Attribute(gs + "equal").AsBool(true))
                {
                    continue;
                }

                element.SetAttributeValue(gs + "equal", 1);

                // change name to match IEquatable<T> built-in .NET method
                element.SetAttributeValue(gs + "managed-name", "Equals");
            }

            // flag to_string methods

            var elementsWithToStringFunction = document
                .Descendants(gi + "method")
                .Where(d =>
                    d.Attribute("name").Value == "to_string"
                    && !d.Element(gi + "parameters").Elements(gi + "parameter").Any()
                );
            foreach (var element in elementsWithToStringFunction)
            {
                if (element.Attribute(gs + "to-string") is not null)
                {
                    continue;
                }
                element.SetAttributeValue(gs + "to-string", "1");
            }

            // flag extension methods

            var elementNamesThatRequireExtensionMethods = new[]
            {
                gi + "enumeration",
                gi + "bitfield",
                gi + "interface",
                gs + "static-class",
            };

            foreach (
                var element in document
                    .Descendants(gi + "method")
                    .Where(e => elementNamesThatRequireExtensionMethods.Contains(e.Parent.Name))
            )
            {
                element.SetAttributeValue(gs + "extension-method", "1");
            }

            // add is-pointer attribute to pointer types

            var typeElements = document.Descendants(gi + "type");
            foreach (var element in typeElements)
            {
                if (element.Parent.Name == gi + "array")
                {
                    // all arrays are pointers
                    element.Parent.SetAttributeValue(gs + "is-pointer", "1");
                }

                if (element.Attribute(gs + "is-pointer") is not null)
                {
                    // don't overwrite existing values
                    continue;
                }

                // special base types
                var name = element.Attribute("name").AsString();
                if (name == "utf8" || name == "filename" || name == "bytestring")
                {
                    element.SetAttributeValue(gs + "is-pointer", "1");
                    continue;
                }

                // https://gitlab.gnome.org/GNOME/gobject-introspection/-/blob/master/girepository/girparser.c
                var pointerDepth = 0;
                var cType = element.Attribute(c + "type").AsString();
                if (cType is not null)
                {
                    pointerDepth += cType.Count(x => x == '*');
                    if (
                        cType.StartsWith("gpointer", StringComparison.Ordinal)
                        || cType.StartsWith("gconstpointer", StringComparison.Ordinal)
                    )
                    {
                        pointerDepth++;
                    }
                }
                else if (element.Ancestors(glib + "signal").Any())
                {
                    // signal parameters don't have c:type for non-basic types for some reason
                    pointerDepth++;
                }

                if (
                    element.Parent.Name == gi + "parameter"
                    && element.Parent.Attribute("direction").AsString("in") != "in"
                )
                {
                    pointerDepth--;
                }

                // TODO: need to handle disguised structs. This probably means
                // resolving is-pointer later since the type may not be defined
                // in the GIR XML.
                if (pointerDepth > 0)
                {
                    element.SetAttributeValue(gs + "is-pointer", "1");
                }
            }

            // add skip attribute for bool return values on functions that throw

            foreach (
                var element in document
                    .Descendants(gi + "return-value")
                    .Where(x =>
                        x.Element(gi + "type")?.Attribute("name").AsString() == "gboolean"
                        && x.Parent.Attribute("throws").AsBool()
                    )
            )
            {
                if (element.Attribute("skip") is not null)
                {
                    continue;
                }
                element.SetAttributeValue("skip", "1");
            }

            // set a value for parameters without direction attribute

            foreach (
                var element in document
                    .Descendants(gi + "parameter")
                    .Concat(document.Descendants(gi + "instance-parameter"))
                    .Concat(document.Descendants(gi + "return-value"))
                    .Where(x => x.Attribute("direction") is null)
            )
            {
                element.SetAttributeValue("direction", "in");
            }

            // make all cancellable parameters have default value

            foreach (
                var element in document
                    .Descendants(gi + "parameter")
                    .Where(x =>
                        x.Element(gi + "type")?.Attribute(c + "type")?.Value == "GCancellable*"
                        && x.Attribute("nullable").AsBool()
                    )
            )
            {
                element.SetAttributeValue(gs + "default", "null");
            }

            // remove closure attribute from user data parameters in methods and functions

            foreach (
                var element in document
                    .Descendants(gi + "parameter")
                    .Where(x =>
                        (
                            x.Parent.Parent.Name == gi + "method"
                            || x.Parent.Parent.Name == gi + "function"
                        )
                        && x.Attribute("closure") is not null
                        && x.Element(gi + "type")?.Attribute("name")?.AsString() == "gpointer"
                    )
            )
            {
                element.Attribute("closure").Remove();
            }

            // add managed-parameters element

            foreach (var element in document.Descendants(gi + "parameters"))
            {
                var managedParametersElement = new XElement(gs + "managed-parameters");
                foreach (var managedParameterElement in element.EnumerateManagedParameters())
                {
                    managedParametersElement.Add(new XElement(managedParameterElement));
                }
                element.Parent.Add(managedParametersElement);
            }

            // flag getters as properties

            var getters = document
                .Descendants()
                .Where(d =>
                    (d.Name == gi + "function" || d.Name == gi + "method")
                    && !d.Attribute(gs + "pinvoke-only").AsBool()
                    && (
                        d.Attribute("name").Value.StartsWith("get_", StringComparison.Ordinal)
                        || d.Attribute("name").Value.StartsWith("is_", StringComparison.Ordinal)
                        // the getter of a GObject property whose method would
                        // have the name of the property (e.g. gtk_widget_has_focus()
                        // of "has-focus")
                        || (
                            d.Attribute(glib + "get-property")?.Value is string property
                            && property.ToPascalCase() == d.Attribute(gs + "managed-name")?.Value
                        )
                    )
                    && (
                        d.Element(gs + "managed-parameters") is null
                        || !d.Element(gs + "managed-parameters").Elements(gi + "parameter").Any()
                    )
                    // not ones that return nothing (e.g. gtk_print_operation_get_error()
                    // only throws), also in C# (the gboolean of a function that throws)
                    && d.Element(gi + "return-value")
                        ?.Element(gi + "type")
                        ?.Attribute("name")
                        ?.Value != "none"
                    && d.Element(gi + "return-value")?.Attribute("skip").AsBool() != true
                );
            foreach (var element in getters.ToList())
            {
                var methodName = element.Attribute(gs + "managed-name").Value;
                var propertyName = methodName;
                var isGet = element
                    .Attribute("name")
                    .Value.StartsWith("get_", StringComparison.Ordinal);
                if (isGet)
                {
                    // drop the Get prefix, but not the Is
                    propertyName = propertyName[3..];
                }

                // Getters of interfaces (extension methods) become extension
                // properties, except:
                // - where the interface has a member of that name (e.g. a
                //   GObject property that classes implementing the interface
                //   must implement, or a static function), which would hide
                //   the property
                // - getters that return a new reference (e.g. IFile.GetParent()),
                //   which a property would hide
                // Other extension methods (e.g. of System.Text.Rune, which
                // has methods of the same names) stay methods.
                if (
                    element.Attribute(gs + "extension-method").AsBool()
                    && (
                        element.Parent.Name != gi + "interface"
                        || element
                            .Parent.Elements()
                            .Any(x =>
                                x != element
                                && x.Attribute(gs + "managed-name")?.Value == propertyName
                            )
                        || ReturnsNewReference(element)
                    )
                )
                {
                    continue;
                }

                if (!isGet)
                {
                    // In this case, the name starts with "Is" (or e.g. "Has"), so add "Get"
                    // prefix to managed name of getter so that it doesn't
                    // conflict with the property name.
                    methodName = "Get" + methodName;
                    element.SetAttributeValue(gs + "managed-name", methodName);
                }

                // avoid conflict with object.GetType()
                if (element.Attribute(gs + "managed-name").AsString() == "GetType")
                {
                    element.Attribute(gs + "managed-name").SetValue("GetType_");
                }

                // create a new <gs:managed-property> element
                var propertyElement = new XElement(element) { Name = gs + "managed-property" };
                propertyElement.SetAttributeValue(gs + "managed-name", propertyName);
                propertyElement.SetAttributeValue(c + "identifier", null);
                element.AddBeforeSelf(propertyElement);

                element.SetAttributeValue(gs + "property-getter-for", propertyName);
                element.SetAttributeValue(gs + "access-modifiers", "private");
            }

            // flag setters as properties (if there is a matching getter only)

            var setters = document
                .Descendants()
                .Where(d =>
                    (d.Name == gi + "function" || d.Name == gi + "method")
                    && !d.Attribute(gs + "pinvoke-only").AsBool()
                    && d.Attribute("name").Value.StartsWith("set_", StringComparison.Ordinal)
                    && d.Element(gi + "return-value")
                        ?.Element(gi + "type")
                        ?.Attribute("name")
                        .AsString("none") == "none"
                    && d.Element(gs + "managed-parameters") is not null
                    && d.Element(gs + "managed-parameters").Elements(gi + "parameter").Count() == 1
                );
            foreach (var element in setters)
            {
                var name = element.Attribute(gs + "managed-name").Value;
                // drop the Set prefix
                name = name[3..];
                var matchingGetter = element
                    .Parent.Elements(element.Name)
                    .SingleOrDefault(e =>
                        e.Attribute(gs + "property-getter-for").AsString() == name
                    );

                if (matchingGetter is null)
                {
                    // try property with "Is" prefix
                    name = $"Is{name}";
                    matchingGetter = element
                        .Parent.Elements(element.Name)
                        .SingleOrDefault(e =>
                            e.Attribute(gs + "property-getter-for").AsString() == name
                        );
                }

                if (matchingGetter is null)
                {
                    // we don't want set-only properties
                    continue;
                }
                var returnValue = matchingGetter.Element(gi + "return-value");
                var getterReturnType = returnValue.Element(gi + "type")
                    ?? returnValue.Element(gi + "array");
                var getterReturnTypeName = getterReturnType.Attribute("name")?.Value;
                var setterParameter = element
                    .Element(gs + "managed-parameters")
                    .Element(gi + "parameter");
                var setterParameterType = setterParameter.Element(gi + "type")
                    ?? setterParameter.Element(gi + "array");
                var setterParameterTypeName = setterParameterType.Attribute("name")?.Value;
                if (
                    getterReturnTypeName != setterParameterTypeName
                    // (UTF-8 bytes, whose array has no name, as another array)
                    || setterParameter.Attribute(gs + "utf8-length") is not null
                )
                {
                    // this isn't the setter if the types don't match
                    continue;
                }
                // TODO: should store access-modifiers in property if different
                // than getter before overwriting
                element.SetAttributeValue(gs + "property-setter-for", name);
                element.SetAttributeValue(gs + "access-modifiers", "private");
            }

            // setters that the GIR names (e.g. gtk_image_set_from_gicon() for
            // "gicon"), if they were not found by name

            foreach (var property in document.Descendants(gi + "property").ToList())
            {
                var getterName = property.Attribute("getter")?.Value;
                var setterName = property.Attribute("setter")?.Value;
                if (getterName is null || setterName is null)
                {
                    continue;
                }
                var methods = property.Parent.Elements(gi + "method").ToList();
                var getter = methods.SingleOrDefault(x =>
                    x.Attribute("name")?.Value == getterName
                    && x.Attribute(gs + "property-getter-for") is not null
                );
                if (getter is null)
                {
                    continue;
                }
                var propertyName = getter.Attribute(gs + "property-getter-for").Value;
                if (
                    methods.Any(x => x.Attribute(gs + "property-setter-for")?.Value == propertyName)
                )
                {
                    continue;
                }
                var setter = methods.SingleOrDefault(x =>
                    x.Attribute("name")?.Value == setterName
                    && !x.Attribute(gs + "pinvoke-only").AsBool()
                    && x.Attribute(gs + "property-setter-for") is null
                );
                // like the setters found by name: no return value, and one
                // parameter of the type of the getter
                var parameters = setter
                    ?.Element(gs + "managed-parameters")
                    ?.Elements(gi + "parameter")
                    .ToList();
                if (
                    setter is null
                    || setter
                        .Element(gi + "return-value")
                        ?.Element(gi + "type")
                        ?.Attribute("name")
                        ?.Value != "none"
                    || parameters?.Count != 1
                )
                {
                    continue;
                }
                var getterReturnValue = getter.Element(gi + "return-value");
                var getterType = (
                    getterReturnValue.Element(gi + "type")
                    ?? getterReturnValue.Element(gi + "array")
                )
                    ?.Attribute("name")
                    ?.Value;
                var setterType = (
                    parameters[0].Element(gi + "type") ?? parameters[0].Element(gi + "array")
                )
                    ?.Attribute("name")
                    ?.Value;
                if (
                    getterType != setterType
                    // (UTF-8 bytes, whose array has no name, as another array)
                    || parameters[0].Attribute(gs + "utf8-length") is not null
                )
                {
                    continue;
                }
                setter.SetAttributeValue(gs + "property-setter-for", propertyName);
                setter.SetAttributeValue(gs + "access-modifiers", "private");
            }

            // merge GObject properties with the managed property of their
            // getter, or fix conflicting property names

            foreach (var element in document.Descendants(gi + "property"))
            {
                var managedName = element.Attribute(gs + "managed-name").Value;
                var getter = element.Attribute("getter")?.Value;
                // the managed property of the getter may have another name
                // (e.g. IsClosed for "closed")
                var managedPropertyElement = (
                    getter is null
                        ? null
                        : element
                            .Parent.Elements(gs + "managed-property")
                            .SingleOrDefault(x => x.Attribute("name").Value == getter)
                )
                    ?? element
                        .Parent.Elements(gs + "managed-property")
                        .SingleOrDefault(x =>
                            x.Attribute(gs + "managed-name").Value == managedName
                        );
                if (managedPropertyElement is null)
                {
                    continue;
                }
                if (getter is not null && getter == managedPropertyElement.Attribute("name").Value)
                {
                    // one C# property that uses the C getter (and setter)
                    // and is known as the GObject property
                    managedPropertyElement.SetAttributeValue(
                        gs + "gobject-property",
                        element.Attribute("name").Value
                    );
                    element.SetAttributeValue(gs + "merged", "1");
                    continue;
                }
                element.SetAttributeValue(gs + "managed-name", managedName + "_");
            }
        }

        /// <summary>
        /// Tests if a function returns a new reference to an object (or
        /// boxed value), which the caller must release.
        /// </summary>
        static bool ReturnsNewReference(XElement function)
        {
            var returnValue = function.Element(gi + "return-value");
            if (returnValue?.Attribute("transfer-ownership")?.Value != "full")
            {
                return false;
            }
            // strings are copied, so they are not references
            var type = returnValue.Element(gi + "type")?.Attribute("name")?.Value;
            return type is not null && type != "utf8" && type != "filename";
        }

        /// <summary>
        /// Runs some tests to validate the XML before trying to use it
        /// </summary>
        /// <returns>The validate.</returns>
        /// <param name="doc">Document.</param>
        public static void Validate(this XDocument doc)
        {
            foreach (
                var e in doc.Descendants().Where(d => ElementsThatDefineAType.Contains(d.Name))
            )
            {
                if (e.Attribute("name") is null)
                {
                    logger.LogWarning("Missing name attribute at {XPath}", e.GetXPath());
                }
                if (e.Attribute(gs + "managed-name") is null)
                {
                    logger.LogWarning("Missing gs:managed-name attribute at {XPath}", e.GetXPath());
                }
            }

            foreach (
                var e in doc.Descendants(gi + "namespace")
                    .Elements(gi + "constant")
                    .Where(x => !x.IsSkipped())
            )
            {
                logger.LogWarning("Unused constant at {XPath}", e.GetXPath());
            }
            foreach (
                var e in doc.Descendants(gi + "namespace")
                    .Elements(gi + "function")
                    .Where(x => !x.IsSkipped())
            )
            {
                logger.LogWarning("Unused function at {XPath}", e.GetXPath());
            }
        }

        /// <summary>
        /// Gets the GIRs included by this one (aka dependencies).
        /// </summary>
        public static IEnumerable<string> GetIncludes(this XDocument doc)
        {
            foreach (var element in doc.Descendants(gi + "include"))
            {
                yield return $"{element.Attribute("name").Value}-{element.Attribute("version").Value}";
            }
        }

        /// <summary>
        /// Enumerates the 'parameter' child elements of a 'parameters' element,
        /// filtering and sorting them for use in managed code.
        /// </summary>
        /// <remarks>
        /// Parameters that are closure, destory and array length arguments are
        /// omitted. The elements are reordered so that any parameter with a
        /// default value is moved to the end.
        /// </remarks>
        /// <returns>The parameter elements.</returns>
        /// <param name="parameters">A 'parameters' element.</param>
        static IEnumerable<XElement> EnumerateManagedParameters(this XElement parameters)
        {
            if (parameters.Name != gi + "parameters")
            {
                throw new ArgumentException("Requires <parameters> element.", nameof(parameters));
            }

            var list = parameters.Elements(gi + "parameter").ToList();

            // hide parameters that are handled internally

            var indexesToRemove = new List<int>();
            var isMethod = parameters.Parent.Name == gi + "method";
            // (the length in bytes of a string, see gs:utf8-length, which is
            // an array with a length unless managed code implements it)
            indexesToRemove.AddRange(
                list.Where(p =>
                        p.Attribute(gs + "utf8-length") is not null
                        && p.Element(gi + "array") is null
                    )
                    .Select(p =>
                        list.FindIndex(x =>
                            x.Attribute("name").AsString() == p.Attribute(gs + "utf8-length").Value
                        )
                    )
            );
            // Closure args are tricky. Most of the time, the "closure" attribute
            // is on the callback argument. But, sometimes the user data argument
            // is annotated with (closure) or (closure <func>), in which case it
            // will also have a "closure" attribute. We don't want to expose the
            // user data args as a managed parameter but not accidentally hide
            // the callback parameter.
            //
            // This should be read as: remove parmeters at indexes specified by
            // closure attributes that are either callbacks (!= gpointer) or
            // user data args that point to themselves (== i).
            indexesToRemove.AddRange(
                list.Where(
                        (p, i) =>
                            p.GetClosureIndex() >= 0
                            && (
                                p.Element(gi + "type").Attribute("name")?.Value != "gpointer"
                                || p.GetClosureIndex(isMethod) == i
                            )
                    )
                    .Select(p => p.GetClosureIndex())
            );
            indexesToRemove.AddRange(
                list.Where(p =>
                        p.GetDestroyIndex() >= 0
                        && p.Element(gi + "type").Attribute("name")?.Value != "DestroyNotify"
                    )
                    .Select(p => p.GetDestroyIndex())
            );
            indexesToRemove.AddRange(
                list.Where(p => p.GetLengthIndex() >= 0).Select(p => p.GetLengthIndex())
            );
            indexesToRemove.AddRange(
                list.Where(p =>
                        p.Element(gi + "type")?.Attribute(c + "type")?.Value
                        == "GAsyncReadyCallback"
                    )
                    .Where(p => p.Parent.Parent.Attribute(gs + "async").AsBool())
                    .Select(p => list.IndexOf(p))
            );
            var returnValueElement = parameters.Parent.Element(gi + "return-value");
            if (returnValueElement.GetClosureIndex() >= 0)
            {
                indexesToRemove.Add(returnValueElement.GetClosureIndex());
            }
            if (returnValueElement.GetDestroyIndex() >= 0)
            {
                indexesToRemove.Add(returnValueElement.GetDestroyIndex());
            }
            if (returnValueElement.GetLengthIndex() >= 0)
            {
                indexesToRemove.Add(returnValueElement.GetLengthIndex());
            }
            list = list.Where((p, i) => !indexesToRemove.Contains(i)).ToList();

            // reorder the parameters to that those with default values are at
            // the end and params are at the very end

            list = list.Where(p =>
                    p.Attribute(gs + "default") is null && p.Attribute(gs + "params") is null
                )
                .Union(
                    list.Where(p =>
                        p.Attribute(gs + "default") is not null
                        && p.Attribute(gs + "params") is null
                    )
                )
                .Union(list.Where(p => p.Attribute(gs + "params") is not null))
                .ToList();

            // In the GObject type system, enums and interfaces can have methods.
            // This is not allowed directly in C#, but it can be made to work
            // using extension methods, in which case we will need the instance
            // parameter. Otherwise, the instance parameter is skipped.

            if (
                parameters.Parent.Attribute(gs + "extension-method").AsBool()
                || parameters.Parent.Name == glib + "signal"
            )
            {
                var instanceParameter = parameters.Element(gi + "instance-parameter");
                if (instanceParameter is not null)
                {
                    list.Insert(0, instanceParameter);
                }
            }

            return list;
        }

        private static bool IsAllowedInFixedSizeBuffers(this string cType)
        {
            // see https://docs.microsoft.com/en-us/dotnet/csharp/programming-guide/unsafe-code-pointers/fixed-size-buffers
            // intptr/uintptr, clong/culong, nint/nuint are not allowed
            return cType switch
            {
                "gchar" or "guchar" => true,
                "gshort" or "gushort" => true,
                "gint" or "guint" => true,
                "gint8" or "guint8" => true,
                "gint16" or "guint16" => true,
                "gint32" or "guint32" => true,
                "gint64" or "guint64" => true,
                "gdouble" or "gfloat" => true,
                _ => false,
            };
        }

        public static IEnumerable<XName> ElementsThatDefineAType
        {
            get
            {
                yield return gi + "alias";
                yield return gi + "bitfield";
                yield return gi + "callback";
                yield return gi + "class";
                yield return gi + "enumeration";
                yield return gi + "interface";
                yield return gi + "record";
                yield return gi + "union";
                yield return gs + "static-class";
            }
        }

        public static string GetXPath(this XElement element)
        {
            ArgumentNullException.ThrowIfNull(element);

            var builder = new StringBuilder();
            foreach (var e in element.AncestorsAndSelf().Reverse())
            {
                builder.Append('/');
                var prefix = e.GetPrefixOfNamespace(e.Name.Namespace);
                if (string.IsNullOrEmpty(prefix))
                {
                    prefix = "gi";
                }
                builder.Append(prefix);
                builder.Append(':');
                builder.Append(e.Name.LocalName);
                var nameAttr = e.Attribute("name")?.Value;
                if (nameAttr is not null)
                {
                    builder.AppendFormat("[@name='{0}']", nameAttr);
                }
            }

            return builder.ToString();
        }

        public static bool AsBool(this XAttribute attr, bool defaultValue = false)
        {
            if (attr is null)
            {
                return defaultValue;
            }
            return attr.Value != "0";
        }

        public static int AsInt(this XAttribute attr, int defaultValue = 0)
        {
            if (attr is null)
            {
                return defaultValue;
            }
            return int.Parse(attr.Value);
        }

        public static string AsString(this XAttribute attr, string defaultValue = null)
        {
            if (attr is null)
            {
                return defaultValue;
            }
            return attr.Value;
        }

        public static Transfer AsTransfer(this XAttribute attribute, string defaultValue)
        {
            return (attribute?.Value ?? defaultValue) switch
            {
                "none" => Transfer.None,
                "container" => Transfer.Container,
                "full" => Transfer.Full,
                _ => throw new ArgumentException("Unknown transfer-ownership type"),
            };
        }

        public static EmissionStage ToEmissionStage(this XAttribute attribute)
        {
            return attribute.Value switch
            {
                "first" => EmissionStage.First,
                "last" => EmissionStage.Last,
                "cleanup" => EmissionStage.Cleanup,
                _ => throw new ArgumentException("Unknown when value", nameof(attribute)),
            };
        }

        public static string ToPascalCase(this string str)
        {
            if (str is null)
            {
                return null;
            }

            if (str.Contains('_') || str.Contains('-'))
            {
                var words = str.Split('_', '-').Select(w => w.ToPascalCase());
                str = string.Join("", words);
            }
            else
            {
                if (string.Equals(str, str.ToUpperInvariant(), StringComparison.Ordinal))
                {
                    str = str.ToLower();
                }
                str =
                    ((str.Length > 0) ? str[..1].ToUpper() : "")
                    + ((str.Length > 1) ? str[1..] : "");
            }

            return str;
        }

        public static string ToCamelCase(this string str)
        {
            if (str is null)
            {
                return null;
            }
            str = str.ToPascalCase();
            str = ((str.Length > 0) ? str[..1].ToLower() : "") + ((str.Length > 1) ? str[1..] : "");
            if (ParseToken(str).IsReservedKeyword())
            {
                str = "@" + str;
            }
            return str;
        }

        public static string ToSnakeCase(this string str)
        {
            if (str is null)
            {
                return null;
            }

            str = Regex.Replace(str, @"[A-Z]", m => $"_{m.Value.ToLowerInvariant()}")[1..];

            return str;
        }

        // Thanks, http://stackoverflow.com/a/3584742/1976323
        static XElement ParseElement(string xml)
        {
            var context = new XmlParserContext(null, Manager, null, XmlSpace.None);
            var reader = XmlReader.Create(new StringReader(xml), null, context);
            return XElement.Load(reader);
        }

        // YAML data structures

#pragma warning disable CS0649
        public abstract class Command { }

        public class AddElement : Command
        {
            public string Xml { get; set; }
            public string Xpath { get; set; }
        }

        public class SetAttribute : Command
        {
            public string Name { get; set; }
            public string Value { get; set; }
            public string Xpath { get; set; }
        }

        public class ChangeAttribute : Command
        {
            public string Name { get; set; }
            public string Regex { get; set; }
            public string Replace { get; set; }
            public string Xpath { get; set; }
        }

        public class ChangeElement : Command
        {
            public string NewName { get; set; }
            public string Xpath { get; set; }
        }

        public class MoveElement : Command
        {
            public string Xpath { get; set; }
            public string NewParentXpath { get; set; }
        }

        public class RemoveElement : Command
        {
            public string Xpath { get; set; }
        }

        /// <summary>
        /// Allowlist of top-level namespace elements (by GIR name) to generate.
        /// When present, every other top-level element is implicitly
        /// introspectable="0". Applied before all other commands.
        /// </summary>
        public class Generate : Command
        {
            public List<string> Names { get; set; } = [];
        }
#pragma warning restore CS0649
    }
}
