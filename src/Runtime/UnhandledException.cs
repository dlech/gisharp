// SPDX-License-Identifier: MIT
// Copyright (c) 2021 David Lechner <david@lechnology.com>

using System;
using System.Collections.Generic;

namespace GISharp.Runtime
{
    /// <summary>
    /// Encapsulates an unhandled exception thrown in a callback to unmanaged code.
    /// </summary>
    public sealed class UnhandledException : Exception
    {
        /// <summary>
        /// Creates a new instance.
        /// </summary>
        /// <param name="ex">
        /// The unhandled exception. This will be set to the inner exception.
        /// </param>
        public UnhandledException(Exception ex)
            : base("Unhandled exception", ex) { }

        /// <summary>
        /// Combines the exceptions of several callbacks into an
        /// <see cref="AggregateException"/> of the original ones, also of
        /// those that a call in a callback threw.
        /// </summary>
        /// <returns>
        /// it, or the exception itself if there is only one
        /// </returns>
        internal static Exception Combine(List<Exception> exceptions) =>
            exceptions.Count == 1
                ? exceptions[0]
                : new AggregateException(
                    exceptions.ConvertAll(x =>
                        x is UnhandledException { InnerException: { } inner } ? inner : x
                    )
                );

        /// <summary>
        /// Whether the application was asked (by
        /// <c>MainLoop.UnhandledException</c>) and didn't handle it.
        /// </summary>
        internal bool WasReported { get; set; }
    }
}
