// SPDX-License-Identifier: MIT
// Copyright (c) 2020-2021 David Lechner <david@lechnology.com>

using System;
using System.Runtime.InteropServices;
using GISharp.Lib.GObject;
using GISharp.Lib.Gtk;
using NUnit.Framework;

namespace GISharp.Test.Gtk
{
    public class AccessibleTests
    {
        // (a function with variable arguments; the caller frees the text)
        [DllImport("libgtk-4.so.1")]
        static extern IntPtr gtk_test_accessible_check_property(
            IntPtr accessible,
            AccessibleProperty property,
            IntPtr expected
        );

        [DllImport("libgtk-4.so.1")]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool gtk_test_accessible_has_property(
            IntPtr accessible,
            AccessibleProperty property
        );

        [DllImport("libgtk-4.so.1")]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool gtk_test_accessible_has_relation(
            IntPtr accessible,
            AccessibleRelation relation
        );

        static void AssertText(Widget widget, AccessibleProperty property, string text)
        {
            var expected = Marshal.StringToCoTaskMemUTF8(text);
            var difference = gtk_test_accessible_check_property(
                widget.UnsafeHandle,
                property,
                expected
            );
            Marshal.FreeCoTaskMem(expected);
            GC.KeepAlive(widget);
            // (null if there is none)
            Assert.That(Marshal.PtrToStringUTF8(difference), Is.Null);
        }

        static bool HasProperty(Widget widget, AccessibleProperty property)
        {
            var has = gtk_test_accessible_has_property(widget.UnsafeHandle, property);
            GC.KeepAlive(widget);
            return has;
        }

        static bool HasRelation(Widget widget, AccessibleRelation relation)
        {
            var has = gtk_test_accessible_has_relation(widget.UnsafeHandle, relation);
            GC.KeepAlive(widget);
            return has;
        }

        internal static void AssertLabel(Widget widget, string label) =>
            AssertText(widget, AccessibleProperty.Label, label);

        [Test, Platform(Exclude = "MacOsX", Reason = "variable arguments")]
        public void TestSetAccessibleLabel()
        {
            GtkDisplay.InitOrIgnore();
            var entry = new Entry();
            Assert.That(HasProperty(entry, AccessibleProperty.Label), Is.False);
            entry.SetAccessibleLabel("Näme");
            AssertLabel(entry, "Näme");
            entry.SetAccessibleLabel("Other");
            AssertLabel(entry, "Other");
            entry.SetAccessibleLabel(null);
            Assert.That(HasProperty(entry, AccessibleProperty.Label), Is.False);
        }

        [Test, Platform(Exclude = "MacOsX", Reason = "variable arguments")]
        public void TestSetAccessibleLabelOfLabelledWidget()
        {
            GtkDisplay.InitOrIgnore();
            // (the button is labelled by its label)
            var button = new Button { Label = "X" };
            Assert.That(HasRelation(button, AccessibleRelation.LabelledBy), Is.True);
            button.SetAccessibleLabel(null);
            Assert.That(HasRelation(button, AccessibleRelation.LabelledBy), Is.True);
            button.SetAccessibleLabel("Close");
            Assert.That(HasRelation(button, AccessibleRelation.LabelledBy), Is.False);
            AssertLabel(button, "Close");
        }

        [Test, Platform(Exclude = "MacOsX", Reason = "variable arguments")]
        public void TestSetAccessibleDescription()
        {
            GtkDisplay.InitOrIgnore();
            var entry = new Entry();
            entry.SetAccessibleDescription("What to buy");
            AssertText(entry, AccessibleProperty.Description, "What to buy");
            Assert.That(HasProperty(entry, AccessibleProperty.Label), Is.False);
            entry.SetAccessibleDescription(null);
            Assert.That(HasProperty(entry, AccessibleProperty.Description), Is.False);
        }

        [Test]
        public void AccessibleAutocompleteGType()
        {
            var gtype = typeof(AccessibleAutocomplete).ToGType();
            Assert.That(gtype.Name, Is.EqualTo("GtkAccessibleAutocomplete"));
        }

        [Test]
        public void AccessibleInvalidStateGType()
        {
            var gtype = typeof(AccessibleInvalidState).ToGType();
            Assert.That(gtype.Name, Is.EqualTo("GtkAccessibleInvalidState"));
        }

        [Test]
        public void AccessiblePropertyGType()
        {
            var gtype = typeof(AccessibleProperty).ToGType();
            Assert.That(gtype.Name, Is.EqualTo("GtkAccessibleProperty"));
        }

        [Test]
        public void AccessibleRelationGType()
        {
            var gtype = typeof(AccessibleRelation).ToGType();
            Assert.That(gtype.Name, Is.EqualTo("GtkAccessibleRelation"));
        }

        [Test]
        public void AccessibleRoleGType()
        {
            var gtype = typeof(AccessibleRole).ToGType();
            Assert.That(gtype.Name, Is.EqualTo("GtkAccessibleRole"));
        }

        [Test]
        public void AccessibleSortGType()
        {
            var gtype = typeof(AccessibleSort).ToGType();
            Assert.That(gtype.Name, Is.EqualTo("GtkAccessibleSort"));
        }

        [Test]
        public void AccessibleStateGType()
        {
            var gtype = typeof(AccessibleState).ToGType();
            Assert.That(gtype.Name, Is.EqualTo("GtkAccessibleState"));
        }

        [Test]
        public void AccessibleTristateGType()
        {
            var gtype = typeof(AccessibleTristate).ToGType();
            Assert.That(gtype.Name, Is.EqualTo("GtkAccessibleTristate"));
        }
    }
}
