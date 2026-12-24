# Names for screen readers

A widget that shows a text, e.g. a button with a label, has that text as its name
for a screen reader. One that shows none needs a name: a button with only an
icon, an entry, a check button without a label.

```csharp
using GISharp.Lib.Gtk;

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
```

- `SetAccessibleLabel()` and `SetAccessibleDescription()` are methods of every
  widget. `null` removes the text again.
- GTK ignores them for a widget whose `AccessibleRole` is `Generic`, as that of a
  `DrawingArea`, a `Box` or a widget of your own. Give it another role when you
  create it: `new DrawingArea { AccessibleRole = AccessibleRole.Img }` for a chart.
- A button with an icon and a `TooltipText` has the tooltip as its name if it has
  no other. That is enough where the button is the only one of its kind.
- Other properties, states and relations are set by `UpdateProperty()`,
  `UpdateState()` and `UpdateRelation()`, with a `GObject.Value` for each.
