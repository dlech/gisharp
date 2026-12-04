// SPDX-License-Identifier: MIT
// Copyright (c) 2018-2021 David Lechner <david@lechnology.com>

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using GISharp.CodeGen.Gir;
using GISharp.Runtime;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;
using static Microsoft.CodeAnalysis.CSharp.SyntaxKind;

namespace GISharp.CodeGen.Syntax
{
    public static class CallbackExtensions
    {
        /// <summary>
        /// Gets the C# delegate declaration for the managed version of a GIR callback
        /// </summary>
        public static DelegateDeclarationSyntax GetManagedDeclaration(
            this Callback callback,
            string name = null
        )
        {
            var returnType = callback.ReturnValue.GetManagedTypeName();
            var identifier = name ?? callback.ManagedName;
            var parameterList = callback.ManagedParameters.GetParameterList();
            if (callback.ParentNode is Field)
            {
                // The first parameter is the instance parameter for a virtual
                // method, so skip it
                parameterList = ParameterList(SeparatedList(parameterList.Parameters.Skip(1)));
            }
            return DelegateDeclaration(returnType, identifier)
                .AddModifiers(Token(PublicKeyword))
                .WithAttributeLists(callback.GetCommonAttributeLists())
                .WithParameterList(parameterList)
                .WithLeadingTrivia(callback.Doc.GetDocCommentTrivia())
                .WithAdditionalAnnotations(new SyntaxAnnotation("extern doc"));
        }

        /// <summary>
        /// Gets the C# delegate declaration for the unmanaged version of a GIR callback
        /// </summary>
        public static DelegateDeclarationSyntax GetUnmanagedDeclaration(
            this Callback callback,
            string name = null
        )
        {
            var returnType = ParseTypeName(callback.ReturnValue.Type.GetUnmanagedType());
            var identifier = "Unmanaged" + (name ?? callback.ManagedName);

            var girTrivia = TriviaList(
                callback.ReturnValue.GetGirXmlTrivia(),
                EndOfLine("\n"),
                callback.ReturnValue.GetAnnotationTrivia()
            );

            // get parameters, injecting some comments along the way
            var parameterList = ParameterList(
                SeparatedList(
                    callback.Parameters.Select(x =>
                        x.GetParameter()
                            .WithLeadingTrivia(
                                TriviaList(
                                    x.GetGirXmlTrivia(),
                                    EndOfLine("\n"),
                                    x.GetAnnotationTrivia(),
                                    EndOfLine("\n")
                                )
                            )
                    )
                )
            );

            var editorBrowsableAttributeList = AttributeList()
                .AddAttributes(
                    Attribute(ParseName(typeof(EditorBrowsableAttribute).ToString()))
                        .AddArgumentListArguments(
                            AttributeArgument(
                                ParseExpression(
                                    $"{typeof(EditorBrowsableState)}.{nameof(EditorBrowsableState.Never)}"
                                )
                            )
                        )
                );

            var unmanagedFunctionPointerAttributeList = AttributeList()
                .AddAttributes(
                    Attribute(ParseName(typeof(UnmanagedFunctionPointerAttribute).FullName))
                        .AddArgumentListArguments(
                            AttributeArgument(
                                ParseExpression(
                                    $"{typeof(CallingConvention)}.{nameof(CallingConvention.Cdecl)}"
                                )
                            )
                        )
                );

            return DelegateDeclaration(returnType, identifier)
                .AddModifiers(
                    Token(PublicKeyword).WithLeadingTrivia(girTrivia),
                    Token(UnsafeKeyword)
                )
                .WithAttributeLists(callback.GetCommonAttributeLists())
                .AddAttributeLists(
                    editorBrowsableAttributeList,
                    unmanagedFunctionPointerAttributeList
                )
                .WithParameterList(parameterList)
                .WithLeadingTrivia(
                    callback.Doc?.GetDocCommentTrivia(false)
                        ?? ParseLeadingTrivia(
                            @"/// <summary>
                    /// Unmanaged callback
                    /// </summary>
                    "
                        )
                );
        }

        // (of a call of the method by a delegate from methodInfo, or, with
        // target, of a call of target, e.g. "provider.DoContentChanged")
        static IEnumerable<StatementSyntax> GetVirtualMethodStatements(
            this Callback callback,
            string target = null
        )
        {
            // e.g. the GValue of GdkContentProviderClass.get_value(), which the
            // caller has initialized and the virtual method fills in
            if (
                callback.ManagedParameters.Any(x =>
                    x.Direction == "out" && x.IsCallerAllocates && x.Type is not Gir.Array
                )
            )
            {
                throw new NotSupportedException(
                    "caller-allocated out parameter of a virtual method"
                );
            }

            var tryStatement = TryStatement();
            var fixedStatements = new List<FixedStatementSyntax>();

            foreach (
                var arg in callback.ManagedParameters.Where(x =>
                    x.Direction != "out" || x.IsCallerAllocates
                )
            )
            {
                var marshalStatements = arg.GetCallbackMarshalInStatements();
                tryStatement = tryStatement.AddBlockStatements(marshalStatements.ToArray());
            }

            var invokeMethod = target ?? $"do{callback.ManagedName}";
            if (target is null)
            {
                var getDelegate = string.Format(
                    "var {0} = (_{1})methodInfo.CreateDelegate(typeof(_{1}), {2})",
                    invokeMethod,
                    callback.ManagedName,
                    callback.ManagedParameters.First().ManagedName
                );
                var getDelegateStatement = ExpressionStatement(ParseExpression(getDelegate));
                tryStatement = tryStatement.AddBlockStatements(getDelegateStatement);
            }

            var returnsValue =
                !callback.ReturnValue.IsSkip && callback.ReturnValue.Type.GirName != "none";

            var invokeStatement = callback.GetInvocationStatement(invokeMethod, !returnsValue);
            tryStatement = tryStatement.AddBlockStatements(invokeStatement);

            foreach (
                var arg in callback.ManagedParameters.Where(x =>
                    x.Direction != "in" && !x.IsCallerAllocates
                )
            )
            {
                if (arg.GetCallbackMarshalOutStatement() is StatementSyntax outStatement)
                {
                    tryStatement = tryStatement.AddBlockStatements(outStatement);
                    continue;
                }
                var statements = arg.GetMarshalManagedToUnmanagedStatements(
                    out var fixedStatement,
                    false
                );
                // optional out parameters may be NULL
                tryStatement = tryStatement.AddBlockStatements(
                    IfStatement(
                        ParseExpression($"{arg.ManagedName}_ is not null"),
                        Block(statements)
                    )
                );
                if (fixedStatement is not null)
                {
                    fixedStatements.Add(fixedStatement);
                }
            }

            if (returnsValue)
            {
                var statements = callback.ReturnValue.GetMarshalManagedToUnmanagedStatements(
                    out var fixedStatement
                );
                tryStatement = tryStatement.AddBlockStatements(statements);
                if (fixedStatement is not null)
                {
                    fixedStatements.Add(fixedStatement);
                }

                var returnStatement = ReturnStatement(ParseExpression("ret_"));
                tryStatement = tryStatement.AddBlockStatements(returnStatement);
            }
            else if (callback.ReturnValue.Type.GirName == "gboolean")
            {
                var returnStatement = ReturnStatement(
                    ParseExpression("GISharp.Runtime.Boolean.True")
                );
                tryStatement = tryStatement.AddBlockStatements(returnStatement);
            }

            // wrap the try block statements in fixed statements, if any
            foreach (var s in fixedStatements)
            {
                tryStatement = tryStatement.WithBlock(Block(s.WithStatement(tryStatement.Block)));
            }

            // if the method has an error parameter, we can propagate any
            // GError exception thrown by the managed callback

            if (callback.ThrowsGErrorException)
            {
                var error = callback.Parameters.ErrorParameter.ManagedName;
                var propagateError = ExpressionStatement(
                    ParseExpression($"GISharp.Lib.GLib.Error.Propagate({error}_, ex.Error)")
                );

                var gErrorExceptionStatements = List<StatementSyntax>().Add(propagateError);

                tryStatement = tryStatement.AddCatches(
                    CatchClause()
                        .WithDeclaration(
                            CatchDeclaration(
                                ParseTypeName("GISharp.Lib.GLib.Error.Exception"),
                                ParseToken("ex")
                            )
                        )
                        .WithBlock(Block(gErrorExceptionStatements))
                );
            }

            // otherwise, we just have to log an unhandled exception since we
            // are returning to unmanaged code, which doesn't know about
            // managed exceptions

            var exception = typeof(Exception).FullName;
            var logUnhandledException = ExpressionStatement(
                ParseExpression("GISharp.Runtime.GMarshal.PushUnhandledException(ex)")
            );

            var exceptionStatements = List<StatementSyntax>().Add(logUnhandledException);

            tryStatement = tryStatement.AddCatches(
                CatchClause()
                    .WithDeclaration(CatchDeclaration(ParseTypeName(exception), ParseToken("ex")))
                    .WithBlock(Block(exceptionStatements))
            );

            yield return tryStatement;

            if (callback.ReturnValue.Type.GirName != "none")
            {
                var returnType = ParseTypeName(callback.ReturnValue.Type.GetUnmanagedType());
                yield return ReturnStatement(DefaultExpression(returnType));
            }
        }

        static QualifiedNameSyntax GetQualifiedName(this Callback callback, bool unmanged = false)
        {
            var @namespace = ParseName($"GISharp.Lib.{callback.Namespace.Name}");
            var prefix = unmanged ? "Unmanaged" : "";
            var name = IdentifierName(prefix + callback.ManagedName);
            return QualifiedName(@namespace, name);
        }

        /// <summary>
        /// Gets the statements for implementing an unmanaged callback function
        /// </summary>
        static IEnumerable<StatementSyntax> GetCallbackStatements(this Callback callback)
        {
            var catchType = ParseTypeName("System.Exception");
            yield return TryStatement()
                .WithBlock(callback.GetCallbackTryBlock())
                .AddCatches(
                    CatchClause()
                        .WithDeclaration(CatchDeclaration(catchType, ParseToken("ex")))
                        .WithBlock(
                            Block(
                                ExpressionStatement(
                                    ParseExpression(
                                        "GISharp.Runtime.GMarshal.PushUnhandledException(ex)"
                                    )
                                )
                            )
                        )
                );

            if (callback.ReturnValue.Type.GirName != "none")
            {
                var returnType = ParseTypeName(callback.ReturnValue.Type.GetUnmanagedType());
                var expression = ParseExpression($"default({returnType})");
                yield return ReturnStatement(expression);
            }
        }

        /// <summary>
        /// Gets the statements for implementing an unmanaged callback function
        /// </summary>
        static IEnumerable<StatementSyntax> GetOldCallbackStatements(this Callback callback)
        {
            var catchType = ParseTypeName("System.Exception");
            var catchStatement = ExpressionStatement(
                ParseExpression("GISharp.Runtime.GMarshal.PushUnhandledException(ex)")
            );
            yield return TryStatement()
                .WithBlock(callback.GetOldCallbackTryBlock())
                .AddCatches(
                    CatchClause()
                        .WithDeclaration(CatchDeclaration(catchType, ParseToken("ex")))
                        .WithBlock(Block(catchStatement))
                );

            if (callback.ReturnValue.Type.GirName != "none")
            {
                var returnType = ParseTypeName(callback.ReturnValue.Type.GetUnmanagedType());
                var expression = ParseExpression($"default({returnType})");
                yield return ReturnStatement(expression);
            }
        }

        static BlockSyntax GetCallbackTryBlock(this Callback callback)
        {
            var dataParam = callback.Parameters.RegularParameters.SingleOrDefault(x =>
                x.ClosureIndex >= 0
            );
            var dataParamName = dataParam.ManagedName;

            var ghHandleType = typeof(GCHandle).FullName;
            var handleStatements = new StatementSyntax[]
            {
                ExpressionStatement(
                    ParseExpression($"var {dataParamName}Handle = ({ghHandleType}){dataParamName}_")
                ),
                ExpressionStatement(
                    ParseExpression(
                        $"var ({dataParamName}, {dataParamName}Scope) = (({callback.ManagedName}, GISharp.Runtime.CallbackScope)){dataParamName}Handle.Target!"
                    )
                ),
            };

            var block = Block();
            var fixedStatements = new List<FixedStatementSyntax>();

            foreach (var arg in callback.ManagedParameters)
            {
                foreach (var s in arg.GetCallbackMarshalInStatements())
                {
                    block = block.AddStatements(s);
                }
            }

            var skipReturnValue =
                callback.ThrowsGErrorException && callback.ReturnValue.Type.GirName == "gboolean";

            block = block.AddStatements(
                callback.GetInvocationStatement($"{dataParamName}.Invoke", skipReturnValue)
            );
            block = block.AddStatements(
                callback
                    .ManagedParameters.Select(x => x.GetCallbackMarshalOutStatement())
                    .Where(x => x is not null)
                    .ToArray()
            );

            if (skipReturnValue)
            {
                // callbacks that throw and return bool should always return true
                block = block.AddStatements(
                    ReturnStatement(ParseExpression("GISharp.Runtime.Boolean.True"))
                );
            }
            else if (callback.ReturnValue.Type.GirName != "none")
            {
                block = block.AddStatements(
                    callback.ReturnValue.GetMarshalManagedToUnmanagedStatements(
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

            // an async callback is only called once, so free the handle even if
            // marshalling or the callback throws
            var freeHandle = IfStatement(
                ParseExpression($"{dataParamName}Scope == GISharp.Runtime.CallbackScope.Async"),
                Block(ExpressionStatement(ParseExpression($"{dataParamName}Handle.Free()")))
            );

            return Block(handleStatements)
                .AddStatements(
                    TryStatement().WithBlock(block).WithFinally(FinallyClause(Block(freeHandle)))
                );
        }

        static BlockSyntax GetOldCallbackTryBlock(this Callback callback)
        {
            var dataParam = callback.Parameters.RegularParameters.SingleOrDefault(x =>
                x.ClosureIndex >= 0
            );
            var dataParamName = dataParam.ManagedName;

            var ghHandleType = typeof(GCHandle).FullName;
            var handleStatements = new StatementSyntax[]
            {
                ExpressionStatement(
                    ParseExpression($"var gcHandle = ({ghHandleType}){dataParamName}_")
                ),
                ExpressionStatement(
                    ParseExpression($"var {dataParamName} = (UserData)gcHandle.Target!")
                ),
            };

            var block = Block();
            var fixedStatements = new List<FixedStatementSyntax>();

            foreach (var arg in callback.ManagedParameters)
            {
                foreach (var s in arg.GetCallbackMarshalInStatements())
                {
                    block = block.AddStatements(s);
                }
            }

            var skipReturnValue =
                callback.ThrowsGErrorException && callback.ReturnValue.Type.GirName == "gboolean";

            block = block.AddStatements(
                callback.GetInvocationStatement($"{dataParamName}.ManagedDelegate", skipReturnValue)
            );
            block = block.AddStatements(
                callback
                    .ManagedParameters.Select(x => x.GetCallbackMarshalOutStatement())
                    .Where(x => x is not null)
                    .ToArray()
            );

            if (skipReturnValue)
            {
                // callbacks that throw and return bool should always return true
                block = block.AddStatements(
                    ReturnStatement(ParseExpression("GISharp.Runtime.Boolean.True"))
                );
            }
            else if (callback.ReturnValue.Type.GirName != "none")
            {
                block = block.AddStatements(
                    callback.ReturnValue.GetMarshalManagedToUnmanagedStatements(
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

            // an async callback is only called once, so free the handle even if
            // marshalling or the callback throws
            var destroy = ParseStatement(
                string.Format(
                    @"if ({0}.Scope == {1}.{2}) {{
                        Destroy({0}_);
                    }}
                    ",
                    dataParamName,
                    typeof(CallbackScope),
                    nameof(CallbackScope.Async)
                )
            );

            return Block(handleStatements)
                .AddStatements(
                    TryStatement().WithBlock(block).WithFinally(FinallyClause(Block(destroy)))
                );
        }

        static StatementSyntax GetInvocationStatement(
            this Callback callback,
            string methodName = null,
            bool skipReturnValue = false
        )
        {
            var invokeExpression = InvocationExpression(
                IdentifierName(methodName ?? callback.ManagedName)
            );
            var argList = callback.ManagedParameters.GetArgumentList();
            if (callback.ParentNode is Field)
            {
                // The first parameter is the instance parameter for a virtual
                // method, so skip it
                argList = ArgumentList(SeparatedList(argList.Arguments.Skip(1)));
            }
            invokeExpression = invokeExpression.WithArgumentList(argList);

            StatementSyntax statement = ExpressionStatement(invokeExpression);
            if (!skipReturnValue && callback.ReturnValue.Type.GirName != "none")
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
        /// Gets the C# class declaration for the factory class of a GIR callback
        /// </summary>
        public static ClassDeclarationSyntax GetDelegateMarshalDeclaration(
            this Callback callback,
            string name = null
        )
        {
            var identifier = (name ?? callback.ManagedName) + "Marshal";
            var syntax = ClassDeclaration(identifier)
                .AddModifiers(Token(PublicKeyword), Token(StaticKeyword), Token(UnsafeKeyword))
                .WithLeadingTrivia(callback.GetDelegateMarshalDocumentationCommentTrivia(name));
            return syntax;
        }

        /// <summary>
        /// Gets the C# delegate factory class members for a GIR callback of a
        /// virtual method
        /// </summary>
        /// <param name="callback">The callback of the field</param>
        /// <param name="method">
        /// The managed method that the virtual method calls, e.g.
        /// "DoContentChanged", or null if there is none
        /// </param>
        /// <param name="implementationType">
        /// For an interface, its implementation interface, which declares the
        /// method, e.g. "GISharp.Lib.Gdk.IPaintableImplementation"; null for a
        /// class
        /// </param>
        public static SyntaxList<MemberDeclarationSyntax> GetVirtualMethodDelegateMarshalMembers(
            this Callback callback,
            string method = null,
            string implementationType = null
        )
        {
            var list = List<MemberDeclarationSyntax>()
                .Add(callback.GetVirtualMethodDelegateMarshalToPointerMethod());
            if (method is null)
            {
                return list;
            }
            var instance = callback.ManagedParameters.First().ManagedName;
            // (the instance of a call of a virtual method is never null,
            // though GIR may annotate the parameter as nullable)
            var target = implementationType is null
                ? $"{instance}!.{method}"
                : $"(({implementationType}){instance}!).{method}";
            var returnType = ParseTypeName(callback.ReturnValue.Type.GetUnmanagedType());
            var callbackMethod = MethodDeclaration(returnType, "Callback")
                .AddModifiers(Token(StaticKeyword))
                .AddAttributeLists(
                    AttributeList()
                        .AddAttributes(
                            Attribute(
                                    ParseName("System.Runtime.InteropServices.UnmanagedCallersOnly")
                                )
                                .AddArgumentListArguments(
                                    AttributeArgument(
                                            ParseExpression(
                                                "new[] { typeof(System.Runtime.CompilerServices.CallConvCdecl) }"
                                            )
                                        )
                                        .WithNameEquals(NameEquals("CallConvs"))
                                )
                        )
                )
                .WithParameterList(callback.Parameters.GetParameterList())
                .WithBody(Block(callback.GetVirtualMethodStatements(target)));
            var field = (Field)callback.ParentNode;
            var overrideMethod = MethodDeclaration(ParseTypeName("void"), "Override")
                .AddModifiers(Token(PublicKeyword), Token(StaticKeyword))
                .AddAttributeLists(
                    AttributeList()
                        .AddAttributes(
                            Attribute(ParseName(typeof(EditorBrowsableAttribute).ToString()))
                                .AddArgumentListArguments(
                                    AttributeArgument(
                                        ParseExpression(
                                            $"{typeof(EditorBrowsableState)}.{nameof(EditorBrowsableState.Never)}"
                                        )
                                    )
                                )
                        )
                )
                .AddParameterListParameters(
                    Parameter(ParseToken("struct_")).WithType(ParseTypeName("System.IntPtr"))
                )
                .WithBody(
                    Block(
                        // (through a pointer of the field's type: the field is
                        // readonly, and a function pointer can't be a type
                        // argument of Unsafe.AsRef())
                        ParseStatement(
                            $"*({callback.GetUnmanagedType()}*)&((UnmanagedStruct*)struct_)->{field.ManagedName} = &Callback;"
                        )
                    )
                )
                .WithLeadingTrivia(
                    ParseLeadingTrivia(
                        $@"/// <summary>
                /// Sets the virtual method of a class (or interface) struct
                /// to call <c>{method}</c>, for class (or interface) init.
                /// </summary>
                "
                    )
                );
            return list.Add(callbackMethod).Add(overrideMethod);
        }

        static MethodDeclarationSyntax GetVirtualMethodDelegateMarshalToPointerMethod(
            this Callback callback
        )
        {
            var type = ParseTypeName($"Unmanaged{callback.ManagedName}");
            var methodInfoParam = Parameter(ParseToken("methodInfo"))
                .WithType(ParseTypeName("System.Reflection.MethodInfo"));
            return MethodDeclaration(type, "Create")
                .AddModifiers(Token(PublicKeyword), Token(StaticKeyword))
                .AddParameterListParameters(methodInfoParam)
                .WithBody(Block(callback.GetUnmanagedDelegateCreateStatements()))
                .WithLeadingTrivia(
                    ParseLeadingTrivia(
                        @"/// <summary>
                /// Creates an unmanaged delegate from a managed delegate.
                /// </summary>
                "
                    )
                );
        }

        static IEnumerable<StatementSyntax> GetUnmanagedDelegateCreateStatements(
            this Callback callback
        )
        {
            var returnType = ParseTypeName(callback.ReturnValue.Type.GetUnmanagedType());
            var identifier = $"unmanaged{callback.ManagedName.ToPascalCase()}";
            yield return LocalFunctionStatement(returnType, identifier)
                .WithParameterList(callback.Parameters.GetParameterList())
                .WithBody(
                    Block(
                        callback
                            .GetVirtualMethodStatements()
                            // HACK: roslyn doesn't put newlines in local function blocks for some reason
                            .Select(x => x.WithTrailingTrivia(EndOfLine("\n")))
                    )
                );

            yield return ReturnStatement(ParseExpression(identifier));
        }

        /// <summary>
        /// Gets the C# delegate factory class members for a GIR callback
        /// </summary>
        public static SyntaxList<MemberDeclarationSyntax> GetCallbackDelegateMarshalClassMembers(
            this Callback callback,
            string name = null
        )
        {
            var list = List<MemberDeclarationSyntax>();

            // emit FromPointer() method for unmanged>managed

            var fromPointerMethod = MethodDeclaration(
                    name is null ? callback.GetQualifiedName() : ParseTypeName(name),
                    "FromPointer"
                )
                .AddModifiers(Token(PublicKeyword), Token(StaticKeyword))
                .WithParameterList(
                    ParseParameterList(
                        $"({callback.GetUnmanagedType()} callback_, System.IntPtr userData_)"
                    )
                )
                .WithBody(Block(callback.GetMarshalFromPointerMethodStatements()))
                .WithLeadingTrivia(
                    callback.GetMarshalFromPointerMethodDocumentationCommentTrivia(name)
                );
            list = list.Add(fromPointerMethod);

            // if there is user data, then we can make an unmanged-callers-only callback

            if (callback.Parameters.Any(x => x.ClosureIndex >= 0))
            {
                var returnType = ParseTypeName(callback.ReturnValue.Type.GetUnmanagedType());
                var callbackMethod = MethodDeclaration(returnType, "Callback")
                    .AddModifiers(Token(PublicKeyword), Token(StaticKeyword))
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
                    .WithParameterList(callback.Parameters.GetParameterList())
                    .WithBody(Block(callback.GetCallbackStatements()))
                    .WithLeadingTrivia(
                        ParseLeadingTrivia(
                            $@"/// <summary>
                    /// For runtime use only.
                    /// </summary>
                    "
                        )
                    );
                list = list.Add(callbackMethod);
            }

            return list;
        }

        /// <summary>
        /// Gets the C# delegate factory class members for a GIR callback
        /// </summary>
        public static SyntaxList<MemberDeclarationSyntax> GetOldCallbackDelegateMarshalClassMembers(
            this Callback callback
        )
        {
            var list = List<MemberDeclarationSyntax>();

            // emit nested private Data class

            var managedDelegateFieldToken = ParseToken("ManagedDelegate");
            var managedDelegateParamToken = ParseToken(
                managedDelegateFieldToken.Text.ToCamelCase()
            );
            var managedDelegateFieldType = callback.GetQualifiedName();
            var managedDelegateField = FieldDeclaration(
                    VariableDeclaration(managedDelegateFieldType)
                        .AddVariables(VariableDeclarator(managedDelegateFieldToken))
                )
                .AddModifiers(Token(PublicKeyword), Token(ReadOnlyKeyword));

            var scopeFieldToken = ParseToken("Scope");
            var scopeParamToken = ParseToken(scopeFieldToken.Text.ToCamelCase());
            var scopeFieldType = ParseTypeName(typeof(CallbackScope).FullName);
            var scopeField = FieldDeclaration(
                    VariableDeclaration(scopeFieldType)
                        .AddVariables(VariableDeclarator(scopeFieldToken))
                )
                .AddModifiers(Token(PublicKeyword), Token(ReadOnlyKeyword));

            var constructor = ConstructorDeclaration("UserData")
                .AddModifiers(Token(PublicKeyword))
                .AddParameterListParameters(
                    Parameter(managedDelegateParamToken)
                        .WithType(managedDelegateField.Declaration.Type),
                    Parameter(scopeParamToken).WithType(scopeField.Declaration.Type)
                )
                .WithBody(Block())
                .AddBodyStatements(
                    ExpressionStatement(
                        AssignmentExpression(
                            SimpleAssignmentExpression,
                            IdentifierName(managedDelegateFieldToken),
                            IdentifierName(managedDelegateParamToken)
                        )
                    ),
                    ExpressionStatement(
                        AssignmentExpression(
                            SimpleAssignmentExpression,
                            IdentifierName(scopeFieldToken),
                            IdentifierName(scopeParamToken)
                        )
                    )
                );

            var dataClass = ClassDeclaration("UserData")
                .AddMembers(managedDelegateField, scopeField, constructor);
            list = list.Add(dataClass);

            // emit FromPointer() method for unmanged>managed

            var fromPointerMethodParams =
                $"({typeof(IntPtr)} callback_, {typeof(IntPtr)} userData_)";
            var fromPointerReturnType = managedDelegateFieldType;
            var fromPointerMethod = MethodDeclaration(fromPointerReturnType, "FromPointer")
                .AddModifiers(Token(PublicKeyword), Token(StaticKeyword))
                .WithParameterList(ParseParameterList(fromPointerMethodParams))
                .WithBody(Block(callback.GetMarshalFromPointerMethodStatements()))
                .WithLeadingTrivia(
                    callback.GetMarshalFromPointerMethodDocumentationCommentTrivia()
                );
            list = list.Add(fromPointerMethod);

            // emit ToUnmanagedFunctionPointer() method for managed>unmanaged

            var toPointerMethodParams =
                $"({managedDelegateFieldType}? callback, {scopeFieldType} scope)";
            var toPointerReturnType = ParseTypeName(
                string.Format("({0} callback_, {0} notify_, {0} userData_)", typeof(IntPtr))
            );
            var create2Method = MethodDeclaration(toPointerReturnType, "ToUnmanagedFunctionPointer")
                .AddModifiers(Token(PublicKeyword), Token(StaticKeyword))
                .WithParameterList(ParseParameterList(toPointerMethodParams))
                .WithBody(Block(callback.GetMarshalToPointerMethodStatements()))
                .WithLeadingTrivia(callback.GetMarshalToPointerMethodDocumentationCommentTrivia());
            list = list.Add(create2Method);

            // emit unmanaged callback method

            var callbackReturnType = ParseTypeName(callback.ReturnValue.Type.GetUnmanagedType());
            var callbackMethod = MethodDeclaration(callbackReturnType, "UnmanagedCallback")
                .AddModifiers(Token(StaticKeyword))
                .WithParameterList(callback.Parameters.GetParameterList())
                .WithBody(Block(callback.GetOldCallbackStatements()));
            list = list.Add(callbackMethod);

            var callbackDelegateVariable = VariableDeclarator("UnmanagedCallbackDelegate")
                .WithInitializer(EqualsValueClause(IdentifierName(callbackMethod.Identifier)));
            var callbackDelegateField = FieldDeclaration(
                    VariableDeclaration(callback.GetQualifiedName(true))
                        .AddVariables(callbackDelegateVariable)
                )
                .AddModifiers(Token(StaticKeyword), Token(ReadOnlyKeyword));
            list = list.Add(callbackDelegateField);

            var callbackMarshalToPointerExpression = ParseExpression(
                string.Format(
                    "{0}.{1}({2})",
                    typeof(Marshal),
                    nameof(Marshal.GetFunctionPointerForDelegate),
                    callbackDelegateVariable.Identifier
                )
            );
            var callbackPointer = FieldDeclaration(
                    VariableDeclaration(ParseTypeName("System.IntPtr"))
                        .AddVariables(
                            VariableDeclarator("callback_")
                                .WithInitializer(
                                    EqualsValueClause(callbackMarshalToPointerExpression)
                                )
                        )
                )
                .AddModifiers(Token(StaticKeyword), Token(ReadOnlyKeyword));
            list = list.Add(callbackPointer);

            // emit destroy notify method

            var destroyParamList = ParseParameterList($"({typeof(IntPtr)} userData_)");

            var destroyTryStatement = ParseStatement(
                string.Format(
                    @"try {{
                var gcHandle = ({0})userData_;
                gcHandle.Free();
            }}
            catch ({1} ex) {{
                GISharp.Runtime.GMarshal.LogUnhandledException(ex);
            }}
            ",
                    typeof(GCHandle),
                    typeof(Exception)
                )
            );

            var destroyMethod = MethodDeclaration(PredefinedType(Token(VoidKeyword)), "Destroy")
                .AddModifiers(Token(StaticKeyword))
                .WithParameterList(destroyParamList)
                .WithBody(Block(destroyTryStatement));

            list = list.Add(destroyMethod);

            var destroyDelegateVariable = VariableDeclarator("UnmanagedDestroyDelegate")
                .WithInitializer(EqualsValueClause(IdentifierName(destroyMethod.Identifier)));
            var destroyDelegateField = FieldDeclaration(
                    VariableDeclaration(ParseTypeName("GISharp.Lib.GLib.UnmanagedDestroyNotify"))
                        .AddVariables(destroyDelegateVariable)
                )
                .AddModifiers(Token(StaticKeyword), Token(ReadOnlyKeyword));
            list = list.Add(destroyDelegateField);

            var destroyMarshalToPointerExpression = ParseExpression(
                string.Format(
                    "{0}.{1}({2})",
                    typeof(Marshal),
                    nameof(Marshal.GetFunctionPointerForDelegate),
                    destroyDelegateVariable.Identifier
                )
            );
            var destroyPointer = FieldDeclaration(
                    VariableDeclaration(ParseTypeName("System.IntPtr"))
                        .AddVariables(
                            VariableDeclarator("destroy_")
                                .WithInitializer(
                                    EqualsValueClause(destroyMarshalToPointerExpression)
                                )
                        )
                )
                .AddModifiers(Token(StaticKeyword), Token(ReadOnlyKeyword));
            list = list.Add(destroyPointer);

            return list;
        }

        static IEnumerable<StatementSyntax> GetMarshalFromPointerMethodStatements(
            this Callback callback
        )
        {
            var userDataParam = callback.Parameters.SingleOrDefault(x => x.ClosureIndex >= 0);
            if (userDataParam is not null && userDataParam.ManagedName != "userData")
            {
                yield return ExpressionStatement(
                    ParseExpression($"var {userDataParam.ManagedName}_ = userData_")
                );
            }

            var paramList = callback.ManagedParameters.GetParameterList();

            // remove default values
            paramList = paramList.WithParameters(
                SeparatedList(paramList.Parameters.Select(x => x.WithDefault(default)))
            );

            var returnType = callback.ReturnValue.GetManagedTypeName();
            yield return LocalFunctionStatement(returnType, "managedCallback")
                .WithParameterList(paramList)
                .AddBodyStatements(
                    callback
                        .GetInvokeBlock("callback_", checkArgs: false)
                        // HACK: roslyn doesn't put newlines in local function blocks for some reason
                        .Statements.Select(x => x.WithTrailingTrivia(EndOfLine("\n")))
                        .ToArray()
                );

            yield return ReturnStatement(ParseExpression("managedCallback"));
        }

        static IEnumerable<StatementSyntax> GetMarshalToPointerMethodStatements(
            this Callback callback
        )
        {
            yield return IfStatement(
                ParseExpression("callback is null"),
                Block(ReturnStatement(ParseExpression("default")))
            );

            yield return ExpressionStatement(
                ParseExpression("var userData = new UserData(callback, scope)")
            );

            var gcHandleStatement = string.Format(
                "var userData_ = ({0}){1}.{2}(userData)",
                typeof(IntPtr),
                typeof(GCHandle),
                nameof(GCHandle.Alloc)
            );
            yield return ExpressionStatement(ParseExpression(gcHandleStatement));

            const string returnExpression = "(callback_, destroy_, userData_)";
            yield return ReturnStatement(ParseExpression(returnExpression));
        }

        static SyntaxTriviaList GetDelegateMarshalDocumentationCommentTrivia(
            this Callback callback,
            string name = null
        )
        {
            var fieldPrefix = callback.ParentNode is Field ? "_" : "";
            var comments =
                $@"/// <summary>
/// Class for marshalling <see cref=""{fieldPrefix}{name ?? callback.ManagedName}""/> methods.
/// </summary>
";
            return ParseLeadingTrivia(comments);
        }

        static SyntaxTriviaList GetMarshalFromPointerMethodDocumentationCommentTrivia(
            this Callback callback,
            string name = null
        )
        {
            const string template =
                @"/// <summary>
/// Marshals an unmanaged pointer to a <see cref=""{0}""/>.
/// </summary>
";
            var comments = string.Format(template, name ?? callback.ManagedName);
            return ParseLeadingTrivia(comments);
        }

        static SyntaxTriviaList GetMarshalToPointerMethodDocumentationCommentTrivia(
            this Callback callback,
            string name = null
        )
        {
            const string template =
                @"/// <summary>
/// Wraps a <see cref=""{0}""/> in an anonymous method that can
/// be passed to unmanaged code.
/// </summary>
/// <param name=""callback"">The managed callback method to wrap.</param>
/// <param name=""scope"">The lifetime scope of the callback.</param>
/// <returns>
/// A tuple containing a pointer to the unmanaged callback, a pointer to the
/// unmanaged notify function and a pointer to the user data.
/// </returns>
/// <remarks>
/// This function is used to marshal managed callbacks to unmanged
/// code. If the scope is <see cref=""{1}.{2}""/>
/// then it is the caller's responsibility to invoke the notify function
/// when the callback is no longer needed. If the scope is
/// <see cref=""{1}.{3}""/>, then the notify
/// function should be ignored.
/// </remarks>
";
            var comments = string.Format(
                template,
                name ?? callback.ManagedName,
                typeof(CallbackScope),
                nameof(CallbackScope.Call),
                nameof(CallbackScope.Async)
            );

            return ParseLeadingTrivia(comments);
        }
    }
}
