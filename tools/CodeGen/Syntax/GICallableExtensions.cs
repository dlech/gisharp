// SPDX-License-Identifier: MIT
// Copyright (c) 2018-2021 David Lechner <david@lechnology.com>

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using GISharp.CodeGen.Gir;
using GISharp.Runtime;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;
using static Microsoft.CodeAnalysis.CSharp.SyntaxKind;

namespace GISharp.CodeGen.Syntax
{
    public static class GICallableExtensions
    {
        static readonly System.Xml.Linq.XNamespace gs = Globals.GISharpNamespace;

        /// <summary>
        /// Gets a partial static method declaration for checking managed arguments.
        /// </summary>
        internal static MethodDeclarationSyntax GetCheckArgsMethodDeclaration(
            this GICallable callable
        )
        {
            var declaration = MethodDeclaration(
                    IdentifierName("void"),
                    $"Check{callable.ManagedName}Args"
                )
                .AddModifiers(Token(PartialKeyword))
                .AddParameterListParameters(
                    callable
                        .ManagedParameters.Where(x => x.Direction != "out")
                        .Select(x => x.GetParameter())
                        .ToArray()
                )
                .WithSemicolonToken(Token(SemicolonToken));

            // constructors and methods need access to "this", so are not static
            if (callable is not Method method || method.IsExtensionMethod)
            {
                declaration = declaration.WithModifiers(
                    TokenList(declaration.Modifiers.Prepend(Token(StaticKeyword)))
                );
            }
            // (readonly, as the method, which calls it, see IsReadOnlyStructMember())
            else if (method.IsReadOnlyStructMember())
            {
                declaration = declaration.WithModifiers(
                    TokenList(declaration.Modifiers.Prepend(Token(ReadOnlyKeyword)))
                );
            }

            return declaration;
        }

        /// <summary>
        /// Gets the method of a callable that returns a pointer to a struct
        /// that can be NULL (see IsNullableStructPointerReturn()) as a Try
        /// method, e.g. Enum.TryGetValue(..., out EnumValue result) for
        /// g_enum_get_value(), which calls the method that returns a copy of
        /// the struct or null (private).
        /// </summary>
        internal static IEnumerable<MethodDeclarationSyntax> WithTryMethod(
            this GICallable callable,
            MethodDeclarationSyntax declaration
        )
        {
            if (
                !callable.ReturnValue.IsNullableStructPointerReturn()
                || !declaration.Modifiers.Any(PublicKeyword)
                || declaration.ReturnType is not NullableTypeSyntax nullableType
            )
            {
                yield return declaration;
                yield break;
            }

            var docs = declaration.GetLeadingTrivia();
            var otherTrivia = docs.Where(x => !x.IsKind(SingleLineDocumentationCommentTrivia));

            yield return declaration
                .WithModifiers(
                    TokenList(
                        declaration.Modifiers.Select(x =>
                            x.IsKind(PublicKeyword) ? Token(PrivateKeyword) : x
                        )
                    )
                )
                .WithAttributeLists(List<AttributeListSyntax>())
                .WithoutAnnotations("extern doc")
                .WithLeadingTrivia(otherTrivia);

            var parameters = declaration.ParameterList.Parameters;
            var result = parameters.Any(x => x.Identifier.ValueText == "result")
                ? "result_"
                : "result";
            var arguments = parameters.Select(x =>
            {
                var argument = Argument(IdentifierName(x.Identifier));
                var refKind = x.Modifiers.FirstOrDefault(m =>
                    m.IsKind(RefKeyword) || m.IsKind(OutKeyword) || m.IsKind(InKeyword)
                );
                return refKind == default ? argument : argument.WithRefKindKeyword(refKind);
            });
            var invocation = InvocationExpression(
                IdentifierName(declaration.Identifier),
                ArgumentList(SeparatedList(arguments))
            );

            // the return value is the result (an out parameter), and the
            // return value is whether there is one
            var docText = Regex.Replace(
                string.Concat(
                    docs.Where(x => x.IsKind(SingleLineDocumentationCommentTrivia))
                        .Select(x => x.ToFullString())
                ),
                "<returns>(.*?)</returns>",
                m =>
                    $"<param name=\"{result}\">"
                    // (the result is the default value for NULL, not null,
                    // unlike in the docs of parameters)
                    + m.Groups[1]
                        .Value.Replace("<c>null</c>", "<c>default</c>", StringComparison.Ordinal)
                    + "</param>",
                RegexOptions.Singleline
            );
            docText += string.Join(
                "\n",
                "/// <returns>",
                "/// <c>true</c> if there is a result, or <c>false</c> (and <c>default</c>",
                $"/// in <paramref name=\"{result}\"/>) if there is none (<c>NULL</c>)",
                "/// </returns>",
                ""
            );

            yield return MethodDeclaration(
                    PredefinedType(Token(BoolKeyword)),
                    "Try" + declaration.Identifier.ValueText
                )
                // (not new, which is for the private method, see
                // FunctionExtensions.HidesInherited())
                .WithModifiers(TokenList(declaration.Modifiers.Where(x => !x.IsKind(NewKeyword))))
                .WithAttributeLists(declaration.AttributeLists)
                .WithParameterList(
                    declaration.ParameterList.WithParameters(
                        // (before optional parameters, which are last)
                        parameters.Insert(
                            parameters.TakeWhile(x => x.Default is null).Count(),
                            Parameter(Identifier(result))
                                .WithModifiers(TokenList(Token(OutKeyword)))
                                .WithType(nullableType.ElementType)
                        )
                    )
                )
                .WithBody(
                    Block(
                        ParseStatement($"var ret_ = {invocation};\n"),
                        ParseStatement($"{result} = ret_.GetValueOrDefault();\n"),
                        ParseStatement("return ret_.HasValue;\n")
                    )
                )
                .WithLeadingTrivia(otherTrivia.Concat(ParseLeadingTrivia(docText)))
                .WithAdditionalAnnotations(new SyntaxAnnotation("extern doc"));
        }

        /// <summary>
        /// Gets the parameters of an overload with strings instead of the
        /// UTF-8 bytes of parameters with gs:utf8-length, and the arguments
        /// with which it calls the method with UTF-8 bytes.
        /// </summary>
        static bool TryGetUtf8StringOverload(
            this GICallable callable,
            ParameterListSyntax parameterList,
            out ParameterListSyntax stringParameterList,
            out ArgumentListSyntax argumentList
        )
        {
            var utf8 = callable
                .ManagedParameters.Where(x => x.IsUtf8Bytes)
                .Select(x => x.ManagedName)
                .ToHashSet();
            if (utf8.Count == 0)
            {
                stringParameterList = null;
                argumentList = null;
                return false;
            }

            var parameters = parameterList.Parameters;
            stringParameterList = parameterList.WithParameters(
                SeparatedList(
                    parameters.Select(x =>
                        utf8.Contains(x.Identifier.Text)
                            ? x.WithType(ParseTypeName("string").WithTrailingTrivia(Space))
                            : x
                    )
                )
            );
            argumentList = ArgumentList(
                SeparatedList(
                    parameters.Select(x =>
                    {
                        var name = x.Identifier.Text;
                        var argument = Argument(
                            utf8.Contains(name)
                                ? ParseExpression(
                                    $"System.Text.Encoding.UTF8.GetBytes({name} ?? throw new System.ArgumentNullException(nameof({name})))"
                                )
                                : IdentifierName(x.Identifier)
                        );
                        var refKind = x.Modifiers.FirstOrDefault(m =>
                            m.IsKind(RefKeyword) || m.IsKind(OutKeyword) || m.IsKind(InKeyword)
                        );
                        return refKind == default ? argument : argument.WithRefKindKeyword(refKind);
                    })
                )
            );
            return true;
        }

        /// <summary>
        /// Tests if another member of the type has the signature of the
        /// overload with strings of a callable (or of its overload with
        /// strings), e.g. Canvas(string spec) for Canvas(string markup), so
        /// that the overload is not generated (it would not compile).
        /// </summary>
        static bool HasMemberWithUtf8StringSignature(this GICallable callable)
        {
            if (callable.ParentNode is not GIRegisteredType type)
            {
                return false;
            }
            var signature = callable.GetSignature(true);
            var others =
                callable is Constructor
                    ? type.Constructors.Cast<GIFunction>()
                    : type
                        .Methods.Cast<GIFunction>()
                        .Concat(type.Functions)
                        .Where(x => x.ManagedName == callable.ManagedName)
                        // (extension methods are in the static class of an
                        // interface, and its functions in the interface)
                        .Where(x =>
                            x is Method { IsExtensionMethod: true }
                            == callable is Method { IsExtensionMethod: true }
                        );
            return others.Any(x =>
                x != callable
                && !x.IsPInvokeOnly
                && !x.IsNotGenerated()
                && x.TryGetSignature(true) is { } s
                && s.SequenceEqual(signature)
            );
        }

        /// <summary>
        /// Tests if the overload with strings of a callable of a class hides a
        /// member of an ancestor class with its signature (which needs new).
        /// </summary>
        static bool Utf8StringOverloadHidesInherited(this GICallable callable) =>
            callable.GetSignature(true) is { } signature
            && callable
                .GetInheritedMembers()
                .Any(x =>
                    x.IsVisibleToSubclassOf(callable)
                        && x.TryGetSignature(false) is { } s
                        && s.SequenceEqual(signature)
                    || x.HasUtf8StringOverload()
                        && x.TryGetSignature(true) is { } u
                        && u.SequenceEqual(signature)
                );

        // the parameter types (with the this parameter of an extension
        // method) and whether they are passed by reference, of the declaration
        // or (asStrings) of its overload with strings, as the generated types
        static List<string> GetSignature(this GICallable callable, bool asStrings)
        {
            IEnumerable<GIArg> parameters = callable.ManagedParameters.RegularParameters;
            if (
                callable is Method { IsExtensionMethod: true }
                && callable.ManagedParameters.ThisParameter is { } @this
            )
            {
                parameters = parameters.Prepend(@this);
            }
            return parameters
                .Select(x =>
                    $"{(x.Direction == "in" ? "" : "ref ")}{(asStrings && x.IsUtf8Bytes ? "string" : x.GetSpecializedManagedType().TrimEnd('?'))}"
                )
                .ToList();
        }

        internal static List<string> TryGetSignature(this GICallable callable, bool asStrings)
        {
            try
            {
                return callable.GetSignature(asStrings);
            }
            catch (Exception)
            {
                // e.g. a type that is not resolved, which is not generated
                return null;
            }
        }

        /// <summary>
        /// Tests if a callable has an overload with strings for UTF-8 bytes
        /// (gs:utf8-length): not if it is not public, nor if it is the
        /// private method of a Try method, nor if another member has its
        /// signature.
        /// </summary>
        internal static bool HasUtf8StringOverload(this GIFunction function) =>
            !function.IsPInvokeOnly
            && !function.IsNotGenerated()
            && function.ManagedParameters.Any(x => x.IsUtf8Bytes)
            // (a constructor is always public, see GetConstructorDeclaration())
            && (function is Constructor || function.GetCommonAccessModifiers().Any(PublicKeyword))
            && !function.ReturnValue.IsNullableStructPointerReturn()
            && !function.HasMemberWithUtf8StringSignature();

        // a member that a subclass sees (not a private one, e.g. the private
        // method of a Try method, see WithTryMethod(), nor an internal one of
        // another assembly)
        static bool IsVisibleToSubclassOf(this GIFunction function, GICallable subclassMember)
        {
            var modifiers = function.GetCommonAccessModifiers();
            var isPublic = modifiers.Any(PublicKeyword);
            var isProtected = modifiers.Any(ProtectedKeyword);
            var isInternal = modifiers.Any(InternalKeyword);
            return (
                    isPublic
                    || isProtected
                    // (internal is only visible in the same assembly)
                    || isInternal && function.Namespace == subclassMember.Namespace
                )
                // (a public one that WithTryMethod() makes private)
                && !(isPublic && function.ReturnValue.IsNullableStructPointerReturn());
        }

        // the generated members of the ancestor classes of a callable
        static IEnumerable<GIFunction> GetInheritedMembers(this GICallable callable)
        {
            if (callable.ParentNode is not Class @class)
            {
                yield break;
            }
            for (var parent = @class.ParentType; parent is not null; parent = parent.ParentType)
            {
                foreach (
                    var x in parent
                        .Functions.Cast<GIFunction>()
                        .Concat(parent.Methods)
                        .Where(x =>
                            x.ManagedName == callable.ManagedName
                            && !x.IsPInvokeOnly
                            && !x.IsNotGenerated()
                        )
                )
                {
                    yield return x;
                }
            }
        }

        /// <summary>
        /// Tests if (the declaration of) a callable hides a member of an
        /// ancestor class with its signature (which needs new), e.g. a method
        /// of a subclass with the name and the parameters of one of its parent.
        /// </summary>
        internal static bool HidesInheritedMember(this GICallable callable) =>
            callable.TryGetSignature(false) is { } signature
            && callable
                .GetInheritedMembers()
                .Any(x =>
                    x.IsVisibleToSubclassOf(callable)
                    && x.TryGetSignature(false) is { } s
                    && s.SequenceEqual(signature)
                );

        /// <summary>
        /// Tests if (the declaration of) a callable hides the overload with
        /// strings of a member of an ancestor class (which needs new).
        /// </summary>
        internal static bool HidesInheritedUtf8StringOverload(this GICallable callable) =>
            callable.TryGetSignature(false) is { } signature
            && callable
                .GetInheritedMembers()
                .Any(x =>
                    x.HasUtf8StringOverload()
                    && x.TryGetSignature(true) is { } s
                    && s.SequenceEqual(signature)
                );

        /// <summary>
        /// Gets a method with an overload with strings for parameters that are
        /// UTF-8 bytes (gs:utf8-length), e.g. TextBuffer.Insert(iter, string)
        /// for TextBuffer.Insert(iter, ReadOnlySpan&lt;byte&gt;), which
        /// encodes them as UTF-8 and calls it.
        /// </summary>
        internal static IEnumerable<MethodDeclarationSyntax> WithUtf8StringOverload(
            this GICallable callable,
            MethodDeclarationSyntax declaration
        )
        {
            yield return declaration;

            if (
                callable is not GIFunction function
                || !function.HasUtf8StringOverload()
                || !declaration.Modifiers.Any(PublicKeyword)
                // (not of a Try method, see WithTryMethod(), whose signature
                // is not the one of the callable)
                || declaration.Identifier.ValueText != callable.ManagedName
                || !callable.TryGetUtf8StringOverload(
                    declaration.ParameterList,
                    out var parameterList,
                    out var argumentList
                )
            )
            {
                yield break;
            }

            var invocation = InvocationExpression(
                IdentifierName(declaration.Identifier),
                argumentList
            );
            var isVoid =
                declaration.ReturnType is PredefinedTypeSyntax p && p.Keyword.IsKind(VoidKeyword);
            // (new for the signature of the overload, not of the method)
            var modifiers = declaration.Modifiers.Where(x => !x.IsKind(NewKeyword));
            if (callable.Utf8StringOverloadHidesInherited())
            {
                modifiers = modifiers.Append(Token(NewKeyword));
            }
            yield return declaration
                .WithModifiers(TokenList(modifiers))
                .WithParameterList(parameterList)
                .WithBody(
                    Block(isVoid ? ExpressionStatement(invocation) : ReturnStatement(invocation))
                );
        }

        /// <summary>
        /// Gets the overload of a constructor with strings for parameters that
        /// are UTF-8 bytes (gs:utf8-length), if there are any.
        /// </summary>
        internal static IEnumerable<ConstructorDeclarationSyntax> GetUtf8StringOverload(
            this GICallable callable,
            ConstructorDeclarationSyntax declaration
        )
        {
            if (
                callable is not GIFunction function
                || !function.HasUtf8StringOverload()
                || !callable.TryGetUtf8StringOverload(
                    declaration.ParameterList,
                    out var parameterList,
                    out var argumentList
                )
            )
            {
                yield break;
            }

            yield return declaration
                .WithParameterList(parameterList)
                .WithInitializer(ConstructorInitializer(ThisConstructorInitializer, argumentList))
                .WithBody(Block());
        }

        /// <summary>
        /// Gets a partial static method declaration for checking managed return value.
        /// </summary>
        internal static MethodDeclarationSyntax GetCheckReturnMethodDeclaration(
            this GICallable callable
        )
        {
            var declaration = MethodDeclaration(
                    IdentifierName("void"),
                    $"Check{callable.ManagedName}Return"
                )
                .AddModifiers(Token(PartialKeyword))
                .WithSemicolonToken(Token(SemicolonToken));

            // constructors and methods need access to "this", so are not static
            if (callable is not Method method || method.IsExtensionMethod)
            {
                declaration = declaration.WithModifiers(
                    TokenList(declaration.Modifiers.Prepend(Token(StaticKeyword)))
                );
            }
            // (readonly, as the method, which calls it, see IsReadOnlyStructMember())
            else if (method.IsReadOnlyStructMember())
            {
                declaration = declaration.WithModifiers(
                    TokenList(declaration.Modifiers.Prepend(Token(ReadOnlyKeyword)))
                );
            }

            if (callable is Constructor)
            {
                declaration = declaration.AddParameterListParameters(
                    Parameter(Identifier("ret_")).WithType(ParseTypeName("System.IntPtr"))
                );
            }
            else if (callable.IsAsync)
            {
                throw new NotSupportedException(
                    "doesn't make sense to check return of async methods"
                );
            }
            else if (callable.ReturnValue.Type.GirName != "none" && !callable.ReturnValue.IsSkip)
            {
                var type = callable.ReturnValue.GetManagedTypeName();
                declaration = declaration.AddParameterListParameters(
                    Parameter(Identifier("ret")).WithType(type)
                );
            }

            return declaration;
        }

        /// <summary>
        /// Gets the overloads of a method or constructor (and of its overload
        /// with strings for UTF-8 bytes) that take a <c>string[]</c>, also of
        /// a collection expression, for each parameter that is an array of
        /// strings, e.g. <c>app.SetAccelsForAction("win.new", ["&lt;Control&gt;n"])</c>.
        /// </summary>
        /// <remarks>
        /// They have a lower priority than the declaration itself, so that a
        /// call that compiles without them (e.g. with <c>default</c>) is of the
        /// declaration as before.
        /// </remarks>
        internal static IEnumerable<T> WithStringArrayOverload<T>(
            this GICallable callable,
            T declaration
        )
            where T : BaseMethodDeclarationSyntax
        {
            yield return declaration;

            if (
                !declaration.Modifiers.Any(PublicKeyword)
                // (one that is written by hand)
                || !callable.Element.Attribute(gs + "string-array-overload").AsBool(true)
            )
            {
                yield break;
            }
            // (the expression of each parameter that is an array of strings)
            var arrays = callable
                .ManagedParameters.Where(x => x.Direction == "in")
                .Select(x => (x.ManagedName, x.IsNullable, Type: x.TryGetStringArrayType()))
                .Where(x => x.Type is not null)
                .ToDictionary(
                    x => x.ManagedName,
                    x =>
                        (
                            Type: x.IsNullable ? "string[]?" : "string[]",
                            Argument: x.Type!.GetStringArrayArgument(x.ManagedName, x.IsNullable)
                        )
                );
            var parameters = declaration.ParameterList.Parameters;
            if (!parameters.Any(x => arrays.ContainsKey(x.Identifier.Text)))
            {
                yield break;
            }

            var parameterList = declaration.ParameterList.WithParameters(
                SeparatedList(
                    parameters.Select(x =>
                        arrays.TryGetValue(x.Identifier.Text, out var array)
                            ? x.WithType(ParseTypeName(array.Type).WithTrailingTrivia(Space))
                            : x
                    )
                )
            );
            var argumentList = ArgumentList(
                SeparatedList(
                    parameters.Select(x =>
                    {
                        var argument = Argument(
                            arrays.TryGetValue(x.Identifier.Text, out var array)
                                ? ParseExpression(array.Argument)
                                : IdentifierName(x.Identifier)
                        );
                        var refKind = x.Modifiers.FirstOrDefault(m =>
                            m.IsKind(RefKeyword) || m.IsKind(OutKeyword) || m.IsKind(InKeyword)
                        );
                        return refKind == default ? argument : argument.WithRefKindKeyword(refKind);
                    })
                )
            );
            var priority = AttributeList()
                .AddAttributes(
                    Attribute(
                            ParseName("System.Runtime.CompilerServices.OverloadResolutionPriority")
                        )
                        .AddArgumentListArguments(AttributeArgument(ParseExpression("-1")))
                );

            BaseMethodDeclarationSyntax overload = declaration switch
            {
                MethodDeclarationSyntax method => method
                    .WithParameterList(parameterList)
                    .WithBody(
                        Block(
                            method.ReturnType is PredefinedTypeSyntax p
                            && p.Keyword.IsKind(VoidKeyword)
                                ? ExpressionStatement(getInvocation(method))
                                : ReturnStatement(getInvocation(method))
                        )
                    ),
                ConstructorDeclarationSyntax constructor => constructor
                    .WithParameterList(parameterList)
                    .WithInitializer(
                        ConstructorInitializer(ThisConstructorInitializer, argumentList)
                    )
                    .WithBody(Block()),
                _ => throw new NotSupportedException($"overload of {declaration.Kind()}"),
            };
            // (the documentation is before the attribute)
            yield return (T)
                overload
                    .WithoutLeadingTrivia()
                    .AddAttributeLists(priority)
                    .WithLeadingTrivia(declaration.GetLeadingTrivia());

            // (an extension method as the static method it is)
            ExpressionSyntax getInvocation(MethodDeclarationSyntax method) =>
                InvocationExpression(IdentifierName(method.Identifier), argumentList);
        }

        // the managed type of a parameter that is an array of strings, if it
        // is one
        static string TryGetStringArrayType(this GIArg arg)
        {
            if (arg.Type is not Gir.Array { GirName: null })
            {
                return null;
            }
            var type = arg.GetSpecializedManagedType();
            return
                type
                    is "GISharp.Runtime.UnownedCPtrArray<GISharp.Runtime.Utf8>"
                        or "GISharp.Runtime.UnownedCPtrArray<GISharp.Runtime.Filename>"
                        or "GISharp.Runtime.UnownedZeroTerminatedCPtrArray<GISharp.Runtime.Utf8>"
                        or "GISharp.Runtime.UnownedZeroTerminatedCPtrArray<GISharp.Runtime.Filename>"
                ? type
                : null;
        }

        // the argument for a parameter of the type, of a string[] (the
        // unowned array keeps the Strv alive)
        static string GetStringArrayArgument(this string type, string name, bool isNullable)
        {
            var element = type[(type.IndexOf('<') + 1)..^1];
            var strv =
                $"new GISharp.Lib.GLib.Strv<{element}>({name}{(isNullable ? "" : $" ?? throw new System.ArgumentNullException(nameof({name}))")})";
            var argument = type.StartsWith(
                "GISharp.Runtime.UnownedCPtrArray<",
                StringComparison.Ordinal
            )
                ? $"({type}){strv}"
                : strv;
            return isNullable ? $"{name} is null ? default({type}) : {argument}" : argument;
        }

        /// <summary>
        /// Gets the names of managed wrapper objects (this and parameters)
        /// that must be kept alive for the duration of an unmanaged call.
        /// </summary>
        static IEnumerable<string> GetKeepAliveNames(this GICallable callable)
        {
            // Note: elements of weak arrays of wrappers are passed as raw
            // pointers and are not kept alive here; callers normally still hold
            // the element wrappers.
            static bool IsWrapper(GIArg arg)
            {
                // (a Filename, also a temporary one, converted from a string,
                // and other strings that are objects)
                if (
                    arg.Type.GirName == "filename"
                    || arg.GetSpecializedManagedType()
                        is "GISharp.Runtime.ByteString"
                            or "GISharp.Lib.GLib.DBusObjectPath"
                            or "GISharp.Lib.GLib.DBusSignature"
                )
                {
                    return true;
                }
                if (arg.Type is Gir.Array || arg.Type.IsValueType())
                {
                    return false;
                }
                if (arg.Type.Interface is not (Class or Interface or Record or Gir.Boxed or Union))
                {
                    return false;
                }
                var managedType = arg.Type.GetManagedType();
                // ref structs (spans, Unowned*) can't be boxed and don't need it
                return !managedType.StartsWith("System.", StringComparison.Ordinal)
                    && !managedType.Contains("Span<", StringComparison.Ordinal)
                    && !managedType.Contains("Unowned", StringComparison.Ordinal);
            }

            if (
                (callable is Method method && !method.IsExtensionMethod)
                || callable is VirtualMethod
            )
            {
                var instance = callable.Parameters.InstanceParameter;
                if (instance is not null && !instance.Type.IsValueType())
                {
                    yield return "this";
                }
            }

            foreach (var arg in callable.ManagedParameters.Where(x => x.Direction != "out"))
            {
                if (IsWrapper(arg))
                {
                    yield return arg.ManagedName;
                }
                else if (
                    arg.Type is Gir.Array
                    && arg.GetSpecializedManagedType() is { } type
                    && (
                        type.StartsWith(
                            "GISharp.Runtime.UnownedCPtrArray<",
                            StringComparison.Ordinal
                        )
                        || type.StartsWith(
                            "GISharp.Runtime.UnownedZeroTerminatedCPtrArray<",
                            StringComparison.Ordinal
                        )
                    )
                )
                {
                    // (a ref struct, of which the owner, e.g. a Strv, may be
                    // a temporary object)
                    yield return $"{arg.ManagedName}.Owner";
                }
            }
        }

        /// <summary>
        /// Gets statements for invoking a callable
        /// </summary>
        /// <remarks>
        /// This generates the required code to invoke an unmanaged callable
        /// from managed code, including marshsalling all of the arguments.
        /// </remarks>
        /// <param name="callable">The GIR callable node</param>
        /// <param name="invokeMethod">An expression describing the pinvoke method</param>
        internal static BlockSyntax GetInvokeBlock(
            this GICallable callable,
            string invokeMethod,
            bool checkArgs = true
        )
        {
            var block = Block();
            var fixedStatements = new List<FixedStatementSyntax>();
            var cleanupStatements = new List<StatementSyntax>();
            var asyncCleanupStatements = new List<StatementSyntax>();

            // might need to do some extra arg checks first

            // strings are marshalled without a null check (a null string is a
            // NULL pointer)
            foreach (
                var arg in callable.ManagedParameters.Where(x =>
                    x.Direction == "in" && x.IsManagedString() && !x.IsNullable
                )
            )
            {
                block = block.AddStatements(
                    ExpressionStatement(
                        ParseExpression(
                            $"System.ArgumentNullException.ThrowIfNull({arg.ManagedName}, nameof({arg.ManagedName}))"
                        )
                    )
                );
            }

            // structs that are not valid when they are default (gs:check-valid),
            // e.g. a GtkTextIter, which GTK would dereference (a crash), are
            // checked by the static CheckValid() of the struct
            static bool isCheckValid(GIArg arg) =>
                arg.Direction != "out"
                && arg.Type.Interface is Record record
                && record.Element.Attribute(gs + "check-valid").AsBool();
            if (
                callable is Method { IsExtensionMethod: false } instanceMethod
                && instanceMethod.Parameters.InstanceParameter is { } instance
                && isCheckValid(instance)
            )
            {
                block = block.AddStatements(
                    ParseStatement(
                        $"{instance.Type.GetManagedType()}.CheckValid(in this, \"this\");\n"
                    )
                );
            }
            foreach (var arg in callable.ManagedParameters.Where(isCheckValid))
            {
                var check = arg.IsNullableValueTypePointer()
                    ? $"if ({arg.ManagedName}.HasValue) {{ {arg.Type.GetManagedType()}.CheckValid({arg.ManagedName}.Value, nameof({arg.ManagedName})); }}\n"
                    : $"{arg.Type.GetManagedType()}.CheckValid(in {arg.ManagedName}, nameof({arg.ManagedName}));\n";
                block = block.AddStatements(ParseStatement(check));
            }

            // call check arg method
            if (checkArgs)
            {
                var expression = ParseExpression($"Check{callable.ManagedName}Args");
                var invocation = InvocationExpression(expression);
                foreach (var arg in callable.ManagedParameters.Where(x => x.Direction != "out"))
                {
                    var @ref =
                        arg.Direction == "inout"
                        || (
                            arg.Direction == "in" && arg.IsByRefValueType() && !arg.IsConstPointer()
                        )
                            ? "ref "
                            : "";
                    var item = Argument(ParseExpression($"{@ref}{arg.ManagedName}"));
                    invocation = invocation.AddArgumentListArguments(item);
                }
                block = block.AddStatements(ExpressionStatement(invocation));
            }

            // marshal managed parameters to unmanaged parameters

            var managedParameters = callable.ManagedParameters.Cast<GIArg>();

            if (callable is Method || callable is VirtualMethod)
            {
                var instanceParameter = callable.Parameters.InstanceParameter;
                if (callable is Method method && method.IsExtensionMethod)
                {
                    // add the instance parameter to the list to be marshalled
                    managedParameters = managedParameters.Prepend(instanceParameter);
                }
                else
                {
                    var identifier = instanceParameter.ManagedName;
                    var managedType = instanceParameter.Type.GetManagedType();
                    var unmanagedType = instanceParameter.Type.GetUnmanagedType();
                    if (instanceParameter.Type.IsValueType())
                    {
                        if (unmanagedType.Contains('*') && managedType != "System.IntPtr")
                        {
                            // struct passed by reference
                            var statement = ExpressionStatement(
                                ParseExpression($"var {identifier}_ = this_")
                            );
                            fixedStatements.Add(
                                FixedStatement(
                                    VariableDeclaration(ParseTypeName(unmanagedType))
                                        .AddVariables(
                                            VariableDeclarator("this_")
                                                .WithInitializer(
                                                    EqualsValueClause(ParseExpression("&this"))
                                                )
                                        ),
                                    Block()
                                )
                            );
                            block = block.AddStatements(statement);
                        }
                        else
                        {
                            // struct passed by value
                            var expression = ParseExpression($"var {identifier}_ = this");
                            block = block.AddStatements(ExpressionStatement(expression));
                        }
                    }
                    else
                    {
                        // opaque type passed by reference
                        var getter =
                            instanceParameter.TransferOwnership == "none"
                                ? "UnsafeHandle"
                                : "Take()";
                        var expression = ParseExpression(
                            $"var {identifier}_ = ({unmanagedType}){getter}"
                        );
                        block = block.AddStatements(ExpressionStatement(expression));
                    }
                }
            }

            // Callbacks allocate a GCHandle and strings (and UTF-8 bytes) may
            // allocate a temporary copy, so they go last: marshalling other arguments can
            // throw and nothing would free them.
            foreach (
                var arg in callable
                    .ManagedParameters.Where(x => x.Direction != "out" || x.IsCallerAllocates)
                    .OrderBy(x =>
                        x.Type.Interface is Callback ? 2
                        : x.IsManagedString() || x.IsUtf8Bytes ? 1
                        : 0
                    )
            )
            {
                block = block.AddStatements(
                    arg.GetMarshalManagedToUnmanagedStatements(
                        out var fixedStatement,
                        cleanupStatements: cleanupStatements,
                        asyncCleanupStatements: asyncCleanupStatements
                    )
                );
                if (fixedStatement is not null)
                {
                    fixedStatements.Add(fixedStatement);
                }
            }

            // everything after this runs in try/finally with the cleanup
            var cleanupFrom = block.Statements.Count;

            foreach (
                var arg in callable.Parameters.RegularParameters.Where(x =>
                    x.Direction == "out" && !x.IsCallerAllocates
                )
            )
            {
                block = block.AddStatements(arg.GetOutVariableDeclaration());
            }

            if (callable.IsAsync)
            {
                var returnTypes = callable.ReturnValue.GetAsyncReturnTypes();
                var completionType = returnTypes switch
                {
                    var x when x.Skip(1).Any() =>
                        $"{typeof(TaskCompletionSource)}<{typeof(ValueTuple)}<{string.Join(", ", returnTypes)}>>",
                    var x when x.Any() =>
                        $"{typeof(TaskCompletionSource)}<{string.Join(", ", returnTypes)}>",
                    _ => $"{typeof(TaskCompletionSource)}<{typeof(ValueTuple)}>",
                };

                var completionVarExpression = $"var completionSource = new {completionType}()";
                block = block.AddStatements(
                    ExpressionStatement(ParseExpression(completionVarExpression))
                );

                var callbackArg = callable.Parameters.Single(x =>
                    x.Type.CType == "GAsyncReadyCallback"
                );
                var callbackExpression =
                    $"var {callbackArg.ManagedName}_ = (delegate* unmanaged[Cdecl] <GISharp.Lib.GObject.Object.UnmanagedStruct*, GISharp.Lib.Gio.AsyncResult.UnmanagedStruct*, System.IntPtr, void>)&{callable.AsyncFinish}";
                block = block.AddStatements(
                    ExpressionStatement(ParseExpression(callbackExpression))
                );

                var userDataArg = callable.Parameters.RegularParameters.ElementAt(
                    callbackArg.ClosureIndex
                );
                var userDataExpression =
                    $"var {userDataArg.ManagedName}_ = ({typeof(IntPtr)}){typeof(GCHandle)}.Alloc(completionSource)";
                block = block.AddStatements(
                    ExpressionStatement(ParseExpression(userDataExpression))
                );
            }

            if (callable.ThrowsGErrorException)
            {
                // error parameters are always ref, so we need to initialize it with a value
                var errorArg = callable.Parameters.ErrorParameter.ManagedName;
                var expression = ParseExpression(
                    $"var {errorArg}_ = default(GISharp.Lib.GLib.Error.UnmanagedStruct*)"
                );
                block = block.AddStatements(ExpressionStatement(expression));
            }

            // emit the PInvoke statement to call into unmanaged code

            var invocationExpression = ParseExpression(invokeMethod);

            invocationExpression = InvocationExpression(invocationExpression)
                .WithArgumentList(callable.Parameters.GetArgumentList("_"));

            if (callable.ReturnValue.Type.GirName != "none" && !callable.ReturnValue.IsSkip)
            {
                invocationExpression = ParseExpression($"var ret_ = {invocationExpression}");
            }

            block = block.AddStatements(ExpressionStatement(invocationExpression));

            // memory used by an async operation is released when it completes
            if (asyncCleanupStatements.Count > 0)
            {
                block = block.AddStatements(
                    ExpressionStatement(
                        ParseExpression(
                            // synchronously, so that it runs when the task
                            // completes, before an await of it continues
                            $"completionSource.Task.ContinueWith(_ => {{ {string.Join(" ", asyncCleanupStatements)} }}, {typeof(CancellationToken)}.None, {typeof(TaskContinuationOptions)}.{nameof(TaskContinuationOptions.ExecuteSynchronously)}, {typeof(TaskScheduler)}.Default)"
                        )
                    )
                );
            }

            // If callback scope for any parameter was "call", then we need to
            // free the managed delegate

            foreach (var arg in callable.Parameters.Where(x => x.Scope == "call"))
            {
                // other callbacks of async functions (e.g. progress callbacks)
                // can be called until the async operation completes
                var free = callable.IsAsync
                    ? $"completionSource.Task.ContinueWith(_ => {arg.ManagedName}Handle.Free(), {typeof(TaskScheduler)}.Default)"
                    : $"{arg.ManagedName}Handle.Free()";
                StatementSyntax freeStatement = ExpressionStatement(ParseExpression(free));
                if (arg.IsNullable)
                {
                    freeStatement = IfStatement(
                        ParseExpression($"{arg.ManagedName} is not null"),
                        Block(freeStatement)
                    );
                }
                block = block.AddStatements(freeStatement);
            }

            // Check for unhandled managed exception
            block = block.AddStatements(
                ExpressionStatement(
                    ParseExpression("GISharp.Runtime.GMarshal.PopUnhandledException()")
                )
            );

            // Check for GError and throw GError exception

            if (callable.ThrowsGErrorException)
            {
                var errorArg = callable.Parameters.ErrorParameter.ManagedName;
                var condition = ParseExpression($"{errorArg}_ is not null");
                var getter =
                    $"{typeof(Opaque)}.{nameof(Opaque.GetInstance)}<GISharp.Lib.GLib.Error>";
                var ownership = $"{typeof(Transfer)}.{nameof(Transfer.Full)}";
                var marshalExpression = ParseExpression(
                    $"var {errorArg} = {getter}((System.IntPtr){errorArg}_, {ownership})"
                );
                var marshalStatement = ExpressionStatement(marshalExpression);
                var exceptionExpression = ParseExpression(
                    $"new GISharp.Lib.GLib.Error.Exception({errorArg})"
                );
                var throwStatement = ThrowStatement(exceptionExpression);
                block = block.AddStatements(
                    IfStatement(condition, Block(marshalStatement, throwStatement))
                );
            }

            // marshal out args back to managed args

            foreach (
                var p in callable.ManagedParameters.RegularParameters.Where(x =>
                    x.Direction != "in"
                    && !x.IsCallerAllocates
                    && !(x.Direction == "inout" && x.Type.IsValueType())
                )
            )
            {
                block = block.AddStatements(p.GetMarshalUnmanagedToManagedStatements(false));
            }
            foreach (
                var p in callable.ManagedParameters.RegularParameters.Where(x =>
                    x.IsCallerAllocatedBoxed()
                )
            )
            {
                block = block.AddStatements(p.GetMarshalCallerAllocatedBoxedStatement());
            }

            // emit the return statement

            if (callable is Constructor constructor)
            {
                if (callable.IsCheckReturn)
                {
                    // (see GetCheckReturnMethodDeclaration()) Nothing owns the
                    // return value yet, so a check that throws for one that is
                    // not NULL must free it.
                    var expression = ParseExpression(
                        $"Check{callable.ManagedName}Return((System.IntPtr)ret_)"
                    );
                    block = block.AddStatements(ExpressionStatement(expression));
                }
                // constructor static methods return the unmanaged value directly
                // for use in the actual C# constructor
                block = block.AddStatements(ReturnStatement(ParseExpression("ret_")));
            }
            else if (callable.IsAsync)
            {
                block = block.AddStatements(
                    ReturnStatement(ParseExpression("completionSource.Task"))
                );
            }
            else if (callable.ReturnValue.Type.GirName != "none" && !callable.ReturnValue.IsSkip)
            {
                foreach (var s in callable.ReturnValue.GetMarshalUnmanagedToManagedStatements())
                {
                    block = block.AddStatements(s);
                }
                if (callable.IsCheckReturn)
                {
                    var expression = ParseExpression($"Check{callable.ManagedName}Return(ret)");
                    block = block.AddStatements(ExpressionStatement(expression));
                }
                var @ref = callable.ReturnValue.IsRefReturn() ? "ref " : "";
                block = block.AddStatements(ReturnStatement(ParseExpression($"{@ref}ret")));
            }

            // Keep managed wrappers alive until the unmanaged call has returned
            // and the return value and out parameters (which may point into
            // memory owned by the wrappers) have been marshalled. Otherwise,
            // after reading UnsafeHandle, the JIT may consider the wrapper dead
            // and the finalizer could free the unmanaged object while it is
            // still in use.
            var keepAlive = callable
                .GetKeepAliveNames()
                .Select(n =>
                    (StatementSyntax)ExpressionStatement(
                        ParseExpression($"System.GC.KeepAlive({n})")
                    )
                )
                .ToArray();
            if (keepAlive.Length > 0)
            {
                if (block.Statements.LastOrDefault() is ReturnStatementSyntax returnStatement)
                {
                    block = block.WithStatements(
                        block
                            .Statements.RemoveAt(block.Statements.Count - 1)
                            .AddRange(keepAlive)
                            .Add(returnStatement)
                    );
                }
                else
                {
                    block = block.AddStatements(keepAlive);
                }
            }

            if (cleanupStatements.Count > 0)
            {
                block = Block(
                    block
                        .Statements.Take(cleanupFrom)
                        .Append(
                            TryStatement(
                                Block(block.Statements.Skip(cleanupFrom)),
                                default,
                                FinallyClause(Block(cleanupStatements))
                            )
                        )
                );
            }

            foreach (var s in fixedStatements)
            {
                block = Block(s.WithStatement(block));
            }

            return block;
        }

        /// <summary>
        /// Gets XML doc comment for thowing a GError exception or default trivia
        /// if the callable does not throw.
        /// </summary>
        public static SyntaxTriviaList GetGErrorExceptionDocCommentTrivia(this GICallable callable)
        {
            if (!callable.ThrowsGErrorException)
            {
                return default;
            }
            var builder = new StringBuilder();
            builder.AppendLine("/// <exception cref=\"GISharp.Lib.GLib.Error.Exception\">");
            builder.AppendLine("/// On error");
            builder.AppendLine("/// </exception>");

            return ParseLeadingTrivia(builder.ToString());
        }

        /// <summary>
        /// Gets a method declaration for an async finish method implementation
        /// </summary>
        public static MethodDeclarationSyntax GetFinishMethodDeclaration(this GICallable callable)
        {
            var instanceParameter = callable.Parameters.InstanceParameter;
            var resultParameter = callable.Parameters.RegularParameters.Single(x =>
                x.Type.CType == "GAsyncResult*"
            );
            var parameterList = string.Format(
                "({0} sourceObject_, {1} {2}_, System.IntPtr userData_)",
                "GISharp.Lib.GObject.Object.UnmanagedStruct*",
                "GISharp.Lib.Gio.AsyncResult.UnmanagedStruct*",
                resultParameter.ManagedName
            );
            return MethodDeclaration(PredefinedType(Token(VoidKeyword)), callable.ManagedName)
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
                .WithParameterList(ParseParameterList(parameterList));
        }

        /// <summary>
        /// Gets a method statements for an async finish method implementation
        /// </summary>
        internal static IEnumerable<StatementSyntax> GetFinishMethodStatements(
            this GICallable callable,
            string invokeMethod
        )
        {
            var tryStatement = TryStatement();

            if (callable.Parameters.InstanceParameter is not null)
            {
                var instanceName = callable.Parameters.InstanceParameter.ManagedName;
                var instanceType = callable.Parameters.InstanceParameter.Type.GetUnmanagedType();
                tryStatement = tryStatement.AddBlockStatements(
                    ExpressionStatement(
                        ParseExpression($"var {instanceName}_ = ({instanceType})sourceObject_")
                    )
                );
            }

            // outside of the try block, so that the catch block can complete
            // the task
            yield return CallbackExtensions.beginCallback;
            var gcHandleExpression = $"var userData = ({typeof(GCHandle)})userData_";
            yield return ExpressionStatement(ParseExpression(gcHandleExpression));

            var returnTypes = callable.ReturnValue.GetAsyncReturnTypes();
            var completionType = returnTypes switch
            {
                var x when x.Skip(1).Any() =>
                    $"{typeof(TaskCompletionSource)}<{typeof(ValueTuple)}<{string.Join(", ", returnTypes)}>>",
                var x when x.Any() =>
                    $"{typeof(TaskCompletionSource)}<{string.Join(", ", returnTypes)}>",
                _ => $"{typeof(TaskCompletionSource)}<{typeof(ValueTuple)}>",
            };
            var targetExpression = $"var completionSource = ({completionType})userData.Target!";
            yield return ExpressionStatement(ParseExpression(targetExpression));

            var gcHandleFreeExpression = "userData.Free()";
            yield return ExpressionStatement(ParseExpression(gcHandleFreeExpression));

            foreach (
                var arg in callable.Parameters.RegularParameters.Where(x =>
                    x.Direction == "out" && !x.IsCallerAllocates
                )
            )
            {
                tryStatement = tryStatement.AddBlockStatements(arg.GetOutVariableDeclaration());
            }

            if (callable.ThrowsGErrorException)
            {
                var errorParameter = callable.Parameters.ErrorParameter.ManagedName;
                var errorExpression = ParseExpression(
                    $"var {errorParameter}_ = default(GISharp.Lib.GLib.Error.UnmanagedStruct*)"
                );
                tryStatement = tryStatement.AddBlockStatements(
                    ExpressionStatement(errorExpression)
                );
            }

            ExpressionSyntax invocationExpression = InvocationExpression(
                    ParseExpression(invokeMethod)
                )
                .WithArgumentList(callable.Parameters.GetArgumentList("_"));
            if (!callable.ReturnValue.IsSkip && callable.ReturnValue.Type.GirName != "none")
            {
                invocationExpression = ParseExpression($"var ret_ = {invocationExpression}");
            }
            var invocationStatement = ExpressionStatement(invocationExpression);
            tryStatement = tryStatement.AddBlockStatements(invocationStatement);

            if (callable.ThrowsGErrorException)
            {
                var errorParameter = callable.Parameters.ErrorParameter.ManagedName;
                var ifErrorStatement = string.Format(
                    @"if ({0}_ is not null) {{
                        var {0} = {1}.{2}<{3}>((System.IntPtr){0}_, {4}.{5});
                        completionSource.SetException(new {6}({0}));
                        return;
                    }}
                    ",
                    errorParameter,
                    typeof(Opaque),
                    nameof(Opaque.GetInstance),
                    "GISharp.Lib.GLib.Error",
                    typeof(Transfer),
                    nameof(Transfer.Full),
                    "GISharp.Lib.GLib.Error.Exception"
                );
                tryStatement = tryStatement.AddBlockStatements(ParseStatement(ifErrorStatement));
            }

            var returnValues = new List<string>();

            foreach (
                var arg in callable.ManagedParameters.RegularParameters.Where(x =>
                    x.Direction != "in"
                )
            )
            {
                var statements = arg.GetMarshalUnmanagedToManagedStatements();
                tryStatement = tryStatement.AddBlockStatements(statements);
                returnValues.Add(arg.ManagedName);
            }

            if (!callable.ReturnValue.IsSkip && callable.ReturnValue.IsGValuePointer())
            {
                // (converted now, while it is valid: its owner, e.g. the
                // GTask, frees it after the callback; or freed then, if it
                // is transfer full, also if the conversion throws)
                var convert = "var ret = ret_ is null ? null : ret_->Get();";
                if (callable.ReturnValue.TransferOwnership == "full")
                {
                    convert =
                        "object? ret; try { ret = ret_ is null ? null : ret_->Get(); } finally { if (ret_ is not null) { ret_->Unset(); GISharp.Runtime.GMarshal.Free((System.IntPtr)ret_); } }";
                }
                tryStatement = tryStatement.AddBlockStatements(ParseStatement(convert + "\n"));
                returnValues.Insert(0, "ret");
            }
            else if (!callable.ReturnValue.IsSkip && callable.ReturnValue.Type.GirName != "none")
            {
                var statements = callable.ReturnValue.GetMarshalUnmanagedToManagedStatements();
                tryStatement = tryStatement.AddBlockStatements(statements);
                var ret = "ret";
                if (callable.ThrowsGErrorException && callable.ReturnValue.IsNullable)
                {
                    ret += "!";
                }
                returnValues.Insert(0, ret);
            }

            var returnValue =
                returnValues.Count != 0
                    ? $"({string.Join(", ", returnValues)})"
                    : $"default({typeof(ValueTuple)})";
            var returnExpression = ParseExpression($"completionSource.SetResult({returnValue})");
            tryStatement = tryStatement.AddBlockStatements(ExpressionStatement(returnExpression));

            tryStatement = tryStatement.AddCatches(
                CatchClause()
                    .WithDeclaration(
                        CatchDeclaration(ParseTypeName("System.Exception"), ParseToken("ex"))
                    )
                    .WithBlock(
                        Block(
                            // e.g. marshalling the result failed: the task
                            // would never complete otherwise
                            IfStatement(
                                ParseExpression("!completionSource.TrySetException(ex)"),
                                Block(
                                    ExpressionStatement(
                                        ParseExpression(
                                            "GISharp.Runtime.GMarshal.PushUnhandledException(ex)"
                                        )
                                    )
                                )
                            )
                        )
                    )
            );

            yield return tryStatement.WithEndCallback();
        }

        /// <summary>
        /// Gets a statement that invokes a managed callback.
        /// </summary>
        static StatementSyntax GetInvokeManagedCallbackStatement(
            this GICallable callable,
            string methodName = null,
            bool skipReturnValue = false
        )
        {
            var invokeExpression = InvocationExpression(
                IdentifierName(methodName ?? callable.ManagedName)
            );
            var argList = callable.ManagedParameters.GetArgumentList();
            if (callable.ParentNode is Field)
            {
                // The first parameter is the instance parameter for a virtual
                // method, so skip it
                argList = ArgumentList(SeparatedList(argList.Arguments.Skip(1)));
            }
            invokeExpression = invokeExpression.WithArgumentList(argList);

            StatementSyntax statement = ExpressionStatement(invokeExpression);
            if (!skipReturnValue && callable.ReturnValue.Type.GirName != "none")
            {
                statement = LocalDeclarationStatement(
                    VariableDeclaration(ParseTypeName("var"))
                        .AddVariables(
                            VariableDeclarator(ParseToken("ret"))
                                .WithInitializer(EqualsValueClause(invokeExpression))
                        )
                );
            }
            return statement;
        }

        /// <summary>
        /// Gets the statements for implementing an unmanaged callback function
        /// </summary>
        public static IEnumerable<StatementSyntax> GetCallbackStatements(this GICallable callable)
        {
            var catchType = ParseTypeName("System.Exception");
            var catchStatement = ExpressionStatement(
                ParseExpression("GISharp.Runtime.GMarshal.PushUnhandledException(ex)")
            );
            yield return CallbackExtensions.beginCallback;
            yield return TryStatement()
                .WithBlock(callable.GetCallbackTryBlock())
                .AddCatches(
                    CatchClause()
                        .WithDeclaration(CatchDeclaration(catchType, ParseToken("ex")))
                        .WithBlock(Block(catchStatement))
                )
                .WithEndCallback();

            if (callable.ReturnValue.Type.GirName != "none")
            {
                var returnType = callable.ReturnValue.Type.GetUnmanagedType();
                var expression = ParseExpression($"default({returnType})");
                yield return ReturnStatement(expression);
            }
        }

        static BlockSyntax GetCallbackTryBlock(this GICallable callable)
        {
            var block = Block();
            var fixedStatements = new List<FixedStatementSyntax>();

            foreach (var arg in callable.ManagedParameters)
            {
                foreach (var s in arg.GetCallbackMarshalInStatements())
                {
                    block = block.AddStatements(s);
                }
            }

            var dataParam = callable.Parameters.RegularParameters.Single(x => x.ClosureIndex >= 0);
            var dataParamName = dataParam.ManagedName;

            var ghHandleType = typeof(GCHandle).FullName;
            var userDataType = callable is Signal ? typeof(CClosureData).FullName : "UserData";
            block = block.AddStatements(
                ExpressionStatement(
                    ParseExpression($"var gcHandle = ({ghHandleType}){dataParamName}_")
                ),
                ExpressionStatement(
                    ParseExpression($"var {dataParamName} = ({userDataType})gcHandle.Target!")
                )
            );

            var skipReturnValue =
                callable.ThrowsGErrorException && callable.ReturnValue.Type.GirName == "gboolean";

            var callbackName = $"{dataParamName}.Callback";
            if (callable is Signal)
            {
                callbackName = $"(({callable.ManagedName}Handler){callbackName})";
            }
            block = block.AddStatements(
                callable.GetInvokeManagedCallbackStatement(callbackName, skipReturnValue)
            );
            block = block.AddStatements(
                callable
                    .ManagedParameters.Select(x => x.GetCallbackMarshalOutStatement())
                    .Where(x => x is not null)
                    .ToArray()
            );

            if (callable is not Signal)
            {
                block = block.AddStatements(
                    IfStatement(
                        ParseExpression(
                            $"{dataParamName}.Scope == {typeof(CallbackScope)}.{nameof(CallbackScope.Async)}"
                        ),
                        Block(ExpressionStatement(ParseExpression("gcHandle.Free()")))
                    )
                );
            }

            if (skipReturnValue)
            {
                // callbacks that throw and return bool should always return true
                block = block.AddStatements(
                    ReturnStatement(ParseExpression("GISharp.Runtime.Boolean.True"))
                );
            }
            else if (callable.ReturnValue.Type.GirName != "none")
            {
                block = block.AddStatements(
                    callable.ReturnValue.GetMarshalManagedToUnmanagedStatements(
                        out var fixedStatement
                    )
                );
                if (fixedStatement is not null)
                {
                    fixedStatements.Add(fixedStatement);
                }
                block = block.AddStatements(ReturnStatement(ParseExpression("ret_")));
            }

            foreach (var s in fixedStatements)
            {
                block = Block(s.WithStatement(block));
            }

            return block;
        }
    }
}
