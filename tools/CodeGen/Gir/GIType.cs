// SPDX-License-Identifier: MIT
// Copyright (c) 2018-2021 David Lechner <david@lechnology.com>

using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;

namespace GISharp.CodeGen.Gir
{
    public abstract class GIType : GIBase
    {
        /// <summary>
        /// Gets the C type for this type
        /// </summary>
        public string CType { get; }

        /// <summary>
        /// Indicates if this type is a pointer type
        /// </summary>
        public bool IsPointer => _IsPointer.Value;
        readonly Lazy<bool> _IsPointer;

        public IEnumerable<GIType> TypeParameters => _TypeParameters.Value;
        readonly Lazy<List<GIType>> _TypeParameters;

        /// <summary>
        /// If this is a GObject, GBoxed, GCallback, get the type, otherwise <c>null</c>.
        /// </summary>
        /// <remarks>
        /// This is not necessarily an interface in the .NET sense.
        /// </remarks>
        public GIBase Interface => _Interface.Value;
        readonly Lazy<GIBase> _Interface;

        private protected GIType(XElement element, GirNode parent)
            : base(element, parent ?? throw new ArgumentNullException(nameof(parent)))
        {
            CType = element.Attribute(c + "type").AsString();
            _IsPointer = new(LazyGetIsPointer);
            _TypeParameters = new(() => LazyGetTypeParameters().ToList());
            _Interface = new(() => LazyGetInterface());
        }

        bool LazyGetIsPointer()
        {
            var isPointer = Element.Attribute(gs + "is-pointer").AsBool();
            // Types of signals have no c:type unless they are basic types, so
            // Fixup takes them for pointers, but enums and flags are passed
            // by value (e.g. the return value of GtkDropTarget::enter), and
            // so are basic types that have no c:type (e.g. none, which would
            // be a reference to void), and aliases of them (e.g. GQuark). (The
            // pointer of an out parameter is not in the type, like the one of
            // an out int.)
            if (
                CType is null
                && this is not Array
                && Element.Ancestors(glib + "signal").Any()
                && IsValue(this)
            )
            {
                return false;
            }
            return isPointer;

            static bool IsValue(GIType type) =>
                type.Interface switch
                {
                    GIEnum => true,
                    Alias alias => IsValue(alias.Type),
                    _ => IsBasicValueType(type.GirName),
                };
        }

        static bool IsBasicValueType(string girName) =>
            girName
                is "none"
                    or "gboolean"
                    or "gchar"
                    or "guchar"
                    or "gshort"
                    or "gushort"
                    or "gint"
                    or "guint"
                    or "glong"
                    or "gulong"
                    or "gint8"
                    or "guint8"
                    or "gint16"
                    or "guint16"
                    or "gint32"
                    or "guint32"
                    or "gint64"
                    or "guint64"
                    or "gfloat"
                    or "gdouble"
                    or "gtype"
                    or "GType"
                    or "gintptr"
                    or "guintptr"
                    or "gsize"
                    or "gssize"
                    or "gunichar"
                    or "gunichar2";

        IEnumerable<GIType> LazyGetTypeParameters() =>
            Element
                .Elements()
                .Where(x => x.Name == gi + "type" || x.Name == gi + "array")
                .Select(x => (GIType)GetNode(x));

        GIBase LazyGetInterface()
        {
            if (this is Array)
            {
                return null;
            }

            switch (GirName)
            {
                case "none":
                case "gboolean":
                case "gchar":
                case "guchar":
                case "gshort":
                case "gushort":
                case "gint":
                case "guint":
                case "glong":
                case "gulong":
                case "gint8":
                case "guint8":
                case "gint16":
                case "guint16":
                case "gint32":
                case "guint32":
                case "gint64":
                case "guint64":
                case "gfloat":
                case "gdouble":
                case "gtype":
                case "utf8":
                case "filename":
                case "bytestring":
                case "gpointer":
                case "gconstpointer":
                case "gintptr":
                case "guintptr":
                case "gsize":
                case "gssize":
                case "gunichar":
                case "gunichar2":
                case "GType":
                case "GError":
                case "GLib.List":
                case "GLib.SList":
                case "GLib.HashTable":
                    return null;
                default:
                    break;
            }

            if (GirName.Contains("Private", StringComparison.Ordinal))
            {
                return null;
            }

            if (ParentNode is Field field && field.Callback is Callback callback)
            {
                return callback;
            }

            return TypeResolver.ResolveType<GIBase>(Namespace, GirName);
        }
    }
}
