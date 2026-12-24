// SPDX-License-Identifier: MIT

using GISharp.Lib.GObject;
using GISharp.Runtime;

namespace GISharp.Lib.Gtk
{
    unsafe partial class Accessible
    {
        /// <summary>
        /// Sets the name of a widget for screen readers and other assistive
        /// technologies, e.g. of a button that has only an icon.
        /// </summary>
        /// <remarks>
        /// It also removes the relation <see cref="AccessibleRelation.LabelledBy"/>,
        /// which some widgets have from the start and which would hide the name.
        /// A widget that shows its name, e.g. a button with a label, needs none.
        /// Call it again after you change the label of the widget: depending on the
        /// widget, GTK keeps this name or replaces it with the label.
        /// <para>
        /// GTK ignores the name of a widget whose
        /// <see cref="IAccessible.AccessibleRole"/> is
        /// <see cref="AccessibleRole.Generic"/>, e.g. a <see cref="DrawingArea"/> or a
        /// <see cref="Box"/>: give it another role when you create it, e.g.
        /// <see cref="AccessibleRole.Img"/> or <see cref="AccessibleRole.Group"/>.
        /// </para>
        /// </remarks>
        /// <param name="self">the widget</param>
        /// <param name="label">
        /// the name in the language of the user, or <c>null</c> to set none
        /// </param>
        public static void SetAccessibleLabel(this IAccessible self, string? label)
        {
            if (label is not null)
            {
                self.ResetRelation(AccessibleRelation.LabelledBy);
            }
            SetText(self, AccessibleProperty.Label, label);
        }

        /// <summary>
        /// Sets a longer text for screen readers and other assistive
        /// technologies, which they read after the name of the widget.
        /// </summary>
        /// <remarks>
        /// It also removes the relation <see cref="AccessibleRelation.DescribedBy"/>,
        /// which would hide the text. As with
        /// <see cref="SetAccessibleLabel"/>, the widget needs another role than
        /// <see cref="AccessibleRole.Generic"/>.
        /// </remarks>
        /// <param name="self">the widget</param>
        /// <param name="description">
        /// the text in the language of the user, or <c>null</c> to set none
        /// </param>
        public static void SetAccessibleDescription(this IAccessible self, string? description)
        {
            if (description is not null)
            {
                self.ResetRelation(AccessibleRelation.DescribedBy);
            }
            SetText(self, AccessibleProperty.Description, description);
        }

        static void SetText(IAccessible self, AccessibleProperty property, string? text)
        {
            if (text is null)
            {
                self.ResetProperty(property);
                return;
            }
            var value = new Value(GType.String, text);
            try
            {
                self.UpdateProperty([property], [value]);
            }
            finally
            {
                value.Unset();
            }
        }
    }
}
