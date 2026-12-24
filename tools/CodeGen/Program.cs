// SPDX-License-Identifier: MIT
// Copyright (c) 2015-2021 David Lechner <david@lechnology.com>

using System;
using System.CommandLine;
using System.IO;
using System.Linq;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using GISharp.CodeGen.Gir;
using GISharp.CodeGen.Syntax;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.Extensions.Logging;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;
using static Microsoft.CodeAnalysis.CSharp.SyntaxKind;
using Generic = System.Collections.Generic;

namespace GISharp.CodeGen
{
    class Program
    {
        private const string createFixupCommandName = "create-fixup";
        private const string generateCommandName = "generate";

        public static int Main(string[] args)
        {
            var projectOption = new Option<string>("--project", "-p")
            {
                Description = "The project directory or .csproj file, e.g. src/Lib/GLib-2.0",
                Required = true,
            };

            var girDirOption = new Option<DirectoryInfo>("--gir-dir", "-g")
            {
                Description = "The directory where the .gir file is located",
            };

            var forceOption = new Option<bool>("--force", "-f")
            {
                Description = "Replace the existing fixup file",
            };

            var debugOption = new Option<bool>("--debug")
            {
                Description = "Enable debug logging",
                Recursive = true,
            };

            var createFixupCommand = new Command(
                createFixupCommandName,
                "Create a new gir-fixup/_default.yml file for a project"
            )
            {
                projectOption,
                girDirOption,
                forceOption,
            };
            createFixupCommand.SetAction(r =>
                Run(
                    createFixupCommandName,
                    r.GetValue(projectOption)!,
                    r.GetValue(girDirOption),
                    r.GetValue(forceOption),
                    r.GetValue(debugOption)
                )
            );

            var generateCommand = new Command(
                generateCommandName,
                "Generate .cs and .xmldoc files for a project"
            )
            {
                projectOption,
                girDirOption,
            };
            generateCommand.SetAction(r =>
                Run(
                    generateCommandName,
                    r.GetValue(projectOption)!,
                    r.GetValue(girDirOption),
                    false,
                    r.GetValue(debugOption)
                )
            );

            var rootCommand = new RootCommand("GISharp code generator")
            {
                createFixupCommand,
                generateCommand,
                debugOption,
            };

            var code = rootCommand.Parse(args).Invoke();
            // flush logs
            Globals.LoggerFactory.Dispose();
            Console.Out.Flush();
            Console.Error.Flush();
            return code;
        }

        sealed class MissingIncludeException(string message) : Exception(message);

        /// <summary>
        /// Finds a .gir file by repository name (e.g. "Cairo-1.0"). The lookup
        /// is case-insensitive since some file names differ in case from the
        /// namespace (e.g. cairo-1.0.gir).
        /// </summary>
        private static string FindGirFile(DirectoryInfo girDir, string repositoryName)
        {
            var fileName = repositoryName + ".gir";
            var dirs = girDir is not null
                ? new[] { girDir.FullName }
                : new[] { Freedesktop.Xdg.BaseDirectory.DataHome }
                    .Concat(Freedesktop.Xdg.BaseDirectory.DataDirs)
                    .Select(d => Path.Combine(d, "gir-1.0"));

            foreach (var dir in dirs.Where(Directory.Exists))
            {
                // prefer an exact match so the result doesn't depend on enumeration order
                var exact = Path.Combine(dir, fileName);
                if (File.Exists(exact))
                {
                    return exact;
                }

                var match = Directory
                    .EnumerateFiles(dir, "*.gir")
                    .FirstOrDefault(f =>
                        string.Equals(
                            Path.GetFileName(f),
                            fileName,
                            StringComparison.OrdinalIgnoreCase
                        )
                    );
                if (match is not null)
                {
                    return match;
                }
            }

            return Path.Combine(girDir?.FullName ?? "gir-1.0", fileName);
        }

        /// <summary>
        /// Finds a project directory by repository name. The lookup is
        /// case-insensitive (e.g. the cairo-1.0 include is the Cairo-1.0
        /// project), preferring an exact match.
        /// </summary>
        private static string FindProjectDirectory(string parent, string repositoryName)
        {
            var exact = Path.Combine(parent, repositoryName);
            if (Directory.Exists(exact) || !Directory.Exists(parent))
            {
                return exact;
            }
            return Directory
                .EnumerateDirectories(parent)
                .FirstOrDefault(d =>
                    string.Equals(
                        Path.GetFileName(d),
                        repositoryName,
                        StringComparison.OrdinalIgnoreCase
                    )
                )
                ?? exact;
        }

        private static int Run(
            string command,
            string project,
            DirectoryInfo girDir,
            bool force,
            bool debug
        )
        {
            Globals.EnableDebugLogging = debug;
            var logger = Globals.LoggerFactory.CreateLogger("Main");

            // resolve the project given by the --project option

            // If the --project argument is a directory, find the .csproj inside
            if (Directory.Exists(project))
            {
                project = Directory.EnumerateFiles(project, "*.csproj").FirstOrDefault() ?? project;
            }

            if (!File.Exists(project))
            {
                logger.LogError("Failed to find project: {Project}", project);
                return 1;
            }

            var projectFilePath = Path.GetFullPath(project);
            var repositoryName = Path.GetFileNameWithoutExtension(projectFilePath);
            var girFilePath = FindGirFile(girDir, repositoryName);

            // load the GIR XML file

            logger.LogInformation("Loading GIR XML file '{Path}'...", girFilePath);
            XDocument girXml;

            try
            {
                girXml = XDocument.Load(girFilePath);
            }
            catch (Exception ex)
            {
                logger.LogError("Failed to load GIR XML: {ExceptionMessage}", ex.Message);
                return 1;
            }

            // load the gir-fixup/*.yml files

            var projectDirPath = Path.GetDirectoryName(projectFilePath);
            var fixupDirPath = Path.Combine(projectDirPath, "gir-fixup");
            var defaultFixupFilePath = Path.Combine(fixupDirPath, "_default.yml");
            var defaultFixupFileExists = File.Exists(defaultFixupFilePath);

            // for most commands, we need an existing fixup file
            if (command != createFixupCommandName && !defaultFixupFileExists)
            {
                logger.LogError(
                    "gir-fixup/_default.yml does not exist. Create it using create-fixup command."
                );
                return 1;
            }
            // for the create-fixup command, we want to make sure we aren't overwriting an existing file
            else if (command == createFixupCommandName == !force && defaultFixupFileExists)
            {
                logger.LogError(
                    "gir-fixup/_default.yml already exists in project. Use --force to overwrite."
                );
                return 1;
            }

            // Handle the create-fixup command

            if (command == createFixupCommandName)
            {
                logger.LogInformation("Generating '{Path}'", defaultFixupFilePath);
                try
                {
                    Directory.CreateDirectory(fixupDirPath);
                    using var writer = new StreamWriter(defaultFixupFilePath);
                    girXml.GenerateFixupFile(writer);
                }
                catch (Exception ex)
                {
                    logger.LogError("Failed to create fixup file: {ExceptionMessage}", ex.Message);
                    return 1;
                }
                return 0;
            }

            // Parse the fixup file

            logger.LogInformation($"Loading fixup file(s)...");
            var commands = new Generic.List<Fixup.Command>();

            // Order matters: _default.yml first, then the rest in a stable
            // (ordinal) order. Directory enumeration order is filesystem-specific.
            var fixupFiles = Directory
                .EnumerateFiles(fixupDirPath, "*.yml")
                .OrderBy(f => Path.GetFileName(f) == "_default.yml" ? 0 : 1)
                .ThenBy(f => Path.GetFileName(f), StringComparer.Ordinal);

            foreach (var file in fixupFiles)
            {
                try
                {
                    using var reader = new StreamReader(file);
                    commands.AddRange(Fixup.Parse(reader));
                }
                catch (Exception ex)
                {
                    logger.LogError(
                        "Fixup file error: {ExceptionMessage} in '{Path}'",
                        ex.Message,
                        file
                    );
                    return 1;
                }
            }

            // Apply the fixups to the GIR XML

            logger.LogInformation("Applying fixup data...");

            var misses = girXml.ApplyFixup(commands);
            if (misses > 0)
            {
                // the GIR changed, so a fixup may silently do nothing
                logger.LogError("{Count} fixup(s) matched nothing; update or remove them", misses);
                return 1;
            }
            girXml.ApplyBuiltinFixup();
            girXml.Validate();

            logger.LogInformation("Writing fixed up GIR XML...");

            girXml.Save(Path.Join(projectDirPath, "gir.xml"));

            logger.LogInformation("Resolving references...");

            // load the .gir files from the dependencies

            // includes form a graph with shared dependencies (e.g. most of
            // them include GLib), so load each one only once
            var loadedIncludes = new Generic.HashSet<string>(StringComparer.Ordinal);

            void resolveReferences(XDocument doc)
            {
                foreach (var include in doc.GetIncludes())
                {
                    if (!loadedIncludes.Add(include))
                    {
                        continue;
                    }
                    var includePath = Path.Combine(
                        FindProjectDirectory(Path.Combine(projectDirPath, ".."), include),
                        "gir.xml"
                    );
                    XDocument includeRepository;
                    if (File.Exists(includePath))
                    {
                        includeRepository = XDocument.Load(includePath);
                    }
                    else
                    {
                        // Dependency without a GISharp project (e.g. freetype2-2.0):
                        // use the system .gir so that its types can still be resolved.
                        var systemGir = FindGirFile(girDir, include);
                        if (!File.Exists(systemGir))
                        {
                            throw new MissingIncludeException(
                                $"No project and no .gir file found for include '{include}' (looked for {systemGir})"
                            );
                        }
                        logger.LogInformation(
                            "No project for include '{Include}', using '{Path}'",
                            include,
                            systemGir
                        );
                        includeRepository = XDocument.Load(systemGir);
                        includeRepository.ApplyBuiltinFixup();
                    }
                    TypeResolver.AddRepository(new Repository(includeRepository));
                    resolveReferences(includeRepository);
                }
            }

            try
            {
                resolveReferences(girXml);
            }
            catch (MissingIncludeException ex)
            {
                logger.LogError("{Message}", ex.Message);
                return 1;
            }

            // write the generate code file

            logger.LogInformation("Generating code...");

            var gir = new Repository(girXml);
            TypeResolver.AddRepository(gir);
            // twice: the first time finds what fails to generate (see
            // GIBaseExtensions.LogException), so that the docs do not refer
            // to it (which would not compile)
            _ = gir.GetCompilationUnits().ToArray();
            var codeCompileUnits = gir.GetCompilationUnits().ToArray();
            foreach (var clash in gir.GetInterfacePropertyClashes())
            {
                // (an error, as it would be lost among the warnings)
                logger.LogError("{Clash}", clash);
            }

            // again, with what failed to generate, for the docs of the
            // projects that include this one
            girXml.Save(Path.Join(projectDirPath, "gir.xml"));

            var slashReplacer = new Regex("^/// ", RegexOptions.Multiline);

            // there may be existing generated files that need to be deleted
            var filesToDelete = Directory
                .GetFiles(projectDirPath, "*.Generated.*")
                .ToHashSet(StringComparer.Ordinal);
            var filesLock = new object();

            // writes the file only if it changed, so that builds stay incremental
            static void WriteIfChanged(string path, string contents)
            {
                if (!File.Exists(path) || File.ReadAllText(path) != contents)
                {
                    File.WriteAllText(path, contents);
                }
            }

            // Formatting is most of the time, and each file is independent.
            // Each thread uses its own workspace.
            using var workspaces = new System.Threading.ThreadLocal<AdhocWorkspace>(
                () => new AdhocWorkspace(),
                trackAllValues: true
            );

            logger.LogInformation($"Writing '*.Generated.*'...");
            System.Threading.Tasks.Parallel.ForEach(codeCompileUnits, item =>
            {
                var (name, unit) = item;
                var docFileName = name + ".xmldoc";
                var collectedDocs = new StringBuilder();
                collectedDocs.AppendLine("<declaration>");
                collectedDocs.AppendLine();

                // Replace all of the public doc comments with an <include>
                // and dump the XML to a separate file so that it can be fixed
                // up by hand.
                SyntaxNode replaceLeadingTrivia(SyntaxNode node, SyntaxNode _)
                {
                    var newNode = node.ReplaceNodes(node.ChildNodes(), replaceLeadingTrivia);

                    if (!node.HasAnnotations("extern doc"))
                    {
                        return newNode;
                    }

                    var memberName = SecurityElement.Escape(node.GetMemberDeclarationName());
                    collectedDocs.AppendFormat("<member name='{0}'>", memberName);
                    collectedDocs.AppendLine();
                    collectedDocs.Append(
                        slashReplacer.Replace(
                            node.GetLeadingTrivia()
                                .Where(x => x.IsKind(SingleLineDocumentationCommentTrivia))
                                .ToSyntaxTriviaList()
                                .ToFullString(),
                            ""
                        )
                    );
                    collectedDocs.AppendLine("</member>");
                    collectedDocs.AppendLine();

                    // make sure we don't lose other trivia like #pragma
                    var otherTrivia = node.GetLeadingTrivia()
                        .Where(x => !x.IsKind(SingleLineDocumentationCommentTrivia));
                    newNode = newNode.WithLeadingTrivia(
                        otherTrivia.Concat(
                            ParseLeadingTrivia(
                                $@"/// <include file=""{docFileName}"" path=""declaration/member[@name='{memberName}']/*"" />
                        "
                            )
                        )
                    );

                    return newNode;
                }

                var modifiedUnit = unit.ReplaceNodes(unit.ChildNodes(), replaceLeadingTrivia);
                collectedDocs.AppendLine("</declaration>");

                var generatedFilePath = Path.Combine(projectDirPath, $"{name}.Generated.cs");
                WriteIfChanged(
                    generatedFilePath,
                    Formatter.Format(modifiedUnit, workspaces.Value).ToFullString()
                );

                var generateDocPath = Path.Combine(projectDirPath, $"{name}.Generated.xmldoc");
                WriteIfChanged(generateDocPath, collectedDocs.ToString());

                lock (filesLock)
                {
                    filesToDelete.Remove(generatedFilePath);
                    filesToDelete.Remove(generateDocPath);
                }

                // create the hand-maintained file only if it doesn't already exist
                var docPath = Path.Combine(projectDirPath, docFileName);
                if (!File.Exists(docPath))
                {
                    File.Copy(generateDocPath, docPath);
                }
            });
            foreach (var w in workspaces.Values)
            {
                w.Dispose();
            }

            // Register the GTypes with the runtime (instead of the runtime
            // searching the assemblies with reflection).

            var registrations = codeCompileUnits
                .SelectMany(x => x.unit.GetGTypeRegistrations())
                .Concat(codeCompileUnits.SelectMany(x => x.unit.GetGenericFactoryRegistrations()))
                .Distinct()
                .OrderBy(x => x, StringComparer.Ordinal)
                .ToList();
            if (registrations.Count > 0)
            {
                var ns = "GISharp.Lib." + Regex.Replace(repositoryName, @"-\d+(\.\d+)*$", "");
                var registryFilePath = Path.Combine(projectDirPath, "GTypeRegistry.Generated.cs");
                File.WriteAllText(
                    registryFilePath,
                    $$"""
                    // SPDX-License-Identifier: MIT
                    // ATTENTION: This file is automatically generated. Do not edit manually.
                    #pragma warning disable CS0612, CS0618 // (registering obsolete types is not using them)
                    namespace {{ns}}
                    {
                        internal static class GTypeRegistrations
                        {
                    #pragma warning disable CA2255 // must run before any type of this assembly is wrapped
                            [System.Runtime.CompilerServices.ModuleInitializer]
                    #pragma warning restore CA2255
                            internal static void Register()
                            {
                    {{string.Join("\n", registrations.Select(r => "            " + r))}}
                            }
                        }
                    }

                    """
                );
                filesToDelete.Remove(registryFilePath);
            }

            // Register native library names with the runtime resolver.

            var sharedLibraries = girXml.GetSharedLibraries();
            if (sharedLibraries.Length > 0)
            {
                var ns = "GISharp.Lib." + Regex.Replace(repositoryName, @"-\d+(\.\d+)*$", "");
                var entries = string.Join(
                    ",\n                ",
                    sharedLibraries.Select(f => $"(\"{Fixup.LogicalLibraryName(f)}\", \"{f}\")")
                );
                var librariesFilePath = Path.Combine(
                    projectDirPath,
                    "NativeLibraries.Generated.cs"
                );
                File.WriteAllText(
                    librariesFilePath,
                    $$"""
                    // SPDX-License-Identifier: MIT
                    // ATTENTION: This file is automatically generated. Do not edit manually.
                    namespace {{ns}}
                    {
                        internal static class NativeLibraries
                        {
                    #pragma warning disable CA2255 // must run before any P/Invoke in this assembly
                            [System.Runtime.CompilerServices.ModuleInitializer]
                    #pragma warning restore CA2255
                            internal static void Register() =>
                                GISharp.Runtime.NativeLibraryResolver.Register(
                                    typeof(NativeLibraries).Assembly,
                                    {{entries}}
                                );
                        }
                    }

                    """
                );
                filesToDelete.Remove(librariesFilePath);
            }

            foreach (var f in filesToDelete)
            {
                File.Delete(f);
            }

            logger.LogInformation("Done.");
            return 0;
        }
    }

    static class ExtensionMethods
    {
#pragma warning disable CS0414, IDE0052 // ignore private field not used
        static readonly XNamespace gi = Globals.CoreNamespace;
        static readonly XNamespace c = Globals.CNamespace;
        static readonly XNamespace glib = Globals.GLibNamespace;
        static readonly XNamespace gs = Globals.GISharpNamespace;
#pragma warning restore CS0414, IDE0052

        /// <summary>
        /// Converts an object to an appropriate ExpressionSyntax
        /// </summary>
        /// <returns>The expression.</returns>
        /// <param name="obj">Object.</param>
        public static ExpressionSyntax ToExpression(this object obj)
        {
            var @bool = obj as bool?;
            if (@bool.HasValue)
            {
                if (@bool.Value)
                {
                    return LiteralExpression(TrueLiteralExpression, Token(TrueKeyword));
                }
                return LiteralExpression(FalseLiteralExpression, Token(FalseKeyword));
            }
            var @byte = obj as byte?;
            if (@byte.HasValue)
            {
                return LiteralExpression(NumericLiteralExpression, Literal(@byte.Value));
            }
            var @sbyte = obj as sbyte?;
            if (@sbyte.HasValue)
            {
                return LiteralExpression(NumericLiteralExpression, Literal(@sbyte.Value));
            }
            var @short = obj as short?;
            if (@short.HasValue)
            {
                return LiteralExpression(NumericLiteralExpression, Literal(@short.Value));
            }
            var @ushort = obj as ushort?;
            if (@ushort.HasValue)
            {
                return LiteralExpression(NumericLiteralExpression, Literal(@ushort.Value));
            }
            var @int = obj as int?;
            if (@int.HasValue)
            {
                return LiteralExpression(NumericLiteralExpression, Literal(@int.Value));
            }
            var @uint = obj as uint?;
            if (@uint.HasValue)
            {
                return LiteralExpression(NumericLiteralExpression, Literal(@uint.Value));
            }
            var @long = obj as long?;
            if (@long.HasValue)
            {
                return LiteralExpression(NumericLiteralExpression, Literal(@long.Value));
            }
            var @ulong = obj as ulong?;
            if (@ulong.HasValue)
            {
                return LiteralExpression(NumericLiteralExpression, Literal(@ulong.Value));
            }
            if (obj is string str)
            {
                return LiteralExpression(StringLiteralExpression, Literal(str));
            }
            if (obj is Enum @enum)
            {
                return MemberAccessExpression(
                    SimpleMemberAccessExpression,
                    ParseExpression(@enum.GetType().FullName),
                    IdentifierName(@enum.ToString())
                );
            }
            var message = string.Format("Unexpected type '{0}", obj.GetType().FullName);
            throw new ArgumentException(message, nameof(obj));
        }

        public static int GetClosureIndex(
            this XElement element,
            bool countInstanceParameter = false
        )
        {
            if (element.Attribute("closure") is null)
            {
                return -1;
            }

            var index = int.Parse(element.Attribute("closure").Value);
            if (
                countInstanceParameter
                && element.Parent.Element(gi + "instance-parameter") is not null
            )
            {
                index++;
            }

            return index;
        }

        public static int GetDestroyIndex(
            this XElement element,
            bool countInstanceParameter = false
        )
        {
            if (element.Attribute("destroy") is null)
            {
                return -1;
            }

            var index = int.Parse(element.Attribute("destroy").Value);
            if (
                countInstanceParameter
                && element.Parent.Element(gi + "instance-parameter") is not null
            )
            {
                index++;
            }

            return index;
        }

        public static int GetLengthIndex(this XElement element, bool countInstanceParameter = false)
        {
            var arrayElement = element.Element(gi + "array");
            if (arrayElement is null || arrayElement.Attribute("length") is null)
            {
                return -1;
            }

            var index = int.Parse(arrayElement.Attribute("length").Value);
            if (countInstanceParameter && element.Ancestors(gi + "method").Any())
            {
                index++;
            }

            return index;
        }

        public static int GetFixedSize(this XElement element)
        {
            var arrayElement = element.Element(gi + "array");
            if (arrayElement is null || arrayElement.Attribute("fixed-size") is null)
            {
                return -1;
            }

            return int.Parse(arrayElement.Attribute("fixed-size").Value);
        }

        public static bool GetZeroTerminated(this XElement element)
        {
            var arrayElement = element.Element(gi + "array");
            if (arrayElement is null)
            {
                return false;
            }

            return arrayElement.Attribute("zero-terminated").AsBool();
        }
    }
}
