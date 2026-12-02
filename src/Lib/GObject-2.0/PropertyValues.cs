// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.ComponentModel;

namespace GISharp.Lib.GObject
{
    unsafe partial class Object
    {
        /// <summary>
        /// The values of properties of a new object, by GObject name, which the
        /// <c>ConstructProperties</c> of a class collects and its constructor passes on
        /// (see <see cref="Object(PropertyValues)"/>).
        /// </summary>
        /// <remarks>
        /// An instance is not changed: <see cref="With(PropertyValues?, string, object?)"/> returns a new one, so
        /// copies of a <c>ConstructProperties</c> (a struct) don't share their values.
        /// </remarks>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public sealed class PropertyValues
        {
            readonly (string Name, object? Value)[] values;

            PropertyValues((string Name, object? Value)[] values) => this.values = values;

            /// <summary>
            /// No values.
            /// </summary>
            public static PropertyValues Empty { get; } = new([]);

            internal IReadOnlyList<(string Name, object? Value)> Values => values;

            /// <summary>
            /// Gets <paramref name="values"/> with a value of a property, which
            /// replaces one that it already has (e.g. of
            /// <c>properties with { Name = "b" }</c>): GLib takes a property only
            /// once.
            /// </summary>
            /// <param name="values">
            /// the values so far (none if <c>null</c>), which are not changed
            /// </param>
            /// <param name="name">
            /// the GObject name of the property (e.g. <c>"parameter-type"</c>)
            /// </param>
            /// <param name="value">
            /// the value, converted to the type of the property as by
            /// <see cref="Value.Set(object?)"/>
            /// </param>
            public static PropertyValues With(PropertyValues? values, string name, object? value)
            {
                ArgumentNullException.ThrowIfNull(name);
                var old = values?.values ?? [];
                var index = Array.FindIndex(old, x => x.Name == name);
                if (index >= 0)
                {
                    var replaced = ((string Name, object? Value)[])old.Clone();
                    replaced[index] = (name, value);
                    return new(replaced);
                }
                var @new = new (string Name, object? Value)[old.Length + 1];
                old.CopyTo(@new, 0);
                @new[^1] = (name, value);
                return new(@new);
            }

            /// <summary>
            /// Gets <paramref name="values"/> with the values of
            /// <paramref name="more"/>, as by <see cref="With(PropertyValues?, string, object?)"/>
            /// for each (e.g. of a member of the <c>ConstructProperties</c> of a
            /// class defined in C# that is one of its parent's).
            /// </summary>
            /// <param name="values">
            /// the values so far (none if <c>null</c>), which are not changed
            /// </param>
            /// <param name="more">the values to add or replace</param>
            public static PropertyValues With(PropertyValues? values, PropertyValues more)
            {
                ArgumentNullException.ThrowIfNull(more);
                var ret = values ?? Empty;
                foreach (var (name, value) in more.values)
                {
                    ret = With(ret, name, value);
                }
                return ret;
            }
        }
    }
}
