// SPDX-License-Identifier: MIT

// the example of doc/articles/accessibility.md, as it is there (but in a
// namespace); MoreGuidesTests runs it

using GISharp.Lib.Gtk;

namespace GISharp.Test.Gtk.Docs.AccessibilityGuide;

public static class TaskRow
{
    public static Box Create(string task)
    {
        var done = new CheckButton();
        done.SetAccessibleLabel($"Done: {task}");

        var name = new Label(task) { Hexpand = true, Xalign = 0 };

        var delete = new Button { IconName = "user-trash-symbolic", TooltipText = "Delete" };
        // (the tooltip is the same in each row)
        delete.SetAccessibleLabel($"Delete {task}");

        var row = new Box(Orientation.Horizontal, 6);
        row.Append(done);
        row.Append(name);
        row.Append(delete);
        return row;
    }
}
