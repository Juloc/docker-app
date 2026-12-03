using Base.Ui;

namespace DockerApp;

/// <summary>
/// Parts of the UI Designer's pages that the base's catalogue does not have yet: the rows of the kit's list (a round tile, a name and a second line, meters, tags), the box of values, the result box, the card of the number trio and the
/// small bars. A STOPGAP (CODE-07): each writes only classes the kit already has (<c>.list</c>, <c>.row</c>, <c>.dot</c>, <c>.block.vals</c>, <c>.kv</c>, <c>.resbox</c>, <c>.card.hero2</c>, <c>.bars</c>), no style and no script, so there is no CSS of the
/// app's own here. The base chief has been told; when the base has them, these go and the base's parts take their place.
/// </summary>
public static class KitParts
{
    /// <summary>A card of the number trio: a line of words over the strip of numbers (<c>.card.hero2</c> with <c>.hs</c>).</summary>
    public static El Hero(IComponent head, IComponent strip) =>
        new El(Tag.Section, new El(Tag.Div, new El(Tag.Span, head).Class("rm")).Class("hs"), strip).Class("card").Class("hero2");

    /// <summary>The rows of a list in a card: each a round tile with an icon, the name and its second line, then whatever is <paramref name="extra"/> (meters) and the tags at the right.</summary>
    public static El List(IEnumerable<El> rows)
    {
        var list = new El(Tag.Ul).Class("list");
        foreach (var row in rows) list.Add(new El(Tag.Li, row));
        return list;
    }

    /// <summary>One row. <paramref name="tone"/> colours the tile ("", "f", "c" or "d"); <paramref name="href"/> makes the whole row a link; <paramref name="danger"/> tints it.</summary>
    public static El Row(string? icon, string tone, IComponent title, IComponent? sub, string? href, bool danger, IEnumerable<IComponent>? extra = null, IEnumerable<IComponent>? tags = null)
    {
        var text = new El(Tag.Span, new El(Tag.Span, title).Class("rn")).Class("g");
        if (sub is not null) text.Add(new El(Tag.Span, sub).Class("rm"));
        if (extra is not null) text.Add([.. extra]);
        var row = new El(href is null ? Tag.Div : Tag.A).Class("row").Class("wrap");
        if (icon is not null)
        {
            var dot = new El(Tag.Span, new Icon(icon)).Class("dot");
            if (tone.Length > 0) dot.Class(tone);
            row.Add(dot);
        }
        row.Add(text);
        if (danger) row.Class("danger");
        if (href is not null) row.Set(Attr.Href, href);
        if (tags is not null) row.Add([.. tags]);
        return row;
    }

    /// <summary>A line of a box of values: its label at the left, its value at the right.</summary>
    public static El Kv(IComponent key, IComponent value) =>
        new El(Tag.Div, new El(Tag.Span, key).Class("k"), new El(Tag.Span, value).Class("v")).Class("kv");

    /// <summary>The box of values (<c>.block.vals</c>).</summary>
    public static El Values(params El[] lines) => new El(Tag.Div, lines).Class("block").Class("vals");

    /// <summary>The result box: a round mark (done, or neutral when it did not work), a heading and a line.</summary>
    public static El Result(string icon, bool ok, IComponent title, IComponent text)
    {
        var ring = new El(Tag.Span, new Icon(icon)).Class("ring");
        if (!ok) ring.Class("no");
        return new El(Tag.Div, ring, new El(Tag.Div, new El(Tag.Div, title).Class("rn"), new El(Tag.Div, text).Class("rm"))).Class("resbox");
    }

    /// <summary>The title of a small block in a card (<c>.ct</c>).</summary>
    public static El Title(IComponent words) => new El(Tag.H2, words).Class("ct");

    /// <summary>A quiet line with a small icon (<c>.quiet</c>).</summary>
    public static El Quiet(string icon, IComponent words) => new El(Tag.P, new Icon(icon), words).Class("quiet");
}

/// <summary>One chip of <see cref="FilterChips"/>: where it leads, its words (a text key), how many it counts, and whether it is the one chosen.</summary>
public readonly record struct CountChip(string Href, string TextKey, int Count, bool On);

/// <summary>
/// A row of filter chips that say how many each one holds ("All · 14"): links, so the choice lives in the address and works without script. The kit's own <c>.chips</c> and <c>.chip</c>; the base's <see cref="Chips"/> cannot put a number
/// after a text of the person's language, so this is a STOPGAP like <see cref="KitParts"/>.
/// </summary>
public sealed class FilterChips(string labelKey, params CountChip[] items) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("chips"u8); h.Class("swipe"u8); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, labelKey);
        foreach (var c in items)
        {
            h.Open(Tag.A); h.Class("chip"u8); if (c.On) h.Class("on"u8);
            h.Set(Attr.Href, c.Href); if (c.On) h.Set(Attr.AriaCurrent, "true");
            h.T(c.TextKey); h.Text(" · "); h.Number(c.Count);
            h.Close(Tag.A);
        }
        h.Close(Tag.Div);
    }
}

/// <summary>"Started 3 days ago" for a container that runs, "Stopped" for one that does not; the time is written in the person's language and zone.</summary>
public sealed class StartedText(bool running, DateTimeOffset? at) : IComponent
{
    public void Write(ref Html h)
    {
        if (running && at is { } moment) { h.T("machine.started"); h.Text(" "); h.Ago(moment); }
        else h.T("state.exited");
    }
}

/// <summary>The time of day of a moment, in the person's zone.</summary>
public sealed class ClockText(DateTimeOffset at) : IComponent
{
    public void Write(ref Html h) => h.Clock(at);
}

/// <summary>A moment as date and time of day, in the person's language and zone.</summary>
public sealed class Moment(DateTimeOffset at) : IComponent
{
    public void Write(ref Html h) => h.At(at);
}

/// <summary>A count with its noun from the texts (<c>key.one</c> and <c>key.other</c>): "1 container", "3 containers".</summary>
public sealed class Counted(string key, int n) : IComponent
{
    public void Write(ref Html h) => h.Plural(key, n);
}

/// <summary>
/// The small bars of the last ten minutes (<c>.bars</c>, the height a class <c>h-10</c> to <c>h-100</c> in steps of ten, because a page may not write a style): one bar per minute, the oldest first, the running minute marked. The scale is
/// the highest value, or 10 when all are small, so a quiet container does not look busy. A STOPGAP, like <see cref="KitParts"/>.
/// </summary>
public sealed class Bars(IReadOnlyList<double> values, string labelKey) : IComponent
{
    private static readonly string[] Heights = ["h-10", "h-10", "h-20", "h-30", "h-40", "h-50", "h-60", "h-70", "h-80", "h-90", "h-100"];

    public void Write(ref Html h)
    {
        var top = Math.Max(10, values.Count == 0 ? 0 : values.Max());
        h.Open(Tag.Div); h.Class("bars"u8); h.Set(Attr.Role, "img"); h.AttrT(Attr.AriaLabel, labelKey);
        for (var i = 0; i < values.Count; i++)
        {
            var last = i == values.Count - 1;
            h.Open(Tag.Div); if (last) h.Class("now"u8);
            h.Open(Tag.I); h.Class(Heights[(int)Math.Clamp(Math.Round(values[i] / top * 10), 0, 10)]); h.Close(Tag.I);
            h.Open(Tag.Span);
            if (last) h.T("load.now"); else { h.Text("-"); h.Number(values.Count - 1 - i); }
            h.Close(Tag.Span);
            h.Close(Tag.Div);
        }
        h.Close(Tag.Div);
    }
}

/// <summary>
/// Several components one after the other with nothing around them. The body of a live region is a sequence, so the browser compares and replaces its children one by one (the base's <c>LiveRegion</c>): a number that changed glows, the rest of the
/// page stays as it is; the element of the region takes no room of its own, so the children lie in the page's own column.
/// </summary>
public sealed class Sequence : IComponent
{
    private readonly List<IComponent> _items = [];

    public Sequence Add(IComponent item) { _items.Add(item); return this; }

    public void Write(ref Html h)
    {
        foreach (var item in _items) item.Write(ref h);
    }
}
