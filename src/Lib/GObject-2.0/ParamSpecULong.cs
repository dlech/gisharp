// SPDX-License-Identifier: MIT
// Copyright (c) 2016-2021 David Lechner <david@lechnology.com>

using System;
using System.Runtime.InteropServices;
using GISharp.Runtime;

namespace GISharp.Lib.GObject
{
    unsafe partial class ParamSpecULong
    {
        /// <summary>
        /// minimum value for the property specified
        /// </summary>
        public CULong Minimum
        {
            get
            {
                var ret = ((UnmanagedStruct*)UnsafeHandle)->Minimum;
                GC.KeepAlive(this);
                return ret;
            }
        }

        /// <summary>
        /// maximum value for the property specified
        /// </summary>
        public CULong Maximum
        {
            get
            {
                var ret = ((UnmanagedStruct*)UnsafeHandle)->Maximum;
                GC.KeepAlive(this);
                return ret;
            }
        }

        /// <summary>
        /// maximum value for the property specified
        /// </summary>
        public new CULong DefaultValue
        {
            get
            {
                var ret = ((UnmanagedStruct*)UnsafeHandle)->DefaultValue;
                GC.KeepAlive(this);
                return ret;
            }
        }

        static readonly GType _GType = paramSpecTypes[6];
    }
}
