// SPDX-License-Identifier: MIT

using System;
using System.Runtime.InteropServices;

namespace GISharp.Test
{
    /// <summary>
    /// Minimal POSIX helpers for tests (replaces Mono.Posix).
    /// </summary>
    public static partial class Posix
    {
        public const int SIGINT = 2;

        [LibraryImport("libc", SetLastError = true)]
        private static partial int kill(int pid, int sig);

        /// <summary>
        /// Sends SIGINT to the current process.
        /// </summary>
        public static void RaiseSigInt()
        {
            if (kill(Environment.ProcessId, SIGINT) != 0)
            {
                throw new InvalidOperationException(
                    $"kill() failed: {Marshal.GetLastPInvokeError()}"
                );
            }
        }
    }
}
