// SPDX-License-Identifier: MIT

using System.Text;

namespace GISharp.Runtime
{
    // (compiled into GISharp.Analyzers too, whose generated code registers
    // the names)
    static class GPropertyName
    {
        /// <summary>
        /// The GObject name of a property with a <c>[GProperty]</c> without a
        /// name, of its C# name: in lower case, with '-' between words, as
        /// GTK names properties ("max-value" of <c>MaxValue</c>).
        /// </summary>
        /// <remarks>
        /// The words are those of System.Text.Json's
        /// <c>JsonNamingPolicy.KebabCaseLower</c>. An upper case letter
        /// starts a word after a lower case letter or a digit
        /// ("html5-title" of <c>Html5Title</c>), and as the last one of
        /// several before a lower case letter ("html-title" of
        /// <c>HTMLTitle</c>, "url" of <c>URL</c>). A digit starts none
        /// ("level2" of <c>Level2</c>). A '_' is a '-'.
        /// </remarks>
        public static string Derive(string name)
        {
            var result = new StringBuilder(name.Length + 4);
            for (var i = 0; i < name.Length; i++)
            {
                var c = name[i];
                if (
                    i > 0
                    && char.IsUpper(c)
                    && (
                        char.IsLower(name[i - 1])
                        || char.IsDigit(name[i - 1])
                        || char.IsUpper(name[i - 1])
                            && i + 1 < name.Length
                            && char.IsLower(name[i + 1])
                    )
                )
                {
                    result.Append('-');
                }
                result.Append(c == '_' ? '-' : char.ToLowerInvariant(c));
            }
            return result.ToString();
        }

        /// <summary>
        /// The canonical name of a property, as GLib has it, by which it is
        /// registered: the one given to <c>[GProperty]</c>, with '-' for '_'
        /// ("my-prop" of "my_prop"), or else the one of its C# name.
        /// </summary>
        public static string Of(string? given, string csharpName) =>
            given?.Replace('_', '-') ?? Derive(csharpName);
    }
}
