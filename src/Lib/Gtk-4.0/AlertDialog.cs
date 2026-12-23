// SPDX-License-Identifier: MIT

using System;
using GISharp.Runtime;

namespace GISharp.Lib.Gtk
{
    partial class AlertDialog
    {
        /// <summary>
        /// Creates a new alert dialog with a message.
        /// </summary>
        /// <param name="message">
        /// the message, which is shown as it is (it is not a format)
        /// </param>
        [Since("4.10")]
        public AlertDialog(string message)
            : this(
                new ConstructProperties
                {
                    Message = message ?? throw new ArgumentNullException(nameof(message)),
                }
            ) { }
    }
}
