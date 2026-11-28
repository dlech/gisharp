// SPDX-License-Identifier: MIT
// Copyright (c) 2016-2021 David Lechner <david@lechnology.com>

using System;

namespace GISharp.Lib.GLibUnix
{
    unsafe partial class UnixSignal
    {
        const int SIGHUP = 1;
        const int SIGINT = 2;
        const int SIGQUIT = 3;

        static partial void CheckAddArgs(
            int signum,
            GISharp.Lib.GLib.SourceFunc handler,
            int priority
        )
        {
            if (signum != SIGHUP && signum != SIGINT && signum != SIGQUIT)
            {
                throw new ArgumentException("Only SIGHUP, SIGINT, SIGQUIT allowed", nameof(signum));
            }
            // TODO: add check for SIGUSR1, SIGUSR2, SIGWINCH based on runtime version
        }
    }
}
