// SPDX-License-Identifier: MIT

using System;
using System.Linq;
using System.Threading;
using GISharp.Lib.GLib;
using GISharp.Runtime;

namespace GISharp.Lib.Gio
{
    unsafe partial class Application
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
        /// An exception that such code, or any callback, throws and nothing
        /// catches stops the application, and this method throws it, unless a
        /// handler of <see cref="MainLoop.UnhandledException"/> says to go on.
        /// After that, the application can't be run again.
        /// </remarks>
        /// <param name="args">
        /// the command line arguments, without the name of the program
        /// </param>
        /// <returns>
        /// the exit status
        /// </returns>
        /// <exception cref="UnhandledException">
        /// A callback threw an exception (the
        /// <see cref="Exception.InnerException"/>), which nothing handled.
        /// </exception>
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

        [System.Runtime.InteropServices.DllImport("gobject-2.0")]
        static extern UnmanagedStruct* g_object_ref(UnmanagedStruct* application);

        [System.Runtime.InteropServices.DllImport("gobject-2.0")]
        static extern void g_object_unref(UnmanagedStruct* application);

        /// <include file="Application.xmldoc" path="declaration/member[@name='Application.Run(GISharp.Runtime.UnownedCPtrArray&lt;GISharp.Runtime.Filename&gt;)']/*" />
        [Since("2.28")]
        public int Run(UnownedCPtrArray<Filename> argv)
        {
            fixed (IntPtr* argvData_ = argv)
            {
                var application_ = (UnmanagedStruct*)UnsafeHandle;
                // (a callback can dispose this)
                g_object_ref(application_);
                try
                {
                    using var runningLoop = new RunningLoop(
                        MainContext.Default,
                        () => g_application_quit(application_),
                        isApplication: true
                    );
                    var ret = g_application_run(application_, argv.Length, (byte**)argvData_);
                    runningLoop.ThrowUnhandled();
                    GC.KeepAlive(argv.Owner);
                    return ret;
                }
                finally
                {
                    g_object_unref(application_);
                    GC.KeepAlive(this);
                }
            }
        }
    }
}
