// SPDX-License-Identifier: MIT
// Copyright (c) 2018-2020 David Lechner <david@lechnology.com>

using System;
using System.Xml.Linq;
using GISharp.Runtime;

namespace GISharp.CodeGen.Gir
{
    public sealed class Property : GIBase
    {
        /// <summary>
        /// Gets if the property is readable
        /// </summary>
        public bool IsReadable { get; }

        /// <summary>
        /// Gets if the property is writeable
        /// </summary>
        public bool IsWriteable { get; }

        /// <summary>
        /// Gets if the property is construct writeable
        /// </summary>
        public bool IsConstruct { get; }

        /// <summary>
        /// Gets if the property is only construct writeable
        /// </summary>
        public bool IsConstructOnly { get; }

        /// <summary>
        /// Gets if the property (of a reference type) is never <c>null</c>,
        /// which a fixup says with <c>nullable="0"</c> (the GIR of a property
        /// doesn't say if it can be).
        /// </summary>
        public bool IsNeverNull => !Element.Attribute("nullable").AsBool(true);

        /// <summary>
        /// Gets if the property is part of the managed property of its getter
        /// (and so is not declared on its own)
        /// </summary>
        public bool IsMerged => Element.Attribute(gs + "merged").AsBool(false);

        /// <summary>
        /// Gets the text of the error for code that uses the property, which a
        /// class inherits but can't have, or <c>null</c> (<c>gs:unusable</c>).
        /// </summary>
        public string UnusableMessage => Element.Attribute(gs + "unusable")?.Value;

        /// <summary>
        /// Gets the ownership transfer of the property
        /// </summary>
        public Transfer Ownership { get; }

        /// <summary>
        /// Gets the type of the property
        /// </summary>
        public GIType Type => _Type.Value;
        readonly Lazy<GIType> _Type;

        public Property(XElement element, GirNode parent)
            : base(element, parent)
        {
            if (element.Name != gi + "property")
            {
                throw new ArgumentException("Requrires <property> element", nameof(element));
            }

            IsReadable = Element.Attribute("readable").AsBool(true);
            IsWriteable = Element.Attribute("writable").AsBool(false);
            IsConstruct = Element.Attribute("construct").AsBool(false);
            IsConstructOnly = Element.Attribute("construct-only").AsBool(false);
            Ownership = Element.Attribute("transfer-ownership").AsTransfer(null);
            _Type = new(LazyGetType, false);
        }

        GIType LazyGetType() =>
            (GIType)GetNode(Element.Element(gi + "type") ?? Element.Element(gi + "array"));
    }
}
