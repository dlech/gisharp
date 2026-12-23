// SPDX-License-Identifier: MIT
// Copyright (c) 2020-2021 David Lechner <david@lechnology.com>

using System;
using System.Runtime.InteropServices;
using GISharp.Runtime;

namespace GISharp.Lib.GLib
{
    unsafe partial class Utf8Extensions
    {
        static partial void CheckSubstringArgs(this UnownedUtf8 str, CLong startPos, CLong endPos)
        {
            if (startPos.Value < 0 || startPos.Value > str.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(startPos));
            }
            if (endPos.Value < 0 || endPos.Value > str.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(endPos));
            }
            if (endPos.Value < startPos.Value)
            {
                throw new ArgumentException(
                    $"{nameof(startPos)} must be less than or equal to ${nameof(endPos)}"
                );
            }
        }

        /// <summary>
        /// Converts a string into a form that is independent of case (for
        /// comparing strings without case), not for showing it.
        /// </summary>
        /// <remarks>
        /// The result is not lowercase; e.g. "ß" is "ss". See g_utf8_casefold().
        /// </remarks>
        /// <param name="str">a UTF-8 string</param>
        /// <returns>the string converted to a case-independent form</returns>
        public static Utf8 CaseFold(this UnownedUtf8 str)
        {
            var str_ = (byte*)str.UnsafeHandle;
            var len_ = (IntPtr)str.Length;
            var ret_ = g_utf8_casefold(str_, len_);
            GMarshal.PopUnhandledException();
            var ret = Opaque.GetInstance<Utf8>((IntPtr)ret_, Transfer.Full)!;
            return ret;
        }

        /// <inheritdoc cref="CaseFold(UnownedUtf8)"/>
        public static Utf8 CaseFold(this Utf8 str)
        {
            var ret = str.AsUnownedUtf8().CaseFold();
            GC.KeepAlive(str);
            return ret;
        }

        /// <inheritdoc cref="Substring(UnownedUtf8, System.Runtime.InteropServices.CLong, System.Runtime.InteropServices.CLong)"/>
        public static Utf8 Substring(this Utf8 str, int startPos, int endPos)
        {
            var ret = str.AsUnownedUtf8().Substring(new(startPos), new(endPos));
            GC.KeepAlive(str);
            return ret;
        }
    }
}
