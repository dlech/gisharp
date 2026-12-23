// SPDX-License-Identifier: MIT

// the examples of doc/articles/dialogs.md, as they are there (but in a
// namespace); DialogsGuideTests runs them

using System.Text;
using System.Threading.Tasks;
using GISharp.Lib.Gdk;
using GISharp.Lib.Gio;
using GISharp.Lib.GLib;
using GISharp.Lib.Gtk;
using Task = System.Threading.Tasks.Task;

namespace GISharp.Test.Gtk.Docs.DialogsGuide;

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
