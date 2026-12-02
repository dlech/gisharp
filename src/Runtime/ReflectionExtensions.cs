// SPDX-License-Identifier: MIT
// Copyright (c) 2016-2020 David Lechner <david@lechnology.com>

using System;
using System.Linq;
using System.Reflection;

namespace GISharp.Runtime
{
    /// <summary>
    /// Extension methods for reflection.
    /// </summary>
    public static class ReflectionExtensions
    {
        /// <summary>
        /// Tries to get the matching PropertyInfo from the interface that is
        /// implemented by this property.
        /// </summary>
        /// <returns>
        /// The matching interface property info or <c>null</c> if this property
        /// does not implement an interface property.
        /// </returns>
        /// <param name="info">The PropertyInfo to check.</param>
        public static PropertyInfo? TryGetMatchingInterfacePropertyInfo(this PropertyInfo info)
        {
            if (info.DeclaringType!.IsInterface)
            {
                // the interface's own property
                return null;
            }
            // non-public for explicit implementations
            var accessor = info.GetGetMethod(true) ?? info.GetSetMethod(true);
            // A property can implement properties of several interfaces (e.g.
            // Count of ICollection<T> and ICollection): prefer the one of a
            // GObject property.
            var candidates = info.DeclaringType!.GetInterfaces()
                .Select(t => info.DeclaringType.GetInterfaceMap(t))
                .Where(m => m.TargetMethods.Contains(accessor))
                .Select(m => GetInterfaceProperty(m, accessor!))
                .ToList();
            return candidates.FirstOrDefault(p =>
                p.GetCustomAttribute<GPropertyAttribute>() is not null
            ) ?? candidates.FirstOrDefault();
        }

        static PropertyInfo GetInterfaceProperty(InterfaceMapping mapping, MethodInfo accessor)
        {
            var index = Array.IndexOf(mapping.TargetMethods, accessor);
            var match = mapping.InterfaceMethods[index];
            return mapping
                .InterfaceType.GetProperties()
                .Single(p => p.GetAccessors().Contains(match));
        }

        /// <summary>
        /// Gets the unmanaged GType name of a property.
        /// </summary>
        /// <returns>
        /// The unmanaged GType name of the property or <c>null</c> if this
        /// property is not registered with the GType system.
        /// </returns>
        /// <param name="info">The property to inspect.</param>
        /// <remarks>
        /// The name is canonical, as GLib has it: with '-' for '_' (e.g.
        /// "my-prop" for <c>[GProperty("my_prop")]</c>), by which GLib sets
        /// and gets the property.
        /// </remarks>
        public static string? TryGetGPropertyName(this PropertyInfo info)
        {
            var propAttr = info.GetCustomAttribute<GPropertyAttribute>(true);
            if (propAttr is null)
            {
                propAttr = info.TryGetMatchingInterfacePropertyInfo()
                    ?.GetCustomAttribute<GPropertyAttribute>();
            }
            var name = propAttr?.Name
                ?? info.TryGetMatchingInterfacePropertyInfo()?.Name
                ?? info.Name;
            return name.Replace('_', '-');
        }
    }
}
