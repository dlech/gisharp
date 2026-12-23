// SPDX-License-Identifier: MIT

using System;
using System.Linq;
using System.Threading;
using GISharp.Lib.GLib;
using GISharp.Runtime;

namespace GISharp.Lib.Gio
{
    partial class Application
    {
        /// <summary>
        /// Runs the application with the command line arguments that
        /// <c>Main(string[] args)</c> gets, which don't include the name of
        /// the program, as g_application_run() expects it (its argv[0]).
        /// </summary>
        /// <remarks>
        /// While it runs, the <see cref="SynchronizationContext"/> is that of
        /// the default <see cref="MainContext"/>, which g_application_run()
        /// iterates, as in <see cref="MainLoop.Run"/>: code after an
        /// <c>await</c> in a handler or override continues on this thread.
        /// An exception that such code throws (out of an <c>async void</c>
        /// handler or override) is kept, as one of a handler, and the next
        /// call of the bindings on this thread that returns from C throws it
        /// as an <see cref="UnhandledException"/>. If that call is in another
        /// callback that doesn't catch it, the exception is kept again,
        /// wrapped in another <see cref="UnhandledException"/>. If no call comes, this method
        /// throws it when the application stops.
        /// </remarks>
        /// <param name="args">
        /// the command line arguments, without the name of the program
        /// </param>
        /// <returns>
        /// the exit status
        /// </returns>
        public int Run(params string[] args)
        {
            ArgumentNullException.ThrowIfNull(args);
            // (the program, without the .dll of `dotnet program.dll`, which
            // GLib makes the program name, see g_get_prgname())
            var program = Environment.GetCommandLineArgs()[0];
            if (program.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            {
                program = program[..^4];
            }
            // (.NET decoded them as UTF-8, whatever the encoding of file names
            // is, and not every one is a file name)
            using var argv = new Strv<Filename>(
                new[] { program }.Concat(args).Select(System.Text.Encoding.UTF8.GetBytes).ToArray()
            );
            var oldSyncContext = SynchronizationContext.Current;
            try
            {
                SynchronizationContext.SetSynchronizationContext(
                    MainContext.Default.SynchronizationContext
                );
                return Run((UnownedCPtrArray<Filename>)argv);
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(oldSyncContext);
            }
        }
    }
}
