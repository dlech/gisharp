// SPDX-License-Identifier: MIT

using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using GISharp.Lib.GObject;
using GISharp.Runtime;
using Object = GISharp.Lib.GObject.Object;

namespace GISharp.Lib.Gtk
{
    unsafe partial class Expression
    {
        /// <summary>
        /// For internal runtime use only.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        protected Expression(IntPtr handle, Transfer ownership)
            : base(handle, ownership)
        {
            if (ownership == Transfer.None)
            {
                this.handle = (IntPtr)gtk_expression_ref((UnmanagedStruct*)handle);
                GMarshal.PopUnhandledException();
            }
        }

        // (e.g. a PropertyExpression from a method that returns an Expression)
#pragma warning disable CA2255 // before an instance is wrapped
        [ModuleInitializer]
#pragma warning restore CA2255
        internal static void RegisterTypeResolver() =>
            RegisterTypeResolver<Expression>(GetInstanceOfActualType);

        /// <summary>
        /// Evaluates the expression.
        /// </summary>
        /// <param name="this">
        /// the object to evaluate it for, e.g. the one that a
        /// <see cref="PropertyExpression"/> gets the property of
        /// </param>
        /// <param name="value">
        /// the value of the expression, or <c>null</c> if it can't be evaluated
        /// </param>
        /// <returns>
        /// <c>true</c> if the expression could be evaluated
        /// </returns>
        public bool TryEvaluate(Object? @this, out object? value)
        {
            // (GTK doesn't check the type of the object that a property
            // expression without another expression gets)
            if (this is PropertyExpression property && @this is not null)
            {
                using var expression = property.Expression;
                // (not disposed: it is shared)
                var pspec = property.Pspec;
                if (
                    expression is null
                    && !@this
                        .GetGType()
                        .IsA(((ParamSpec.UnmanagedStruct*)pspec.UnsafeHandle)->OwnerType)
                )
                {
                    GC.KeepAlive(pspec);
                    value = null;
                    return false;
                }
            }
            var value_ = default(Value);
            var ret_ = gtk_expression_evaluate(
                (UnmanagedStruct*)UnsafeHandle,
                (Object.UnmanagedStruct*)(@this?.UnsafeHandle ?? IntPtr.Zero),
                &value_
            );
            GMarshal.PopUnhandledException();
            GC.KeepAlive(this);
            GC.KeepAlive(@this);
            value = null;
            // (GTK also returns true if GObject couldn't get the property,
            // e.g. one that can only be written)
            if (!ret_.IsTrue() || value_.ValueGType == GType.Invalid)
            {
                return false;
            }
            try
            {
                value = value_.Get();
                return true;
            }
            finally
            {
                value_.Unset();
            }
        }
    }
}
