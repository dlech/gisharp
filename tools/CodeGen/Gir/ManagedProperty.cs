// SPDX-License-Identifier: MIT
// Copyright (c) 2018-2020 David Lechner <david@lechnology.com>

using System;
using System.Linq;
using System.Xml.Linq;

namespace GISharp.CodeGen.Gir
{
    public sealed class ManagedProperty : GIBase
    {
        /// <summary>
        /// Gets the type of the property
        /// </summary>
        public GIType Type => _Type.Value;
        readonly Lazy<GIType> _Type;

        /// <summary>
        /// Gets the getter method of the property
        /// </summary>
        public GIFunction Getter => _Getter.Value;
        readonly Lazy<GIFunction> _Getter;

        /// <summary>
        /// Gets the setter method of the property, if any
        /// </summary>
        public GIFunction Setter => _Setter.Value;
        readonly Lazy<GIFunction> _Setter;

        /// <summary>
        /// Gets the GObject property that this property also is, if any
        /// </summary>
        public Property GObjectProperty => _GObjectProperty.Value;
        readonly Lazy<Property> _GObjectProperty;

        public ManagedProperty(XElement element, GirNode parent)
            : base(element, parent)
        {
            if (element.Name != gs + "managed-property")
            {
                throw new ArgumentException(
                    "Requrires <gs:managed-property> element",
                    nameof(element)
                );
            }

            _Type = new(LazyGetType, false);
            _Getter = new(LazyGetGetter, false);
            _Setter = new(LazyGetSetter, false);
            _GObjectProperty = new(LazyGetGObjectProperty, false);
        }

        Property LazyGetGObjectProperty()
        {
            var name = Element.Attribute(gs + "gobject-property")?.Value;
            if (name is null)
            {
                return null;
            }
            return (Property)GetNode(
                Element
                    .Parent.Elements(gi + "property")
                    .Single(x => x.Attribute("name").Value == name)
            );
        }

        GIType LazyGetType() =>
            (GIType)GetNode(
                Element.Element(gi + "return-value").Element(gi + "type")
                    ?? Element.Element(gi + "return-value").Element(gi + "array")
            );

        GIFunction LazyGetGetter() =>
            (GIFunction)GetNode(
                Element
                    .Parent.Elements()
                    .Single(x => x.Attribute(gs + "property-getter-for")?.Value == ManagedName)
            );

        GIFunction LazyGetSetter() =>
            (GIFunction)GetNode(
                Element
                    .Parent.Elements()
                    .SingleOrDefault(x =>
                        x.Attribute(gs + "property-setter-for")?.Value == ManagedName
                    )
            );
    }
}
