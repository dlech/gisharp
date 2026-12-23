// SPDX-License-Identifier: MIT
// Copyright (c) 2018-2021 David Lechner <david@lechnology.com>

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using GISharp.CodeGen.Gir;
using GISharp.Runtime;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;
using static Microsoft.CodeAnalysis.CSharp.SyntaxKind;
using Signal = GISharp.CodeGen.Gir.Signal;

namespace GISharp.CodeGen.Syntax
{
    public static class SignalExtensions
    {
        private static SyntaxTriviaList GetSignalDocComments(this Signal signal)
        {
            // The event handler delegate gets the main docs since it has the
            // parameters, so the event itself just refers to the signal handler
            // delegate type, otherwise we end up with broken paramref elements
            // that have to be fixed.
            return ParseLeadingTrivia(
                $@"/// <seealso cref=""{signal.ManagedName}Handler""/>
            "
            );
        }

        /// <summary>
        /// Gets the C# interface event declaration for a GIR signal, with a
        /// default implementation, so that any GObject can implement the
        /// interface without code of its own
        /// </summary>
        private static EventDeclarationSyntax GetInterfaceEventDeclaration(this Signal signal)
        {
            var type = ParseTypeName($"{signal.ManagedName}Handler");
            var name = signal.GirName;

            var addAccessor = AccessorDeclaration(AddAccessorDeclaration)
                .WithExpressionBody(
                    ArrowExpressionClause(
                        ParseExpression(
                            $"((GISharp.Lib.GObject.Object)this).AddEventSignalHandler(\"{name}\", value)"
                        )
                    )
                )
                .WithSemicolonToken(Token(SemicolonToken));

            var removeAccessor = AccessorDeclaration(RemoveAccessorDeclaration)
                .WithExpressionBody(
                    ArrowExpressionClause(
                        ParseExpression(
                            $"((GISharp.Lib.GObject.Object)this).RemoveEventSignalHandler(\"{name}\", value)"
                        )
                    )
                )
                .WithSemicolonToken(Token(SemicolonToken));

            return EventDeclaration(type, signal.ManagedName)
                .WithAttributeLists(signal.GetCommonAttributeLists())
                .AddAttributeLists(signal.GetGSignalAttributeList())
                .AddAccessorListAccessors(addAccessor, removeAccessor)
                .WithLeadingTrivia(signal.GetSignalDocComments())
                .WithAdditionalAnnotations(new SyntaxAnnotation("extern doc"));
        }

        static AttributeListSyntax GetGSignalAttributeList(this Signal signal)
        {
            // create the attribute
            var attrName = ParseName(typeof(GSignalAttribute).FullName);
            var nameArg = ParseExpression($"\"{signal.GirName}\"");
            var attr = Attribute(attrName).AddArgumentListArguments(AttributeArgument(nameArg));

            var whenExpression =
                $"{nameof(GSignalAttribute.When)} = {typeof(EmissionStage)}.{signal.When}";
            attr = attr.AddArgumentListArguments(
                AttributeArgument(ParseExpression(whenExpression))
            );

            // add optional arguments

            if (signal.IsNoRecurse)
            {
                var expression = ParseExpression($"{nameof(GSignalAttribute.IsNoRecurse)} = true");
                attr = attr.AddArgumentListArguments(AttributeArgument(expression));
            }

            if (signal.IsDetailed)
            {
                var expression = ParseExpression($"{nameof(GSignalAttribute.IsDetailed)} = true");
                attr = attr.AddArgumentListArguments(AttributeArgument(expression));
            }

            if (signal.IsAction)
            {
                var expression = ParseExpression($"{nameof(GSignalAttribute.IsAction)} = true");
                attr = attr.AddArgumentListArguments(AttributeArgument(expression));
            }

            if (signal.IsNoHooks)
            {
                var expression = ParseExpression($"{nameof(GSignalAttribute.IsNoHooks)} = true");
                attr = attr.AddArgumentListArguments(AttributeArgument(expression));
            }

            return AttributeList().AddAttributes(attr);
        }

        /// <summary>
        /// Gets an event declaration like:
        /// <code>
        /// public event SomethingChangedSignalHandler SomethingChangedSignal {
        ///     add => AddEventSignalHandler("name", value);
        ///     remove => RemoveEventSignalHandler("name", value);
        /// }
        /// </code>
        /// </summary>
        public static EventDeclarationSyntax GetEventDeclaration(this Signal signal)
        {
            var typeName = ParseTypeName($"{signal.ManagedName}Handler");
            var name = signal.GirName;

            var addAccessor = AccessorDeclaration(AddAccessorDeclaration)
                .WithExpressionBody(
                    ArrowExpressionClause(
                        ParseExpression($"AddEventSignalHandler(\"{name}\", value)")
                    )
                )
                .WithSemicolonToken(Token(SemicolonToken));

            var removeAccessor = AccessorDeclaration(RemoveAccessorDeclaration)
                .WithExpressionBody(
                    ArrowExpressionClause(
                        ParseExpression($"RemoveEventSignalHandler(\"{name}\", value)")
                    )
                )
                .WithSemicolonToken(Token(SemicolonToken));

            var accessorList = AccessorList().AddAccessors(addAccessor, removeAccessor);

            return EventDeclaration(typeName, signal.ManagedName)
                .WithAttributeLists(signal.GetCommonAttributeLists())
                .AddAttributeLists(signal.GetGSignalAttributeList())
                .AddModifiers(signal.GetCommonAccessModifiers().ToArray())
                .WithAccessorList(accessorList)
                .WithLeadingTrivia(signal.GetSignalDocComments())
                .WithAdditionalAnnotations(new SyntaxAnnotation("extern doc"));
        }

        /// <summary>
        /// Generates delegate like:
        /// <code>
        /// public delegate void SomethingChangedSignalHandler(Object @object, ...);
        /// </code>
        /// </summary>
        static DelegateDeclarationSyntax GetSignalHandlerDelegateDeclaration(this Signal signal)
        {
            var returnType = signal.ReturnValue.GetManagedTypeName();
            var identifier = $"{signal.ManagedName}Handler";
            return DelegateDeclaration(returnType, identifier)
                .AddModifiers(Token(PublicKeyword))
                .WithParameterList(signal.ManagedParameters.GetParameterList())
                .WithLeadingTrivia(
                    signal
                        .Doc.GetDocCommentTrivia()
                        .AddRange(
                            signal.ManagedParameters.SelectMany(x => x.Doc.GetDocCommentTrivia())
                        )
                        .AddRange(signal.ReturnValue.Doc.GetDocCommentTrivia())
                )
                .WithAdditionalAnnotations(new SyntaxAnnotation("extern doc"));
        }

        /// <summary>
        /// Gets the member declarations for the signals, logging a warning
        /// for any exceptions that are thrown.
        /// </summary>
        internal static SyntaxList<MemberDeclarationSyntax> GetMemberDeclarations(
            this IEnumerable<Signal> signals,
            bool forInterface = false
        )
        {
            var list = List<MemberDeclarationSyntax>();
            var callbacks = new List<string>();
            string typeName = null;

            foreach (var signal in signals)
            {
                // (of one that isn't introspectable, or that failed to
                // generate before)
                if (signal.IsNotGenerated())
                {
                    list = list.AddUnboundEventDeclaration(signal);
                    continue;
                }
                try
                {
                    // (all of a signal's members or none)
                    var callback = signal.GetManagedSignalCallbackDeclaration();
                    var members = List<MemberDeclarationSyntax>()
                        .Add(signal.GetSignalHandlerDelegateDeclaration())
                        .Add(
                            forInterface
                                ? signal.GetInterfaceEventDeclaration()
                                : signal.GetEventDeclaration()
                        )
                        .Add(callback);
                    list = list.AddRange(members);
                    callbacks.Add(callback.GetSignalCallbackRegistration(signal));
                    typeName ??= ((GIBase)signal.ParentNode).ManagedName;
                }
                catch (Exception ex)
                {
                    signal.LogException(ex);
                    list = list.AddUnboundEventDeclaration(signal);
                }
            }

            if (typeName is not null)
            {
                list = list.Add(GetRegisterSignalCallbacksDeclaration(typeName, callbacks));
            }

            return list;
        }

        /// <summary>
        /// The name of the method that gives the runtime the unmanaged
        /// callbacks of a type's signal handler delegates, which the module
        /// initializer of its assembly (GTypeRegistrations) calls (of the
        /// type's name, so that it hides none of a parent's).
        /// </summary>
        internal static string RegisterSignalCallbacks(string typeName) =>
            $"__Register{typeName}SignalCallbacks";

        // GMarshal.AddSignalCallback(typeof(SomethingSignalHandler),
        //     (System.IntPtr)(delegate* unmanaged[Cdecl]<..., ...>)&ManagedSomethingSignalHandler);
        // (so that the runtime needn't find the callback by reflection,
        // which NativeAOT can break)
        static string GetSignalCallbackRegistration(
            this MethodDeclarationSyntax callback,
            Signal signal
        )
        {
            var types = callback
                .ParameterList.Parameters.Select(x => x.Type!.ToString())
                .Append(callback.ReturnType.ToString());
            return $"GISharp.Runtime.GMarshal.AddSignalCallback(typeof({signal.ManagedName}Handler), (System.IntPtr)(delegate* unmanaged[Cdecl]<{string.Join(", ", types)}>)&{callback.Identifier.ValueText});";
        }

        static MethodDeclarationSyntax GetRegisterSignalCallbacksDeclaration(
            string typeName,
            List<string> callbacks
        ) =>
            (MethodDeclarationSyntax)
                ParseMemberDeclaration(
                        $$"""
                        [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
                        internal static void {{RegisterSignalCallbacks(typeName)}}()
                        {
                            {{string.Join("\n        ", callbacks)}}
                        }
                        """
                    )!
                    .WithTrailingTrivia(LineFeed, LineFeed);

        static SyntaxList<MemberDeclarationSyntax> AddUnboundEventDeclaration(
            this SyntaxList<MemberDeclarationSyntax> list,
            Signal signal
        )
        {
            try
            {
                return list.Add(signal.GetUnboundEventDeclaration());
            }
            catch (Exception ex)
            {
                // (of its name only, which may fail too: logged, as of the
                // signal, once)
                signal.LogException(ex);
                return list;
            }
        }

        /// <summary>
        /// Generates, of a signal that failed to generate, an event that
        /// can't be used (an error of the compiler, and an exception if a
        /// handler is added by reflection), with its <c>[GSignal]</c>, so that the analyzer
        /// knows the signal's name (GI1210: GLib refuses a subclass's signal
        /// of the name):
        /// <code>
        /// [Obsolete("...", true)]
        /// [EditorBrowsable(EditorBrowsableState.Never)]
        /// [GSignal("some-thing", When = ...)]
        /// public event System.Action? SomeThingSignal { add => throw ...; remove { } }
        /// </code>
        /// </summary>
        static EventDeclarationSyntax GetUnboundEventDeclaration(this Signal signal)
        {
            var declaration = (EventDeclarationSyntax)
                ParseMemberDeclaration(
                    $$"""
                    [System.Obsolete("GISharp doesn't bind the signal \"{{signal.GirName}}\"", true)]
                    [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
                    public event System.Action? {{signal.ManagedName}} { add => throw new System.NotSupportedException("GISharp doesn't bind the signal \"{{signal.GirName}}\""); remove { } }
                    """
                )!;
            return declaration
                .AddAttributeLists(signal.GetGSignalAttributeList())
                .WithTrailingTrivia(LineFeed, LineFeed)
                .WithLeadingTrivia(
                    ParseLeadingTrivia(
                        $"/// <summary>The signal \"{signal.GirName}\", which GISharp doesn't bind (its name only).</summary>\n"
                    )
                );
        }

        private static MethodDeclarationSyntax GetManagedSignalCallbackDeclaration(
            this Signal signal
        )
        {
            var returnType = ParseTypeName(signal.ReturnValue.Type.GetUnmanagedType());
            var method = MethodDeclaration(returnType, $"Managed{signal.ManagedName}Handler")
                .AddAttributeLists(
                    AttributeList()
                        .AddAttributes(
                            Attribute(ParseName(typeof(UnmanagedCallersOnlyAttribute).FullName))
                                .AddArgumentListArguments(
                                    AttributeArgument(
                                        ParseExpression(
                                            $"CallConvs = new[] {{ typeof({typeof(CallConvCdecl)}) }}"
                                        )
                                    )
                                )
                        )
                )
                .AddModifiers(Token(PrivateKeyword), Token(StaticKeyword))
                .WithParameterList(signal.Parameters.GetParameterList())
                .WithBody(Block(signal.GetCallbackStatements()));
            return method;
        }

        // Gets an event declaration like:
        // public event SomethingChangedSignalHandler SomethingChangedSignal {
        ///     add => AddEventSignalHandler("name", value);
        ///     remove => RemoveEventSignalHandler("name", value);
        // }
        internal static EventDeclarationSyntax GetImplementsEventDeclaration(this Signal signal)
        {
            var delcaringType = signal.Ancestors.OfType<Interface>().Single();
            var typeName = ParseTypeName(
                $"{delcaringType.GetManagedType()}.{signal.ManagedName}Handler"
            );
            var name = signal.GirName;

            var addAccessor = AccessorDeclaration(AddAccessorDeclaration)
                .WithExpressionBody(
                    ArrowExpressionClause(
                        ParseExpression($"AddEventSignalHandler(\"{name}\", value)")
                    )
                )
                .WithSemicolonToken(Token(SemicolonToken));

            var removeAccessor = AccessorDeclaration(RemoveAccessorDeclaration)
                .WithExpressionBody(
                    ArrowExpressionClause(
                        ParseExpression($"RemoveEventSignalHandler(\"{name}\", value)")
                    )
                )
                .WithSemicolonToken(Token(SemicolonToken));

            return EventDeclaration(typeName, signal.ManagedName)
                .AddModifiers(
                    Token(PublicKeyword)
                        // Can't add leading trivia to EventDeclaration, so have to
                        // attach it to public keyword.
                        // TODO: inheritdoc only makes sense when implementing an
                        // interface. If info is GirEventInfo, we should be able to
                        // get docs from the GIR XML
                        .WithLeadingTrivia(ParseLeadingTrivia("/// <inheritdoc />\n"))
                )
                .AddAccessorListAccessors(addAccessor, removeAccessor);
        }
    }
}
