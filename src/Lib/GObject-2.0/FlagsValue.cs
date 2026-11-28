// SPDX-License-Identifier: MIT
// Copyright (c) 2015-2021 David Lechner <david@lechnology.com>

using System;
using GISharp.Runtime;

namespace GISharp.Lib.GObject
{
    unsafe partial struct FlagsValue
    {
        /// <summary>
        /// the flags value
        /// </summary>
        public uint Value => value;

        /// <summary>
        /// the name of the value
        /// </summary>
        public string Name =>
            System.Runtime.InteropServices.Marshal.PtrToStringUTF8((IntPtr)valueName)!;

        /// <summary>
        /// the nickname of the value
        /// </summary>
        public string Nick =>
            System.Runtime.InteropServices.Marshal.PtrToStringUTF8((IntPtr)valueNick)!;

        /// <summary>
        /// Creates a new instance.
        /// </summary>
        public FlagsValue(uint value, string name, string nick)
        {
            this.value = value;
            // never freed, since registered types are never unregistered
            valueName = (byte*)GMarshal.StringToUtf8Ptr(name);
            valueNick = (byte*)GMarshal.StringToUtf8Ptr(nick);
        }
    }
}
