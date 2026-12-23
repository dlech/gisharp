// SPDX-License-Identifier: MIT
// Copyright (c) 2026 David Lechner <david@lechnology.com>

using System;
using GISharp.Lib.GObject;
using GISharp.Runtime;

namespace GISharp.Lib.Gtk
{
    partial class Builder
    {
        /// <summary>
        /// Converts a string (as in a UI definition) to a value of the type of
        /// <paramref name="pspec"/>, converted to a managed value (see
        /// <see cref="Value.Get()"/>).
        /// </summary>
        /// <exception cref="GLib.Error.Exception">
        /// The string can't be converted.
        /// </exception>
        public object? ValueFromString(ParamSpec pspec, string @string)
        {
            ValueFromString(pspec, @string, out var value);
            try
            {
                return value.Get();
            }
            finally
            {
                value.Unset();
            }
        }

        /// <summary>
        /// Converts a string (as in a UI definition) to a value of type
        /// <paramref name="type"/>, converted to a managed value (see
        /// <see cref="Value.Get()"/>).
        /// </summary>
        /// <exception cref="GLib.Error.Exception">
        /// The string can't be converted.
        /// </exception>
        public object? ValueFromStringType(GType type, string @string)
        {
            ValueFromStringType(type, @string, out var value);
            try
            {
                return value.Get();
            }
            finally
            {
                value.Unset();
            }
        }

#pragma warning disable CA1822 // the generated declaration is an instance method
        partial void CheckExtendWithTemplateArgs(
            GISharp.Lib.GObject.Object @object,
            GType templateType,
            ReadOnlySpan<byte> buffer
        )
        {
            ObjectClass.RegisterManagedClasses();
            // (GTK returns FALSE without an error for an empty one, which is
            // one whose first byte is NUL, too)
            if (buffer.IsEmpty || buffer[0] == 0)
            {
                throw new ArgumentException(
                    "The template must not be empty (or start with a NUL byte).",
                    nameof(buffer)
                );
            }
        }

        // (GtkBuilder finds a class defined in C# by its GType name once
        // GLib knows it: before it parses a UI definition, of the classes
        // of the assemblies in use)
        static partial void CheckNewFromFileArgs(Filename filename) =>
            ObjectClass.RegisterManagedClasses();

        static partial void CheckNewFromResourceArgs(string resourcePath) =>
            ObjectClass.RegisterManagedClasses();

        static partial void CheckNewFromStringArgs(ReadOnlySpan<byte> @string) =>
            ObjectClass.RegisterManagedClasses();

        partial void CheckAddFromFileArgs(Filename filename) =>
            ObjectClass.RegisterManagedClasses();

        partial void CheckAddFromResourceArgs(string resourcePath) =>
            ObjectClass.RegisterManagedClasses();

        partial void CheckAddFromStringArgs(ReadOnlySpan<byte> buffer) =>
            ObjectClass.RegisterManagedClasses();

        partial void CheckAddObjectsFromFileArgs(
            Filename filename,
            UnownedZeroTerminatedCPtrArray<Utf8> objectIds
        ) => ObjectClass.RegisterManagedClasses();

        partial void CheckAddObjectsFromResourceArgs(
            string resourcePath,
            UnownedZeroTerminatedCPtrArray<Utf8> objectIds
        ) => ObjectClass.RegisterManagedClasses();

        partial void CheckAddObjectsFromStringArgs(
            ReadOnlySpan<byte> buffer,
            UnownedZeroTerminatedCPtrArray<Utf8> objectIds
        ) => ObjectClass.RegisterManagedClasses();

        partial void CheckGetTypeFromNameArgs(string typeName) =>
            ObjectClass.RegisterManagedClasses();
#pragma warning restore CA1822

        // more of the message of GtkBuilder's "Invalid object type 'X'" or
        // "Invalid type 'X'" (of
        // a builder that C# calls): of a class defined in C# that failed to
        // register, its error; else where a class's GType name comes from
        internal static string? InvalidObjectTypeHint(GISharp.Lib.GLib.Error error)
        {
            if (!error.Matches(BuilderError.InvalidValue))
            {
                return null;
            }
            var match = System.Text.RegularExpressions.Regex.Match(
                error.Message,
                // (of <object class>, and of the type of a <lookup>,
                // <constant> or <closure> of an expression)
                "Invalid (?:object )?type '([^']*)'"
            );
            if (!match.Success)
            {
                return null;
            }
            var name = match.Groups[1].Value;
            if (GTypeRegistry.TryGet(name, out var entry))
            {
                try
                {
                    entry.GetGType?.Invoke();
                }
#pragma warning disable CA1031 // (its message)
                catch (Exception ex)
#pragma warning restore CA1031
                {
                    return $": '{name}' is the GType name of '{entry.Type}', which failed to register: {ex.Message}";
                }
                return null;
            }
            return $": no class defined in C# (of an assembly in use) has the GType name '{name}'. A library's classes are known once it is in use: if the class is in one that nothing has used yet, use one of its types first, as typeof(MyClass).ToGType(). A class's GType name is the name that its [GType] gives, or else its full name with '.' as '-', as 'MyApp-MainWindow'";
        }
    }
}
