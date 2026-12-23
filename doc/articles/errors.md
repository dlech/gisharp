# Matching errors of GLib

Where a C function returns a `GError`, the C# method throws a
`GISharp.Lib.GLib.Error.Exception`. There is one exception type for all: what
went wrong is a value of an enum, which `Matches()` compares.

```csharp
using System.Threading.Tasks;
using GISharp.Lib.Gio;
using GISharp.Lib.GLib;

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
```

The enum tells the library that reports the error (its "domain"), so the same
problem can have several:

| Enum | Of |
|---|---|
| `Gio.IOErrorEnum` | files (`IFile`), streams, and cancelling with a `Cancellable` |
| `GLib.FileError` | files read by GLib itself (e.g. `KeyFile`) |
| `GLib.KeyFileError` | the contents of a `KeyFile` |
| `Gtk.DialogError` | [dialogs](dialogs.md) that got no answer |
| `Gtk.BuilderError` | UI definitions |

- `ex.Message` is a text for the user, in their language. `ex.Error.Domain`
  and `ex.Error.Code` say which enum and value it is: print them to find out
  what to match.
- Catch what you expect with `when`, as here, so that other errors go on.
- An async method throws the same exception from `await`.
- `throw new Error.Exception(IOErrorEnum.Failed, "message")` is for an
  override whose C function returns an error.
- An `UnhandledException` isn't an error of GLib: see [Exceptions in
  overrides and signal
  handlers](application.md#exceptions-in-overrides-and-signal-handlers).
