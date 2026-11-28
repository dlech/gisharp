// SPDX-License-Identifier: MIT
// Copyright (c) 2018-2021 David Lechner <david@lechnology.com>

using System;
using System.Linq;
using System.Runtime.InteropServices;
using GISharp.Lib.Gio;
using GISharp.Lib.GIRepository;
using GISharp.Lib.GLib;
using GISharp.Lib.GObject;
using GISharp.Runtime;
using NUnit.Framework;
using BindingFlags = System.Reflection.BindingFlags;
using InterfaceInfo = GISharp.Lib.GIRepository.InterfaceInfo;
using Object = GISharp.Lib.GObject.Object;
using Transfer = GISharp.Runtime.Transfer;

namespace GISharp.Test.Gio
{
    public class LoadableIconTests
    {
        [Test]
        public void TestGType()
        {
            var gtype = typeof(ILoadableIcon).ToGType();
            Assert.That(gtype.Name, Is.EqualTo("GLoadableIcon"));
            var info = (InterfaceInfo)Repository.Default.FindByGtype(gtype);
            Assert.That(
                Marshal.SizeOf<LoadableIconIface.UnmanagedStruct>(),
                Is.EqualTo(info.IfaceStruct.Size)
            );
        }

        [Test]
        public void TestLoad()
        {
            using var icon = TestLoadableIcon.New();
            using var stream = icon.Load(16, out var type);
            Assert.That(stream, Is.Not.Null);
            Assert.That<string>(type, Is.EqualTo("test"));
        }

        [DllImport("gio-2.0", CallingConvention = CallingConvention.Cdecl)]
        static extern IntPtr g_loadable_icon_load(
            IntPtr icon,
            int size,
            IntPtr type,
            IntPtr cancellable,
            IntPtr error
        );

        [Test]
        public void TestLoadWithoutType()
        {
            using var icon = TestLoadableIcon.New();
            // type is an optional out parameter, so C callers may pass NULL
            var ret = g_loadable_icon_load(icon.UnsafeHandle, 16, default, default, default);
            Assert.That(ret, Is.Not.EqualTo(IntPtr.Zero));
            using var stream = Opaque.GetInstance<InputStream>(ret, Transfer.Full);
            Assert.That(stream, Is.Not.Null);
        }

        [Test]
        public void TestSubclassOfWrappedClass()
        {
            // GThemedIcon implements GIcon, which the subclass inherits
            using var icon = TestLoadableThemedIcon.New();
            using var stream = icon.Load(16, out var type);
            Assert.That<string>(type, Is.EqualTo("test"));
            Assert.That(Icon.ToString(icon)?.ToString(), Is.EqualTo("test"));
        }

        [Test]
        public void TestVirtualMethodsInOwnVtable()
        {
            using var icon = TestLoadableIcon.New();

            // InterfaceInit must only install the virtual methods of the
            // interface being initialized (from it and its implementation
            // interface), not those of another GType interface of the class
            var virtualMethods = (System.Collections.IDictionary)
                typeof(TypeClass)
                    .GetField("virtualMethods", BindingFlags.NonPublic | BindingFlags.Static)!
                    .GetValue(null)!;
            System.Collections.IDictionary Overloads(Type delegateType)
            {
                var info = virtualMethods[delegateType]!;
                return (System.Collections.IDictionary)
                    info.GetType().GetField("Overloads")!.GetValue(info)!;
            }
            var iconVtables = Overloads(typeof(IconIface.UnmanagedHash)).Keys.Cast<IntPtr>();
            var loadableIconVtables = Overloads(typeof(LoadableIconIface.UnmanagedLoad))
                .Keys.Cast<IntPtr>();
            Assert.That(loadableIconVtables, Is.Not.Empty);
            Assert.That(loadableIconVtables.Intersect(iconVtables), Is.Empty);
        }
    }

    [GType]
    sealed class TestLoadableThemedIcon : ThemedIcon, ILoadableIconImplementation
    {
        public static TestLoadableThemedIcon New() =>
            CreateInstance<TestLoadableThemedIcon>("name", "test");

        public TestLoadableThemedIcon(IntPtr handle, Transfer ownership)
            : base(handle, ownership) { }

        InputStream ILoadableIconImplementation.DoLoad(
            int size,
            out string type,
            Cancellable? cancellable
        )
        {
            type = new Utf8("test");
            return TestInputStream.New();
        }

        void ILoadableIconImplementation.DoLoadAsync(
            int size,
            AsyncReadyCallback? callback,
            Cancellable? cancellable
        ) => throw new NotImplementedException();

        InputStream ILoadableIconImplementation.DoLoadFinish(
            Lib.Gio.IAsyncResult res,
            out string type
        ) => throw new NotImplementedException();
    }

    [GType]
    sealed class TestLoadableIcon : Object, ILoadableIconImplementation, IIconImplementation
    {
        public static TestLoadableIcon New()
        {
            return CreateInstance<TestLoadableIcon>();
        }

        InputStream ILoadableIconImplementation.DoLoad(
            int size,
            out string type,
            Cancellable? cancellable
        )
        {
            type = new Utf8("test");
            return TestInputStream.New();
        }

        void ILoadableIconImplementation.DoLoadAsync(
            int size,
            AsyncReadyCallback? callback,
            Cancellable? cancellable
        )
        {
            throw new NotImplementedException();
        }

        InputStream ILoadableIconImplementation.DoLoadFinish(
            Lib.Gio.IAsyncResult res,
            out string type
        )
        {
            throw new NotImplementedException();
        }

        bool IIconImplementation.DoEqual(IIcon? icon2)
        {
            throw new NotImplementedException();
        }

        uint IIconImplementation.DoHash()
        {
            throw new NotImplementedException();
        }

        Variant? IIconImplementation.DoSerialize()
        {
            throw new NotImplementedException();
        }

        bool IIconImplementation.DoTryToTokens(WeakPtrArray<Utf8> tokens, out int outVersion)
        {
            throw new NotImplementedException();
        }

        public TestLoadableIcon(IntPtr handle, Transfer ownership)
            : base(handle, ownership) { }
    }
}
