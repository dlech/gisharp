// SPDX-License-Identifier: MIT
// Copyright (c) 2018-2021 David Lechner <david@lechnology.com>

using System;
using System.Linq;
using System.Xml.Linq;

namespace GISharp.CodeGen.Gir
{
    public sealed class Function : GIFunction
    {
        /// <summary>
        /// Tests if this function is a compare function
        /// </summary>
        public bool IsCompare => Element.Attribute(gs + "special-func").AsString() == "compare";

        public Function(XElement element, GirNode parent)
            : base(element, parent)
        {
            if (element.Name != gi + "function")
            {
                throw new ArgumentException("Requrires <function> element", nameof(element));
            }
        }
    }
}
