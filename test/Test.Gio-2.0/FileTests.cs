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
        public void TestLoadContentsAsync()
        {
            RunAsyncTest(async () =>
            {
                var path = Path.Combine(dir, "text");
                System.IO.File.WriteAllText(path, "abc");
                using var file = IFile.NewForPath(path);
                // (typed, as those of LoadContents())
                var (contents, etag) = await file.LoadContentsAsync();
                using (contents)
                {
                    Assert.That(contents, Is.EqualTo("abc"u8.ToArray()));
                    Assert.That(System.Text.Encoding.UTF8.GetString(contents), Is.EqualTo("abc"));
                }
                Assert.That(etag, Is.Not.Null);
            });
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

        // a GCharsetConverter, whose class has no managed type, is a
        // GConverter and a GInitable: unrelated interfaces, so it gets the
        // proxy of one and a view for the other
        static IntPtr NewCharsetConverter()
        {
            using var toCharset = new GISharp.Runtime.Utf8("ISO-8859-1");
            using var fromCharset = new GISharp.Runtime.Utf8("UTF-8");
            var handle = g_charset_converter_new(
                toCharset.UnsafeHandle,
                fromCharset.UnsafeHandle,
                IntPtr.Zero
            );
            Assert.That(handle, Is.Not.EqualTo(IntPtr.Zero), "g_charset_converter_new()");
            return handle;
        }

        [System.Runtime.InteropServices.DllImport("gio-2.0")]
        static extern IntPtr g_charset_converter_new(
            IntPtr toCharset,
            IntPtr fromCharset,
            IntPtr error
        );

        [Test]
        public void TestValueOfInterfaceIsView()
        {
            // (a GValue of GInitable of a GCharsetConverter, whose proxy is
            // an IConverter, gets the view that is an IInitable)
            var handle = NewCharsetConverter();
            using var converter = Opaque.GetInstance<IConverter>(handle, Transfer.Full);
            Assert.That(IsProxy(converter), Is.True);
            var value = new Value(typeof(IInitable).ToGType());
            value.Set(converter);
            Assert.That(value.Get(), Is.InstanceOf<IInitable>().And.EqualTo(converter));
            value.Unset();
        }

        [Test]
        public void TestProxyView()
        {
            var handle = NewCharsetConverter();
            using var converter = Opaque.GetInstance<IConverter>(handle, Transfer.Full);
            Assert.That(IsProxy(converter), Is.True);
            Assert.That(converter, Is.Not.InstanceOf<IInitable>());
            var refCount = RefCount(handle);
            using var initable = Opaque.GetInstance<IInitable>(handle, Transfer.None);
            Assert.That(IsProxy(initable), Is.True);
            Assert.That(initable, Is.Not.SameAs(converter));
            Assert.That(initable, Is.EqualTo(converter));
            // one view per interface, which doesn't own a reference
            Assert.That(Opaque.GetInstance<IInitable>(handle, Transfer.None), Is.SameAs(initable));
            Assert.That(RefCount(handle), Is.EqualTo(refCount));

            // (no Init(): the converter is initialized, and GInitable need
            // not support initializing again)
            var output = new byte[8];
            var result = converter.Convert(
                "été"u8,
                output,
                ConverterFlags.InputAtEnd,
                out var bytesRead,
                out var bytesWritten
            );
            Assert.That(result, Is.AnyOf(ConverterResult.Converted, ConverterResult.Finished));
            Assert.That(bytesRead, Is.EqualTo(5));
            Assert.That(output[..bytesWritten], Is.EqualTo(new byte[] { 0xe9, (byte)'t', 0xe9 }));

            // disposing a view does nothing, disposing the proxy disposes it
            initable.Dispose();
            Assert.That(ToCharset(initable), Is.EqualTo("ISO-8859-1"));
            converter.Dispose();
            Assert.That(() => ToCharset(initable), Throws.InstanceOf<ObjectDisposedException>());
        }

        [Test]
        public void TestProxyViewMethods()
        {
            // the methods of an interface, through a view: a GMemoryInputStream,
            // whose class has no managed type, gets the proxy of GInputStream,
            // and the GSeekable that it implements is a view
            var handle = g_memory_input_stream_new();
            using var stream = Opaque.GetInstance<InputStream>(handle, Transfer.Full);
            Assert.That(IsProxy(stream), Is.True);
            Assert.That(stream, Is.Not.InstanceOf<ISeekable>());
            using var seekable = Opaque.GetInstance<ISeekable>(handle, Transfer.None);
            Assert.That(IsProxy(seekable), Is.True);
            Assert.That(seekable, Is.Not.SameAs(stream));
            Assert.That(seekable.CanSeek(), Is.True);
            Assert.That(seekable.Tell(), Is.Zero);

            // disposing a view does nothing, disposing the proxy disposes it
            seekable.Dispose();
            Assert.That(seekable.Tell(), Is.Zero);
            stream.Dispose();
            Assert.That(() => seekable.Tell(), Throws.InstanceOf<ObjectDisposedException>());
        }

        static object? ToCharset(object obj) =>
            ((GISharp.Lib.GObject.Object)obj).GetProperty("to-charset");

        // ref_count of a GObject, after the GTypeInstance
        static int RefCount(IntPtr handle) =>
            System.Runtime.InteropServices.Marshal.ReadInt32(handle, IntPtr.Size);

        [Test]
        public void TestProxyViewKeepsProxyAlive()
        {
            var handle = NewCharsetConverter();
            using var initable = GetViewOnly(handle);
            // only the view references the proxy, which owns the reference
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Assert.That(ToCharset(initable), Is.EqualTo("ISO-8859-1"));
        }

        [System.Runtime.CompilerServices.MethodImpl(
            System.Runtime.CompilerServices.MethodImplOptions.NoInlining
        )]
        static IInitable GetViewOnly(IntPtr handle)
        {
            Opaque.GetInstance<IConverter>(handle, Transfer.Full);
            return Opaque.GetInstance<IInitable>(handle, Transfer.None);
        }

        [System.Runtime.InteropServices.DllImport("gobject-2.0")]
        static extern IntPtr g_type_default_interface_ref(GType type);

        [System.Runtime.InteropServices.DllImport("gobject-2.0")]
        static extern void g_type_default_interface_unref(IntPtr iface);

        [System.Runtime.InteropServices.DllImport("gobject-2.0")]
        static extern IntPtr g_object_interface_find_property(IntPtr iface, IntPtr name);

        // a property of an interface (e.g. of GAction, which a
        // GCharsetConverter doesn't have)
        static ParamSpec InterfaceProperty<T>(string name)
        {
            var iface = g_type_default_interface_ref(typeof(T).ToGType());
            try
            {
                using var utf8 = new GISharp.Runtime.Utf8(name);
                return ParamSpec.GetInstance(
                    g_object_interface_find_property(iface, utf8.UnsafeHandle),
                    Transfer.None
                )!;
            }
            finally
            {
                g_type_default_interface_unref(iface);
            }
        }

        [Test]
        public void TestProxyPropertyChanged()
        {
            var handle = NewCharsetConverter();
            using var converter = Opaque.GetInstance<IConverter>(handle, Transfer.Full);
            Assert.That(IsProxy(converter), Is.True);
            var names = new System.Collections.Generic.List<string?>();
            ((System.ComponentModel.INotifyPropertyChanged)converter).PropertyChanged += (_, e) =>
                names.Add(e.PropertyName);
            var obj = (GISharp.Lib.GObject.Object)converter;
            // a property of the class, which has no managed property, and one
            // of an interface, by its managed name
            obj.Notify("use-fallback");
            obj.Emit(
                Signal.Lookup<GISharp.Lib.GObject.Object>("notify"),
                default,
                InterfaceProperty<IAction>("enabled")
            );
            Assert.That(names, Is.EqualTo(new[] { "use-fallback", "Enabled" }));
        }

        [Test]
        public void TestProxyViewSharesState()
        {
            var handle = NewCharsetConverter();
            using var converter = Opaque.GetInstance<IConverter>(handle, Transfer.Full);
            using var initable = Opaque.GetInstance<IInitable>(handle, Transfer.None);
            Assert.That(IsProxy(converter), Is.True);
            Assert.That(initable, Is.Not.SameAs(converter));
            var obj = (GISharp.Lib.GObject.Object)converter;

            var count = 0;
            GISharp.Lib.GObject.Object.NotifySignalHandler handler = (_, _) => count++;
            ((GISharp.Lib.GObject.Object)initable).AddEventSignalHandler("notify", handler);
            obj.SetProperty("use-fallback", true);
            Assert.That(count, Is.EqualTo(1));

            // removed through the proxy
            obj.RemoveEventSignalHandler("notify", handler);
            obj.SetProperty("use-fallback", false);
            Assert.That(count, Is.EqualTo(1));

            // PropertyChanged connects to notify of the proxy, with the view
            // as the sender, and the name of the interface property
            var notify = Signal.Lookup<GISharp.Lib.GObject.Object>("notify");
            var changes = new System.Collections.Generic.List<(object?, string?)>();
            System.ComponentModel.PropertyChangedEventHandler changed = (s, e) =>
                changes.Add((s, e.PropertyName));
            ((System.ComponentModel.INotifyPropertyChanged)initable).PropertyChanged += changed;
            Assert.That(Signal.HasHandlerPending(obj, notify), Is.True);
            obj.Emit(notify, default, InterfaceProperty<IAction>("enabled"));
            Assert.That(changes, Has.Count.EqualTo(1));
            Assert.That(changes[0].Item1, Is.SameAs(initable));
            Assert.That(changes[0].Item2, Is.EqualTo("Enabled"));
            ((System.ComponentModel.INotifyPropertyChanged)initable).PropertyChanged -= changed;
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

        // the names of the files in the folder
        static readonly string[] names = ["a", "b", "src"];

        IFile NewFolder()
        {
            System.IO.File.WriteAllText(Path.Combine(dir, "a"), "a");
            Directory.CreateDirectory(Path.Combine(dir, "b"));
            return IFile.NewForPath(dir);
        }

        [Test]
        public void TestEnumerateChildren()
        {
            using var folder = NewFolder();
            using var enumerator = folder.EnumerateChildren(
                "standard::name,standard::type",
                FileQueryInfoFlags.None
            );
            Assert.That(enumerator.Container, Is.SameAs(folder));
            var found = new System.Collections.Generic.List<string>();
            while (enumerator.NextFile() is { } info)
            {
                using (info)
                using (var child = enumerator.GetChild(info))
                {
                    Assert.That(
                        info.FileType,
                        Is.EqualTo(
                            info.Name.ToString() == "b" ? FileType.Directory : FileType.Regular
                        )
                    );
                    Assert.That(
                        child.Path?.ToString(),
                        Is.EqualTo(Path.Combine(dir, info.Name.ToString()))
                    );
                    found.Add(info.Name.ToString());
                }
            }
            Assert.That(found, Is.EquivalentTo(names));
            Assert.That(enumerator.IsClosed, Is.False);
            enumerator.Close();
            Assert.That(enumerator.IsClosed);
            Assert.That(
                () => enumerator.NextFile(),
                Throws.TypeOf<GISharp.Lib.GLib.Error.Exception>()
            );
        }

        [Test]
        public void TestEnumerateChildrenAsync()
        {
            RunAsyncTest(async () =>
            {
                using var folder = NewFolder();
                using var enumerator = await folder.EnumerateChildrenAsync(
                    "standard::name",
                    FileQueryInfoFlags.None
                );
                var found = new System.Collections.Generic.List<string>();
                int count;
                do
                {
                    using var infos = await enumerator.NextFilesAsync(2);
                    count = 0;
                    foreach (var info in infos)
                    {
                        found.Add(info.Name.ToString());
                        count++;
                    }
                    Assert.That(count, Is.LessThanOrEqualTo(2));
                } while (count != 0);
                Assert.That(found, Is.EquivalentTo(names));
                Assert.That(
                    () => enumerator.NextFilesAsync(-1),
                    Throws.TypeOf<ArgumentOutOfRangeException>()
                );
                await enumerator.CloseAsync();
                Assert.That(enumerator.IsClosed);
            });
        }

        [Test]
        public void TestEnumerateChildrenOfMissingFolder()
        {
            using var folder = IFile.NewForPath(Path.Combine(dir, "missing"));
            Assert.That(
                () => folder.EnumerateChildren("standard::name", FileQueryInfoFlags.None),
                Throws.TypeOf<GISharp.Lib.GLib.Error.Exception>()
            );
        }

        [Test]
        public void TestMonitorDirectory()
        {
            using var folder = IFile.NewForPath(dir);
            using var monitor = folder.MonitorDirectory(FileMonitorFlags.WatchMoves);
            var events = new System.Collections.Generic.List<string>();
            monitor.ChangedSignal += (_, file, otherFile, eventType) =>
                events.Add($"{eventType} {file.Basename} {otherFile?.Basename}".Trim());
            using var context = GISharp.Lib.GLib.MainContext.Default;
            void WaitFor(string expected)
            {
                var timeout = System.Diagnostics.Stopwatch.StartNew();
                while (!events.Contains(expected) && timeout.ElapsedMilliseconds < 10000)
                {
                    context.Iteration(false);
                }
                Assert.That(events, Does.Contain(expected));
            }

            System.IO.File.WriteAllText(Path.Combine(dir, "new"), "text");
            WaitFor("Created new");
            System.IO.File.Move(Path.Combine(dir, "new"), Path.Combine(dir, "other"));
            WaitFor("Renamed new other");
            System.IO.File.Delete(Path.Combine(dir, "other"));
            WaitFor("Deleted other");

            Assert.That(monitor.IsCancelled, Is.False);
            monitor.Cancel();
            Assert.That(monitor.IsCancelled);
        }
    }
}
