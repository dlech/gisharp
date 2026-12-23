# Styling with CSS

GTK draws its widgets by CSS. A `CssProvider` adds rules of your own:

```csharp
using System;
using GISharp.Lib.Gdk;
using GISharp.Lib.Gtk;

public static class Styles
{
    const string css = """
        .temperature { font-size: 200%; }
        .temperature.hot { color: red; }
        #status { padding: 6px; }
        """;

    // for all windows of the display; call it once, e.g. in DoStartup()
    public static CssProvider Load(Display display)
    {
        var provider = new CssProvider();
        provider.ParsingErrorSignal += (_, section, error) =>
            Console.Error.WriteLine($"{section}: {error.Message}");
        provider.LoadFromString(css);
        StyleContext.AddProviderForDisplay(display, provider, StyleProviderPriority.Application);
        return provider;
    }

    public static Label CreateLabel(int temperature)
    {
        var label = new Label($"{temperature} °C") { Name = "status" };
        label.AddCssClass("temperature");
        if (temperature > 30)
        {
            label.AddCssClass("hot");
        }
        return label;
    }
}
```

- `Display.Default` is the display once GTK is initialized, so in
  `DoStartup()` after the base method, or later.
- `.temperature` matches a CSS class (`AddCssClass()`, `RemoveCssClass()`, or
  `CssClasses` for all at once), `#status` the `Name` of a widget, and
  `button` the kind of widget, whose name is in the documentation of each
  widget in GTK.
- `StyleProviderPriority.Application` comes before the theme. Of two rules
  with the same priority, the more specific one counts, as in a browser.
- An error in the CSS isn't an exception: GTK skips the declaration, or the
  whole rule if its selector is wrong, and tells the handlers of
  `ParsingErrorSignal`, so add the handler before loading. Without one, GTK
  logs a warning.
- Loading again replaces what the provider had, and all widgets change: that
  is a way to change a style while the program runs.
- GTK has classes of its own, e.g. `suggested-action` and
  `destructive-action` for buttons, and `title-1` to `title-4`, `heading`,
  `dim-label` and `error` for labels.
- `CssClasses` returns a copy: changing an element does nothing until you
  assign the array.
