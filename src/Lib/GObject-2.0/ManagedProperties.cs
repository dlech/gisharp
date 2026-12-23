// SPDX-License-Identifier: MIT

using System.ComponentModel;

namespace GISharp.Lib.GObject
{
    partial class Object
    {
        /// <summary>
        /// Sets a GObject property of a class defined in C#, for GLib (the
        /// <c>set_property</c> of the class): implemented by the code that
        /// GISharp's source generator makes for the class.
        /// </summary>
        /// <param name="name">the GObject name of the property</param>
        /// <param name="value">the value</param>
        /// <returns>
        /// <c>false</c> if the class has no generated code for a property of
        /// <paramref name="name"/> (nor its parents defined in C#): GLib's set
        /// then throws <see cref="System.InvalidOperationException"/>
        /// </returns>
        [EditorBrowsable(EditorBrowsableState.Never)]
        protected internal virtual bool TrySetGProperty(string name, ref Value value) => false;

        /// <summary>
        /// Gets a GObject property of a class defined in C#, for GLib (the
        /// <c>get_property</c> of the class): implemented by the code that
        /// GISharp's source generator makes for the class.
        /// </summary>
        /// <param name="name">the GObject name of the property</param>
        /// <param name="value">
        /// the value to set, initialized to the type of the property
        /// </param>
        /// <returns>
        /// <c>false</c> if the class has no generated code for a property of
        /// <paramref name="name"/> (nor its parents defined in C#): GLib's get
        /// then throws <see cref="System.InvalidOperationException"/>
        /// </returns>
        [EditorBrowsable(EditorBrowsableState.Never)]
        protected internal virtual bool TryGetGProperty(string name, ref Value value) => false;
    }
}
