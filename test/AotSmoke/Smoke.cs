// SPDX-License-Identifier: MIT

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using GISharp.Lib.Gdk;
using GISharp.Lib.Gio;
using GISharp.Lib.GLib;
using GISharp.Lib.GObject;
using GISharp.Lib.Gtk;
using GISharp.Runtime;
using Action = System.Action;
using Application = GISharp.Lib.Gtk.Application;
using ListStore = GISharp.Lib.Gio.ListStore;
using Object = GISharp.Lib.GObject.Object;
using Task = System.Threading.Tasks.Task;

namespace AotSmoke;

[GType("SmokeLevel")]
public enum Level
{
    Low,
    Mid,
    High,
}

// a widget of its own properties (an enum, a string), its own signal, and
// overrides of inherited virtual methods that call the base method, whose
// effect the checks see: of out parameters (GtkFrame's measure, of its
// child's size) and of none (GtkWidget's hide, which clears visible)
[GType("SmokeGauge")]
public sealed partial class Gauge : Frame
{
    [GProperty("level"), DefaultValue(Level.Mid)]
    public partial Level Level { get; set; }

    [GProperty("label"), DefaultValue("")]
    public partial string Label { get; set; }

    [GSignal]
    public event Action<int>? Changed;

    public int Measured;

    public void Change(int value) => Changed?.Invoke(value);

    protected override void DoMeasure(
        Orientation orientation,
        int forSize,
        out int minimum,
        out int natural,
        out int minimumBaseline,
        out int naturalBaseline
    )
    {
        base.DoMeasure(
            orientation,
            forSize,
            out minimum,
            out natural,
            out minimumBaseline,
            out naturalBaseline
        );
        Measured++;
        minimum += 10;
        natural += 20;
    }

    public int Hidden;

    protected override void DoHide()
    {
        base.DoHide();
        Hidden++;
    }
}

[GType("SmokeApp")]
public sealed partial class SmokeApp : Application
{
    public bool StartupOnly { get; init; }

    public int Failures;

    // (set when DoActivate ran, and when all the checks ran: else, as if
    // the override wasn't called, the run fails)
    public bool Activated;
    public bool Completed;
    int startups;
    int startupSignals;
    int activateSignals;

    protected override void DoConstructed()
    {
        base.DoConstructed();
        // (typed events of a library class)
        StartupSignal += _ => startupSignals++;
        ActivateSignal += _ => activateSignals++;
    }

    protected override void DoStartup()
    {
        base.DoStartup();
        startups++;
    }

    // (an inherited virtual method, GApplication's, of no out parameters,
    // whose base is called)
    protected override void DoActivate()
    {
        base.DoActivate();
        Activated = true;
        if (StartupOnly)
        {
            Quit();
            return;
        }
        Hold();
        _ = RunChecks();
    }

    void Check(string name, bool ok, object? got = null)
    {
        Console.WriteLine(
            $"{(ok ? "ok  " : "FAIL")} {name}{(ok ? "" : $" (got {got ?? "false"})")}"
        );
        Failures += ok ? 0 : 1;
    }

    void Equal<T>(string name, T expected, T actual) =>
        Check(
            name,
            EqualityComparer<T>.Default.Equals(expected, actual),
            $"{actual}, not {expected}"
        );

    void Try(string name, Action check)
    {
        try
        {
            check();
        }
        catch (Exception ex)
        {
            Check(name, false, ex);
        }
    }

    async Task RunChecks()
    {
        try
        {
            Console.WriteLine(
                $"native: {AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is null}"
            );
            // (to check that a failure fails the run)
            Check(
                "not forced to fail",
                Environment.GetEnvironmentVariable("AOT_SMOKE_FAIL") is null
            );
            Try("application", Application);
            Try("builder", BuilderObject);
            Try("properties", Properties);
            Try("signals", Signals);
            Try("virtual methods", VirtualMethods);
            Try("arrays", Arrays);
            Try("errors", Errors);
            Try("list view", ListViewRows);
            Try("dialogs and files", DialogsAndFiles);
            Try("input", Input);
            Try("list models", ListModels);
            Try("drawing", Drawing);
            Try("editing and dialog buttons", EditingAndDialogButtons);
            try
            {
                await Async();
            }
            catch (Exception ex)
            {
                Check("async", false, ex);
            }
            Completed = true;
            Console.WriteLine(Failures == 0 ? "PASSED" : $"{Failures} FAILED");
        }
        finally
        {
            Release();
            Quit();
        }
    }

    void Application()
    {
        Equal("the app's GType name", "SmokeApp", typeof(SmokeApp).ToGType().Name);
        Equal("DoStartup ran once", 1, startups);
        Equal("StartupSignal (a library event)", 1, startupSignals);
        Equal("ActivateSignal (a library event)", 1, activateSignals);
    }

    void BuilderObject()
    {
        using var stream = typeof(SmokeApp).Assembly.GetManifestResourceStream("smoke.ui")!;
        using var reader = new StreamReader(stream);
        using var builder = new Builder();
        builder.AddFromString(reader.ReadToEnd());
        var gauge = (Gauge)builder.GetObject("gauge")!;
        Equal("enum from the UI", Level.High, gauge.Level);
        Equal("string from the UI", "from the UI", gauge.Label);
    }

    void Properties()
    {
        var gauge = new Gauge();
        Equal("enum default", Level.Mid, gauge.Level);
        Equal("string default", "", gauge.Label);
        gauge.SetProperty("level", Level.Low);
        Equal("enum set by name", Level.Low, gauge.Level);
        Equal("enum got by name", Level.Low, gauge.GetProperty<Level>("level"));
        gauge.SetProperty("label", "by name");
        Equal("string got by name", "by name", gauge.GetProperty<string>("label"));
        Equal("enum's GType name", "SmokeLevel", typeof(Level).ToGType().Name);
        var made = new Gauge(new() { Label = "made", Level = Level.High });
        Equal("ConstructProperties", "made High", $"{made.Label} {made.Level}");
        var changed = new System.Collections.Generic.List<string>();
        ((INotifyPropertyChanged)gauge).PropertyChanged += (_, e) => changed.Add(e.PropertyName!);
        gauge.Level = Level.High;
        Equal("PropertyChanged", "Level", string.Join(",", changed));
        // (of an interface, which the class has as its own)
        var box = new Box(Orientation.Horizontal, 0) { Orientation = Orientation.Vertical };
        Equal("interface property", Orientation.Vertical, ((IOrientable)box).Orientation);
    }

    void Signals()
    {
        var gauge = new Gauge();
        var values = new System.Collections.Generic.List<int>();
        gauge.Changed += values.Add;
        gauge.Change(3);
        Equal("own [GSignal]", "3", string.Join(",", values));
        var notified = new System.Collections.Generic.List<string>();
        gauge.NotifySignal += (_, pspec) => notified.Add(pspec.Name);
        gauge.Label = "x";
        Equal("NotifySignal (a library event)", "label", string.Join(",", notified));
        using var cancellable = new Cancellable();
        var cancelled = 0;
        cancellable.CancelledSignal += _ => cancelled++;
        cancellable.Cancel();
        Equal("CancelledSignal (a library event)", 1, cancelled);
    }

    void VirtualMethods()
    {
        // (the size of a plain GtkFrame of the same child, which the base
        // call gives, not 0)
        var frame = new Frame(null) { Child = new Label("measured") };
        frame.Measure(
            Orientation.Vertical,
            -1,
            out var frameMinimum,
            out var frameNatural,
            out _,
            out _
        );
        var gauge = new Gauge { Child = new Label("measured") };
        gauge.Measure(Orientation.Vertical, -1, out var minimum, out var natural, out _, out _);
        Equal("DoMeasure ran", 1, gauge.Measured);
        Check("a frame's size isn't 0", frameMinimum > 0, frameMinimum);
        Equal(
            "DoMeasure's base (of out parameters) and its out values",
            $"{frameMinimum + 10} {frameNatural + 20}",
            $"{minimum} {natural}"
        );
        Check("visible before Hide()", gauge.Visible);
        gauge.Hide();
        Equal("DoHide ran", 1, gauge.Hidden);
        Check("DoHide's base (of no out parameters) cleared visible", !gauge.Visible);
    }

    void Arrays()
    {
        var names = TypeClass
            .GetInstance<ObjectClass>(typeof(Gauge).ToGType())
            .ListProperties()
            .Select(x => x.Name)
            .ToList();
        Check(
            "ListProperties (a PtrArray of ParamSpec)",
            names.Contains("level") && names.Contains("label"),
            string.Join(",", names)
        );
    }

    void Errors()
    {
        var file = IFile.NewForPath("/nonexistent/aot-smoke");
        try
        {
            file.LoadContents(out _, out _);
            Check("GError thrown", false);
        }
        catch (Error.Exception ex)
        {
            Check("GError thrown", ex.Error.Matches(IOErrorEnum.NotFound));
        }
    }

    // (objects of a C# class in a list model, shown by a factory's typed
    // events, in rows that GTK asks for)
    void ListViewRows()
    {
        var store = new ListStore(typeof(Gauge).ToGType());
        store.Append(new Gauge(new() { Label = "b" }));
        store.Splice(1, 0, new Gauge(new() { Label = "c" }), new Gauge(new() { Label = "a" }));
        store.Sort<Gauge>((x, y) => string.CompareOrdinal(x.Label, y.Label));
        Equal(
            "ListStore, sorted by a C# comparison",
            "a b c",
            string.Join(
                " ",
                Enumerable.Range(0, 3).Select(i => ((Gauge)store.GetItem((uint)i)!).Label)
            )
        );
        var shown = new SortedDictionary<uint, string>();
        var factory = new SignalListItemFactory();
        factory.SetupSignal += (_, item) => ((ListItem)item).Child = new Label("");
        factory.BindSignal += (_, item) =>
        {
            var listItem = (ListItem)item;
            var label = (Label)listItem.Child!;
            label.Text = ((Gauge)listItem.Item!).Label;
            shown[listItem.Position] = label.Text;
        };
        var selection = new SingleSelection(store);
        var window = new Window(new() { Child = new ListView(selection, factory) });
        window.Present();
        var time = System.Diagnostics.Stopwatch.StartNew();
        while (shown.Count < 3 && time.ElapsedMilliseconds < 10000)
        {
            MainContext.Default.Iteration(false);
        }
        Equal("ListView's rows (SetupSignal, BindSignal)", "a b c", string.Join(" ", shown.Values));
        selection.Selected = 2;
        Equal("SelectedItem", "c", (selection.SelectedItem as Gauge)?.Label);
        window.Destroy();
    }

    void DialogsAndFiles()
    {
        var dialog = new AlertDialog("Delete?") { Buttons = ["Cancel", "Delete"] };
        Equal("AlertDialog.Message", "Delete?", dialog.Message);
        Equal("AlertDialog.Buttons", "Cancel,Delete", string.Join(",", dialog.Buttons ?? []));
        using var list = new FileList(IFile.NewForPath("/a"), IFile.NewForPath("/b"));
        var fileList = typeof(FileList).ToGType();
        using var provider = new ContentProvider(fileList, list);
        using var files = (FileList)provider.GetValue(fileList)!;
        Equal("FileList", "/a,/b", string.Join(",", files.Files.Select(x => x.Path)));
        try
        {
            using var keyFile = new KeyFile();
            keyFile.LoadFromFile("/does/not/exist", KeyFileFlags.None);
            Check("FileError thrown", false);
        }
        catch (Error.Exception ex)
        {
            Check("FileError.Noent", ex.Matches(FileError.Noent));
        }
        Equal("Key.Escape", 0xff1bu, Key.Escape);
    }

    void Input()
    {
        var controller = new EventControllerKey();
        var pressed = 0u;
        controller.KeyPressedSignal += (_, keyval, _, _) =>
        {
            pressed = keyval;
            return true;
        };
        var handled = controller.Emit<bool>(
            Signal.Lookup<EventControllerKey>("key-pressed"),
            default,
            Key.Escape,
            9u,
            default(ModifierType)
        );
        Check("KeyPressedSignal", handled && pressed == Key.Escape, pressed);
        var label = new Label("a");
        Widget? called = null;
        var action = new CallbackAction(
            (widget, _) =>
            {
                called = widget;
                return true;
            }
        );
        Check("CallbackAction", action.Activate(default, label, null) && called == label);
    }

    void ListModels()
    {
        static string strings(IListModel model) =>
            string.Join(
                ",",
                Enumerable
                    .Range(0, (int)model.NItems)
                    .Select(i => ((StringObject)model.GetItem((uint)i)!).String)
            );

        var sorter = new CustomSorter(
            (a, b) => string.CompareOrdinal(((StringObject)a).String, ((StringObject)b).String)
        );
        var column = new ColumnViewColumn("Name", new SignalListItemFactory()) { Sorter = sorter };
        var view = new ColumnView(null);
        view.AppendColumn(column);
        var sorted = new SortListModel(new StringList(["b", "c", "a"]), view.Sorter);
        view.Model = new SingleSelection(sorted);
        view.SortByColumn(column, SortType.Ascending);
        Equal("ColumnView sorted", "a,b,c", strings(sorted));

        using var expression = new PropertyExpression(
            typeof(StringObject).ToGType(),
            null,
            "string"
        );
        var filter = new StringFilter(new() { Expression = expression, Search = "b" });
        Equal("StringFilter", "b", strings(new FilterListModel(sorted, filter)));
        var custom = new CustomFilter(x => ((StringObject)x).String != "b");
        Equal("CustomFilter", "a,c", strings(new FilterListModel(sorted, custom)));
        var dropDown = new DropDown(["x", "y"]) { Selected = 1 };
        Equal("DropDown", "y", (dropDown.SelectedItem as StringObject)?.String);
    }

    void Drawing()
    {
        var drawn = 0;
        var area = new DrawingArea { ContentWidth = 20, ContentHeight = 20 };
        area.SetDrawFunc(
            (_, cr, width, height) =>
            {
                cr.SetSourceRgb(1, 0, 0);
                cr.Rectangle(0, 0, width, height);
                cr.Fill();
                cr.MoveTo(0, 10);
                cr.ShowText("ü");
                drawn = width;
            }
        );
        var window = new Window { Child = area };
        window.Present();
        var end = System.DateTime.UtcNow.AddSeconds(20);
        while (drawn == 0 && System.DateTime.UtcNow < end)
        {
            MainContext.Default.Iteration(false);
        }
        window.Destroy();
        Check("DrawingArea", drawn >= 20, drawn);
    }

    void EditingAndDialogButtons()
    {
        var buffer = new EntryBuffer("ü");
        Equal("Entry of EntryBuffer", "ü", new Entry(buffer).Text);
        using var font = GISharp.Lib.Pango.FontDescription.FromString("Sans 12");
        var button = new FontDialogButton(new FontDialog()) { FontDesc = font };
        Equal("FontDialogButton", "Sans", button.FontDesc?.Family);
        var color = new ColorDialogButton(new ColorDialog()) { Rgba = new(0, 1, 0, 1) };
        Equal("ColorDialogButton", 1f, color.Rgba.Green);
    }

    async Task Async()
    {
        // (the answer to a dialog, which is cancelled here)
        var cancellable = new Cancellable();
        var answer = new AlertDialog("Delete?").ChooseAsync(null, cancellable);
        cancellable.Cancel();
        try
        {
            await answer;
            Check("AlertDialog cancelled", false);
        }
        catch (Error.Exception ex)
        {
            Check("AlertDialog cancelled", ex.Matches(IOErrorEnum.Cancelled));
        }

        var path = Path.Combine(Path.GetTempPath(), $"aot-smoke-{Environment.ProcessId}.txt");
        // (synchronous: Application.Run() has no SynchronizationContext, so
        // the GIO call stays on the main thread)
        System.IO.File.WriteAllText(path, "contents");
        try
        {
            var (contents, _) = await IFile.NewForPath(path).LoadContentsAsync();
            var bytes = ((CArray<byte>)contents).ToArray();
            Equal("async GIO", "contents", System.Text.Encoding.UTF8.GetString(bytes));
        }
        finally
        {
            System.IO.File.Delete(path);
        }
    }
}
