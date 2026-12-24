// SPDX-License-Identifier: MIT

using System;
using System.Collections.Concurrent;
using GISharp.Runtime;

namespace GISharp.Lib.GLib
{
    /// <summary>
    /// Wraps translation functions of managed strings in a <see cref="TranslateFunc"/>.
    /// </summary>
    static class TranslateFuncWrapper
    {
        /// <summary>
        /// Wraps a translation function in a <see cref="TranslateFunc"/>,
        /// which keeps its translations (native strings, which GLib does not
        /// copy) for as long as it is kept itself.
        /// </summary>
        /// <remarks>
        /// GLib never gets <c>null</c> for a string (it would not show it): if
        /// the function returns <c>null</c> or throws, the string is not
        /// translated this time (and the exception is thrown when GLib
        /// returns), and it is called again the next time.
        /// </remarks>
        public static TranslateFunc Wrap(Func<string, string> translate)
        {
            ArgumentNullException.ThrowIfNull(translate);
            var translations = new ConcurrentDictionary<string, Utf8>(StringComparer.Ordinal);
            // (the strings as they are, for when they are not translated)
            var untranslated = new ConcurrentDictionary<string, Utf8>(StringComparer.Ordinal);
            return str =>
            {
                // (GLib translates NULL too, e.g. for the arg_description of
                // a G_OPTION_REMAINING entry without one)
                if (str is null)
                {
                    return default;
                }
                if (translations.TryGetValue(str, out var translation))
                {
                    return translation;
                }
                var pending = GMarshal.BeginCallback();
                try
                {
                    // (in the try too: e.g. a lone surrogate can't be converted)
                    if (translate(str) is string translated)
                    {
                        return translations.GetOrAdd(str, new Utf8(translated));
                    }
                }
#pragma warning disable CA1031 // Do not catch general exception types
                catch (Exception ex)
#pragma warning restore CA1031
                {
                    GMarshal.PushUnhandledException(ex);
                }
                finally
                {
                    GMarshal.EndCallback(pending);
                }
                return untranslated.GetOrAdd(str, x => new Utf8(x));
            };
        }
    }
}
