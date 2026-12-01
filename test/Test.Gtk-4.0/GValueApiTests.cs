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
    /// Tests of the rule that the public API never hands a
    /// <see cref="Value"/> out to user code (a return value, a property, a
    /// field, a task, or a parameter of a signal handler, which user code
    /// implements and could keep it), since it is a struct without a
    /// destructor, so a copy of one that outlives its owner points to freed
    /// data. (Low level members that lend one for the length of a call, in
    /// or ref, are fine.)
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
                // (a signal handler gets converted values, not a Value)
                if (
                    typeof(Delegate).IsAssignableFrom(type)
                    && type.Name.EndsWith("SignalHandler", StringComparison.Ordinal)
                    && type.GetMethod("Invoke")!.GetParameters().Any(x => IsValue(x.ParameterType))
                )
                {
                    handedOut.Add(type.FullName!);
                }
                const BindingFlags flags =
                    BindingFlags.Public
                    | BindingFlags.NonPublic
                    | BindingFlags.Instance
                    | BindingFlags.Static
                    | BindingFlags.DeclaredOnly;
                foreach (var member in type.GetMembers(flags))
                {
                    // (public and protected members)
                    var visible = member switch
                    {
                        MethodBase m => m.IsPublic || m.IsFamily || m.IsFamilyOrAssembly,
                        FieldInfo f => f.IsPublic || f.IsFamily || f.IsFamilyOrAssembly,
                        PropertyInfo p => p.GetAccessors(true)
                            .Any(x => x.IsPublic || x.IsFamily || x.IsFamilyOrAssembly),
                        _ => false,
                    };
                    if (!visible)
                    {
                        continue;
                    }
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
