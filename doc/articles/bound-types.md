# What is bound

The bindings cover a part of GTK and of the libraries below it, which grows,
and a few classes of libadwaita. These are the classes and interfaces of GTK,
libadwaita, GDK, Gio, Pango and cairo that you can use, without the deprecated ones. Their enumerations, callbacks and plain
structs (e.g. `TextIter` and `Gdk.Rectangle`) are bound with them, but not
listed, nor are the types of GLib, GObject and GdkPixbuf. A member that needs
a type that isn't bound is left out, e.g. `Label.Attributes`, which is a
`PangoAttrList`.

A type that is missing can be used with a proxy of your own: see [Registering
types with the runtime](registration.md).

## Widgets

`AboutDialog`, `ActionBar`, `ApplicationWindow`, `AspectFrame`, `Box`,
`Button`, `Calendar`, `CenterBox`, `CheckButton`, `ColorDialogButton`,
`ColumnView`, `DrawingArea`, `DropDown`, `EditableLabel`, `Entry`, `Expander`,
`FlowBox`, `FlowBoxChild`, `FontDialogButton`, `Frame`, `Grid`, `GridView`,
`HeaderBar`, `Image`, `Label`, `LevelBar`, `LinkButton`, `ListBase`,
`ListBox`, `ListBoxRow`, `ListView`, `MenuButton`, `Notebook`, `Overlay`,
`Paned`, `PasswordEntry`, `Picture`, `Popover`, `PopoverMenu`,
`PopoverMenuBar`, `ProgressBar`, `Range`, `Revealer`, `Scale`, `ScaleButton`,
`Scrollbar`, `ScrolledWindow`, `SearchBar`, `SearchEntry`, `Separator`,
`SpinButton`, `Spinner`, `Stack`, `StackSidebar`, `StackSwitcher`, `Switch`,
`Text`, `TextView`, `ToggleButton`, `Video`, `Viewport`, `Widget`, `Window`,
`WindowControls`, `WindowHandle`

## Other types of GTK

`Adjustment`, `AlertDialog`, `Application`, `Bitset`, `Builder`,
`CallbackAction`, `ColorDialog`, `ColumnViewColumn`, `CssProvider`,
`CssSection`, `CustomFilter`, `CustomSorter`, `DragSource`, `DropTarget`,
`DropTargetAsync`, `EntryBuffer`, `EventController`, `EventControllerFocus`,
`EventControllerKey`, `EventControllerMotion`, `EventControllerScroll`,
`Expression`, `FileDialog`, `FileFilter`, `FileLauncher`, `Filter`,
`FilterListModel`, `FontDialog`, `Gesture`, `GestureClick`, `GestureDrag`,
`GestureLongPress`, `GestureSingle`, `IAccessible`, `IAccessibleHypertext`,
`IAccessibleRange`, `IAccessibleText`, `IActionable`, `IBuildable`,
`IBuilderScope`, `IConstraintTarget`, `IEditable`, `INative`, `IOrientable`,
`IPrintOperationPreview`, `IRoot`, `IScrollable`, `ISectionModel`,
`ISelectionModel`, `IShortcutManager`, `IStyleProvider`, `ISymbolicPaintable`,
`IconPaintable`, `IconTheme`, `KeyvalTrigger`, `ListItem`, `ListItemFactory`,
`MediaFile`, `MediaStream`, `MultiSelection`, `MultiSorter`, `NamedAction`,
`NoSelection`, `NotebookPage`, `PrintContext`, `PrintOperation`,
`PropertyExpression`, `RecentInfo`, `RecentManager`, `ScrollInfo`, `Settings`,
`Shortcut`, `ShortcutAction`, `ShortcutController`, `ShortcutTrigger`,
`SignalListItemFactory`, `SingleSelection`, `SizeGroup`, `Snapshot`,
`SortListModel`, `Sorter`, `StackPage`, `StringFilter`, `StringList`,
`StringObject`, `Svg`, `TextBuffer`, `TextChildAnchor`, `TextMark`, `TextTag`,
`TextTagTable`, `Tooltip`, `UriLauncher`, `WidgetPaintable`

## libadwaita

An experiment, in a package of its own (`GISharp.Lib.Adw.1`):

`ActionRow`, `AlertDialog`, `Application`, `ApplicationWindow`, `Banner`,
`Bin`, `Breakpoint`, `BreakpointCondition`, `Clamp`, `ComboRow`, `Dialog`,
`EntryRow`, `ExpanderRow`, `HeaderBar`, `PreferencesGroup`, `PreferencesRow`,
`SpinRow`, `Spinner`, `StatusPage`, `StyleManager`, `SwitchRow`, `Toast`,
`ToastOverlay`, `Toggle`, `ToggleGroup`, `ToolbarView`, `Window`,
`WindowTitle`

## GDK

`Clipboard`, `ContentFormats`, `ContentProvider`, `Cursor`, `Display`, `Drag`,
`Drop`, `EventSequence`, `FileList`, `FrameClock`, `FrameTimings`,
`IPaintable`, `MemoryTexture`, `Rgba`, `Snapshot`, `Surface`, `Texture`

## Gio

`Application`, `ApplicationCommandLine`, `Cancellable`,
`FileAttributeInfoList`, `FileAttributeMatcher`, `FileEnumerator`,
`FileIOStream`, `FileInfo`,
`FileInputStream`, `FileMonitor`, `FileOutputStream`, `IAction`, `IActionGroup`,
`IActionMap`, `IAsyncInitable`, `IAsyncResult`, `IConverter`,
`IDebugController`, `IFile`, `IIcon`, `IInitable`, `IListModel`,
`ILoadableIcon`, `IOStream`, `ISeekable`, `InputStream`, `ListStore`, `Menu`,
`MenuAttributeIter`, `MenuItem`, `MenuLinkIter`, `MenuModel`, `OutputStream`,
`Permission`, `PropertyAction`, `Resource`, `SimpleAction`,
`SimpleActionGroup`, `Task`, `ThemedIcon`

## Pango

`FontDescription`

## cairo

`Context`
