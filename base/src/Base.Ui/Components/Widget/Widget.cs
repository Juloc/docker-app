namespace Base.Ui;

/// <summary>
/// The sizes of a widget tile (SHELL-04, decisions 402 and 900). A tile has any number of cells W x H of the free grid, from 1x1 up to the whole area; the three words are presets: <see cref="Small"/> (<c>1x1</c>) is 2x2 cells, <see cref="Wide"/> (<c>2x1</c>) is 4x2 and
/// <see cref="Large"/> (<c>2x2</c>) is 4x4 (<see cref="Cells"/>). The words stay what an app declares and the desk stores; the frame of a tile asks for the word and its true cells (<c>?size=2x1&amp;cells=4x2</c>, <see cref="Query"/>), and <see cref="Asked"/> says which of the three a widget draws for them.
/// </summary>
public static class WidgetSize
{
    public const string Small = "1x1", Wide = "2x1", Large = "2x2";

    public static readonly string[] All = [Small, Wide, Large];

    /// <summary>The preset word, or null when it is none of the three.</summary>
    public static string? Parse(string? s) => s is not null && Array.IndexOf(All, s) >= 0 ? s : null;

    /// <summary>The cells a preset has: small 2x2, medium 4x2, large 4x4.</summary>
    public static (int W, int H) Cells(string size) => size switch { Wide => (4, 2), Large => (4, 4), _ => (2, 2) };

    /// <summary>The cells as the frame asks for them (<c>4x2</c>): the width 1 to 32 and the height 1 to 24; null for anything else.</summary>
    public static (int W, int H)? ParseCells(string? s)
    {
        if (s is null || s.Length is < 3 or > 5) return null;
        var x = s.IndexOf('x');
        if (x is < 1 or > 2) return null;
        return int.TryParse(s.AsSpan(0, x), System.Globalization.NumberStyles.None, null, out var w) && int.TryParse(s.AsSpan(x + 1), System.Globalization.NumberStyles.None, null, out var h) && w is >= 1 and <= 32 && h is >= 1 and <= 24 ? (w, h) : null;
    }

    /// <summary>The preset a tile of these cells is drawn for: up to four cells small, at most two rows medium, else large.</summary>
    public static string OfCells(int w, int h) => w * h <= 4 ? Small : h <= 2 ? Wide : Large;

    /// <summary>What a frame of these cells asks for: the word every app of any version understands, then the cells (decision 968).</summary>
    public static string Query(int w, int h) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"?size={OfCells(w, h)}&cells={w}x{h}");

    /// <summary>The preset asked for: by the cells when they are named, else by the word as it always was, else by cells in <c>size</c> (a host of 2.0.1-dev.78 or dev.79); null for anything else.</summary>
    public static string? Asked(string? size, string? cells) =>
        ParseCells(cells) is { } c ? OfCells(c.W, c.H) : Parse(size) ?? (ParseCells(size) is { } s ? OfCells(s.W, s.H) : null);

    /// <summary>The words of the cells, as the person reads them: <c>4 × 2</c>.</summary>
    public static string Say(int w, int h) => w + " × " + h;
}

/// <summary>
/// A widget of an app (SHELL-04, decision 402): a <see cref="Part"/> that draws one tile's content for the size it is asked for (<c>?size=2x1&amp;cells=4x2</c>, decisions 900 and 968; <see cref="WidgetSize.Asked"/>). The app designs the content freely, a number, a list, a chart, from the parts of the kit;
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
        var asked = WidgetSize.Asked(c.Query("size"), c.Query("cells"));
        Size = asked is not null ? Sizes.Contains(asked) ? asked : Nearest(asked) : Sizes[0];
        return LoadData(c);
    }

    private string Nearest(string asked) => Sizes.OrderBy(x => Math.Abs(Array.IndexOf(WidgetSize.All, x) - Array.IndexOf(WidgetSize.All, asked))).First();

    /// <summary>Fetches the data the content needs (it may await); <see cref="Content"/> awaits nothing.</summary>
    protected virtual ValueTask LoadData(PageContext c) => ValueTask.CompletedTask;

    /// <summary>The content for <paramref name="size"/>: it fills the tile, which is 172 px high for 1x1 and 2x1 and 360 px for 2x2 on a desk (160 and 332 on a phone) and as wide as its cells.</summary>
    protected abstract IComponent Content(string size);

    public sealed override IComponent Define() => new Framed(new El(Tag.Div, Content(Size)).Class("wg-page").Class("wg-s-" + Size));

    /// <summary>The tile's page is styled by the desk's stylesheet (<c>.wg-page</c>).</summary>
    private sealed class Framed(IComponent inner) : IComponent
    {
        public void Write(ref Html h) { h.Use("c/DeskFrame.css"); inner.Write(ref h); }
    }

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
    /// <summary>What the desk adds behind the size in the address of the frame (the person it opens the app for, decision 1156); empty as a rule.</summary>
    internal string Also { get; init; } = "";

    internal bool IsOwn => Content is null && Src.StartsWith('/') && !Src.StartsWith("//", StringComparison.Ordinal);
}
