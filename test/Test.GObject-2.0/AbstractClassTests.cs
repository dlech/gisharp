// SPDX-License-Identifier: MIT

using GISharp.Lib.GObject;
using GISharp.Runtime;
using NUnit.Framework;
using Object = GISharp.Lib.GObject.Object;

namespace GISharp.Test.GObject
{
    // an abstract class defined in C#: an abstract GType, as an abstract
    // class of C, of which GLib creates no object (g_object_new() of it, as
    // GtkBuilder's, is a fatal error, g_error()), and the runtime throws
    // first
    public partial class AbstractClassTests
    {
        [GType]
        abstract partial class AbstractBase : Object { }

        [GType]
        sealed partial class Concrete : AbstractBase { }

        [Test]
        public void TestAbstractGType()
        {
            Assert.That(typeof(AbstractBase).ToGType().IsAbstract, Is.True);
            Assert.That(typeof(Concrete).ToGType().IsAbstract, Is.False);
            Assert.That(
                typeof(Concrete).ToGType().Parent,
                Is.EqualTo(typeof(AbstractBase).ToGType())
            );
            using var obj = new Concrete();
            Assert.That(obj.GetGType(), Is.EqualTo(typeof(Concrete).ToGType()));
        }

        [Test]
        public void TestCreateAbstract()
        {
            Assert.That(
                () => Object.CreateInstance<AbstractBase>(),
                Throws.ArgumentException.With.Message.StartsWith("Must not be abstract")
            );
            using var obj = Object.CreateInstance<Concrete>();
            Assert.That(obj.GetGType(), Is.EqualTo(typeof(Concrete).ToGType()));
        }
    }
}
