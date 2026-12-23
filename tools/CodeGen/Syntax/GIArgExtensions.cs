// SPDX-License-Identifier: MIT
// Copyright (c) 2018-2021 David Lechner <david@lechnology.com>

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml.Linq;
using GISharp.CodeGen.Gir;
using GISharp.Runtime;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;
using static Microsoft.CodeAnalysis.CSharp.SyntaxKind;
using Signal = GISharp.CodeGen.Gir.Signal;

namespace GISharp.CodeGen.Syntax
{
    public static class GIArgExtensions
    {
        static readonly XNamespace gi = Globals.CoreNamespace;
        static readonly XNamespace gs = Globals.GISharpNamespace;

        /// <summary>
        /// Gets the managed type. If the arg is a buffer type, it gets the
        // specialized type taking into account arg attributes such as nullability,
        /// direction, ownership, etc.
        /// </summary>
        public static string GetSpecializedManagedType(this GIArg arg)
        {
            var type = arg.Type.GetManagedType();
            var isAsync = arg.Ancestors.Any(x => x is GICallable callable && callable.IsAsync);

            // special case for hash functions to match .NET object.GetHash() return value
            if (
                arg is ReturnValue returnValue
                && returnValue.Callable is Method method
                && method.IsHash
            )
            {
                return typeof(int).FullName;
            }

            if (arg.Type.GirName == "utf8")
            {
                if (arg.IsManagedString())
                {
                    return "string";
                }
                if (arg.Direction == "out" && arg.IsCallerAllocates)
                {
                    if (isAsync)
                    {
                        return "System.Memory<byte>";
                    }
                    return "System.Span<byte>";
                }
                if (arg.TransferOwnership == "container")
                {
                    throw new NotSupportedException("can't treat string as container");
                }
                if (arg.TransferOwnership == "none")
                {
                    if (arg.IsNullable)
                    {
                        return "GISharp.Runtime.NullableUnownedUtf8";
                    }
                    return "GISharp.Runtime.UnownedUtf8";
                }
                return type;
            }

            var isZeroTerminated = false;

            // special case for fully owned zero terminated arrays of zero terminated strings
            if (arg.Type is Gir.Array array)
            {
                isZeroTerminated = array.IsZeroTerminated;

                if (
                    array.GirName is null
                    && !isZeroTerminated
                    && array.LengthIndex < 0
                    && array.FixedSize < 0
                )
                {
                    throw new NotSupportedException("array without a length");
                }

                if (array.GirName is null && isZeroTerminated && arg.TransferOwnership == "full")
                {
                    var elementType = array.TypeParameters.Single();
                    if (elementType.IsString())
                    {
                        return $"GISharp.Lib.GLib.Strv<{elementType.GetManagedType()}>";
                    }
                }
            }

            if (
                arg.Type.TypeParameters.Any()
                && arg.Type.GirName != "GLib.ByteArray"
                && arg.Type.GirName != "bytestring"
            )
            {
                // arrays of structs need to use unmanaged type since it may be a
                // different size compared to managed type
                var useUnmanagedElementType = false;

                if (type == "GISharp.Runtime.CArray")
                {
                    useUnmanagedElementType = true;
                    // TODO: probably need check TransferOwnership == "in" on special types
                    if (isAsync)
                    {
                        if (isZeroTerminated)
                        {
                            throw new NotSupportedException(
                                "don't know how to handle zero-terminated CArray in async"
                            );
                        }
                        if (arg.Direction == "out" && arg.IsCallerAllocates)
                        {
                            type = "System.Memory";
                        }
                        else
                        {
                            type = "System.ReadOnlyMemory";
                        }
                    }
                    else if (arg.Direction == "out" && arg.IsCallerAllocates)
                    {
                        if (isZeroTerminated)
                        {
                            throw new NotSupportedException(
                                "don't know how to handle caller allocated zero-terminated CArray"
                            );
                        }
                        type = "System.Span";
                    }
                    // (also when a returned array that has a length is
                    // zero-terminated too, e.g. the return value of
                    // gdk_content_formats_get_gtypes(), but not an array that
                    // is passed or returned to C, e.g. by a callback, since a C
                    // function may look for the end)
                    else if (
                        (
                            !isZeroTerminated
                            || (
                                arg is ReturnValue { Callable: Function or Method }
                                && arg.Type is Gir.Array { LengthIndex: >= 0 }
                            )
                        )
                        && arg.TransferOwnership == "none"
                    )
                    {
                        type = "System.ReadOnlySpan";
                    }
                    else if (isZeroTerminated)
                    {
                        if (arg.TransferOwnership == "none")
                        {
                            if (arg.IsNullable)
                            {
                                type = type.Replace(
                                    "CArray",
                                    "NullableUnownedZeroTerminatedCArray"
                                );
                            }
                            else
                            {
                                type = type.Replace("CArray", "UnownedZeroTerminatedCArray");
                            }
                        }
                        else
                        {
                            type = type.Replace("CArray", "ZeroTerminatedCArray");
                        }
                    }
                }
                else
                {
                    if (isZeroTerminated)
                    {
                        if (type == "GISharp.Runtime.CPtrArray")
                        {
                            type = type.Replace("CPtrArray", "ZeroTerminatedCPtrArray");
                        }
                        else
                        {
                            throw new NotSupportedException(
                                $"don't know how to handle zero-terminated {type}"
                            );
                        }
                    }

                    if (arg.Direction == "out" && arg.IsCallerAllocates)
                    {
                        throw new NotImplementedException(
                            "Not sure how to handle caller allocated pointer array"
                        );
                    }

                    if (arg.Type.GirName == "GLib.Array")
                    {
                        useUnmanagedElementType = true;
                    }

                    // Reference-counted containsers can only be weak or fully owned
                    // since it is trivial to take a reference to the container.
                    // Other container types also have an unowned version to avoid
                    // copying the container.
                    var lastDot = type.LastIndexOf('.') + 1;
                    if (
                        arg.TransferOwnership == "none"
                        && (
                            type == "GISharp.Runtime.CPtrArray"
                            || type == "GISharp.Runtime.ZeroTerminatedCPtrArray"
                            || type == "GISharp.Lib.GLib.List"
                            || type == "GISharp.Lib.GLib.SList"
                        )
                    )
                    {
                        type = $"{type[..lastDot]}Unowned{type[lastDot..]}";
                    }
                    else if (arg.TransferOwnership != "full")
                    {
                        type = $"{type[..lastDot]}Weak{type[lastDot..]}";
                    }
                }

                // append the type parameters to the type
                var typeParameters = arg.Type.TypeParameters.Select(x =>
                    useUnmanagedElementType ? x.GetUnmanagedType() : x.GetManagedType()
                );
                type += $"<{string.Join(", ", typeParameters)}>";
            }

            return type;
        }

        public static ParameterSyntax GetParameter(this GIArg arg, string suffix = "")
        {
            if (arg is ReturnValue)
            {
                throw new ArgumentException("Return value can't be a parameter", nameof(arg));
            }

            var managed = arg.ParentNode is ManagedParameters;
            var type = managed ? arg.GetSpecializedManagedType() : arg.Type.GetUnmanagedType();
            if (managed && arg.IsConvertedGValueParameter())
            {
                type = "object?";
            }

            if (!managed && arg.Direction != "in" && !arg.IsCallerAllocatesBuffer())
            {
                type += "*";
            }

            var identifier = ParseToken(arg.ManagedName + suffix);

            IEnumerable<SyntaxToken> getModifiers()
            {
                // unmanaged parameters don't get modifiers
                if (!managed)
                {
                    yield break;
                }

                if (arg.Direction == "inout")
                {
                    yield return Token(RefKeyword);
                }
                else if (arg.Direction == "out" && !arg.IsCallerAllocatesBuffer())
                {
                    yield return Token(OutKeyword);
                }
                else if (arg.IsParams)
                {
                    yield return Token(ParamsKeyword);
                }
                else if (arg is InstanceParameter && arg.ParentNode.ParentNode is not Signal)
                {
                    yield return Token(ThisKeyword);
                }
                else if (arg.Direction == "in" && arg.IsByRefValueType())
                {
                    if (arg.IsConstPointer())
                    {
                        yield return Token(InKeyword);
                    }
                    else
                    {
                        yield return Token(RefKeyword);
                    }
                }
            }

            var syntax = Parameter(identifier)
                // .WithAttributeLists(AttributeLists)
                .WithModifiers(TokenList(getModifiers()))
                .WithType(ParseTypeName(type));

            if (managed && arg.IsNullableValueTypePointer())
            {
                syntax = syntax.WithType(NullableType(syntax.Type));
            }
            else if (
                arg.IsNullable
                && !arg.Type.IsValueType()
                && !type.Contains('*')
                && type != "System.IntPtr"
                && !type.Contains("Unowned", StringComparison.Ordinal)
                && !type.StartsWith("System.Span", StringComparison.Ordinal)
                && !type.StartsWith("System.ReadOnlySpan", StringComparison.Ordinal)
            )
            {
                syntax = syntax.WithType(NullableType(syntax.Type));
            }

            if (arg.ParentNode is ManagedParameters && arg.DefaultValue is not null)
            {
                var @default = EqualsValueClause(ParseExpression(arg.DefaultValue));
                syntax = syntax.WithDefault(@default);
            }
            return syntax;
        }

        /// <summary>
        /// Tests if an argument is a pointer to const (e.g. an in parameter
        /// that is a const struct, which is in, not ref), by gs:const, e.g.
        /// of a signal, which has no c:type (which the fixup sets from the
        /// virtual method of the signal), or of one that the callee only
        /// reads though its c:type isn't const (a fixup), else its c:type.
        /// </summary>
        internal static bool IsConstPointer(this GIArg arg) =>
            arg.Element.Attribute(gs + "const") is { } @const
                ? @const.AsBool()
                : arg.Type.CType?.Contains("const", StringComparison.Ordinal) ?? false;

        public static ArgumentSyntax GetArgument(
            this GIArg arg,
            string suffix = "",
            bool declareOutVars = true
        )
        {
            var expression = arg.ManagedName + suffix;

            if (arg.ParentNode is ManagedParameters)
            {
                if (arg.Direction == "inout")
                {
                    expression = $"ref {expression}";
                }
                else if (arg.Direction == "out" && !arg.IsCallerAllocatesBuffer())
                {
                    var @var = declareOutVars ? "var " : "";
                    expression = $"out {@var}{expression}";
                }
                else if (arg.Direction == "in" && arg.IsByRefValueType())
                {
                    if (!arg.IsConstPointer())
                    {
                        expression = $"ref {expression}";
                    }
                }
            }

            if (arg.ParentNode is Parameters)
            {
                if (
                    arg.Direction != "in"
                    && !arg.IsCallerAllocates
                    && !(arg.Direction == "inout" && arg.Type.IsValueType())
                )
                {
                    expression = "&" + expression;
                }
            }

            return Argument(ParseExpression(expression));
        }

        public static MemberAccessExpressionSyntax GetOwnershipTransfer(this GIArg arg)
        {
            return MemberAccessExpression(
                SimpleMemberAccessExpression,
                ParseExpression(typeof(Transfer).FullName),
                IdentifierName(arg.TransferOwnership.ToPascalCase())
            );
        }

        public static LocalDeclarationStatementSyntax GetOutVariableDeclaration(this GIArg arg)
        {
            // TODO: also handle managed type
            return LocalDeclarationStatement(
                VariableDeclaration(ParseTypeName(arg.Type.GetUnmanagedType()))
                    .AddVariables(VariableDeclarator(arg.ManagedName + "_"))
            );
        }

        /// <param name="cleanupStatements">
        /// Receives statements that must run after the unmanaged call returns,
        /// also if it throws (e.g. freeing a temporary copy of a string).
        /// </param>
        public static StatementSyntax[] GetMarshalManagedToUnmanagedStatements(
            this GIArg arg,
            out FixedStatementSyntax fixedStatement,
            bool declareVariable = true,
            List<StatementSyntax> cleanupStatements = null,
            List<StatementSyntax> asyncCleanupStatements = null
        )
        {
            fixedStatement = null;

            var @var = declareVariable
                ? "var "
                : (arg.Direction != "in" && !arg.IsCallerAllocates ? "*" : "");

            var statements = new List<StatementSyntax>();
            var expressions = new List<ExpressionSyntax>();
            var type = arg.GetSpecializedManagedType();
            var unmanagedName = arg.ManagedName + "_";
            var unmanagedType = arg.Type.GetUnmanagedType();

            // explicit cast expression to unmanaged type
            var unmanagedCast = $"({unmanagedType})";

            if (
                arg.Type is Gir.Array array
                && array.GirName is null
                && !type.Contains("GISharp.Lib.GLib.Strv")
            )
            {
                var isSpanLike = arg.TransferOwnership == "none";
                var takeData = arg.TransferOwnership == "full";
                var isAsync = arg.Ancestors.Any(x => x is GICallable callable && callable.IsAsync);

                if (!takeData && !isAsync && !arg.IsUtf8Bytes)
                {
                    var isPtrArray = type.Contains(nameof(CPtrArray), StringComparison.Ordinal);
                    var dataType = ParseTypeName(isPtrArray ? "System.IntPtr*" : unmanagedType);
                    fixedStatement = FixedStatement(
                        VariableDeclaration(dataType)
                            .AddVariables(
                                VariableDeclarator($"{arg.ManagedName}Data_")
                                    .WithInitializer(
                                        EqualsValueClause(ParseExpression(arg.ManagedName))
                                    )
                            ),
                        Block()
                    );
                }

                if (takeData && isAsync)
                {
                    throw new NotSupportedException(
                        "don't know how to transfer ownership of an array in async"
                    );
                }

                if (takeData)
                {
                    expressions.Add(
                        ParseExpression(
                            $"var ({arg.ManagedName}Data_, {arg.ManagedName}Length_) = {arg.ManagedName}{(arg.IsNullable ? "?.TakeData() ?? (System.IntPtr.Zero, 0)" : ".TakeData()")}"
                        )
                    );
                }

                var getter = $"{unmanagedCast}{arg.ManagedName}Data_";
                if (arg.IsUtf8Bytes)
                {
                    if (isAsync)
                    {
                        // (the fixup does not allow it, see ApplyBuiltinFixup())
                        throw new NotSupportedException("UTF-8 bytes of an async method");
                    }
                    // a temporary NUL-terminated copy (not pinned), on the
                    // stack if it is small, since the callee may pass it on to
                    // code that reads up to a NUL (e.g. the handlers of
                    // GtkTextBuffer::insert-text), which is "" (not NULL) for
                    // an empty span
                    if (cleanupStatements is null)
                    {
                        throw new NotSupportedException(
                            "temporary UTF-8 copy needs cleanup statements"
                        );
                    }
                    var copy = $"{arg.ManagedName}Copy_";
                    const string copyType = "GISharp.Runtime.TemporaryUtf8Bytes";
                    statements.Add(
                        ParseStatement(
                            $"scoped {copyType} {copy} = new({arg.ManagedName}, stackalloc byte[{copyType}.BufferSize]);\n"
                        )
                    );
                    cleanupStatements.Add(
                        ExpressionStatement(ParseExpression($"{copy}.Dispose()"))
                    );
                    getter = $"{unmanagedCast}{copy}.Pointer";
                }
                if (isAsync)
                {
                    // pinned until the async operation completes
                    if (asyncCleanupStatements is null)
                    {
                        throw new NotSupportedException("pinned memory needs async cleanup");
                    }
                    // only managed memory can be pinned, an unowned array of
                    // pointers is unmanaged memory that the caller would have
                    // to keep alive
                    if (!type.StartsWith("System.", StringComparison.Ordinal))
                    {
                        throw new NotSupportedException(
                            $"don't know how to keep {type} alive in async"
                        );
                    }
                    expressions.Add(
                        ParseExpression($"var {arg.ManagedName}Handle_ = {arg.ManagedName}.Pin()")
                    );
                    asyncCleanupStatements.Add(
                        ExpressionStatement(ParseExpression($"{arg.ManagedName}Handle_.Dispose()"))
                    );
                    getter = $"{unmanagedCast}{arg.ManagedName}Handle_.Pointer";
                }

                expressions.Add(ParseExpression($"{@var}{unmanagedName} = {getter}"));

                if (array.LengthIndex >= 0)
                {
                    var lengthArg = arg.Callable.Parameters.RegularParameters.ElementAt(
                        array.LengthIndex
                    );
                    var lengthIdentifier = lengthArg.ManagedName;
                    var lengthType = lengthArg.Type.GetUnmanagedType();
                    var lengthGetter =
                        (arg.IsNullable && !isSpanLike)
                            ? $"{arg.ManagedName}?.Length ?? 0"
                            : $"{arg.ManagedName}.Length";
                    if (takeData)
                    {
                        lengthGetter = $"{arg.ManagedName}Length_";
                    }

                    // if there is another parameter before this one that shares the
                    // same length arg, then verify that the length of this arg
                    // matches the first
                    if (
                        arg
                            .Callable.ManagedParameters.TakeWhile(x => x != arg)
                            .Where(x => x.Type is Gir.Array a && a.LengthIndex == array.LengthIndex)
                            .FirstOrDefault()
                        is GIArg first
                    )
                    {
                        // TODO: change expressions list to statements list so we
                        // can have a proper if statement
                        var exception =
                            $"System.ArgumentException(\"Length length of {arg.ManagedName} must be the same as {first.ManagedName}\", nameof({arg.ManagedName}))";
                        expressions.Add(
                            ParseExpression(
                                $"{lengthIdentifier}_ = {lengthIdentifier}_ == ({lengthType}){lengthGetter} ? {lengthIdentifier}_ : throw new {exception}"
                            )
                        );
                    }
                    else
                    {
                        expressions.Add(
                            ParseExpression(
                                $"{@var}{lengthIdentifier}_ = ({lengthType}){lengthGetter}"
                            )
                        );
                    }
                }
            }
            else if (arg.IsManagedString())
            {
                if (arg.TransferOwnership == "none")
                {
                    // a temporary copy, on the stack if it is small
                    if (cleanupStatements is null)
                    {
                        throw new NotSupportedException(
                            "temporary string copy needs cleanup statements"
                        );
                    }
                    var marshaller = $"{arg.ManagedName}Marshaller_";
                    var marshallerType =
                        "System.Runtime.InteropServices.Marshalling.Utf8StringMarshaller.ManagedToUnmanagedIn";
                    // (scoped, so that it can hold the stack buffer; each with
                    // a newline, since the formatter keeps parsed trivia)
                    statements.Add(
                        ParseStatement($"scoped {marshallerType} {marshaller} = new();\n")
                    );
                    statements.Add(
                        ParseStatement(
                            $"{marshaller}.FromManaged({arg.ManagedName}, stackalloc byte[{marshallerType}.BufferSize]);\n"
                        )
                    );
                    statements.Add(
                        ParseStatement(
                            $"{@var}{unmanagedName} = {unmanagedCast}{marshaller}.ToUnmanaged();\n"
                        )
                    );
                    if (arg.IsUtf8StringWithLength)
                    {
                        // (the length in bytes, which is not a managed
                        // parameter, e.g. of the invoker of a virtual method)
                        var length = arg.GetUtf8LengthArg();
                        statements.Add(
                            ParseStatement(
                                $"var {length.ManagedName}_ = checked(({length.Type.GetUnmanagedType()})System.Text.Encoding.UTF8.GetByteCount({arg.ManagedName}));\n"
                            )
                        );
                    }
                    cleanupStatements.Add(
                        ExpressionStatement(ParseExpression($"{marshaller}.Free()"))
                    );
                }
                else
                {
                    // the callee takes ownership of a copy allocated by GLib
                    expressions.Add(
                        ParseExpression(
                            $"{@var}{unmanagedName} = {unmanagedCast}GISharp.Runtime.GMarshal.StringToUtf8Ptr({arg.ManagedName})"
                        )
                    );
                }
            }
            else if (arg.Type.IsOpaque())
            {
                if (arg.Direction == "out" && arg.IsCallerAllocates)
                {
                    // the callee fills in a struct on the stack, which the
                    // managed object gets a copy of after the call (see
                    // GetMarshalCallerAllocatedBoxedStatement())
                    if (!declareVariable || !arg.IsCallerAllocatedBoxed())
                    {
                        throw new NotSupportedException(
                            "caller-allocated out parameter of an opaque type"
                        );
                    }
                    var structType = $"{type.TrimEnd('?')}.UnmanagedStruct";
                    expressions.Add(
                        ParseExpression($"var {arg.ManagedName}Struct_ = default({structType})")
                    );
                    expressions.Add(
                        ParseExpression($"var {unmanagedName} = &{arg.ManagedName}Struct_")
                    );
                }
                else if (arg.Type.GirName == "utf8" && arg.TransferOwnership == "none")
                {
                    expressions.Add(
                        ParseExpression(
                            $"{@var}{unmanagedName} = {unmanagedCast}{arg.ManagedName}.UnsafeHandle"
                        )
                    );
                }
                else
                {
                    var getter = arg.TransferOwnership == "none" ? "UnsafeHandle" : "Take()";
                    expressions.Add(
                        arg.IsNullable
                            ? ParseExpression(
                                $"{@var}{unmanagedName} = {unmanagedCast}({arg.ManagedName}?.{getter} ?? System.IntPtr.Zero)"
                            )
                            : ParseExpression(
                                $"{@var}{unmanagedName} = {unmanagedCast}{arg.ManagedName}.{getter}"
                            )
                    );
                }
            }
            else if (arg.Type.IsValueType())
            {
                // value types are used directly
                if ((arg.Direction == "out" && arg.IsCallerAllocates) || arg.Direction == "inout")
                {
                    // a bool is not a gboolean (which has the size of an int),
                    // so it can't be passed by reference
                    if (arg.Type.GirName == "gboolean")
                    {
                        throw new NotSupportedException("bool passed by reference");
                    }
                    if (arg.Direction == "out" && declareVariable)
                    {
                        // the callee gets the caller's variable (fixed), which
                        // has a value if the caller passes one that it used
                        // before, but an out parameter is for the callee to
                        // fill in, e.g. an empty GValue for
                        // gtk_tree_model_get_value(), which initializes it (a
                        // function that needs a value is inout, with a fixup);
                        // another struct is not cleared, since it can be the
                        // same variable as an in one, e.g. the match start of
                        // gtk_text_iter_forward_search() (which C allows)
                        statements.Add(
                            ParseStatement(
                                arg.Type.GetManagedType() == "GISharp.Lib.GObject.Value"
                                    ? $"{arg.ManagedName} = default;\n"
                                    : $"System.Runtime.CompilerServices.Unsafe.SkipInit(out {arg.ManagedName});\n"
                            )
                        );
                    }
                    fixedStatement = FixedStatement(
                        VariableDeclaration(ParseTypeName($"{unmanagedType}*"))
                            .AddVariables(
                                VariableDeclarator(unmanagedName)
                                    .WithInitializer(
                                        EqualsValueClause(ParseExpression($"&{arg.ManagedName}"))
                                    )
                            ),
                        Block()
                    );
                }
                else if (arg.Direction == "in" && arg.IsByRefValueType())
                {
                    // (as above, e.g. the gboolean* parameters of
                    // GtkWidgetClass.compute_expand())
                    if (arg.Type.GirName == "gboolean")
                    {
                        throw new NotSupportedException("bool passed by reference");
                    }
                    // basically same as above without "*" added to unmanaged type
                    fixedStatement = FixedStatement(
                        VariableDeclaration(ParseTypeName($"{unmanagedType}"))
                            .AddVariables(
                                VariableDeclarator(unmanagedName)
                                    .WithInitializer(
                                        EqualsValueClause(ParseExpression($"&{arg.ManagedName}"))
                                    )
                            ),
                        Block()
                    );
                }
                else if (arg.IsNullableValueTypePointer())
                {
                    // a pointer to a copy, or NULL for null
                    expressions.Add(
                        ParseExpression(
                            $"var {arg.ManagedName}Value_ = {arg.ManagedName}.GetValueOrDefault()"
                        )
                    );
                    expressions.Add(
                        ParseExpression(
                            $"{@var}{unmanagedName} = {arg.ManagedName}.HasValue ? &{arg.ManagedName}Value_ : null"
                        )
                    );
                }
                else if (unmanagedType.Contains('*'))
                {
                    expressions.Add(ParseExpression($"{@var}{unmanagedName} = &{arg.ManagedName}"));
                }
                else if (arg.Type.GirName == "gboolean")
                {
                    expressions.Add(
                        ParseExpression(
                            $"{@var}{unmanagedName} = {typeof(BooleanExtensions)}.{nameof(BooleanExtensions.ToBoolean)}({arg.ManagedName})"
                        )
                    );
                }
                else if (arg.Type.GirName == "gunichar")
                {
                    // System.Text.Rune doesn't have cast from Rune operators
                    expressions.Add(
                        ParseExpression(
                            $"{@var}{unmanagedName} = {unmanagedCast}{arg.ManagedName}.Value"
                        )
                    );
                }
                else
                {
                    expressions.Add(
                        ParseExpression($"{@var}{unmanagedName} = {unmanagedCast}{arg.ManagedName}")
                    );
                }
            }
            else if (arg.Type.Interface is Callback callback)
            {
                if (
                    arg.Callable.Parameters.RegularParameters.ElementAtOrDefault(arg.ClosureIndex)
                    is Parameter userData
                )
                {
                    // if the callback is a closure (has user data) then we use the
                    // unmanaged callers only callback and pass the managed callback
                    // GC handle as the user data.

                    var nullCheck = arg.IsNullable ? $"{arg.ManagedName} is null ? default : " : "";
                    // (else it would fail when it is called)
                    var callbackValue = arg.IsNullable
                        ? arg.ManagedName
                        : $"{arg.ManagedName} ?? throw new System.ArgumentNullException(nameof({arg.ManagedName}))";

                    expressions.Add(
                        ParseExpression(
                            $"{@var}{unmanagedName} = {nullCheck}{unmanagedCast}&{type}Marshal.Callback"
                        )
                    );
                    expressions.Add(
                        ParseExpression(
                            $"var {arg.ManagedName}Handle = {nullCheck}{typeof(GCHandle)}.Alloc(({callbackValue}, GISharp.Runtime.CallbackScope.{arg.Scope.ToPascalCase()}))"
                        )
                    );
                    expressions.Add(
                        ParseExpression(
                            $"{@var}{userData.ManagedName}_ = (System.IntPtr){arg.ManagedName}Handle"
                        )
                    );
                }
                else
                {
                    throw new NotImplementedException("need to handle callback without user data");
                }

                if (
                    arg.Callable.Parameters.RegularParameters.ElementAtOrDefault(arg.DestroyIndex)
                    is Parameter destroy
                )
                {
                    var nullCheck = arg.IsNullable ? $"{arg.ManagedName} is null ? default : " : "";
                    expressions.Add(
                        ParseExpression(
                            $"{@var}{destroy.ManagedName}_ = {nullCheck}({destroy.Type.GetUnmanagedType()})&GISharp.Runtime.GMarshal.DestroyGCHandle"
                        )
                    );
                }
                else if (arg.Scope == "notified")
                {
                    throw new InvalidOperationException("notified scope without destroy index");
                }
            }
            else
            {
                expressions.Add(
                    ParseExpression(
                        $"throw new System.NotImplementedException(\"{nameof(GetMarshalManagedToUnmanagedStatements)}\")"
                    )
                );
            }

            return statements.Concat(expressions.Select(x => ExpressionStatement(x))).ToArray();
        }

        /// <summary>
        /// Tests if an argument of an unmanaged callback is a number or an
        /// enum passed by reference (out or inout), e.g. the position of
        /// GtkEditableInterface.insert_text(), which is converted with a cast
        /// (not a gboolean or a gunichar, whose managed types are bool and
        /// System.Text.Rune).
        /// </summary>
        static bool IsCallbackValueByRef(this GIArg arg) =>
            arg.Direction != "in"
            && !arg.IsCallerAllocates
            && arg.Type is not Gir.Array
            && arg.Type.IsValueType()
            && arg.Type.Interface is null or GIEnum
            && arg.Type.GirName is not "gboolean" and not "gunichar";

        /// <summary>
        /// Tests if an argument of an unmanaged callback is a struct that the
        /// caller allocates and the managed callback fills in, e.g. the
        /// GdkRectangle of GtkOverlay::get-child-position; not a GValue, which
        /// the caller may have initialized to the type that it is to hold.
        /// </summary>
        static bool IsCallbackOutStruct(this GIArg arg) =>
            arg.Direction == "out"
            && arg.IsCallerAllocates
            && arg.Type is not Gir.Array
            && arg.Type.IsValueType()
            && arg.Type.Interface is Record
            && arg.Type.GetManagedType() != "GISharp.Lib.GObject.Value";

        /// <summary>
        /// Gets the statements of an unmanaged callback that marshal an
        /// argument before calling the managed callback.
        /// </summary>
        internal static IEnumerable<StatementSyntax> GetCallbackMarshalInStatements(this GIArg arg)
        {
            if (
                arg.Direction != "in"
                && !arg.IsCallerAllocates
                && arg.Type.GirName is "gboolean" or "gunichar"
            )
            {
                // (not converted with a cast, and only the out parameters of
                // virtual methods are written back otherwise, which don't get
                // here)
                throw new NotSupportedException($"{arg.Type.GirName} passed by reference");
            }
            if (
                arg.Direction == "out"
                && arg.IsCallerAllocates
                && arg.Type.GetManagedType() == "GISharp.Lib.GObject.Value"
            )
            {
                throw new NotSupportedException("a GValue that a callback fills in");
            }
            if (arg.IsCallbackOutStruct())
            {
                // (the managed callback is called with "out var")
                return [];
            }
            if (!arg.IsCallbackValueByRef())
            {
                return arg.GetMarshalUnmanagedToManagedStatements();
            }
            if (arg.Direction == "out")
            {
                // (the managed callback is called with "out var")
                return [];
            }
            var type = arg.GetSpecializedManagedType();
            var name = arg.ManagedName;
            return
            [
                ParseStatement(
                    $"var {name} = {name}_ is null ? default({type}) : ({type})(*{name}_);"
                ),
            ];
        }

        /// <summary>
        /// Gets the statement of an unmanaged callback that marshals a number
        /// or an enum passed by reference, or a struct that the managed
        /// callback fills in, after calling it, or <c>null</c> if the argument
        /// is not one.
        /// </summary>
        internal static StatementSyntax GetCallbackMarshalOutStatement(this GIArg arg)
        {
            if (!arg.IsCallbackValueByRef() && !arg.IsCallbackOutStruct())
            {
                return null;
            }
            var unmanagedType = arg.Type.GetUnmanagedType();
            // optional out parameters may be NULL
            return IfStatement(
                ParseExpression($"{arg.ManagedName}_ is not null"),
                Block(
                    ExpressionStatement(
                        ParseExpression(
                            arg.IsCallbackOutStruct()
                                ? $"*{arg.ManagedName}_ = {arg.ManagedName}"
                                : $"*{arg.ManagedName}_ = ({unmanagedType}){arg.ManagedName}"
                        )
                    )
                )
            );
        }

        /// <summary>
        /// Gets the length parameter of a string (gs:utf8-length).
        /// </summary>
        internal static GIArg GetUtf8LengthArg(this GIArg arg) =>
            arg.Callable.Parameters.RegularParameters.Single(x => x.GirName == arg.Utf8LengthName);

        public static StatementSyntax[] GetMarshalUnmanagedToManagedStatements(
            this GIArg arg,
            bool declareVariable = true
        )
        {
            var expressions = new List<ExpressionSyntax>();
            var type = arg.GetSpecializedManagedType();
            var @var = declareVariable ? "var " : "";
            var ownership = arg.GetOwnershipTransfer();

            if (arg.IsManagedString())
            {
                var notNullable = arg.IsNullable ? "" : "!";
                var getter =
                    arg.TransferOwnership == "none"
                        ? $"System.Runtime.InteropServices.Marshal.PtrToStringUTF8((System.IntPtr){arg.ManagedName}_)"
                        : $"GISharp.Runtime.GMarshal.PtrToStringUTF8AndFree((System.IntPtr){arg.ManagedName}_)";
                if (arg.IsUtf8StringWithLength)
                {
                    // read with the length in bytes (it is not NUL-terminated
                    // then, e.g. a run of markup of GtkTextBuffer::insert-text)
                    // or up to the NUL for -1 (of a signed one)
                    var length = arg.GetUtf8LengthArg();
                    // (and "" for 0, which may be NULL, which
                    // PtrToStringUTF8() with a length doesn't take)
                    var withLength =
                        $"{length.ManagedName}_ == 0 ? \"\" : System.Runtime.InteropServices.Marshal.PtrToStringUTF8((System.IntPtr){arg.ManagedName}_, checked((int){length.ManagedName}_))";
                    getter = length.Type.GirName is "gint" or "gssize"
                        ? $"({length.ManagedName}_ < 0 ? {getter} : {withLength})"
                        : $"({withLength})";
                }
                expressions.Add(
                    ParseExpression($"{@var}{arg.ManagedName} = {getter}{notNullable}")
                );
            }
            else if (type.Contains("GISharp.Lib.GLib.Strv"))
            {
                var lengthArg = "-1";

                if (arg.Type is Gir.Array v && v.LengthIndex >= 0)
                {
                    // If there is a length provided for Strv, capture it
                    var lengthParameter = arg.Callable.Parameters.RegularParameters.ElementAt(
                        v.LengthIndex
                    );
                    lengthArg = $"(int){lengthParameter.ManagedName}_";
                }

                var nullCheck =
                    arg is ReturnValue && arg.IsNullable
                        ? $"{arg.ManagedName}_ is null ? null : "
                        : "";
                expressions.Add(
                    ParseExpression(
                        $"{@var}{arg.ManagedName} = {nullCheck}new {type}((System.IntPtr){arg.ManagedName}_, {lengthArg}, {ownership})"
                    )
                );
            }
            else if (arg.Type is Gir.Array array && array.GirName is null)
            {
                var lengthArg = "-1";
                if (array.LengthIndex >= 0)
                {
                    var lengthParameter = arg.Callable.Parameters.RegularParameters.ElementAt(
                        array.LengthIndex
                    );
                    lengthArg = $"(int){lengthParameter.ManagedName}_";
                }
                var getter =
                    $"new {type}((System.IntPtr){arg.ManagedName}_, {lengthArg}, {ownership})";

                if (
                    type.Contains("Unowned", StringComparison.Ordinal)
                    || type.Contains("Span", StringComparison.Ordinal)
                )
                {
                    getter = $"new {type}({arg.ManagedName}_, {lengthArg})";
                }
                else if (arg is ReturnValue && arg.IsNullable)
                {
                    getter = $"{arg.ManagedName}_ is null ? null : {getter}";
                }

                expressions.Add(ParseExpression($"{@var}{arg.ManagedName} = {getter}"));
            }
            else if (type.Contains("Unowned", StringComparison.Ordinal))
            {
                expressions.Add(
                    ParseExpression($"{@var}{arg.ManagedName} = new {type}({arg.ManagedName}_)")
                );
            }
            else if (
                (arg is ReturnValue gvalueReturnValue && gvalueReturnValue.IsConvertedGValue())
                || arg.IsConvertedGValueParameter()
            )
            {
                // (converted while it is valid, see IsConvertedGValue() and
                // IsConvertedGValueParameter())
                if (arg.TransferOwnership != "none")
                {
                    throw new NotSupportedException("converted GValue that is not transfer none");
                }
                expressions.Add(
                    ParseExpression(
                        $"{@var}{arg.ManagedName} = {arg.ManagedName}_ is null ? null : {arg.ManagedName}_->Get()"
                    )
                );
            }
            else if (arg.Type.IsValueType())
            {
                // value types are used directly
                if (
                    arg is ReturnValue nullableReturnValue
                    && nullableReturnValue.IsNullableStructPointerReturn()
                )
                {
                    // a copy of the struct, or null for NULL
                    expressions.Add(
                        ParseExpression(
                            $"{@var}{arg.ManagedName} = {arg.ManagedName}_ is null ? null : ({type}?)(*{arg.ManagedName}_)"
                        )
                    );
                }
                else if (
                    (arg is ReturnValue returnValue && returnValue.IsRefReturn())
                    || (arg.Direction == "in" && arg.IsByRefValueType())
                )
                {
                    // (e.g. the gboolean* parameters of an override of
                    // GtkWidgetClass.compute_expand(), see above)
                    if (arg.Type.GirName == "gboolean")
                    {
                        throw new NotSupportedException("bool passed by reference");
                    }
                    // TODO: consider "readonly" here if arg type is const
                    expressions.Add(
                        ParseExpression(
                            $"ref {@var}{arg.ManagedName} = ref System.Runtime.CompilerServices.Unsafe.AsRef<{type}>({arg.ManagedName}_)"
                        )
                    );
                }
                else if (arg.Type.GirName == "gboolean")
                {
                    expressions.Add(
                        ParseExpression(
                            $"{@var}{arg.ManagedName} = {typeof(BooleanExtensions)}.{nameof(BooleanExtensions.IsTrue)}({arg.ManagedName}_)"
                        )
                    );
                }
                else if (arg.IsNullableValueTypePointer())
                {
                    // a copy, or null for NULL
                    expressions.Add(
                        ParseExpression(
                            $"{@var}{arg.ManagedName} = {arg.ManagedName}_ is null ? null : ({type}?)(*{arg.ManagedName}_)"
                        )
                    );
                }
                else if (arg.Type.GirName == "guint" && $"{type}" == $"{typeof(int)}")
                {
                    // (the guint of a hash function as the int of
                    // GetHashCode(): any 32 bits, so half of them are
                    // negative; the libraries are compiled with overflow
                    // checks)
                    expressions.Add(
                        ParseExpression(
                            $"{@var}{arg.ManagedName} = unchecked(({type}){arg.ManagedName}_)"
                        )
                    );
                }
                else
                {
                    expressions.Add(
                        ParseExpression($"{@var}{arg.ManagedName} = ({type}){arg.ManagedName}_")
                    );
                }
            }
            else if (arg.Type.Interface is Interface)
            {
                // gets an additional proxy if the object's proxy doesn't
                // implement the interface
                var nullable = arg.IsNullable ? "?" : "";
                var notNullable = arg.IsNullable ? "" : "!";
                expressions.Add(
                    ParseExpression(
                        $"{@var}{arg.ManagedName} = GISharp.Runtime.Opaque.GetInstance<{type}{nullable}>((System.IntPtr){arg.ManagedName}_, {ownership}){notNullable}"
                    )
                );
            }
            else if (arg.Type.Interface is Callback)
            {
                var userDataArg = arg.Callable.Parameters.ElementAt(arg.ClosureIndex);
                var userData = userDataArg.ManagedName;
                var marshal = $"{type}Marshal";
                var getter = $"{marshal}.FromPointer({arg.ManagedName}_, {userData}_)";
                if (arg.IsNullable)
                {
                    getter = $"{arg.ManagedName}_ is null ? default({type}) : {getter}";
                }
                expressions.Add(ParseExpression($"{@var}{arg.ManagedName} = {getter}"));
            }
            else if (arg.Type.GirName is "GLib.List" or "GLib.SList" && !arg.IsNullable)
            {
                // (NULL is the empty list)
                expressions.Add(
                    ParseExpression(
                        $"{@var}{arg.ManagedName} = new {type}((System.IntPtr){arg.ManagedName}_, {ownership})"
                    )
                );
            }
            else if (arg.Type.IsOpaque())
            {
                var notNullable = arg.IsNullable ? "" : "!";
                expressions.Add(
                    ParseExpression(
                        $"{@var}{arg.ManagedName} = {type}.GetInstance<{type}>((System.IntPtr){arg.ManagedName}_, {ownership}){notNullable}"
                    )
                );
            }
            else
            {
                expressions.Add(
                    ParseExpression(
                        $"throw new System.NotImplementedException(\"{nameof(GetMarshalUnmanagedToManagedStatements)}() for {type}\")"
                    )
                );
            }

            return expressions.Select(x => ExpressionStatement(x)).ToArray();
        }

        // create a multi-line comment that contains the type info from the GIR XML file
        public static SyntaxTrivia GetGirXmlTrivia(this GIArg arg)
        {
            var copy = new XElement(arg.Element);
            copy.Descendants(gi + "doc").Remove();
            // (and custom annotations, e.g. the element-type of the GListModel
            // of gtk_window_get_toplevels())
            copy.Descendants(gi + "attribute").Remove();
            // Thanks: http://stackoverflow.com/a/14865785/1976323
            foreach (var e in copy.DescendantsAndSelf())
            {
                // Stripping the namespace by setting the name of the element to it's localname only
                e.Name = e.Name.LocalName;
                // replacing all attributes with attributes that are not namespaces
                // and their names are set to only the localname
                e.ReplaceAttributes(
                    e.Attributes()
                        .Where(a => !a.IsNamespaceDeclaration)
                        .Select(a => new XAttribute(a.Name.LocalName, a.Value))
                );
            }
            var comment = $"/* {copy.Elements().Single()} */".Replace("\n", "\n * ");
            return Comment(comment);
        }

        public static SyntaxTrivia GetAnnotationTrivia(this GIArg arg)
        {
            var builder = new StringBuilder("/* ");
            var attrs = arg
                .Element.Attributes()
                .Where(x => x.Name.Namespace != gs && x.Name != "name");
            foreach (var attr in attrs)
            {
                builder.AppendFormat("{0}:{1} ", attr.Name.LocalName, attr.Value);
            }
            builder.Append("*/");
            return Comment(builder.ToString());
        }

        public static bool IsUnownedUtf8(this GIArg arg)
        {
            return arg.Type.GirName == "utf8"
                && arg.TransferOwnership == "none"
                && !arg.IsManagedString();
        }

        /// <summary>
        /// Tests if the arg is a single UTF-8 string that is marshalled as a
        /// <see cref="string"/>.
        /// </summary>
        /// <remarks>
        /// Not caller-allocated buffers, not inout, and not strings that
        /// managed code gives to unmanaged code without transferring ownership
        /// (callback and virtual method return values and out parameters),
        /// since those have to stay valid after the callback returns.
        /// </remarks>
        public static bool IsManagedString(this GIArg arg)
        {
            if (arg.Type.GirName != "utf8" || arg.Type is Gir.Array)
            {
                return false;
            }
            if (arg.Element.Attribute(gs + "native-utf8").AsBool())
            {
                return false;
            }
            if (arg.Direction == "inout" || (arg.Direction == "out" && arg.IsCallerAllocates))
            {
                return false;
            }
            if (arg.TransferOwnership == "container")
            {
                return false;
            }
            if (
                (arg is ReturnValue || arg.Direction == "out")
                && arg.TransferOwnership == "none"
                && arg.Callable is Callback or VirtualMethod or Signal
            )
            {
                return false;
            }
            return true;
        }

        /// <summary>
        /// Tests if an argument is a boxed struct that the caller allocates
        /// and the callee fills in, e.g. the GtkTreeIter of
        /// gtk_list_store_append() or the GdkRGBA of gtk_widget_get_color().
        /// </summary>
        /// <remarks>
        /// The struct is on the stack and the managed object is a copy of
        /// it, so the boxed type needs fields (the size of the struct), and
        /// no anonymous unions or structs, which UnmanagedStruct does not
        /// have.
        /// </remarks>
        public static bool IsCallerAllocatedBoxed(this GIArg arg) =>
            arg.Direction == "out"
            && arg.IsCallerAllocates
            && arg.Type is not Gir.Array
            && arg.Type.Interface is Gir.Boxed boxed
            && boxed.Fields.Any()
            && !boxed.Element.Elements().Any(x => x.Name == gi + "union" || x.Name == gi + "record")
            && !arg.Ancestors.Any(x => x is GICallable { IsAsync: true });

        /// <summary>
        /// Gets the statement that sets an out parameter to a copy of the
        /// caller-allocated struct that the callee filled in.
        /// </summary>
        public static StatementSyntax GetMarshalCallerAllocatedBoxedStatement(this GIArg arg)
        {
            var type = arg.GetSpecializedManagedType().TrimEnd('?');
            var ownership = $"{typeof(Transfer)}.{nameof(Transfer.None)}";
            return ParseStatement(
                // (with a newline, since the formatter keeps parsed trivia)
                $"{arg.ManagedName} = {type}.GetInstance<{type}>((System.IntPtr){arg.ManagedName}_, {ownership})!;\n"
            );
        }

        /// <summary>
        /// Returns <c>true</c> if the arg is out, caller-allocates and is a
        /// C array or string.
        /// </summary>
        public static bool IsCallerAllocatesBuffer(this GIArg arg)
        {
            if (arg.Direction != "out")
            {
                return false;
            }
            if (!arg.IsCallerAllocates)
            {
                return false;
            }
            if (arg.Type.IsString())
            {
                return true;
            }
            if (arg.Type is Gir.Array)
            {
                return true;
            }
            return false;
        }

        /// <summary>
        /// Tests if an argument is a const GValue* in parameter of a signal
        /// (e.g. the value of GtkDropTarget::drop), which the handler gets
        /// as a managed value (<see cref="object"/>, converted with
        /// Value.Get()), as the ones that functions return (see
        /// ReturnValueExtensions.IsConvertedGValue()), since a handler (which
        /// user code implements) could keep a copy of a Value, which would
        /// point to freed data after the emission.
        /// </summary>
        /// <remarks>
        /// Not one that the handler may set (not const, ref), and not of a
        /// callback or virtual method (low level, in Value).
        /// </remarks>
        public static bool IsConvertedGValueParameter(this GIArg arg) =>
            arg is not ReturnValue
            && arg.Callable is Signal
            && arg.Direction == "in"
            && arg.Type.IsPointer
            && arg.Type.GetManagedType() == "GISharp.Lib.GObject.Value"
            && arg.IsConstPointer();

        /// <summary>
        /// Tests if arg managed type is a value type and it is passed by reference
        /// to unmanaged code.
        /// </summary>
        public static bool IsByRefValueType(this GIArg arg)
        {
            if (!arg.Type.IsValueType())
            {
                return false;
            }

            // (a managed value, see IsConvertedGValueParameter())
            if (arg.IsConvertedGValueParameter())
            {
                return false;
            }

            if (!arg.Type.IsPointer)
            {
                return false;
            }

            if (arg.Type.GetUnmanagedType() == "System.IntPtr")
            {
                return false;
            }

            // (a reference can't be null, so one that can be NULL is a
            // nullable value, see IsNullableValueTypePointer())
            if (arg.IsNullableValueTypePointer())
            {
                return false;
            }

            return true;
        }

        /// <summary>
        /// Tests if an argument is an in pointer to a const struct that can be
        /// NULL (e.g. the parent GtkTreeIter of gtk_tree_store_append(), by
        /// gs:const), or one that managed code implements (a callback,
        /// virtual method or signal), which is a nullable value (a copy, or
        /// NULL), since a reference can't be null. (One that is not const of a
        /// function, method or constructor is ref, so it can't be NULL.)
        /// </summary>
        public static bool IsNullableValueTypePointer(this GIArg arg) =>
            arg.IsNullable
            && arg.Direction == "in"
            && arg is not ReturnValue
            && arg.Type.IsValueType()
            && arg.Type.IsPointer
            && arg.Type.Interface is Record
            && arg.Type.GetUnmanagedType() != "System.IntPtr"
            // (only a const one, which the callee doesn't set, since it gets a
            // copy, e.g. a GtkTreeIter that it only reads, see gs:const; or
            // one that managed code implements, which can't get NULL as a
            // reference, e.g. the iter of GtkTreeModel::iter_n_children())
            && (arg.IsConstPointer() || arg.Callable is Callback or VirtualMethod or Signal)
            // (not a GValue, a copy of which shares its data)
            && arg.Type.GetManagedType() != "GISharp.Lib.GObject.Value";
    }
}
