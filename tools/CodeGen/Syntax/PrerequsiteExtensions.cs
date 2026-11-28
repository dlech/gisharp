// SPDX-License-Identifier: MIT
// Copyright (c) 2018-2019,2021 David Lechner <david@lechnology.com>

using GISharp.CodeGen.Gir;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace GISharp.CodeGen.Syntax
{
    public static class PrerequisiteExtensions
    {
        /// <summary>
        /// Gets the C# base type for a GIR prerequisite
        /// </summary>
        public static BaseTypeSyntax GetBaseType(this Prerequisite prerequisite)
        {
            var type = prerequisite.Type.GetManagedType();
            // a class (e.g. GtkWidget of GtkNative) is the type of the objects
            // that implement the interface, not a base type
            if (prerequisite.Type is Class)
            {
                type = $"GISharp.Lib.GObject.GInterface<{type}>";
            }
            return SimpleBaseType(ParseTypeName(type));
        }
    }
}
