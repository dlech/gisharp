// SPDX-License-Identifier: MIT
// Copyright (c) 2016-2020 David Lechner <david@lechnology.com>

using System;

namespace GISharp.Runtime
{
    /// <summary>
    /// GObject property attribute.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This is used to mark properties for registration with the GObject type
    /// system. Its name, with '_' as '-' (as GLib has it; "my-prop" of
    /// <c>[GProperty("my_prop")]</c>), is <see cref="Name"/> if specified,
    /// otherwise it is derived from the property's C# name, in lower case
    /// with '-' between words: "max-value" of <c>MaxValue</c>, "url" of
    /// <c>URL</c>, "html5-title" of <c>Html5Title</c>. Of an override,
    /// it is the name of the parent's property, and of an implementation
    /// of an interface's property, that one's. When wrapping unmanaged
    /// types, the <see cref="Name"/> value must be set to the actual value
    /// assigned in unmanaged code.
    /// </para>
    /// <para>
    /// <b>Notify.</b> The ParamSpec of a property of a class defined in C#
    /// has <c>G_PARAM_EXPLICIT_NOTIFY</c>: GLib emits <c>notify</c> only
    /// when the set accessor calls <c>Notify("name")</c>, also when C sets
    /// the property (<c>g_object_set()</c>). A partial property (C# 13 or
    /// later), which the generator implements, does when the value changes.
    /// A hand-written set accessor calls it itself (GI1220 reports an auto
    /// set accessor, which can't).
    /// </para>
    /// <para>
    /// <b>Default value.</b> A
    /// <see cref="System.ComponentModel.DefaultValueAttribute"/> of a
    /// constant of the property's type gives the ParamSpec's default value
    /// (else it is the default of the type; of a CLong, CULong or Variant,
    /// which have no constants, it is always 0 or null). GLib takes it for a new
    /// object's: <c>g_object_new()</c> sets a construct property that isn't
    /// given to it, and a reset and introspection read it. A partial
    /// property starts as it (the generator initializes its field); any
    /// other starts as its initializer, or as the field that its getter
    /// returns, which should be the same value (GI1222).
    /// </para>
    /// <para>
    /// <b>Range.</b> A
    /// <c>System.ComponentModel.DataAnnotations.RangeAttribute</c> of a
    /// number property gives the ParamSpec's minimum and maximum, which
    /// must contain the default value (GI1224). GLib's bounds are
    /// inclusive: a [Range] with an exclusive bound has no effect (GI1223).
    /// GLib clamps a value outside them that it sets
    /// (<c>g_object_set()</c>), and the set accessor of a
    /// partial property clamps one set from C#. A hand-written set accessor
    /// must clamp (or reject) a value set from C# itself: GLib clamps only
    /// its own sets.
    /// </para>
    /// </remarks>
    [AttributeUsage(AttributeTargets.Property, Inherited = true)]
    public sealed class GPropertyAttribute : Attribute
    {
        /// <summary>
        /// The name of the property that will be registered with the GObject type system.
        /// </summary>
        public string? Name { get; }

        /// <summary>
        /// Property construction flags
        /// </summary>
        /// <remarks>
        /// A construct or construct-only property of a class defined in C# is
        /// set while GLib creates the object, after the field initializers
        /// of its C# object and before its constructor bodies: to the value
        /// given at creation, or else to its default (of a
        /// <see cref="System.ComponentModel.DefaultValueAttribute"/>, or the
        /// default of its type), which replaces the value of an initializer
        /// of the property.
        /// </remarks>
        public GPropertyConstruct Construct { get; init; }

        /// <summary>
        /// Creates a new instance.
        /// </summary>
        public GPropertyAttribute(string? name = null)
        {
            Name = name;
        }
    }

    /// <summary>
    /// Enum used for <see cref="GPropertyAttribute.Construct"/>.
    /// </summary>
    public enum GPropertyConstruct
    {
        /// <summary>
        /// Indicates that a property cannot be set via the GType constructor
        /// </summary>
        No,

        /// <summary>
        /// Indicates that a property is set via the GType constructor (to its
        /// default if not given), and can be set later (G_PARAM_CONSTRUCT)
        /// </summary>
        Yes,

        /// <summary>
        /// Indicates that a property <b>only</b> can be set via the GType
        /// constructor (to its default if not given) (G_PARAM_CONSTRUCT_ONLY)
        /// </summary>
        Only,
    }
}
