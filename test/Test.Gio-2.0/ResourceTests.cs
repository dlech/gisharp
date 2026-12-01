// SPDX-License-Identifier: MIT

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using GISharp.Lib.Gio;
using GISharp.Lib.GLib;
using NUnit.Framework;
using File = System.IO.File;

namespace GISharp.Test.Gio
{
    public class ResourceTests
    {
        string dir = null!;

        [SetUp]
        public void SetUp()
        {
            dir = Path.Combine(Path.GetTempPath(), $"gisharp-resource-{Guid.NewGuid()}");
            Directory.CreateDirectory(dir);
        }

        [TearDown]
        public void TearDown() => Directory.Delete(dir, true);

        // a compiled resource with /test/hello.txt (glib-compile-resources)
        string CompileResource()
        {
            File.WriteAllText(Path.Combine(dir, "hello.txt"), "hello");
            File.WriteAllText(
                Path.Combine(dir, "test.gresource.xml"),
                """
                <?xml version="1.0" encoding="UTF-8"?>
                <gresources>
                  <gresource prefix="/test">
                    <file>hello.txt</file>
                  </gresource>
                </gresources>
                """
            );
            var target = Path.Combine(dir, "test.gresource");
            try
            {
                using var process = Process.Start(
                    new ProcessStartInfo("glib-compile-resources")
                    {
                        ArgumentList =
                        {
                            "--sourcedir",
                            dir,
                            "--target",
                            target,
                            Path.Combine(dir, "test.gresource.xml"),
                        },
                    }
                )!;
                process.WaitForExit();
                Assert.That(process.ExitCode, Is.Zero, "glib-compile-resources");
            }
            catch (System.ComponentModel.Win32Exception)
            {
                Assert.Ignore("glib-compile-resources is not installed");
            }
            return target;
        }

        [Test]
        public void TestLoad()
        {
            using var resource = Resource.Load(CompileResource());
            using var data = resource.LookupData("/test/hello.txt", ResourceLookupFlags.None);
            Assert.That(Encoding.UTF8.GetString(data.Data), Is.EqualTo("hello"));
            Assert.That(resource.HasChildren("/test"), Is.True);
            using var children = resource.EnumerateChildren("/test", ResourceLookupFlags.None);
            Assert.That(children.Select(x => x.ToString()), Is.EqualTo(new[] { "hello.txt" }));
            resource.GetInfo(
                "/test/hello.txt",
                ResourceLookupFlags.None,
                out var size,
                out var flags
            );
            Assert.That(size, Is.EqualTo(5));
            Assert.That(flags, Is.EqualTo(ResourceFlags.None));
            Assert.That(
                () => resource.LookupData("/test/missing.txt", ResourceLookupFlags.None),
                Throws.InstanceOf<GISharp.Lib.GLib.Error.Exception>()
            );
        }

        [Test]
        public void TestNewFromData()
        {
            using var bytes = new Bytes(File.ReadAllBytes(CompileResource()));
            using var resource = new Resource(bytes);
            using var stream = resource.OpenStream("/test/hello.txt", ResourceLookupFlags.None);
            Assert.That(ReadAll(stream), Is.EqualTo("hello"));
        }

        static string ReadAll(InputStream stream)
        {
            var buffer = new byte[64];
            var length = stream.Read(buffer);
            return Encoding.UTF8.GetString(buffer, 0, length);
        }

        [Test]
        public void TestRegister()
        {
            // (the g_resources_*() functions, of all registered resources)
            using var resource = Resource.Load(CompileResource());
            Resources.Register(resource);
            try
            {
                using var data = Resources.LookupData("/test/hello.txt", ResourceLookupFlags.None);
                Assert.That(Encoding.UTF8.GetString(data.Data), Is.EqualTo("hello"));
                Assert.That(Resources.HasChildren("/test"), Is.True);
                using var children = Resources.EnumerateChildren("/test", ResourceLookupFlags.None);
                Assert.That(children.Select(x => x.ToString()), Does.Contain("hello.txt"));
                Resources.GetInfo(
                    "/test/hello.txt",
                    ResourceLookupFlags.None,
                    out var size,
                    out var flags
                );
                Assert.That(size, Is.EqualTo(5));
                Assert.That(flags, Is.EqualTo(ResourceFlags.None));
                using var stream = Resources.OpenStream(
                    "/test/hello.txt",
                    ResourceLookupFlags.None
                );
                Assert.That(ReadAll(stream), Is.EqualTo("hello"));
            }
            finally
            {
                Resources.Unregister(resource);
            }
            Assert.That(
                () => Resources.LookupData("/test/hello.txt", ResourceLookupFlags.None),
                Throws.InstanceOf<GISharp.Lib.GLib.Error.Exception>()
            );
        }
    }
}
