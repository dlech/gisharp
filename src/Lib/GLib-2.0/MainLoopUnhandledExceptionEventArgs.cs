// SPDX-License-Identifier: MIT

using System;

namespace GISharp.Lib.GLib
{
    /// <summary>
    /// The arguments of <see cref="MainLoop.UnhandledException"/>.
    /// </summary>
    public sealed class MainLoopUnhandledExceptionEventArgs : EventArgs
    {
        internal MainLoopUnhandledExceptionEventArgs(Exception exception)
        {
            Exception = exception;
        }

        /// <summary>
        /// Gets the exception, as the callback threw it.
        /// </summary>
        public Exception Exception { get; }

        /// <summary>
        /// Gets or sets whether the loop goes on. If no handler sets it, the
        /// loop stops, and its <c>Run()</c> throws.
        /// </summary>
        public bool Handled { get; set; }
    }
}
