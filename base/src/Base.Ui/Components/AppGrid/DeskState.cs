namespace Base.Ui;

/// <summary>A folder of apps the person made: a name and the ids of its apps.</summary>
public sealed record DeskFolder(string Name, IReadOnlyList<string> Apps);

/// <summary>A widget on the desktop: the app that gives it, which widget it is, and its size (<c>1x1</c>, <c>2x1</c>, <c>2x2</c>).</summary>
public sealed record DeskWidget(string App, string Widget, string Size);

/// <summary>
/// A window of the desktop: the app, the address inside it (a path of this server or the address of a connected app), its place and size as fractions 0..1 of the work area, and its state
/// (<c>normal</c>, <c>min</c>, <c>max</c>, <c>left</c>, <c>right</c>).
/// </summary>
public sealed record DeskWindow(string App, string Href, double X, double Y, double W, double H, string State);

/// <summary>
/// What a person keeps of their desk, at their account (decision 389): the side of the dock, the apps pinned to it, the favourites, the folders, the widgets, the open windows and the switched-on search sources.
/// Read by <c>ReadDesk</c>, changed by <c>ChangeDesk</c>; the parts of the desktop only read it.
/// </summary>
/// <remarks><paramref name="Arranged"/> says the person has arranged the phone's home screen (decision 469): from then on an empty list of favourites is a home screen with nothing on it, not "nothing chosen yet, show every app".</remarks>
public sealed record DeskState(string Dock, IReadOnlyList<string> Pinned, IReadOnlyList<string> Favourites, IReadOnlyList<DeskFolder> Folders, IReadOnlyList<DeskWidget> Widgets, IReadOnlyList<DeskWindow> Windows, IReadOnlyList<string> Sources, bool Arranged = false)
{
    public const string DefaultDock = "bottom";

    /// <summary>A desk with nothing on it: the dock at the bottom.</summary>
    public static DeskState Empty { get; } = new(DefaultDock, [], [], [], [], [], []);
}
