namespace Base.Ui;

/// <summary>One tile of <see cref="StartTiles"/>: where it leads, its name, its mark (a <see cref="ServerMark"/>) and what its menu holds.</summary>
public sealed record StartTile(string Href, string Name, IComponent Mark, Menu Menu)
{
    /// <summary>The address of its last picture; null: the mark stands large in its place, and not again beside the name.</summary>
    public string? Picture { get; init; }

    /// <summary>The text key of the second line (what kind of thing it is).</summary>
    public string LineKey { get; init; } = "";

    /// <summary>When it was opened last: the large tile says this in place of <see cref="LineKey"/>.</summary>
    public DateTimeOffset? At { get; init; }
}

/// <summary>
/// A start of things one opens, each with its last picture (decision 972): the first one large with a key that says to go on, the others small beside it (from six on in two columns); on a phone the large one and rows below. A click anywhere on a
/// tile follows it, a right click or the "⋯" holds its menu.
/// </summary>
/// <param name="tiles">The tiles, the one that stands large first.</param>
/// <param name="continueKey">The text key of the word on the large tile.</param>
public sealed class StartTiles(IReadOnlyList<StartTile> tiles, string continueKey) : IComponent
{
    /// <summary>What stands in a row below the tiles (links to the rest).</summary>
    public IReadOnlyList<IComponent> Below { get; init; } = [];

    /// <summary>The place of the key that adds a tile, for the slot of the top bar (on a phone only its icon shows).</summary>
    public static IComponent HeadAction(IComponent button) => new El(Tag.Div, button).Class("st-add");

    public void Write(ref Html h)
    {
        h.Use("c/StartTiles.css");
        var rest = tiles.Count - 1;
        h.Open(Tag.Div); h.Class("st"u8);
        if (rest < 1) h.Class("st-one"u8); else if (rest < 5) h.Class("st-few"u8); else h.Class("st-many"u8);
        if (tiles.Count > 0) Tile(ref h, tiles[0], big: true);
        if (rest > 0)
        {
            h.Open(Tag.Div); h.Class("st-rest"u8);
            for (var i = 1; i < tiles.Count; i++) Tile(ref h, tiles[i], big: false);
            h.Close(Tag.Div);
        }
        h.Close(Tag.Div);
        if (Below.Count == 0) return;
        h.Open(Tag.Div); h.Class("st-free"u8);
        foreach (var part in Below) part.Write(ref h);
        h.Close(Tag.Div);
    }

    private void Tile(ref Html h, StartTile tile, bool big)
    {
        var host = new Inline((ref Html h) =>
        {
            h.Open(Tag.A); h.Class("st-tile"u8); if (big) h.Class("st-big"u8); h.Set(Attr.Href, tile.Href);
            h.Open(Tag.Span); h.Class("st-pic"u8);
            if (tile.Picture is { } picture) { h.Open(Tag.Img); h.Set(Attr.Src, picture); h.Set(Attr.Alt, ""); }
            else tile.Mark.Write(ref h);
            h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("st-cap"u8);
            if (tile.Picture is not null) tile.Mark.Write(ref h);          // without a picture the mark stands large above, once
            h.Open(Tag.Span); h.Class("st-name"u8);
            h.Open(Tag.Strong); h.Text(tile.Name); h.Close(Tag.Strong);
            h.Open(Tag.Small);
            if (big && tile.At is { } at) h.Stamp(at); else h.T(tile.LineKey);
            h.Close(Tag.Small);
            h.Close(Tag.Span);
            if (big) { h.Open(Tag.Span); h.Class("btn"u8); h.Class("primary"u8); h.Class("st-go"u8); Icon.Write(ref h, "play"); h.T(continueKey); h.Close(Tag.Span); }
            h.Close(Tag.Span);
            h.Close(Tag.A);
        });
        new ContextMenu("app", tile.Menu, host) { Class = big ? "st-item st-item-big" : "st-item" }.Write(ref h);
    }
}
