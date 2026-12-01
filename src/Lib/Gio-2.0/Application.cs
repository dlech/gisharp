// SPDX-License-Identifier: MIT

using System;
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
            using var argv = new Strv<Filename>([program, .. args]);
            return Run((UnownedCPtrArray<Filename>)argv);
        }
    }
}
