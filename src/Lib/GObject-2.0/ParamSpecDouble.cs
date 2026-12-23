// SPDX-License-Identifier: MIT
// Copyright (c) 2016-2021 David Lechner <david@lechnology.com>

using System;
using GISharp.Runtime;

namespace GISharp.Lib.GObject
{
    unsafe partial class ParamSpecDouble
    {
        /// <summary>
        /// minimum value for the property specified
        /// </summary>
        public double Minimum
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
        public double Maximum
        {
            get
            {
                var ret = ((UnmanagedStruct*)UnsafeHandle)->Maximum;
                GC.KeepAlive(this);
                return ret;
            }
        }

        /// <summary>
        /// default value for the property specified
        /// </summary>
        public new double DefaultValue
        {
            get
            {
                var ret = ((UnmanagedStruct*)UnsafeHandle)->DefaultValue;
                GC.KeepAlive(this);
                return ret;
            }
        }

        /// <summary>
        /// values closer than epsilon will be considered identical by
        /// g_param_values_cmp(); the default value is 1e-90.
        /// </summary>
        public double Epsilon
        {
            get
            {
                var ret = ((UnmanagedStruct*)UnsafeHandle)->Epsilon;
                GC.KeepAlive(this);
                return ret;
            }
        }

        static readonly GType _GType = paramSpecTypes[13];
    }
}
