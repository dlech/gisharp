// SPDX-License-Identifier: MIT
// Copyright (c) 2018-2019 David Lechner <david@lechnology.com>

using System;
using System.Collections.Generic;
using System.Linq;
using GISharp.CodeGen.Gir;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using static Microsoft.CodeAnalysis.CSharp.SyntaxFactory;

namespace GISharp.CodeGen.Syntax
{
    public static class ImplementsExtensions
    {
        /// <summary>
        /// Gets the C# interface event implementation declarations for a GIR
        /// implements
        /// </summary>
        static SyntaxList<MemberDeclarationSyntax> GetSignalImplementations(
            this Implements implements
        )
        {
            var list = List<MemberDeclarationSyntax>();

            // (not ones that failed, e.g. for a parameter whose type is not generated)
            foreach (var signal in implements.Interface.Signals.Where(x => !x.IsNotGenerated()))
            {
                list = list.Add(signal.GetImplementsEventDeclaration());
            }

            return list;
        }

        /// <summary>
        /// Gets the signal member declarations for the implementses,
        /// logging a warning for any exceptions that are thrown.
        /// </summary>
        internal static SyntaxList<MemberDeclarationSyntax> GetSignalMemberDeclarations(
            this IEnumerable<Implements> implementses
        )
        {
            var list = List<MemberDeclarationSyntax>();

            foreach (var implements in implementses)
            {
                try
                {
                    list = list.AddRange(implements.GetSignalImplementations());
                }
                catch (Exception ex)
                {
                    implements.LogException(ex);
                }
            }

            return list;
        }
    }
}
