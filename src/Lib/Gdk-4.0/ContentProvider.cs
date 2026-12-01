// SPDX-License-Identifier: MIT

using System;
using GISharp.Lib.GObject;
using GISharp.Runtime;

namespace GISharp.Lib.Gdk
{
    unsafe partial class ContentProvider
    {
        /// <summary>
        /// Creates a content provider that provides <paramref name="value"/>
        /// as type <paramref name="type"/> (see
        /// <see cref="Value.Set(object?)"/>), e.g.
        /// <c>new ContentProvider(GType.String, "text")</c>, or
        /// <c>new ContentProvider(typeof(IFile).ToGType(), file)</c>.
        /// </summary>
        /// <exception cref="ArgumentException">
        /// The value can't be converted to <paramref name="type"/>.
        /// </exception>
        public ContentProvider(GType type, object? value)
            : this(NewForObject(type, value), Transfer.Full) { }

        static IntPtr NewForObject(GType type, object? value)
        {
            var value_ = new Value(type);
            try
            {
                value_.Set(value);
                return (IntPtr)NewForValue(value_);
            }
            finally
            {
                value_.Unset();
            }
        }

        /// <summary>
        /// Gets the contents of the provider as type <paramref name="type"/>,
        /// converted to a managed value (see <see cref="Value.Get()"/>).
        /// </summary>
        /// <exception cref="GLib.Error.Exception">
        /// The provider can't provide the contents as <paramref name="type"/>.
        /// </exception>
        public object? GetValue(GType type)
        {
            var value = new Value(type);
            try
            {
                GetValue(ref value);
                return value.Get();
            }
            finally
            {
                value.Unset();
            }
        }

        /// <summary>
        /// Gets the contents of the provider as <typeparamref name="T"/> (of
        /// its GType, see <see cref="Value.Get{T}()"/>), e.g.
        /// <c>GetValue&lt;string&gt;()</c> or <c>GetValue&lt;IFile&gt;()</c>.
        /// </summary>
        /// <exception cref="GLib.Error.Exception">
        /// The provider can't provide the contents as <typeparamref name="T"/>.
        /// </exception>
        public T GetValue<T>()
        {
            var value = new Value(Display.GTypeOf<T>());
            try
            {
                GetValue(ref value);
                return value.Get<T>();
            }
            finally
            {
                value.Unset();
            }
        }

#pragma warning disable CA1822 // the generated declaration is an instance method
        partial void CheckGetValueArgs(ref Value value)
        {
            if (value.ValueGType == GType.Invalid)
            {
                throw new ArgumentException(
                    "The value must be initialized with the type to get, e.g. new Value(GType.String), or use GetValue<T>() or GetValue(GType).",
                    nameof(value)
                );
            }
        }
#pragma warning restore CA1822
    }
}
