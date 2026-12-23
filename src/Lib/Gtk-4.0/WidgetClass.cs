// SPDX-License-Identifier: MIT

using GISharp.Lib.GLib;
using GISharp.Lib.GObject;

namespace GISharp.Lib.Gtk
{
    partial class WidgetClass
    {
#pragma warning disable CA1822 // the generated declaration is an instance method
        // (GTK finds a class defined in C# of the template by its GType name
        // once GLib knows it: before it parses the template, when an object
        // of the class is created, of the classes of the assemblies in use)
        partial void CheckSetTemplateArgs(Bytes templateBytes) =>
            ObjectClass.RegisterManagedClasses();

        partial void CheckSetTemplateFromResourceArgs(string resourceName) =>
            ObjectClass.RegisterManagedClasses();
#pragma warning restore CA1822
    }
}
