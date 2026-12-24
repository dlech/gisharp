// SPDX-License-Identifier: MIT

using System;

namespace GISharp.Lib.Gio
{
    unsafe partial class FileEnumerator
    {
#pragma warning disable CA1822 // the generated declaration is an instance method
        // (GIO would only log a critical, and the task would never complete)
        partial void CheckNextFilesAsyncArgs(
            int numFiles,
            int ioPriority,
            Cancellable? cancellable
        ) => ArgumentOutOfRangeException.ThrowIfNegative(numFiles);
#pragma warning restore CA1822
    }
}
