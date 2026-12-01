// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using GISharp.Lib.GObject;
using GISharp.Lib.Gtk;
using NUnit.Framework;
using BindingFlags = System.Reflection.BindingFlags;

namespace GISharp.Test.Gtk
{
    /// <summary>
    /// Tests of the rule that a <see cref="Value"/> is only lent to user
    /// code for the length of a call (in, ref, a span): the public API
    /// never hands one out (a return value, a property, a field, a task),
    /// since it is a struct without a destructor, so a copy of one that
    /// outlives its owner points to freed data.
    /// </summary>
    public class GValueApiTests
    {
        static bool IsValue(Type type) =>
            type == typeof(Value)
            || type.HasElementType && IsValue(type.GetElementType()!)
            || type.IsGenericType && type.GetGenericArguments().Any(IsValue);

        [Test]
        public void TestNoValueIsHandedOut()
        {
            var assemblies = new[]
            {
                typeof(Value).Assembly,
                typeof(GISharp.Lib.Gio.IFile).Assembly,
                typeof(GISharp.Lib.Gdk.Display).Assembly,
                typeof(Widget).Assembly,
            };
            var handedOut = new List<string>();
            foreach (var type in assemblies.SelectMany(x => x.GetExportedTypes()))
            {
                // (the members of Value itself, e.g. Init(), are of itself)
                if (type == typeof(Value))
                {
                    continue;
                }
                const BindingFlags flags =
                    BindingFlags.Public
                    | BindingFlags.Instance
                    | BindingFlags.Static
                    | BindingFlags.DeclaredOnly;
                foreach (var member in type.GetMembers(flags))
                {
                    var memberType = member switch
                    {
                        MethodInfo { IsSpecialName: false } m => m.ReturnType,
                        PropertyInfo p => p.PropertyType,
                        FieldInfo f => f.FieldType,
                        _ => null,
                    };
                    if (memberType is not null && IsValue(memberType))
                    {
                        handedOut.Add($"{type.FullName}.{member.Name}");
                    }
                }
            }
            Assert.That(handedOut, Is.Empty);
        }
    }
}
