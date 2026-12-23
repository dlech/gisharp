// SPDX-License-Identifier: MIT

using System;
using System.Runtime.InteropServices;
using GISharp.Lib.GObject;
using GISharp.Runtime;
using NUnit.Framework;
using Object = GISharp.Lib.GObject.Object;

namespace GISharp.Test.GObject
{
    // a Filename keeps its bytes, which needn't be UTF-8, through a GValue
    // of G_TYPE_STRING: as a property, set by GObject and got from it, and
    // as a parameter of a signal
    public partial class FilenameValueTests
    {
        static readonly byte[] bytes = [0xff, 0x41];

        static Filename NewRaw()
        {
            var raw = Marshal.AllocHGlobal(bytes.Length + 1);
            Marshal.Copy(bytes, 0, raw, bytes.Length);
            Marshal.WriteByte(raw, bytes.Length, 0);
            using var copy = new Filename(raw, Transfer.None);
            Marshal.FreeHGlobal(raw);
            return new Filename(copy.UnsafeHandle, Transfer.None);
        }

        static byte[] BytesOf(Filename? filename)
        {
            Assert.That(filename, Is.Not.Null);
            var handle = filename!.UnsafeHandle;
            var length = 0;
            while (Marshal.ReadByte(handle, length) != 0)
            {
                length++;
            }
            var ret = new byte[length];
            Marshal.Copy(handle, ret, 0, length);
            return ret;
        }

        [GType]
        sealed partial class FilenameHolder : Object
        {
            [GProperty("name")]
            public partial Filename? Name { get; set; }

#pragma warning disable CS0067 // (emitted by GLib only)
            [GSignal("happened")]
            public event Action<Filename>? Happened;
#pragma warning restore CS0067
        }

        [Test]
        public void TestGet()
        {
            using var raw = NewRaw();
            var value = new Value(GType.String, raw);
            using var got = value.Get<Filename>();
            value.Unset();
            Assert.That(BytesOf(got), Is.EqualTo(bytes));
        }

        [Test]
        public void TestProperty()
        {
            using var obj = new FilenameHolder();
            using var raw = NewRaw();
            obj.Name = raw;
            using var got = obj.GetProperty<Filename>("name");
            Assert.That(BytesOf(got), Is.EqualTo(bytes));

            using var other = new FilenameHolder();
            var value = new Value(GType.String, raw);
            other.SetProperty("name", in value);
            value.Unset();
            Assert.That(BytesOf(other.Name), Is.EqualTo(bytes));
        }

        [Test]
        public void TestSignal()
        {
            using var obj = new FilenameHolder();
            using var raw = NewRaw();
            byte[]? got = null;
            obj.Happened += x => got = BytesOf(x);
            obj.Emit(Signal.Lookup<FilenameHolder>("happened"), default, raw);
            Assert.That(got, Is.EqualTo(bytes));
        }
    }
}
