// SPDX-License-Identifier: MIT

using System;
using GISharp.Lib.GObject;
using GISharp.Runtime;
using Object = GISharp.Lib.GObject.Object;

namespace GISharp.Lib.Adw
{
    partial class Breakpoint
    {
        /// <summary>
        /// Adds a setter: while the breakpoint applies, the property of the object
        /// has the value, and afterwards its original one again.
        /// </summary>
        /// <param name="object">the object</param>
        /// <param name="property">the GObject name of the property</param>
        /// <param name="value">the value</param>
        /// <exception cref="ArgumentException">
        /// <paramref name="object"/> has no property <paramref name="property"/>.
        /// </exception>
        [Since("1.4")]
        public void AddSetter(Object @object, string property, object? value)
        {
            ArgumentNullException.ThrowIfNull(@object);
            var pspec = TypeClass
                .GetInstance<ObjectClass>(@object.GetGType())
                .FindProperty(property)
                ?? throw new ArgumentException(
                    $"{@object.GetType().Name} has no property \"{property}\"",
                    nameof(property)
                );
            var value_ = new Value(pspec.ValueType);
            try
            {
                value_.Set(value);
                AddSetter(@object, property, in value_);
            }
            finally
            {
                value_.Unset();
            }
        }
    }
}
