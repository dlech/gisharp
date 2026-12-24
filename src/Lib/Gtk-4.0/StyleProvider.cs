// SPDX-License-Identifier: MIT

namespace GISharp.Lib.Gtk
{
    // (in C they are functions of GtkStyleContext, whose other members are
    // deprecated: the C# class is obsolete as a whole)
#pragma warning disable CS0612, CS0618
    unsafe partial class StyleProvider
    {
        /// <summary>
        /// Adds the styles to all widgets of a display:
        /// <c>gtk_style_context_add_provider_for_display()</c>.
        /// </summary>
        /// <param name="provider">
        /// the styles, e.g. a <see cref="CssProvider"/>
        /// </param>
        /// <param name="display">
        /// the display, e.g. <see cref="Gdk.Display.Default"/>
        /// </param>
        /// <param name="priority">
        /// which provider counts if two have the same property of a widget, one of
        /// <see cref="StyleProviderPriority"/>
        /// </param>
        public static void AddForDisplay(
            this IStyleProvider provider,
            Gdk.Display display,
            uint priority = StyleProviderPriority.Application
        ) => StyleContext.AddProviderForDisplay(display, provider, priority);

        /// <summary>
        /// Removes the styles that <see cref="AddForDisplay"/> added.
        /// </summary>
        /// <param name="provider">the styles</param>
        /// <param name="display">the display</param>
        public static void RemoveForDisplay(this IStyleProvider provider, Gdk.Display display) =>
            StyleContext.RemoveProviderForDisplay(display, provider);
    }
#pragma warning restore CS0612, CS0618
}
