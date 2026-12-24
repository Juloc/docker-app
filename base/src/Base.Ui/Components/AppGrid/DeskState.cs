namespace Base.Ui;

/// <summary>A folder of apps the person made: a name and the ids of its apps.</summary>
public sealed record DeskFolder(string Name, IReadOnlyList<string> Apps);

/// <summary>
/// An item of the free grid (decision 900) in its cells, on the wall of a desktop and on the pages of a phone's home: column and row counted from 0 at the top left of its <paramref name="Page"/> (<c>DeskRules.IconCols</c> by <c>DeskRules.IconRows</c> cells at most, 96 px on the wall),
/// <paramref name="W"/> by <paramref name="H"/> cells big. An app is <paramref name="App"/>; a widget is its app and <paramref name="Widget"/>; a folder is <c>folder-</c> and its index (<see cref="Folder"/>).
/// </summary>
public sealed record DeskIcon(string App, int Col, int Row, string? Widget = null, int W = 1, int H = 1, int Page = 0)
{
    public const string FolderPrefix = "folder-";

    /// <summary>The id a folder has in the grid.</summary>
    public static string Folder(int index) => FolderPrefix + index.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The key of the item: the app, the app and widget, or the folder (an app and its widget are two items).</summary>
    public string Key => Widget is null ? App : App + "/" + Widget;

    /// <summary>The place as classes of the stylesheet (<c>ic-c</c> and <c>ic-r</c>, and <c>ic-w</c> and <c>ic-h</c> for the size when it is more than one cell, or always with <paramref name="span"/>), so the wall shows it without script; a page other than the first is the attribute <c>data-p</c> (the phone's script reads it).</summary>
    internal void Write(ref Html h, bool span = false)
    {
        h.Class("ic-c" + Col.ToString(System.Globalization.CultureInfo.InvariantCulture)); h.Class("ic-r" + Row.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Span(ref h, W, H, span);
        if (Page > 0) h.Set(Attr.Data("p"), Page.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>The size in cells as classes: only the sides that are more than one cell, or both with <paramref name="always"/>.</summary>
    internal static void Span(ref Html h, int w, int h2, bool always)
    {
        if (always || w > 1) h.Class("ic-w" + w.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (always || h2 > 1) h.Class("ic-h" + h2.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }
}

/// <summary>A widget on the desktop: the app that gives it, which widget it is, and its preset size (<c>1x1</c> small, <c>2x1</c> medium, <c>2x2</c> large: 2x2, 4x2 and 4x4 cells, <see cref="WidgetSize.Cells"/>); the cells it really has are its <see cref="DeskIcon"/>.</summary>
public sealed record DeskWidget(string App, string Widget, string Size);

/// <summary>
/// A machine a person pinned to the taskbar (decision 969): the app that shows it, the address of its session inside that app (a path, never an address of another server), and how its mark looks. Opened at the origin of the app's own tile.
/// </summary>
public sealed record DeskMachine(string App, string Path, string Name, int Colour, string Label, string Kind)
{
    public static readonly IReadOnlyList<string> Kinds = ["desktop", "terminal"];
}

/// <summary>
/// A window of the desktop: the app, the address inside it (a path of this server or the address of a connected app), its place and size as fractions 0..1 of the work area, and its state
/// (<see cref="States"/>: <c>normal</c>, <c>min</c>, <c>max</c>, the halves <c>left</c> and <c>right</c>, the quarters <c>tl</c>, <c>tr</c>, <c>bl</c>, <c>br</c>, the thirds <c>third1</c> to <c>third3</c> and the two thirds <c>l23</c> and <c>r23</c>, like the snap layouts of Windows 11 and the six of the old JulOS).
/// </summary>
public sealed record DeskWindow(string App, string Href, double X, double Y, double W, double H, string State)
{
    /// <summary>The states a window may have; the stylesheet and the script know the same names. A state that is a place of the work area (not <c>normal</c> or <c>min</c>) is drawn by its class, the place of <c>X</c> to <c>H</c> is the one the window has when it is normal again.</summary>
    public static readonly IReadOnlyList<string> States = ["normal", "min", "max", "left", "right", "tl", "tr", "bl", "br", "third1", "third2", "third3", "l23", "r23"];

    /// <summary>What a minimised window was before (<c>max</c>, a half, a quarter, a third): it comes back like that; null for a window that floated, and for every one that is not minimised.</summary>
    public string? Was { get; init; }
}

/// <summary>
/// What a person keeps of their desk, at their account (decision 389): the side of the dock, the apps pinned to it, the favourites, the folders, the widgets, the open windows and the switched-on search sources.
/// Read by <c>ReadDesk</c>, changed by <c>ChangeDesk</c>; the parts of the desktop only read it.
/// </summary>
/// <remarks><paramref name="Machines"/> are the pinned machines of the taskbar (decision 969). <paramref name="Known"/> are the app ids the person has had on their grid when they last saved it; an app that is not in it is new to them and shows at the end of the wall and the home screen until they remove or move it (like a phone that puts a new app on the home screen). None (a desk never saved since this existed): no app counts as new, so nothing floods an old desk; the first save fills it. <paramref name="Icons"/> are the cells the person gave to icons of the wall on THIS device (decision 737; none: the icons flow as before). <paramref name="Arranged"/> says the person has arranged the phone's home screen (decision 469): from then on an empty list of favourites is a home screen with nothing on it, not "nothing chosen yet, show every app".</remarks>
public sealed record DeskState(string Dock, IReadOnlyList<string> Pinned, IReadOnlyList<string> Favourites, IReadOnlyList<DeskFolder> Folders, IReadOnlyList<DeskWidget> Widgets, IReadOnlyList<DeskWindow> Windows, IReadOnlyList<string> Sources, bool Arranged = false, IReadOnlyList<DeskIcon>? Icons = null, IReadOnlyList<string>? Known = null, IReadOnlyList<DeskMachine>? Machines = null)
{
    public const string DefaultDock = "bottom";

    /// <summary>A desk with nothing on it: the dock at the bottom.</summary>
    public static DeskState Empty { get; } = new(DefaultDock, [], [], [], [], [], []);
}
