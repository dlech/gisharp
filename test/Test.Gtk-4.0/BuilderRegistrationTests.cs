// SPDX-License-Identifier: MIT

using GISharp.Lib.GLib;
using GISharp.Lib.Gtk;
using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.Gtk
{
    // GtkBuilder finds a class defined in C# by its GType name: the binding
    // registers the classes of the assemblies in use with GLib before a
    // builder parses a UI definition; of a name it doesn't find, the error
    // says what to do
    public partial class BuilderRegistrationTests
    {
        // (used by no C# code but the UI definition)
        [GType("GisharpTestBuilderOnly")]
        sealed partial class BuilderOnly : GISharp.Lib.GObject.Object { }

        [Test]
        public void TestClassOfUiDefinitionOnly()
        {
            using var builder = new Builder();
            builder.AddFromString(
                """<interface><object class="GisharpTestBuilderOnly" id="only"/></interface>"""
            );
            Assert.That(builder.GetObject("only"), Is.InstanceOf<BuilderOnly>());
        }

        [Test]
        public void TestUnknownName()
        {
            using var builder = new Builder();
            var ex = Assert.Throws<Error.Exception>(() =>
                builder.AddFromString(
                    """<interface><object class="GisharpNoSuchClass" id="none"/></interface>"""
                )
            );
            Assert.That(
                ex!.Message,
                Does.EndWith(
                    "Invalid object type 'GisharpNoSuchClass': no class defined in C# (of an assembly in use) has the GType name 'GisharpNoSuchClass'. A library's classes are known once it is in use: if the class is in one that nothing has used yet, use one of its types first, as typeof(MyClass).ToGType(). A class's GType name is the name that its [GType] gives, or else its full name with '.' as '-', as 'MyApp-MainWindow'"
                )
            );
        }

        [Test]
        public void TestUnknownNameOfExpression()
        {
            using var builder = new Builder();
            var ex = Assert.Throws<Error.Exception>(() =>
                builder.AddFromString(
                    """<interface><object class="GtkLabel" id="label"><binding name="label"><lookup name="name" type="GisharpNoSuchItem"/></binding></object></interface>"""
                )
            );
            Assert.That(
                ex!.Message,
                Does.Contain(
                    "Invalid type 'GisharpNoSuchItem': no class defined in C# (of an assembly in use) has the GType name 'GisharpNoSuchItem'"
                )
            );
        }
    }
}
