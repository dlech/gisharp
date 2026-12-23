// SPDX-License-Identifier: MIT

using GISharp.Lib.Gio;
using GISharp.Lib.GObject;
using GISharp.Runtime;
using NUnit.Framework;

namespace GISharp.Test.Gio
{
    // (not in Test.Gtk-4.0, where the first Builder registers all classes)
    public partial class DerivedPropertyNameTests
    {
        // (GApplicationCommandLine's platform-data has a member that isn't a
        // [GProperty], so the analyzer doesn't know that the name is a parent's)
        [GType]
        sealed partial class WithPlatformData : ApplicationCommandLine
        {
            [GProperty]
            public new partial int PlatformData { get; set; }
        }

        [GType]
        sealed partial class WithPlatformDataByName : ApplicationCommandLine
        {
            [GProperty("platform-data")]
            public new partial int PlatformData { get; set; }
        }

        [Test]
        public void TestWarningOfUnboundParentsProperty()
        {
            Setup.ExpectLog(
                "'WithPlatformData.PlatformData' of a class defined in C# has the GObject name 'platform-data', derived from its C# name, which a parent has too",
                () => TypeClass.Get(typeof(WithPlatformData).ToGType())
            );
            // (none of a name given)
            Assert.That(
                () => TypeClass.Get(typeof(WithPlatformDataByName).ToGType()),
                Throws.Nothing
            );
        }
    }
}
