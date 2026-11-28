// SPDX-License-Identifier: MIT

using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using GISharp.Lib.GLib;
using GISharp.Lib.GObject;
using GISharp.Runtime;
using NUnit.Framework;
using BindingFlags = System.Reflection.BindingFlags;

namespace GISharp.Test.GObject
{
    public class PtrArrayFreeFuncTests
    {
        [Test]
        public void TestFreeFunctionsAreUnmanagedCallersOnly()
        {
            // free functions are passed to GLib and called through
            // unmanaged[Cdecl] function pointers
            const BindingFlags flags =
                BindingFlags.Static
                | BindingFlags.Public
                | BindingFlags.NonPublic
                | BindingFlags.DeclaredOnly;
            var methods = new[]
            {
                typeof(Opaque).Assembly,
                typeof(Variant).Assembly,
                typeof(ParamSpec).Assembly,
            }
                .SelectMany(a => a.GetTypes())
                .SelectMany(t => t.GetMethods(flags))
                .Where(m => m.IsDefined(typeof(PtrArrayFreeFuncAttribute), false))
                .ToList();
            Assert.That(methods, Is.Not.Empty);

            foreach (var method in methods)
            {
                var uco = method.GetCustomAttribute<UnmanagedCallersOnlyAttribute>();
                Assert.That(uco, Is.Not.Null, $"{method.DeclaringType}.{method.Name}");
                Assert.That(
                    uco!.CallConvs,
                    Is.EqualTo(new[] { typeof(CallConvCdecl) }),
                    $"{method.DeclaringType}.{method.Name}"
                );
            }
        }
    }
}
