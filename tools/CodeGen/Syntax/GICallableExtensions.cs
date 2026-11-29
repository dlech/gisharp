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
                .WithModifiers(declaration.Modifiers)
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
        /// Gets the names of managed wrapper objects (this and parameters)
        /// that must be kept alive for the duration of an unmanaged call.
        /// </summary>
        static IEnumerable<string> GetKeepAliveNames(this GICallable callable)
        {
            // Note: elements of arrays of wrappers are passed as raw pointers and
            // are not kept alive here (the managed array type is a ref struct);
            // callers normally still hold the element wrappers.
            static bool IsWrapper(GIArg arg)
            {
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
                            arg.Direction == "in"
                            && arg.IsByRefValueType()
                            && !arg.Type.CType.Contains("const")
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

            // Callbacks allocate a GCHandle and strings may allocate a
            // temporary copy, so they go last: marshalling other arguments can
            // throw and nothing would free them.
            foreach (
                var arg in callable
                    .ManagedParameters.Where(x => x.Direction != "out" || x.IsCallerAllocates)
                    .OrderBy(x =>
                        x.Type.Interface is Callback ? 2
                        : x.IsManagedString() ? 1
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

            if (!callable.ReturnValue.IsSkip && callable.ReturnValue.Type.GirName != "none")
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

            yield return tryStatement;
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
            yield return TryStatement()
                .WithBlock(callable.GetCallbackTryBlock())
                .AddCatches(
                    CatchClause()
                        .WithDeclaration(CatchDeclaration(catchType, ParseToken("ex")))
                        .WithBlock(Block(catchStatement))
                );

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
