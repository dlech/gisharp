// SPDX-License-Identifier: MIT
// Copyright (c) 2026 David Lechner <david@lechnology.com>

namespace GISharp.Lib.GObject
{
    // The generated constructors of the parameter specs take managed strings,
    // which are only copied for the duration of the call.
    partial class ParamSpecBoolean
    {
        static partial void CheckNewArgs(
            string name,
            string? nick,
            string? blurb,
            bool defaultValue,
            GISharp.Lib.GObject.ParamFlags flags
        ) => ThrowIfStaticStrings(flags);
    }

    partial class ParamSpecBoxed
    {
        static partial void CheckNewArgs(
            string name,
            string? nick,
            string? blurb,
            GISharp.Runtime.GType boxedType,
            GISharp.Lib.GObject.ParamFlags flags
        ) => ThrowIfStaticStrings(flags);
    }

    partial class ParamSpecChar
    {
        static partial void CheckNewArgs(
            string name,
            string? nick,
            string? blurb,
            sbyte minimum,
            sbyte maximum,
            sbyte defaultValue,
            GISharp.Lib.GObject.ParamFlags flags
        ) => ThrowIfStaticStrings(flags);
    }

    partial class ParamSpecDouble
    {
        static partial void CheckNewArgs(
            string name,
            string? nick,
            string? blurb,
            double minimum,
            double maximum,
            double defaultValue,
            GISharp.Lib.GObject.ParamFlags flags
        ) => ThrowIfStaticStrings(flags);
    }

    partial class ParamSpecEnum
    {
        static partial void CheckNewArgs(
            string name,
            string? nick,
            string? blurb,
            GISharp.Runtime.GType enumType,
            int defaultValue,
            GISharp.Lib.GObject.ParamFlags flags
        ) => ThrowIfStaticStrings(flags);
    }

    partial class ParamSpecFlags
    {
        static partial void CheckNewArgs(
            string name,
            string? nick,
            string? blurb,
            GISharp.Runtime.GType flagsType,
            uint defaultValue,
            GISharp.Lib.GObject.ParamFlags flags
        ) => ThrowIfStaticStrings(flags);
    }

    partial class ParamSpecFloat
    {
        static partial void CheckNewArgs(
            string name,
            string? nick,
            string? blurb,
            float minimum,
            float maximum,
            float defaultValue,
            GISharp.Lib.GObject.ParamFlags flags
        ) => ThrowIfStaticStrings(flags);
    }

    partial class ParamSpecGType
    {
        static partial void CheckNewArgs(
            string name,
            string? nick,
            string? blurb,
            GISharp.Runtime.GType isAType,
            GISharp.Lib.GObject.ParamFlags flags
        ) => ThrowIfStaticStrings(flags);
    }

    partial class ParamSpecInt
    {
        static partial void CheckNewArgs(
            string name,
            string? nick,
            string? blurb,
            int minimum,
            int maximum,
            int defaultValue,
            GISharp.Lib.GObject.ParamFlags flags
        ) => ThrowIfStaticStrings(flags);
    }

    partial class ParamSpecInt64
    {
        static partial void CheckNewArgs(
            string name,
            string? nick,
            string? blurb,
            long minimum,
            long maximum,
            long defaultValue,
            GISharp.Lib.GObject.ParamFlags flags
        ) => ThrowIfStaticStrings(flags);
    }

    partial class ParamSpecLong
    {
        static partial void CheckNewArgs(
            string name,
            string? nick,
            string? blurb,
            System.Runtime.InteropServices.CLong minimum,
            System.Runtime.InteropServices.CLong maximum,
            System.Runtime.InteropServices.CLong defaultValue,
            GISharp.Lib.GObject.ParamFlags flags
        ) => ThrowIfStaticStrings(flags);
    }

    partial class ParamSpecObject
    {
        static partial void CheckNewArgs(
            string name,
            string? nick,
            string? blurb,
            GISharp.Runtime.GType objectType,
            GISharp.Lib.GObject.ParamFlags flags
        ) => ThrowIfStaticStrings(flags);
    }

    partial class ParamSpecParam
    {
        static partial void CheckNewArgs(
            string name,
            string? nick,
            string? blurb,
            GISharp.Runtime.GType paramType,
            GISharp.Lib.GObject.ParamFlags flags
        ) => ThrowIfStaticStrings(flags);
    }

    partial class ParamSpecPointer
    {
        static partial void CheckNewArgs(
            string name,
            string? nick,
            string? blurb,
            GISharp.Lib.GObject.ParamFlags flags
        ) => ThrowIfStaticStrings(flags);
    }

    partial class ParamSpecString
    {
        static partial void CheckNewArgs(
            string name,
            string? nick,
            string? blurb,
            string? defaultValue,
            GISharp.Lib.GObject.ParamFlags flags
        ) => ThrowIfStaticStrings(flags);
    }

    partial class ParamSpecUChar
    {
        static partial void CheckNewArgs(
            string name,
            string? nick,
            string? blurb,
            byte minimum,
            byte maximum,
            byte defaultValue,
            GISharp.Lib.GObject.ParamFlags flags
        ) => ThrowIfStaticStrings(flags);
    }

    partial class ParamSpecUInt
    {
        static partial void CheckNewArgs(
            string name,
            string? nick,
            string? blurb,
            uint minimum,
            uint maximum,
            uint defaultValue,
            GISharp.Lib.GObject.ParamFlags flags
        ) => ThrowIfStaticStrings(flags);
    }

    partial class ParamSpecUInt64
    {
        static partial void CheckNewArgs(
            string name,
            string? nick,
            string? blurb,
            ulong minimum,
            ulong maximum,
            ulong defaultValue,
            GISharp.Lib.GObject.ParamFlags flags
        ) => ThrowIfStaticStrings(flags);
    }

    partial class ParamSpecULong
    {
        static partial void CheckNewArgs(
            string name,
            string? nick,
            string? blurb,
            System.Runtime.InteropServices.CULong minimum,
            System.Runtime.InteropServices.CULong maximum,
            System.Runtime.InteropServices.CULong defaultValue,
            GISharp.Lib.GObject.ParamFlags flags
        ) => ThrowIfStaticStrings(flags);
    }

    partial class ParamSpecUnichar
    {
        static partial void CheckNewArgs(
            string name,
            string? nick,
            string? blurb,
            System.Text.Rune defaultValue,
            GISharp.Lib.GObject.ParamFlags flags
        ) => ThrowIfStaticStrings(flags);
    }

    partial class ParamSpecVariant
    {
        static partial void CheckNewArgs(
            string name,
            string? nick,
            string? blurb,
            GISharp.Lib.GLib.VariantType type,
            GISharp.Lib.GLib.Variant? defaultValue,
            GISharp.Lib.GObject.ParamFlags flags
        ) => ThrowIfStaticStrings(flags);
    }
}
