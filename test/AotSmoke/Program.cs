// SPDX-License-Identifier: MIT

using System;
using System.Linq;
using GISharp.Lib.Gio;

namespace AotSmoke;

// (no option): run the checks, print each, exit 0 if all ran and passed
// --startup: start up and quit at once (to time the start), exit 0 if
// DoActivate ran
static class Program
{
    static int Main(string[] args)
    {
        using var app = new SmokeApp
        {
            ApplicationId = "org.gisharp.AotSmoke",
            Flags = ApplicationFlags.NonUnique,
            StartupOnly = args.Contains("--startup"),
        };
        var status = app.Run();
        return status != 0 ? status
            : app.StartupOnly ? (app.Activated ? 0 : 1)
            : app.Completed && app.Failures == 0 ? 0
            : 1;
    }
}
