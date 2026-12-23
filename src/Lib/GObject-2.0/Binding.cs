// SPDX-License-Identifier: MIT
// Copyright (c) 2016-2021 David Lechner <david@lechnology.com>

using System;
using GISharp.Runtime;

namespace GISharp.Lib.GObject
{
    unsafe partial class Binding
    {
        /// <summary>
        /// Explicitly releases the binding between the source and the target
        /// property expressed by this instance. This object can no longer
        /// be used after calling <see cref="Unbind"/> (it becomes disposed).
        /// </summary>
        [Since("2.38")]
        public void Unbind()
        {
            // (this releases the binding's own reference, not the one of this
            // instance, which Dispose() does)
            g_binding_unbind((UnmanagedStruct*)UnsafeHandle);
            GMarshal.PopUnhandledException();
            Dispose();
        }
    }
}
