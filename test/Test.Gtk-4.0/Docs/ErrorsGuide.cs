// SPDX-License-Identifier: MIT

// the examples of doc/articles/errors.md, as they are there (but in a
// namespace); ErrorsGuideTests runs them

using System.Threading.Tasks;
using GISharp.Lib.Gio;
using GISharp.Lib.GLib;

namespace GISharp.Test.Gtk.Docs.ErrorsGuide;

public static class Settings
{
    // The value of a key, or a default if there is no file or no such key.
    public static string GetLanguage(string path)
    {
        using var settings = new KeyFile();
        try
        {
            settings.LoadFromFile(path, KeyFileFlags.None);
            return settings.GetString("General", "Language");
        }
        catch (Error.Exception ex)
            when (ex.Matches(FileError.Noent)
                || ex.Matches(KeyFileError.GroupNotFound)
                || ex.Matches(KeyFileError.KeyNotFound)
            )
        {
            return "en";
        }
    }

    public static async Task<bool> DeleteIfExistsAsync(IFile file)
    {
        try
        {
            await file.DeleteAsync((int)Priority.Default);
            return true;
        }
        catch (Error.Exception ex) when (ex.Matches(IOErrorEnum.NotFound))
        {
            return false;
        }
    }
}
