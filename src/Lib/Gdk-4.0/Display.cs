// SPDX-License-Identifier: MIT

using System;
using GISharp.Lib.GObject;
using GISharp.Runtime;

namespace GISharp.Lib.Gdk
{
    partial class Display
    {
        /// <summary>
        /// Gets a setting of the display (e.g. "gtk-double-click-time") as
        /// type <paramref name="type"/>, converted to a managed value (see
        /// <see cref="Value.Get()"/>).
        /// </summary>
        /// <param name="name">the name of the setting</param>
        /// <param name="type">the type to get it as</param>
        /// <param name="value">the value, if there is the setting</param>
        /// <returns>
        /// <c>true</c> if there is the setting
        /// </returns>
        public bool TryGetSetting(string name, GType type, out object? value)
        {
            var value_ = new Value(type);
            try
            {
                var ret = GetSetting(name, ref value_);
                value = ret ? value_.Get() : null;
                return ret;
            }
            finally
            {
                value_.Unset();
            }
        }

        /// <summary>
        /// Gets a setting of the display (e.g. "gtk-double-click-time") as
        /// <typeparamref name="T"/> (of its GType, see
        /// <see cref="Value.Get{T}()"/>), e.g.
        /// <c>TryGetSetting&lt;int&gt;("gtk-double-click-time", out var time)</c>.
        /// </summary>
        /// <param name="name">the name of the setting</param>
        /// <param name="value">the value, if there is the setting</param>
        /// <returns>
        /// <c>true</c> if there is the setting
        /// </returns>
        public bool TryGetSetting<T>(string name, out T value)
        {
            var value_ = new Value(GTypeOf<T>());
            try
            {
                var ret = GetSetting(name, ref value_);
                value = ret ? value_.Get<T>() : default!;
                return ret;
            }
            finally
            {
                value_.Unset();
            }
        }

#pragma warning disable CA1822 // the generated declaration is an instance method
        /// <summary>
        /// Gets the GType of <typeparamref name="T"/> (of the underlying type
        /// of a nullable value type).
        /// </summary>
        /// <exception cref="ArgumentException">
        /// <typeparamref name="T"/> has no GType, e.g. <see cref="object"/>.
        /// </exception>
        internal static GType GTypeOf<T>()
        {
            var type = Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T);
            if (type == typeof(object))
            {
                throw new ArgumentException(
                    $"{typeof(T)} has no GType: use a type that has one, e.g. string or int, or the overload that takes a GType."
                );
            }
            return type.ToGType();
        }

        partial void CheckGetSettingArgs(string name, ref Value value)
        {
            if (value.ValueGType == GType.Invalid)
            {
                throw new ArgumentException(
                    "The value must be initialized with the type to get, e.g. new Value(GType.Int), or use TryGetSetting<T>().",
                    nameof(value)
                );
            }
        }
#pragma warning restore CA1822
    }
}
