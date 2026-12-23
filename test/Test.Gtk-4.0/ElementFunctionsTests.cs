// SPDX-License-Identifier: MIT

using System;
using System.Linq;
using System.Runtime.CompilerServices;
using GISharp.Lib.GLib;
using GISharp.Lib.Gtk;
using NUnit.Framework;

namespace GISharp.Test.Gtk
{
    // a container that owns its elements needs their functions, which each type
    // of an element registers
    public class ElementFunctionsTests
    {
        [SetUp]
        public void SetUp() => GtkDisplay.InitOrIgnore();

        static readonly Type[] containers =
        [
            .. new[]
            {
                typeof(Lib.Gio.File),
                typeof(Lib.Gdk.Display),
                typeof(Widget),
                typeof(Lib.GObject.Object),
                typeof(MainLoop),
            }
                .SelectMany(x => x.Assembly.GetExportedTypes())
                .Where(x => !x.ContainsGenericParameters)
                .SelectMany(x =>
                    x.GetMethods()
                        .Select(y => y.ReturnType)
                        .Concat(x.GetProperties().Select(y => y.PropertyType))
                )
                .Where(x => x.IsConstructedGenericType && !x.ContainsGenericParameters)
                .Where(x =>
                    x.GetGenericTypeDefinition() is var definition
                    && (
                        definition == typeof(List<>)
                        || definition == typeof(SList<>)
                        || definition == typeof(PtrArray<>)
                    )
                )
                .Distinct()
                .OrderBy(x => x.ToString(), StringComparer.Ordinal),
        ];

        [TestCaseSource(nameof(containers))]
        public void TestElementFunctions(Type container)
        {
            Assert.That(
                () => RuntimeHelpers.RunClassConstructor(container.TypeHandle),
                Throws.Nothing
            );
        }

#pragma warning disable CS0612, CS0618 // deprecated classes
        [Test]
        public void TestListOfTreePaths()
        {
            var store = new ListStore([Runtime.GType.String]);
            store.Append(out _);
            store.Append(out _);
            var view = new IconView(store) { SelectionMode = SelectionMode.Multiple };
            view.SelectAll();
            using var paths = view.SelectedItems;
            Assert.That(
                paths.Select(x => x!.ToString()).Order(StringComparer.Ordinal),
                Is.EqualTo(new[] { "0", "1" })
            );
        }
#pragma warning restore CS0612, CS0618
    }
}
