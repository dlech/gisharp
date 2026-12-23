# Dialogs and files

The dialogs of GTK are asynchronous: a method shows the dialog and returns a
`Task`, which ends when the user has answered. An `await` resumes on the main
thread (see [Writing an application](application.md#awaiting-under-run)).

## Choosing, reading and writing a file

```csharp
using System.Text;
using System.Threading.Tasks;
using GISharp.Lib.Gdk;
using GISharp.Lib.Gio;
using GISharp.Lib.GLib;
using GISharp.Lib.Gtk;
using Task = System.Threading.Tasks.Task;

public static class Files
{
    // Lets the user choose a text file, and reads it; null if they cancel.
    public static async Task<string?> OpenAsync(Window parent)
    {
        var filter = new FileFilter { Name = "Text files" };
        filter.AddMimeType("text/plain");
        var dialog = new FileDialog { Title = "Open a file", DefaultFilter = filter };
        try
        {
            var file = await dialog.OpenAsync(parent);
            return await ReadAsync(file);
        }
        catch (Error.Exception ex) when (ex.Matches(DialogError.Dismissed))
        {
            return null;
        }
    }

    public static async Task<string> ReadAsync(IFile file)
    {
        var (contents, _) = await file.LoadContentsAsync();
        using (contents)
        {
            return Encoding.UTF8.GetString(contents);
        }
    }

    public static async Task WriteAsync(IFile file, string text)
    {
        // (null and false: whatever the file has now, without a backup)
        var contents = Encoding.UTF8.GetBytes(text);
        await file.ReplaceContentsAsync(contents, null, false, FileCreateFlags.None);
    }
}
```

- A dialog that the user closes or cancels isn't a result, but an exception:
  `DialogError.Dismissed`. (`DialogError.Cancelled` is for one that the
  program cancels, with the `Cancellable` of the method.) See [Matching
  errors of GLib](errors.md).
- `SaveAsync()` asks for the file to write to, and asks before an existing
  one is replaced. `InitialName`, `InitialFolder` and `Filters` set what the
  dialog starts with.
- An `IFile` is a name, not an open file. It needn't be a local file: `Path`
  is null for one that isn't. `ParseName` is a name to show.
- `ReplaceContentsAsync()` can lose the old contents if writing fails, e.g. on
  a full disk. With `true` for its third parameter (`makeBackup`) they are
  kept in a file with `~` after its name.
- The names `File`, `Task` and `List` are also .NET's: see [Names that clash
  with .NET](names.md).

## Asking a question

```csharp
public static class Questions
{
    // Asks whether to save; null if the user cancels.
    public static async Task<bool?> AskToSaveAsync(Window parent, string name)
    {
        var dialog = new AlertDialog($"Save changes to “{name}”?")
        {
            Detail = "Your changes are lost if you don't save them.",
            Buttons = ["Cancel", "Discard", "Save"],
            CancelButton = 0,
            DefaultButton = 2,
        };
        return await dialog.ChooseAsync(parent) switch
        {
            1 => false,
            2 => true,
            _ => null,
        };
    }
}
```

The result is the index of the button. Closing the dialog, or Escape, gives
`CancelButton` if it is set, and otherwise throws `DialogError.Dismissed`.
`Show()` shows a message with nothing to answer.

A handler of `Window.CloseRequestSignal` can't wait for the answer: return
`true` to keep the window open, ask, and call `Destroy()` when the user agrees.

## Colors and fonts

```csharp
public static class Colors
{
    public static async Task<Rgba?> ChooseAsync(Window parent, Rgba initial)
    {
        try
        {
            return await new ColorDialog { WithAlpha = false }.ChooseRgbaAsync(parent, initial);
        }
        catch (Error.Exception ex) when (ex.Matches(DialogError.Dismissed))
        {
            return null;
        }
    }
}
```

`FontDialog.ChooseFontAsync()` gives a `Pango.FontDescription` the same way. A
`ColorDialogButton` or a `FontDialogButton` shows the choice and opens the
dialog by itself: read its `Rgba` or `FontDesc`.
