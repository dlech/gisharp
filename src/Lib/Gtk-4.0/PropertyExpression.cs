// SPDX-License-Identifier: MIT

using System;
using GISharp.Lib.GObject;
using GISharp.Runtime;

namespace GISharp.Lib.Gtk
{
    partial class PropertyExpression
    {
        // (GTK returns NULL for one that doesn't exist)
        static partial void CheckNewArgs(
            GType thisType,
            Expression? expression,
            string propertyName
        )
        {
            ParamSpec? property;
            if (thisType.Fundamental == GType.Object)
            {
                property = ((ObjectClass)TypeClass.Get(thisType)).FindProperty(propertyName);
            }
            else if (thisType.IsInterface && thisType != GType.Interface)
            {
#pragma warning disable CS0618 // (its replacement needs GLib 2.84)
                using var type = new TypeDefaultInterface(thisType);
#pragma warning restore CS0618
                property = type.FindProperty(propertyName);
            }
            else
            {
                throw new ArgumentException(
                    $"'{thisType.Name}' is not a class or interface with properties",
                    nameof(thisType)
                );
            }
            if (property is null)
            {
                throw new ArgumentException(
                    $"'{thisType.Name}' has no property '{propertyName}'",
                    nameof(propertyName)
                );
            }
        }
    }
}
