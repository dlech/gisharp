// SPDX-License-Identifier: MIT

using System;

namespace GISharp.Runtime
{
    /// <summary>
    /// Links a GInterface to the interface that classes implementing it in
    /// managed code implement (e.g. IFileImplementation for IFile), which
    /// declares the virtual methods.
    /// </summary>
    [AttributeUsage(AttributeTargets.Interface, Inherited = false)]
    public sealed class GInterfaceImplementationAttribute : Attribute
    {
        /// <summary>
        /// The implementation interface.
        /// </summary>
        public Type ImplementationInterface { get; }

        /// <summary>
        /// Creates a new instance.
        /// </summary>
        public GInterfaceImplementationAttribute(Type implementationInterface)
        {
            ImplementationInterface = implementationInterface;
        }
    }
}
