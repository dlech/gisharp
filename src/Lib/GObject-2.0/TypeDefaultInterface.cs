// SPDX-License-Identifier: MIT
// Copyright (c) 2021 David Lechner <david@lechnology.com>

using System;
using System.ComponentModel;
using GISharp.Runtime;

namespace GISharp.Lib.GObject
{
    unsafe partial class TypeDefaultInterface
    {
        /// <summary>
        /// For internal runtime use only.
        /// </summary>
        [EditorBrowsable(EditorBrowsableState.Never)]
        public TypeDefaultInterface(IntPtr handle, Transfer ownership)
            : base(handle, ownership)
        {
            if (ownership != Transfer.Full)
            {
                // we don't own a reference, so the finalizer must not unref it
                this.handle = IntPtr.Zero;
                GC.SuppressFinalize(this);
                throw new NotSupportedException();
            }
        }

        /// <inheritdoc/>
        protected override void Dispose(bool disposing)
        {
            if (handle != IntPtr.Zero)
            {
                g_type_default_interface_unref((TypeInterface.UnmanagedStruct*)handle);
            }

            // zero the handle first so that it is not freed again (by the
            // finalizer) if this throws
            base.Dispose(disposing);
            GMarshal.PopUnhandledException(disposing);
        }
    }
}
