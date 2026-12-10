using Base.Ui;

namespace DockerApp;

/// <summary>
/// Value-only live updates of an explorer table (the owner's decision of 9 Dec 2026, replacing "the lists are not live" of decision 83). A value that changes is written inside <c>&lt;span data-live="row:column"&gt;</c>; the live script asks
/// <see cref="LiveCellList"/> (the same writers, so the same texts) when the machine stream says the machine changed, and replaces only the children of a span whose value differs. The rows, the ticks, the typed search, the sort, the open stacks and the
/// scroll stay as they are; when the ROWS differ (one came, one went) the script shows <see cref="LiveNotice"/> instead of redrawing.
/// // stopgap: belongs in base (CODE-07): the base has no live explorer table (told to the base chief, docs/STATE.md).
/// </summary>
public static class LiveCells
{
    private static readonly Attr DataLive = Attr.Data("live");

    /// <summary>Opens the span of one live cell; <paramref name="row"/> is the key of the row (a made-up shape like <c>c/web-1</c>, never free markup) and <paramref name="column"/> the id of the value.</summary>
    public static void Open(ref Html h, string row, string column) { h.Open(Tag.Span); h.Set(DataLive, row + ":" + column); }

    public static void Close(ref Html h) => h.Close(Tag.Span);
}

public delegate void LiveWriter(ref Html h);

/// <summary>The answer of a live part: every live cell of the rows the page shows, each in its span, nothing else. The script compares it with the page by the span's key.</summary>
public sealed class LiveCellList(LiveWriter write) : IComponent
{
    public void Write(ref Html h) { h.Open(Tag.Div); h.Set(Attr.Data("live-values"), "1"); write(ref h); h.Close(Tag.Div); }
}

/// <summary>
/// The hook of the script and the notice "list changed, reload" (hidden until the script shows it; it takes no room in the page, so nothing jumps). The data- attributes say where to ask (<paramref name="src"/>, with the same filter as the page),
/// which stream and which region to follow.
/// </summary>
public sealed class LiveNotice(string src, string region, string reload) : IComponent
{
    private static readonly Attr DataFeed = Attr.Data("live-feed"), DataSrc = Attr.UrlOf("data-src"), DataStream = Attr.UrlOf("data-stream"), DataRegion = Attr.Data("region");

    public void Write(ref Html h)
    {
        h.Use("p/LiveValues.js");
        h.Open(Tag.P); h.Class("live-changed"u8); h.Set(DataFeed, "1"); h.Set(DataSrc, src); h.Set(DataStream, LiveNames.StreamMachine); h.Set(DataRegion, region); h.Set(Attr.Role, "status");
        h.Open(Tag.A); h.Set(Attr.Href, reload); h.T("live.changed"); h.Close(Tag.A);
        h.Close(Tag.P);
    }
}
