// SPDX-License-Identifier: MIT
// Copyright (c) 2018-2020 David Lechner <david@lechnology.com>

using System;
using System.Linq;
using GISharp.CodeGen.Gir;
using GISharp.Runtime;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.Extensions.Logging;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;
using static Microsoft.CodeAnalysis.CSharp.SyntaxKind;

namespace GISharp.CodeGen.Syntax
{
    public static class GIBaseExtensions
    {
        /// <summary>
        /// Adds member declaration attributes (such as [Since]) to a declaration
        /// </summary>
        public static SyntaxList<AttributeListSyntax> GetCommonAttributeLists(this GIBase member)
        {
            var list = List<AttributeListSyntax>();

            // Translate GIR "deprecated" annotation to .NET ObsoleteAttribute
            // and possibly a GISharp DeprecatedSinceAttribute

            if (member.IsDeprecated)
            {
                var attr = Attribute(ParseName(typeof(ObsoleteAttribute).FullName));

                // if there is a "doc-deprecated" annotation, use it as the
                // message parameter of ObsoleteAttribute

                if (member.DocDeprecated is not null)
                {
                    var arg = AttributeArgument(
                        LiteralExpression(
                            StringLiteralExpression,
                            Literal(member.DocDeprecated.Text)
                        )
                    );
                    attr = attr.AddArgumentListArguments(arg);
                }

                list = list.Add(AttributeList().AddAttributes(attr));

                // translate the "deprecated-version" annotation to a DeprecatedSinceAttribute

                if (member.DeprecatedVersion is not null)
                {
                    var arg = AttributeArgument(
                        LiteralExpression(
                            StringLiteralExpression,
                            Literal(member.DeprecatedVersion)
                        )
                    );
                    var attr2 = Attribute(ParseName(typeof(DeprecatedSinceAttribute).FullName))
                        .AddArgumentListArguments(arg);
                    list = list.Add(AttributeList().AddAttributes(attr2));
                }
            }

            // a property that its class can't have is an error to use

            if (member is Property { UnusableMessage: { } message })
            {
                list = list.Add(
                    AttributeList()
                        .AddAttributes(
                            Attribute(ParseName(typeof(ObsoleteAttribute).FullName))
                                .AddArgumentListArguments(
                                    AttributeArgument(
                                        LiteralExpression(StringLiteralExpression, Literal(message))
                                    ),
                                    AttributeArgument(LiteralExpression(TrueLiteralExpression))
                                ),
                            Attribute(
                                    ParseName(
                                        typeof(System.ComponentModel.EditorBrowsableAttribute).FullName!
                                    )
                                )
                                .AddArgumentListArguments(
                                    AttributeArgument(
                                        ParseExpression(
                                            $"{typeof(System.ComponentModel.EditorBrowsableState)}.{nameof(System.ComponentModel.EditorBrowsableState.Never)}"
                                        )
                                    )
                                )
                        )
                );
            }

            // If there is a "version" GIR annotation, convert it to a GISharp SinceAttribute

            if (member.Version is not null)
            {
                var attrName = ParseName(typeof(SinceAttribute).FullName);
                var arg = AttributeArgument(
                    LiteralExpression(StringLiteralExpression, Literal(member.Version))
                );
                var attr = Attribute(attrName).AddArgumentListArguments(arg);

                list = list.Add(AttributeList().AddAttributes(attr));
            }

            // a member that takes a GValue (in, ref, out, a span) is low
            // level: user code usually uses one that takes (or returns) an
            // object, e.g. Object.SetProperty(string, object?), so it is
            // hidden from IntelliSense (not of Value itself, which is low
            // level anyway, or of a callback, virtual method or signal)
            if (member.IsLowLevelGValueMember())
            {
                var attr = Attribute(
                        ParseName(typeof(System.ComponentModel.EditorBrowsableAttribute).FullName!)
                    )
                    .AddArgumentListArguments(
                        AttributeArgument(
                            ParseExpression(
                                $"{typeof(System.ComponentModel.EditorBrowsableState)}.{nameof(System.ComponentModel.EditorBrowsableState.Advanced)}"
                            )
                        )
                    );
                list = list.Add(AttributeList().AddAttributes(attr));
            }

            return list;
        }

        /// <summary>
        /// Tests if a member is a function, method or constructor with a
        /// GValue parameter (see <see cref="GetCommonAttributeLists"/>).
        /// </summary>
        internal static bool IsLowLevelGValueMember(this GIBase member) =>
            member is GICallable callable and not (Callback or VirtualMethod or Signal)
            && callable.ParentNode is not GIRegisteredType { CType: "GValue" }
            && callable.ManagedParameters.Any(x =>
                x.Type.TypeParameters.Prepend(x.Type)
                    .Any(t => t.GetManagedType() == "GISharp.Lib.GObject.Value")
            );

        internal static SyntaxTokenList GetCommonAccessModifiers(this GIBase member)
        {
            var list = TokenList();

            if (member.AccessModifiers is null)
            {
                list = list.Add(Token(PublicKeyword));
            }
            else
            {
                list = list.AddRange(member.AccessModifiers.Split(" ").Select(x => ParseToken(x)));
            }

            return list;
        }

        internal static SyntaxTokenList GetInheritanceModifiers(
            this GIBase member,
            SyntaxToken? @default
        )
        {
            if (member.InheritanceModifiers is null)
            {
                if (@default.HasValue)
                {
                    return TokenList(@default.Value);
                }
                return TokenList();
            }
            return TokenList(ParseTokens(member.InheritanceModifiers));
        }

        private static readonly ILogger logger = Globals.LoggerFactory.CreateLogger("Generator");

        // marks the elements that failed to generate, also in the gir.xml of
        // a project for the projects that include it (see Program)
        static readonly System.Xml.Linq.XName failedToGenerate =
            (System.Xml.Linq.XNamespace)Globals.GISharpNamespace + "failed-to-generate";

        internal static void LogException(this GIBase member, Exception ex)
        {
            // (once, though the code is generated twice, see Program)
            if (member.Element.Attribute(failedToGenerate) is not null)
            {
                return;
            }
            member.Element.SetAttributeValue(failedToGenerate, "1");
            logger.LogWarning(
                "Problem with {XPath}: {ExceptionMessage}",
                member.Element.GetXPath(),
                ex.Message
            );
            logger.LogDebug("{StackTrace}", ex.StackTrace);
        }

        static readonly System.Xml.Linq.XName resolveOnly =
            (System.Xml.Linq.XNamespace)Globals.GISharpNamespace + "resolve-only";

        /// <summary>
        /// Gets whether an element is not generated, or one that contains it
        /// (e.g. its type), so that docs do not refer to it: it has failed to
        /// generate (so far, or in the project of another namespace), or it
        /// is only for resolving references (gs:resolve-only).
        /// </summary>
        internal static bool IsNotGenerated(this System.Xml.Linq.XElement element) =>
            element
                .AncestorsAndSelf()
                .Any(x =>
                    x.Attribute(failedToGenerate) is not null || x.Attribute(resolveOnly).AsBool()
                );

        /// <summary>
        /// Gets whether a type is only for resolving references to it
        /// (gs:resolve-only), so it is not declared.
        /// </summary>
        internal static bool IsResolveOnly(this GIBase node) =>
            node.Element.Attribute(resolveOnly).AsBool();

        /// <inheritdoc cref="IsNotGenerated(System.Xml.Linq.XElement)"/>
        internal static bool IsNotGenerated(this GIBase node) => node.Element.IsNotGenerated();
    }
}
