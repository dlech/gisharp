// SPDX-License-Identifier: MIT

using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.Gio
{
    public class GTypeRegistryTests
    {
        [OneTimeSetUp]
        public void LoadBindings()
        {
            // the registrations run when code in each assembly first runs
            foreach (
                var type in new[]
                {
                    typeof(GISharp.Lib.GLib.MainLoop),
                    typeof(GISharp.Lib.GObject.Object),
                    typeof(GISharp.Lib.Gio.Application),
                }
            )
            {
                RuntimeHelpers.RunModuleConstructor(type.Module.ModuleHandle);
            }
        }

        [Test]
        public void TestEntriesMatchTheirTypes()
        {
            var entries = GTypeRegistry.Entries.ToList();
            Assert.That(entries, Has.Count.GreaterThan(50));

            foreach (var entry in entries)
            {
                // (of a class defined in C#, which GTypeClassGenerator
                // registers, its GType name)
                var attribute = entry.Type.GetCustomAttribute<GTypeAttribute>();
                var name = attribute is { IsProxyForUnmanagedType: false }
                    ? entry.Type.GetGTypeName()
                    : attribute?.Name;
                Assert.That(name, Is.EqualTo(entry.Name), entry.Name);

                // the generated getter returns the GType it was registered for
                // (of a binding: that of a class defined in C# registers it,
                // which other tests do, and which fails for a class that is
                // wrong on purpose, as TestIncompleteAction)
                if (
                    entry.GetGType is not null
                    && attribute is not { IsProxyForUnmanagedType: false }
                )
                {
                    Assert.That(entry.GetGType().Name, Is.EqualTo(entry.Name), entry.Name);
                }

                // only instantiable classes, and interfaces and abstract
                // classes (through a proxy class), have a factory
                if (entry.Factory is not null)
                {
                    if (entry.Type.IsInterface || entry.Type.IsAbstract)
                    {
                        Assert.That(
                            entry.Type.GetNestedType("Proxy", BindingFlags.NonPublic),
                            Is.Not.Null,
                            entry.Name
                        );
                    }
                    Assert.That(entry.Type.IsAssignableTo(typeof(IOpaque)), Is.True, entry.Name);
                }
            }
        }

        [Test]
        public void TestLookups()
        {
            Assert.That(GTypeRegistry.TryGet("GApplication", out var byName), Is.True);
            Assert.That(byName!.Type, Is.EqualTo(typeof(GISharp.Lib.Gio.Application)));
            Assert.That(
                GTypeRegistry.TryGet(typeof(GISharp.Lib.Gio.Application), out var byType),
                Is.True
            );
            Assert.That(byType, Is.SameAs(byName));
        }
    }
}
