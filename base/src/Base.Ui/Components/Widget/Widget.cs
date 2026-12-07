namespace Base.Ui;

/// <summary>The three sizes of a widget tile (SHELL-04, decision 402), counted in cells of the desk: 1x1 is one cell, 2x1 two side by side, 2x2 a block of four. The stylesheet gives each a fixed height, so a tile never changes its room.</summary>
public static class WidgetSize
{
    public const string Small = "1x1", Wide = "2x1", Large = "2x2";

    public static readonly string[] All = [Small, Wide, Large];

    /// <summary>The size of a word, or null when it is none of the three.</summary>
    public static string? Parse(string? s) => s is not null && Array.IndexOf(All, s) >= 0 ? s : null;
}

/// <summary>
/// A widget of an app (SHELL-04, decision 402): a <see cref="Part"/> that draws one tile's content for the size it is asked for (<c>?size=1x1|2x1|2x2</c>). The app designs the content freely, a number, a list, a chart, from the parts of the kit;
/// what it writes fills exactly the tile (a box of the size's fixed height), so nothing jumps. The address of the part is the one a desk puts in a frame: its page has no shell (no menu, no pill), a transparent background and may be framed by its own
/// origin and by the connected hub (the app must be <c>Embeddable</c> for the hub), nobody else. A person who opens the address in a tab sees the same bare tile. The widget is declared in <c>BaseAppOptions.Widgets</c> (its id, name, sizes and this address), which
/// <c>/api/about</c> tells to a hub. A size the widget does not offer, or none, is its first one.
/// </summary>
public abstract class Widget : Part
{
    /// <summary>The size this request draws.</summary>
    public string Size { get; private set; } = WidgetSize.Small;

    /// <summary>The sizes this widget draws, smallest first; all three by default.</summary>
    protected virtual IReadOnlyList<string> Sizes => WidgetSize.All;

    public sealed override ValueTask Load(PageContext c)
    {
        var asked = WidgetSize.Parse(c.Query("size"));
        Size = asked is not null && Sizes.Contains(asked) ? asked : Sizes[0];
        return LoadData(c);
    }

    /// <summary>Fetches the data the content needs (it may await); <see cref="Content"/> awaits nothing.</summary>
    protected virtual ValueTask LoadData(PageContext c) => ValueTask.CompletedTask;

    /// <summary>The content for <paramref name="size"/>: it fills the tile, which is 172 px high for 1x1 and 2x1 and 360 px for 2x2 on a desk (160 and 332 on a phone) and as wide as its cells.</summary>
    protected abstract IComponent Content(string size);

    public sealed override IComponent Define() => new El(Tag.Div, Content(Size)).Class("wg-page").Class("wg-s-" + Size);

}

/// <summary>
/// A widget a person can put on the desk, as the host knows it (SHELL-04): which app gives it, its id, its name in the person's language, the sizes it has and where its content is. <see cref="Src"/> is a path of this server (an own widget) or an address of
/// another app (https, or http on this machine); the desk writes the tile as a frame of the exact size at <c>Src?size=…</c>, and only when the origin is one the host lists as a program (<c>DeskFrame.Frames</c>), else as a link. <see cref="Content"/>, when
/// set, is written into the tile itself instead of a frame (the catalogue's demo, a host's own tile); it is the host's own code, never another app's markup.
/// </summary>
public sealed record WidgetEntry(string AppId, string AppName, string Id, string Name, IReadOnlyList<string> Sizes, string Src, IComponent? Content = null)
{
    /// <summary>The key a tile is known by: <c>app/widget</c>.</summary>
    public string Key => AppId + "/" + Id;

    /// <summary>The size a tile of this widget gets when the person asked for <paramref name="size"/>: that one if the widget has it, else its first.</summary>
    internal string Fit(string size) => Sizes.Contains(size) ? size : Sizes.Count > 0 ? Sizes[0] : WidgetSize.Small;

    /// <summary>Written by the desk for a path of this server: the frame needs the own origin in the policy.</summary>
    internal bool IsOwn => Content is null && Src.StartsWith('/') && !Src.StartsWith("//", StringComparison.Ordinal);
}
