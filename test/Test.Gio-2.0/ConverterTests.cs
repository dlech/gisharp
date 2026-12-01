// SPDX-License-Identifier: MIT

using System;
using System.Text;
using GISharp.Lib.Gio;
using GISharp.Lib.GLib;
using GISharp.Runtime;
using NUnit.Framework;
using Object = GISharp.Lib.GObject.Object;

namespace GISharp.Test.Gio
{
    public class ConverterTests
    {
        [Test]
        public void TestConvert()
        {
            // (a managed implementation, through g_converter_convert())
            using var converter = UpperConverter.New();
            var output = new byte[8];
            var result = converter.Convert(
                "abc"u8,
                output,
                ConverterFlags.InputAtEnd,
                out var bytesRead,
                out var bytesWritten
            );
            Assert.That(result, Is.EqualTo(ConverterResult.Finished));
            Assert.That(bytesRead, Is.EqualTo(3));
            Assert.That(Encoding.ASCII.GetString(output, 0, bytesWritten), Is.EqualTo("ABC"));

            // (the output is limited to the length of the buffer)
            var small = new byte[2];
            result = converter.Convert(
                "abc"u8,
                small,
                ConverterFlags.InputAtEnd,
                out bytesRead,
                out bytesWritten
            );
            Assert.That(result, Is.EqualTo(ConverterResult.Converted));
            Assert.That(bytesRead, Is.EqualTo(2));
            Assert.That(Encoding.ASCII.GetString(small, 0, bytesWritten), Is.EqualTo("AB"));
        }

        [Test]
        public void TestConvertBytes()
        {
            // (g_converter_convert_bytes() calls the convert vfunc until it
            // is finished)
            using var converter = UpperConverter.New();
            using var input = new Bytes(Encoding.ASCII.GetBytes("hello"));
            using var output = converter.ConvertBytes(input);
            Assert.That(Encoding.ASCII.GetString(output.Data), Is.EqualTo("HELLO"));
        }

        [Test]
        public void TestReset()
        {
            using var converter = UpperConverter.New();
            converter.Reset();
            Assert.That(converter.ResetCount, Is.EqualTo(1));
        }

        [Test]
        public void TestConvertError()
        {
            // (an exception of the implementation is the GError of the
            // caller)
            using var converter = UpperConverter.New();
            var output = new byte[8];
            var ex = Assert.Throws<Error.Exception>(() =>
                converter.Convert(
                    "!"u8,
                    output,
                    ConverterFlags.None,
                    out var bytesRead,
                    out var bytesWritten
                )
            );
            Assert.That(ex!.Error.Matches(IOErrorEnum.InvalidData), Is.True);
        }

        [GType]
        sealed class UpperConverter : Object, IConverterImplementation
        {
            public static UpperConverter New() => CreateInstance<UpperConverter>();

            public UpperConverter(IntPtr handle, Transfer ownership)
                : base(handle, ownership) { }

            ConverterResult IConverterImplementation.DoConvert(
                ReadOnlySpan<byte> inbuf,
                Span<byte> outbuf,
                ConverterFlags flags,
                out int bytesRead,
                out int bytesWritten
            )
            {
                if (inbuf.IndexOf((byte)'!') >= 0)
                {
                    throw new Error.Exception(new Error(IOErrorEnum.InvalidData, "!"));
                }
                var length = Math.Min(inbuf.Length, outbuf.Length);
                for (var i = 0; i < length; i++)
                {
                    outbuf[i] = (byte)char.ToUpperInvariant((char)inbuf[i]);
                }
                bytesRead = bytesWritten = length;
                return flags.HasFlag(ConverterFlags.InputAtEnd) && length == inbuf.Length
                    ? ConverterResult.Finished
                    : ConverterResult.Converted;
            }

            public int ResetCount { get; private set; }

            void IConverterImplementation.DoReset() => ResetCount++;
        }
    }
}
