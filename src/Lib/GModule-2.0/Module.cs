// SPDX-License-Identifier: MIT
// Copyright (c) 2021 David Lechner <david@lechnology.com>

using System;

namespace GISharp.Lib.GModule
{
    unsafe partial class Module
    {
        /// <inheritdoc/>
        protected override void Dispose(bool disposing)
        {
            if (handle != IntPtr.Zero)
            {
                // Not using Close() since this can be called from a finalizer.
                // REVISIT: should we check the return value and throw an
                // exception if closing failed?
                g_module_close((UnmanagedStruct*)handle);
                GISharp.Runtime.GMarshal.PopUnhandledException(disposing);
            }
            base.Dispose(disposing);
        }

        partial void CheckCloseReturn(bool ret)
        {
            // if closing was successful, pointer is no longer valid
            if (ret)
            {
                base.Dispose(true);
            }
        }
    }
}
