// SPDX-License-Identifier: MIT
// Copyright (c) 2021 David Lechner <david@lechnology.com>

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using GISharp.CodeGen.Gir;
using GISharp.CodeGen.Syntax;

namespace GISharp.CodeGen
{
    public static class TypeResolver
    {
        private static readonly Dictionary<string, Repository> repositoryMap = new();

        public static void AddRepository(Repository repository)
        {
            repositoryMap.TryAdd(repository.Namespace.Name, repository);
        }

        /// <summary>
        /// Gets the namespace of a loaded repository by name, if any.
        /// </summary>
        public static Namespace GetNamespace(string name) =>
            repositoryMap.TryGetValue(name, out var repository) ? repository.Namespace : null;

        public static T ResolveType<T>(Namespace defaultNamespace, string typeName)
            where T : GIBase
        {
            var @namespace = defaultNamespace.Name;

            if (typeName.Contains('.'))
            {
                var split = typeName.Split('.');
                @namespace = split[0];
                typeName = split[1];
            }

            var repository = repositoryMap[@namespace];
            return (T)repository.Namespace.AllTypes.SingleOrDefault(x => x.GirName == typeName)
                ?? throw new KeyNotFoundException($"could not resolve {typeName}");
        }

        private record UnmanagedType(string Value);

        public static string GetUnmanagedType(this Callback callback)
        {
            var typeParameters = callback
                .Parameters.Append(callback.ReturnValue)
                // (a buffer that the caller allocates is passed as itself,
                // as for the parameters of the marshaller)
                .Select(x =>
                    $"{x.Type.GetUnmanagedType()}{(x.Direction != "in" && !x.IsCallerAllocatesBuffer() ? "*" : "")}"
                );
            return $"delegate* unmanaged[Cdecl]<{string.Join(", ", typeParameters)}>";
        }

        public static string GetUnmanagedType(this GIType type)
        {
            // return cached type if present
            if (type.Element.Annotation<UnmanagedType>() is UnmanagedType unmanaged)
            {
                return unmanaged.Value;
            }

            var pointer = type.IsPointer ? "*" : "";

            var name = type.GirName switch
            {
                // basic/fundamental types
                "none" => $"void{pointer}",
                "gboolean" => $"{typeof(Runtime.Boolean)}{pointer}",
                "gchar" or "gint8" => $"sbyte{pointer}",
                "guchar" or "guint8" => $"byte{pointer}",
                "gshort" or "gint16" => $"short{pointer}",
                "gushort" or "guint16" => $"ushort{pointer}",
                "gint" or "gint32" => $"int{pointer}",
                "guint" or "guint32" => $"uint{pointer}",
                "gint64" => $"long{pointer}",
                "guint64" => $"ulong{pointer}",
                "glong" => $"{typeof(CLong)}{pointer}",
                "gulong" => $"{typeof(CULong)}{pointer}",
                "gfloat" => $"float{pointer}",
                "gdouble" => $"double{pointer}",
                "gpointer" or "gconstpointer" => "System.IntPtr",
                "gssize" or "gintptr" => $"nint{pointer}",
                "gsize" or "guintptr" => $"nuint{pointer}",
                "gunichar" => $"uint{pointer}",
                "gunichar2" => $"char{pointer}",
                "GType" => $"GISharp.Runtime.GType{pointer}",
                "filename" or "utf8" or "bytestring" => "byte*",
                "GLib.DestroyNotify" => "delegate* unmanaged[Cdecl]<System.IntPtr, void>",
                "va_list" =>
                // va_list should be filtered out, but just in case...
                throw new NotSupportedException("va_list is not supported"),
                var n when n is not null && n.EndsWith("Private") => "System.IntPtr",
                var n when n is not null && n.Contains('.') => type switch
                {
                    var t
                        when t.Interface is Alias alias
                            && alias.Type.Interface is Callback callback =>
                        callback.GetUnmanagedType(),
                    var t when t.Interface is Callback callback => callback.GetUnmanagedType(),
                    var t when t.IsValueType() => $"{t.GetLibTypeName()}{pointer}",
                    var t => $"{t.GetLibTypeName(unmanagedStruct: true)}.UnmanagedStruct{pointer}",
                },
                var n when n is null && type is Gir.Array array =>
                    $"{array.TypeParameters.Single().GetUnmanagedType()}*",
                _ => type switch
                {
                    var t
                        when t.Interface is Alias alias
                            && alias.Type.Interface is Callback callback =>
                        callback.GetUnmanagedType(),
                    var t when t.Interface is Alias alias && alias.Type.GirName == "utf8" =>
                        "byte*",
                    var t when t.Interface is Callback callback => callback.GetUnmanagedType(),
                    var t when t.IsValueType() => $"{t.GetLibTypeName()}{pointer}",
                    var t => $"{t.GetLibTypeName(unmanagedStruct: true)}.UnmanagedStruct{pointer}",
                },
            };

            type.Element.AddAnnotation(new UnmanagedType(name));
            return name;
        }

        private record ManagedType(string Value);

        public static string GetManagedType(this GIType type)
        {
            // return cached type if present
            if (type.Element.Annotation<ManagedType>() is ManagedType managed)
            {
                return managed.Value;
            }

            var name = type.GirName switch
            {
                // basic/fundamental types
                "none" => "void",
                "gboolean" => "bool",
                "gchar" or "gint8" => "sbyte",
                "guchar" or "guint8" => "byte",
                "gshort" or "gint16" => "short",
                "gushort" or "guint16" => "ushort",
                "gint" or "gint32" => "int",
                "guint" or "guint32" => "uint",
                "gint64" => "long",
                "guint64" => "ulong",
                "glong" => typeof(CLong).ToString(),
                "gulong" => typeof(CULong).ToString(),
                "gfloat" => "float",
                "gdouble" => "double",
                "gpointer" or "gconstpointer" => "System.IntPtr",
                "gintptr" => "nint",
                "guintptr" => "nuint",
                // size/offset are cast to int to match .NET convention
                "gsize" or "gssize" => "int",
                "gunichar" => "System.Text.Rune",
                "gunichar2" => "char",
                "GType" => "GISharp.Runtime.GType",
                "utf8" => "GISharp.Runtime.Utf8",
                "filename" => "GISharp.Runtime.Filename",
                "bytestring" => "GISharp.Runtime.ByteString",
                "va_list" =>
                // va_list should be filtered out, but just in case...
                throw new NotSupportedException("va_list is not supported"),
                var n when n is null && type is Gir.Array => type.TypeParameters.Single() switch
                {
                    var t when t.IsValueType() => "GISharp.Runtime.CArray",
                    // the elements are structs, not pointers (e.g. the GdkRGBA
                    // array of gtk_color_chooser_add_palette()), which a
                    // CPtrArray of the managed objects is not
                    { CType: { } cType, Interface: Gir.Boxed or Gir.Record }
                        when !cType.EndsWith('*') => throw new NotSupportedException(
                        "array of structs of an opaque type"
                    ),
                    _ => "GISharp.Runtime.CPtrArray",
                },
                var n when n is not null && n.EndsWith("Private") => "System.IntPtr",
                _ => type.GetLibTypeName(),
            };

            type.Element.AddAnnotation(new ManagedType(name));
            return name;
        }

        public static string GetManagedType(this GIRegisteredType type) =>
            $"{type.Namespace.ManagedNamespace}.{type.ManagedName}";

        /// <summary>
        /// Gets the fully qualified name of the declaration of a type of a
        /// GIR namespace.
        /// </summary>
        /// <param name="type">The type.</param>
        /// <param name="unmanagedStruct">
        /// For an interface, the static class that has its unmanaged struct
        /// instead of the interface.
        /// </param>
        /// <remarks>
        /// This is the name that the declaration has, which is not always the
        /// GIR name, e.g. <c>Rgba</c> for the boxed type <c>RGBA</c>.
        /// </remarks>
        private static string GetLibTypeName(this GIType type, bool unmanagedStruct = false)
        {
            var dot = type.GirName.IndexOf('.');
            var @namespace = dot < 0 ? type.Namespace.Name : type.GirName[..dot];
            var name = type.Interface?.GetDeclarationName(staticClass: unmanagedStruct)
                ?? type.GirName[(dot + 1)..];
            return $"{Namespace.GetManagedNamespace(@namespace)}.{name}";
        }

        /// <summary>
        /// Gets the name of the C# declaration of a type, which is not always
        /// its managed name.
        /// </summary>
        /// <param name="type">The type.</param>
        /// <param name="staticClass">
        /// For an interface, the static class (that has its methods and its
        /// unmanaged struct) instead of the interface.
        /// </param>
        public static string GetDeclarationName(this GIBase type, bool staticClass = false) =>
            type switch
            {
                // (declared with the GIR name)
                Record or Union => type.GirName,
                // (the interface has an "I" prefix, the static class has not)
                Interface when staticClass => type.ManagedName[1..],
                _ => type.ManagedName,
            };

        /// <summary>
        /// Tests if the managed type is a value type.
        /// </summary>
        public static bool IsValueType(this GIType type)
        {
            if (type is Gir.Array)
            {
                return false;
            }

            if (
                type.GirName == "utf8"
                || type.GirName == "filename"
                || type.GirName == "bytestring"
            )
            {
                return false;
            }

            if (type.GirName == "GLib.List" || type.GirName == "GLib.SList")
            {
                return false;
            }

            if (type.GirName == "GLib.HashTable")
            {
                return false;
            }

            if (type.Interface is null)
            {
                return true;
            }

            if (type.Interface is Bitfield || type.Interface is Enumeration)
            {
                return true;
            }

            if (type.Interface is Record record)
            {
                return !record.IsDisguised && record.IsGTypeStructFor is null;
            }

            if (type.Interface is Alias alias)
            {
                return alias.Type.IsValueType();
            }

            if (type.Interface is Union)
            {
                return true;
            }

            return false;
        }

        /// <summary>
        /// Tests if the managed type is an opaque type.
        /// </summary>
        public static bool IsOpaque(this GIType type)
        {
            if (type.IsValueType())
            {
                return false;
            }

            if (type.Interface is Callback)
            {
                return false;
            }

            return true;
        }
    }
}
