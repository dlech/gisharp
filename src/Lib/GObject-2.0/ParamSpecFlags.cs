// SPDX-License-Identifier: MIT
// Copyright (c) 2016-2021 David Lechner <david@lechnology.com>

using System;
using GISharp.Runtime;

namespace GISharp.Lib.GObject
{
    unsafe partial class ParamSpecFlags
    {
        /// <summary>
        /// the <see cref="FlagsClass"/> for the flags
        /// </summary>
        public FlagsClass FlagsClass
        {
            get
            {
                var ret = Opaque.GetInstance<FlagsClass>(
                    (IntPtr)((UnmanagedStruct*)UnsafeHandle)->FlagsClass,
                    Transfer.None
                );
                GC.KeepAlive(this);
                return ret;
            }
        }

        /// <summary>
        /// default value for the property specified
        /// </summary>
        public new System.Enum DefaultValue
        {
            get
            {
                var ret_ = ((UnmanagedStruct*)UnsafeHandle)->DefaultValue;
                var gType = ((UnmanagedStruct*)UnsafeHandle)->FlagsClass->GTypeClass.GType;
                var ret = (System.Enum)System.Enum.ToObject(gType.ToType(), ret_);
                GC.KeepAlive(this);
                return ret;
            }
        }

        static readonly GType _GType = paramSpecTypes[11];

        /// <include file="ParamSpecFlags.xmldoc" path="declaration/member[@name='ParamSpecFlags.ParamSpecFlags(string,string?,string?,GISharp.Runtime.GType,uint,GISharp.Lib.GObject.ParamFlags)']/*" />
        public ParamSpecFlags(
            string name,
            string? nick,
            string? blurb,
            GType flagsType,
            System.Enum defaultValue,
            ParamFlags flags
        )
            : this(
                (IntPtr)New(name, nick, blurb, flagsType, Value.ToFlags(defaultValue), flags),
                Transfer.None
            ) { }
    }
}
