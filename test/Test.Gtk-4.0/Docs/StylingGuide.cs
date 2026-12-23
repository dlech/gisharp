// SPDX-License-Identifier: MIT

// the examples of doc/articles/styling.md, as they are there (but in a
// namespace); StylingGuideTests runs them

using System;
using GISharp.Lib.Gdk;
using GISharp.Lib.Gtk;

namespace GISharp.Test.Gtk.Docs.StylingGuide;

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
