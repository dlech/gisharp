// SPDX-License-Identifier: MIT

// the examples of doc/articles/define-a-class.md that use GtkBuilder, as
// they are there (but in a namespace); ClassGuideTests runs them

using GISharp.Lib.GObject;
using GISharp.Runtime;
using Object = GISharp.Lib.GObject.Object; // (not System.Object)

namespace GISharp.Test.Gtk.Docs.ClassGuide;

[GType("MyAppLevel")]
public enum Level
{
    Low,
    Normal,

    [GEnumMember("MY_APP_LEVEL_VERY_HIGH", "very-high")]
    VeryHigh,
}

[GType("MyAppTank")]
public sealed partial class Tank : Object
{
    // (GObject name "water-level": from the C# name)
    [GProperty]
    public partial Level WaterLevel { get; set; }

    // (GObject name "capacity": the name given)
    [GProperty("capacity")]
    public partial int MaxVolume { get; set; }
}
