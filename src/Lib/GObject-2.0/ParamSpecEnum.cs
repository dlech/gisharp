// SPDX-License-Identifier: MIT
// Copyright (c) 2016-2021 David Lechner <david@lechnology.com>

using System;
using GISharp.Runtime;

namespace GISharp.Lib.GObject
{
    unsafe partial class ParamSpecEnum
    {
        /// <summary>
        /// the <see cref="EnumClass"/> for the enum
        /// </summary>
        public EnumClass EnumClass
        {
            get
            {
                var ret = Opaque.GetInstance<EnumClass>(
                    (IntPtr)((UnmanagedStruct*)UnsafeHandle)->EnumClass,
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
                var gType = ((UnmanagedStruct*)UnsafeHandle)->EnumClass->GTypeClass.GType;
                var ret = (System.Enum)System.Enum.ToObject(gType.ToType(), ret_);
                GC.KeepAlive(this);
                return ret;
            }
        }

        static readonly GType _GType = paramSpecTypes[10];

        /// <include file="ParamSpecEnum.xmldoc" path="declaration/member[@name='ParamSpecEnum.ParamSpecEnum(string,string?,string?,GISharp.Runtime.GType,int,GISharp.Lib.GObject.ParamFlags)']/*" />
        public ParamSpecEnum(
            string name,
            string? nick,
            string? blurb,
            GType enumType,
            System.Enum defaultValue,
            ParamFlags flags
        )
            : this(
                (IntPtr)New(name, nick, blurb, enumType, Value.ToEnum(defaultValue), flags),
                Transfer.None
            ) { }
    }
}
