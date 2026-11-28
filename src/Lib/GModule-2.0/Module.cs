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
            }
            // zero the handle first so that it is not freed again (by the
            // finalizer) if this throws
            base.Dispose(disposing);
            GISharp.Runtime.GMarshal.PopUnhandledException(disposing);
        }

        partial void CheckCloseReturn(bool ret)
        {
            // g_module_close() always releases the reference, even when it
            // returns false (unloading failed), so the pointer is no longer
            // valid either way
            base.Dispose(true);
        }
    }
}
