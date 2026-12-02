// SPDX-License-Identifier: MIT
// Copyright (c) 2016-2020 David Lechner <david@lechnology.com>

using System;

namespace GISharp.Runtime
{
    /// <summary>
    /// GObject property attribute.
    /// </summary>
    /// <remarks>
    /// This is used to mark properties for registration with the GObject type
    /// system. If <see cref="Name"/> is specified, it will be used for the
    /// property name, otherwise a name will be automatically generated.
    /// When wrapping unmanged types, the <see cref="Name"/> value must be
    /// set to the actual value assigned in unmanaged code.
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
