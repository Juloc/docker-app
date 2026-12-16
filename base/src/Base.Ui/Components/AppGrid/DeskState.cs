namespace Base.Ui;

/// <summary>A folder of apps the person made: a name and the ids of its apps.</summary>
public sealed record DeskFolder(string Name, IReadOnlyList<string> Apps);

/// <summary>An icon of the desktop wall in a cell of its grid: column and row counted from 0 at the top left (<c>DeskRules.IconCols</c> by <c>DeskRules.IconRows</c> cells of 96 px).</summary>
public sealed record DeskIcon(string App, int Col, int Row);

/// <summary>A widget on the desktop: the app that gives it, which widget it is, and its size (<c>1x1</c>, <c>2x1</c>, <c>2x2</c>).</summary>
public sealed record DeskWidget(string App, string Widget, string Size);

/// <summary>
/// A window of the desktop: the app, the address inside it (a path of this server or the address of a connected app), its place and size as fractions 0..1 of the work area, and its state
/// (<see cref="States"/>: <c>normal</c>, <c>min</c>, <c>max</c>, the halves <c>left</c> and <c>right</c>, the quarters <c>tl</c>, <c>tr</c>, <c>bl</c>, <c>br</c> and the thirds <c>third1</c> to <c>third3</c>, like the snap layouts of Windows 11).
/// </summary>
public sealed record DeskWindow(string App, string Href, double X, double Y, double W, double H, string State)
{
    /// <summary>The states a window may have; the stylesheet and the script know the same names. A state that is a place of the work area (not <c>normal</c> or <c>min</c>) is drawn by its class, the place of <c>X</c> to <c>H</c> is the one the window has when it is normal again.</summary>
    public static readonly IReadOnlyList<string> States = ["normal", "min", "max", "left", "right", "tl", "tr", "bl", "br", "third1", "third2", "third3"];
}

/// <summary>
/// What a person keeps of their desk, at their account (decision 389): the side of the dock, the apps pinned to it, the favourites, the folders, the widgets, the open windows and the switched-on search sources.
/// Read by <c>ReadDesk</c>, changed by <c>ChangeDesk</c>; the parts of the desktop only read it.
/// </summary>
/// <remarks><paramref name="Known"/> are the app ids the person has had on their grid when they last saved it; an app that is not in it is new to them and shows at the end of the wall and the home screen until they remove or move it (like a phone that puts a new app on the home screen). None (a desk never saved since this existed): no app counts as new, so nothing floods an old desk; the first save fills it. <paramref name="Icons"/> are the cells the person gave to icons of the wall on THIS device (decision 737; none: the icons flow as before). <paramref name="Arranged"/> says the person has arranged the phone's home screen (decision 469): from then on an empty list of favourites is a home screen with nothing on it, not "nothing chosen yet, show every app".</remarks>
public sealed record DeskState(string Dock, IReadOnlyList<string> Pinned, IReadOnlyList<string> Favourites, IReadOnlyList<DeskFolder> Folders, IReadOnlyList<DeskWidget> Widgets, IReadOnlyList<DeskWindow> Windows, IReadOnlyList<string> Sources, bool Arranged = false, IReadOnlyList<DeskIcon>? Icons = null, IReadOnlyList<string>? Known = null)
{
    public const string DefaultDock = "bottom";

    /// <summary>A desk with nothing on it: the dock at the bottom.</summary>
    public static DeskState Empty { get; } = new(DefaultDock, [], [], [], [], [], []);
}
