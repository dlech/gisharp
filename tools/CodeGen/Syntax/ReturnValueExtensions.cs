// SPDX-License-Identifier: MIT
// Copyright (c) 2018-2021 David Lechner <david@lechnology.com>

using System;
using System.Collections.Generic;
using System.Linq;
using GISharp.CodeGen.Gir;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;
using static Microsoft.CodeAnalysis.CSharp.SyntaxKind;

namespace GISharp.CodeGen.Syntax
{
    public static class ReturnValueExtensions
    {
        /// <summary>
        /// Gets the return type name, fixed up to account for the possibility
        /// that it is skipped or that it is a pointer to a value type.
        /// </summary>
        internal static TypeSyntax GetManagedTypeName(this ReturnValue returnValue)
        {
            if (returnValue.ParentNode is GICallable callable && callable.IsAsync)
            {
                var task = "System.Threading.Tasks.Task";
                var returnTypes = returnValue.GetAsyncReturnTypes();
                if (returnTypes.Skip(1).Any())
                {
                    task += $"<System.ValueTuple<{string.Join(", ", returnTypes)}>>";
                }
                else if (returnTypes.Any())
                {
                    task += $"<{string.Join(", ", returnTypes)}>";
                }
                return ParseTypeName(task);
            }

            if (returnValue.IsSkip)
            {
                return PredefinedType(Token(VoidKeyword));
            }

            if (returnValue.IsConvertedGValue())
            {
                return NullableType(PredefinedType(Token(ObjectKeyword)));
            }

            var managedType = returnValue.GetSpecializedManagedType();
            var syntax = ParseTypeName(managedType);

            if (returnValue.IsRefReturn())
            {
                syntax = RefType(syntax).WithReadOnlyKeyword(Token(ReadOnlyKeyword));
            }

            if (returnValue.IsNullableStructPointerReturn())
            {
                return NullableType(syntax);
            }

            if (
                returnValue.IsNullable
                && !returnValue.Type.IsValueType()
                && !managedType.Contains("Unowned", StringComparison.Ordinal)
                && !managedType.StartsWith("System.Span", StringComparison.Ordinal)
                && !managedType.StartsWith("System.ReadOnlySpan", StringComparison.Ordinal)
            )
            {
                syntax = NullableType(syntax);
            }

            return syntax;
        }

        public static bool IsRefReturn(this ReturnValue returnValue)
        {
            if (returnValue.IsConvertedGValue())
            {
                return false;
            }

            if (!returnValue.Type.IsValueType())
            {
                return false;
            }

            if (returnValue.Type.GetManagedType() == "System.IntPtr")
            {
                return false;
            }

            if (!returnValue.Type.IsPointer)
            {
                return false;
            }

            if (returnValue.TransferOwnership != "none")
            {
                throw new NotSupportedException(
                    "Don't know how to free pointer to unmanaged struct."
                );
            }

            // (a reference can't be null, see IsNullableStructPointerReturn())
            return !returnValue.IsCopiedForNull();
        }

        /// <summary>
        /// Tests if a return value is a pointer to a struct that can be NULL,
        /// e.g. the GEnumValue of g_enum_get_value(), which is a copy of the
        /// struct (or null) rather than a reference to it.
        /// </summary>
        public static bool IsNullableStructPointerReturn(this ReturnValue returnValue) =>
            returnValue.Type.IsValueType()
            && returnValue.Type.GetManagedType() != "System.IntPtr"
            && returnValue.Type.IsPointer
            // (it throws for one that is owned, which is not freed)
            && !returnValue.IsRefReturn()
            && returnValue.IsCopiedForNull();

        // A copy of a struct is a shallow copy, which shares the data that
        // the struct points to, so not a GValue, which its owner unsets (e.g.
        // the one of gtk_drop_target_get_value() after a drop), so that a
        // copy would point to freed data (a reference sees that it is unset).
        // And not the return value of a callback or a virtual method that
        // managed code implements, which is not marshalled as a copy.
        static bool IsCopiedForNull(this ReturnValue returnValue) =>
            returnValue.IsNullable
            && returnValue.Type.GetManagedType() != "GISharp.Lib.GObject.Value"
            && returnValue.Callable is not (Callback or VirtualMethod or Signal);

        internal static IEnumerable<string> GetAsyncReturnTypes(this ReturnValue returnValue)
        {
            var callable = returnValue.Ancestors.OfType<GICallable>().Single();
            var finishFunction = callable.IsFinish
                ? callable
                : (GICallable)
                    callable
                        .ParentNode.Element.Elements()
                        .Select(x => GirNode.GetNode(x))
                        .Single(x => x is GICallable c && c.ManagedName == callable.AsyncFinish);
            var returnTypes = finishFunction
                .ManagedParameters.Where(x => x.Direction != "in")
                .Select(GetAsyncReturnType);
            if (!finishFunction.ReturnValue.IsSkip && finishFunction.ReturnValue.GirName != "none")
            {
                returnTypes = returnTypes.Prepend(GetAsyncReturnType(finishFunction.ReturnValue));
            }
            return returnTypes;

            static string GetAsyncReturnType(GIArg arg) =>
                arg.IsManagedString() ? (arg.IsNullable ? "string?" : "string")
                : arg is ReturnValue r && r.IsGValuePointer() ? "object?"
                // (with its element type, as the method that isn't async)
                : arg.Type is Gir.Array { GirName: null } && arg.TransferOwnership != "none"
                || arg.Type.GirName is "GLib.List" or "GLib.SList"
                    ? arg.GetSpecializedManagedType()
                : arg.Type.GetManagedType();
        }

        /// <summary>
        /// Tests if a return value is a pointer to a GValue, e.g. the one of
        /// gdk_clipboard_read_value_finish(), which is converted to a managed
        /// value (<see cref="object"/>) while it is valid, since its owner
        /// frees it (e.g. the GTask, after the callback).
        /// </summary>
        internal static bool IsGValuePointer(this ReturnValue returnValue) =>
            returnValue.Type.IsPointer
            && returnValue.Type.GetManagedType() == "GISharp.Lib.GObject.Value";

        /// <summary>
        /// Tests if a return value is a pointer to a GValue that is converted
        /// to a managed value (<see cref="object"/>, null for NULL), e.g. the
        /// one of gtk_drop_target_get_value(), since a reference to it (or a
        /// copy of it) would point to freed data after its owner unsets it
        /// (e.g. after the drop), and a reference can't be null.
        /// </summary>
        /// <remarks>
        /// Not of a callback, virtual method or signal, which managed code
        /// implements.
        /// </remarks>
        internal static bool IsConvertedGValue(this ReturnValue returnValue) =>
            !returnValue.IsSkip
            && returnValue.IsGValuePointer()
            && returnValue.Callable is not (Callback or VirtualMethod or Signal);
    }
}
