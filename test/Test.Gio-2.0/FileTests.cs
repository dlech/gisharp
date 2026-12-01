// SPDX-License-Identifier: MIT

using System;
using System.IO;
using GISharp.Lib.Gio;
using GISharp.Lib.GObject;
using GISharp.Runtime;
using NUnit.Framework;
using static GISharp.TestHelpers;

namespace GISharp.Test.Gio
{
    public class FileTests
    {
        const int Size = 1024 * 1024;
        string dir = null!;

        [SetUp]
        public void SetUp()
        {
            dir = Directory.CreateTempSubdirectory("gisharp-").FullName;
            System.IO.File.WriteAllBytes(Path.Combine(dir, "src"), new byte[Size]);
        }

        [TearDown]
        public void TearDown()
        {
            Directory.Delete(dir, true);
        }

        [Test]
        public void TestPollMountableAsync()
        {
            // g_file_poll_mountable() has no "_async" suffix, but a finish function
            RunAsyncTest(async () =>
            {
                using var file = IFile.NewForPath("/");
                // (awaited here: a blocking assertion would block the main loop)
                GISharp.Lib.GLib.Error.Exception? error = null;
                try
                {
                    await file.PollMountableAsync();
                }
                catch (GISharp.Lib.GLib.Error.Exception ex)
                {
                    error = ex;
                }
                Assert.That(error?.Matches(IOErrorEnum.NotSupported), Is.True);
            });
        }

        [Test]
        public void TestProperties()
        {
            using var file = IFile.NewForPath("/tmp/gisharp-test.txt");
            Assert.That(file.Path?.ToString(), Is.EqualTo("/tmp/gisharp-test.txt"));
            Assert.That(file.Basename?.ToString(), Is.EqualTo("gisharp-test.txt"));
            Assert.That(file.Uri, Is.EqualTo("file:///tmp/gisharp-test.txt"));
            Assert.That(file.UriScheme, Is.EqualTo("file"));
            Assert.That(file.IsNative, Is.True);
            // these return a new reference or have the name of another
            // member of IFile, so they are methods
            using var parent = file.GetParent();
            Assert.That(parent?.Path?.ToString(), Is.EqualTo("/tmp"));
            Assert.That(file.GetParseName(), Is.EqualTo("/tmp/gisharp-test.txt"));
        }

        [Test]
        public void TestNewForPath()
        {
            // a GLocalFile, whose class is private to GIO
            using var file = IFile.NewForPath(Path.Combine(dir, "src"));
            Assert.That(file.Path?.ToString(), Is.EqualTo(Path.Combine(dir, "src")));
            Assert.That(file.Basename?.ToString(), Is.EqualTo("src"));
        }

        [Test]
        public void TestProxy()
        {
            using var file = IFile.NewForPath(Path.Combine(dir, "src"));
            var obj = (GISharp.Lib.GObject.Object)file;
            Assert.That(obj.GetGType().Name, Is.EqualTo("GLocalFile"));
            Assert.That(TypeExtensions.GetGType(file).Name, Is.EqualTo("GLocalFile"));

            // marshaling as the interface gets the existing proxy
            var again = Opaque.GetInstance<IFile>(obj.UnsafeHandle, Transfer.None);
            Assert.That(again, Is.SameAs(file));
        }

        [Test]
        public void TestProxyOfAbstractClass()
        {
            // a GMemoryInputStream, whose class has no managed type, wrapped
            // as its parent, the abstract InputStream
            var handle = g_memory_input_stream_new();
            using var stream = Opaque.GetInstance<InputStream>(handle, Transfer.Full);
            Assert.That(IsProxy(stream), Is.True);
            Assert.That(stream.IsClosed, Is.False);
        }

        [System.Runtime.InteropServices.DllImport("gio-2.0")]
        static extern IntPtr g_memory_input_stream_new();

        [Test]
        public void TestProxyMostDerivedInterface()
        {
            // a GFileIcon, whose class has no managed type, is a GIcon and a
            // GLoadableIcon (which requires GIcon)
            using var icon = IIcon.NewForString(Path.Combine(dir, "src"));
            Assert.That(IsProxy(icon), Is.True);
            Assert.That(icon, Is.InstanceOf<ILoadableIcon>());
        }

        [Test]
        public void TestValueOfInterfaceIsView()
        {
            // (a GValue of GActionMap of a GSimpleActionGroup, whose proxy is
            // an IActionGroup, gets the view that is an IActionMap)
            var handle = g_simple_action_group_new();
            using var group = Opaque.GetInstance<IActionGroup>(handle, Transfer.Full);
            var value = new Value(typeof(IActionMap).ToGType());
            value.Set(group);
            Assert.That(value.Get(), Is.InstanceOf<IActionMap>().And.EqualTo(group));
            value.Unset();
        }

        [Test]
        public void TestProxyView()
        {
            // a GSimpleActionGroup, whose class has no managed type, is a
            // GActionGroup and a GActionMap: unrelated interfaces, so it gets
            // the proxy of one and a view for the other
            var handle = g_simple_action_group_new();
            using var group = Opaque.GetInstance<IActionGroup>(handle, Transfer.Full);
            Assert.That(group, Is.Not.InstanceOf<IActionMap>());
            var refCount = RefCount(handle);
            using var map = Opaque.GetInstance<IActionMap>(handle, Transfer.None);
            Assert.That(IsProxy(map), Is.True);
            Assert.That(map, Is.Not.SameAs(group));
            Assert.That(map, Is.EqualTo(group));
            // one view per interface, which doesn't own a reference
            Assert.That(Opaque.GetInstance<IActionMap>(handle, Transfer.None), Is.SameAs(map));
            Assert.That(RefCount(handle), Is.EqualTo(refCount));

            using var action = new SimpleAction("test", null);
            map.AddAction(action);
            Assert.That(group.HasAction("test"), Is.True);

            // disposing a view does nothing, disposing the proxy disposes it
            map.Dispose();
            Assert.That(map.LookupAction("test"), Is.Not.Null);
            group.Dispose();
            Assert.That(
                () => map.LookupAction("test"),
                Throws.InstanceOf<ObjectDisposedException>()
            );
        }

        // ref_count of a GObject, after the GTypeInstance
        static int RefCount(IntPtr handle) =>
            System.Runtime.InteropServices.Marshal.ReadInt32(handle, IntPtr.Size);

        [Test]
        public void TestProxyViewKeepsProxyAlive()
        {
            var handle = g_simple_action_group_new();
            using var map = GetViewOnly(handle);
            // only the view references the proxy, which owns the reference
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            using var action = new SimpleAction("test", null);
            map.AddAction(action);
            Assert.That(map.LookupAction("test"), Is.Not.Null);
        }

        [System.Runtime.CompilerServices.MethodImpl(
            System.Runtime.CompilerServices.MethodImplOptions.NoInlining
        )]
        static IActionMap GetViewOnly(IntPtr handle)
        {
            Opaque.GetInstance<IActionGroup>(handle, Transfer.Full);
            return Opaque.GetInstance<IActionMap>(handle, Transfer.None);
        }

        [System.Runtime.InteropServices.DllImport("gio-2.0")]
        static extern IntPtr g_simple_action_group_new();

        [System.Runtime.InteropServices.DllImport("gobject-2.0")]
        static extern IntPtr g_type_default_interface_ref(GType type);

        [System.Runtime.InteropServices.DllImport("gobject-2.0")]
        static extern IntPtr g_object_interface_find_property(IntPtr iface, IntPtr name);

        [Test]
        public void TestProxyPropertyChanged()
        {
            // a GPropertyAction, whose class has no managed type
            using var target = new SimpleAction("target", null);
            using var name = new GISharp.Runtime.Utf8("test");
            using var propertyName = new GISharp.Runtime.Utf8("enabled");
            var handle = g_property_action_new(
                name.UnsafeHandle,
                target.UnsafeHandle,
                propertyName.UnsafeHandle
            );
            using var action = Opaque.GetInstance<IAction>(handle, Transfer.Full);
            Assert.That(IsProxy(action), Is.True);
            var names = new System.Collections.Generic.List<string?>();
            ((System.ComponentModel.INotifyPropertyChanged)action).PropertyChanged += (_, e) =>
                names.Add(e.PropertyName);
            // a property that GPropertyAction installs itself (which IAction
            // implements by default) and one without a managed property
            ((GISharp.Lib.GObject.Object)action).Notify("enabled");
            ((GISharp.Lib.GObject.Object)action).Notify("invert-boolean");
            Assert.That(names, Is.EqualTo(new[] { "Enabled", "invert-boolean" }));
        }

        [System.Runtime.InteropServices.DllImport("gio-2.0")]
        static extern IntPtr g_property_action_new(
            IntPtr name,
            IntPtr @object,
            IntPtr propertyName
        );

        [Test]
        public void TestProxyViewSharesState()
        {
            var handle = g_simple_action_group_new();
            using var group = Opaque.GetInstance<IActionGroup>(handle, Transfer.Full);
            using var map = Opaque.GetInstance<IActionMap>(handle, Transfer.None);

            var count = 0;
            IActionGroup.ActionAddedSignalHandler handler = (_, _) => count++;
            ((GISharp.Lib.GObject.Object)map).AddEventSignalHandler("action-added", handler);
            using var action = new SimpleAction("a", null);
            map.AddAction(action);
            Assert.That(count, Is.EqualTo(1));

            // removed through the proxy
            ((GISharp.Lib.GObject.Object)group).RemoveEventSignalHandler("action-added", handler);
            using var action2 = new SimpleAction("b", null);
            map.AddAction(action2);
            Assert.That(count, Is.EqualTo(1));

            // PropertyChanged connects to notify of the proxy, with the view
            // as the sender, and the name of the interface property
            var notify = Signal.Lookup<GISharp.Lib.GObject.Object>("notify");
            var changes = new System.Collections.Generic.List<(object?, string?)>();
            System.ComponentModel.PropertyChangedEventHandler changed = (s, e) =>
                changes.Add((s, e.PropertyName));
            ((System.ComponentModel.INotifyPropertyChanged)map).PropertyChanged += changed;
            var obj = (GISharp.Lib.GObject.Object)group;
            Assert.That(Signal.HasHandlerPending(obj, notify), Is.True);
            // a property of GAction (which GSimpleActionGroup doesn't have)
            var iface = g_type_default_interface_ref(typeof(IAction).ToGType());
            using var enabled = new GISharp.Runtime.Utf8("enabled");
            var pspec = ParamSpec.GetInstance(
                g_object_interface_find_property(iface, enabled.UnsafeHandle),
                Transfer.None
            )!;
            obj.Emit(notify, default, pspec);
            Assert.That(changes, Has.Count.EqualTo(1));
            Assert.That(changes[0].Item1, Is.SameAs(map));
            Assert.That(changes[0].Item2, Is.EqualTo("Enabled"));
            ((System.ComponentModel.INotifyPropertyChanged)map).PropertyChanged -= changed;
            Assert.That(Signal.HasHandlerPending(obj, notify), Is.False);
        }

        // a generated proxy for an object whose class has no managed type
        static bool IsProxy(object obj) =>
            !obj.GetType().IsDefined(typeof(GTypeAttribute), inherit: false);

        [Test]
        public void TestCopyAsyncProgress()
        {
            var count = 0;
            RunAsyncTest(async () =>
            {
                using var src = IFile.NewForPath(Path.Combine(dir, "src"));
                using var dest = IFile.NewForPath(Path.Combine(dir, "dest"));
                // GIO calls the progress callback later, from the main loop, so it
                // must still be valid after CopyAsync() returns
                var task = src.CopyAsync(
                    dest,
                    FileCopyFlags.None,
                    progressCallback: (current, total) => count++
                );
                GC.Collect();
                GC.WaitForPendingFinalizers();
                await task;
            });
            Assert.That(count, Is.GreaterThan(0));
            Assert.That(new System.IO.FileInfo(Path.Combine(dir, "dest")).Length, Is.EqualTo(Size));
        }

        [Test]
        public void TestMoveAsyncProgress()
        {
            var count = 0;
            RunAsyncTest(async () =>
            {
                using var src = IFile.NewForPath(Path.Combine(dir, "src"));
                using var dest = IFile.NewForPath(Path.Combine(dir, "dest"));
                // a rename, which still reports progress once
                var task = src.MoveAsync(dest, FileCopyFlags.None, (current, total) => count++);
                GC.Collect();
                GC.WaitForPendingFinalizers();
                await task;
            });
            Assert.That(count, Is.GreaterThan(0));
            Assert.That(new System.IO.FileInfo(Path.Combine(dir, "dest")).Length, Is.EqualTo(Size));
            Assert.That(System.IO.File.Exists(Path.Combine(dir, "src")), Is.False);
        }

        [Test]
        public unsafe void TestFileReadMoreCallbackMarshal()
        {
            // the data read so far: bytes, not a NUL-terminated string
            byte[]? contents = null;
            FileReadMoreCallback callback = x =>
            {
                contents = x.ToArray();
                return true;
            };
            var handle = System.Runtime.InteropServices.GCHandle.Alloc(
                (callback, CallbackScope.Call)
            );
            try
            {
                // managed -> unmanaged -> managed
                var roundTrip = FileReadMoreCallbackMarshal.FromPointer(
                    &FileReadMoreCallbackMarshal.Callback,
                    (IntPtr)handle
                );
                Assert.That(roundTrip([1, 2, 0, 3]), Is.True);
                Assert.That(contents, Is.EqualTo(new byte[] { 1, 2, 0, 3 }));
            }
            finally
            {
                handle.Free();
            }
        }
    }
}
