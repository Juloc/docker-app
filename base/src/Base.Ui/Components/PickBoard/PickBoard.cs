using System.Globalization;

namespace Base.Ui;

/// <summary>One example line of a <see cref="PickTile"/>: a round letter of who it is from (<see cref="Avatar"/>), the line itself and a short time, already written.</summary>
public sealed record PickExample(string Who, int Cat, string Title, string When);

/// <summary>
/// One tile of a <see cref="PickBoard"/>: a symbol in a category colour, a title, a figure with where it goes (or an empty word), a few examples and a switch. The whole tile is a link
/// (<see cref="Href"/>) or a submit button (<see cref="SubmitName"/>, of the form <see cref="FormId"/>); the switch is a check box of its own on top of it, sent with that form.
/// </summary>
public sealed record PickTile(string Title, string Icon, int Cat)
{
    public string? Href { get; init; }
    public string? SubmitName { get; init; }
    public string? SubmitValue { get; init; }
    public string? FormId { get; init; }

    /// <summary>The name of the check box of the switch; null: the tile has none.</summary>
    public string? SwitchName { get; init; }
    public string SwitchValue { get; init; } = "";
    public bool On { get; init; } = true;
    public string SwitchLabel { get; init; } = "";

    /// <summary>The figure in large writing (already written); null: <see cref="Empty"/> stands in its place.</summary>
    public string? Figure { get; init; }
    /// <summary>A small note after the figure ("of 3,000").</summary>
    public string? FigureNote { get; init; }
    /// <summary>What the figure counts while the tile is on, a whole number: <c>PickBoard.js</c> adds them into the elements with <c>data-pick-sum</c>.</summary>
    public int Count { get; init; }
    /// <summary>A word the figures of some tiles are also added up under (<c>[data-pick-sum="word"]</c>), such as "trash".</summary>
    public string? Mark { get; init; }
    public string? Target { get; init; }
    public string? TargetIcon { get; init; }
    public string? Empty { get; init; }
    public string? EmptyIcon { get; init; }
    /// <summary>The empty word tells of something done (in the colour of success).</summary>
    public bool Good { get; init; }
    public IReadOnlyList<PickExample> Examples { get; init; } = [];
    /// <summary>The line under the examples when there are more than those ("See all 198", already written): the last example is cut then, so a part shows that it is a part. The tile itself is the link. Null: these are all.</summary>
    public string? All { get; init; }
}

/// <summary>
/// Tiles to choose from, each with a switch (<c>new PickBoard("tidy.board", tiles)</c>, decision 990). On a wide screen all of them stand on one screen: the board takes the height that is left under the page's head, three columns
/// (four with more than six tiles), and the examples of a tile are as many as fit; what is not shown is told (<see cref="PickTile.All"/>). On a narrow screen every tile is one low row. Without script the switches are check boxes of the form around the board;
/// with it <c>PickBoard.js</c> adds the counts of the tiles that are on into <c>[data-pick-sum]</c> and writes the addresses of <c>[data-pick-keep]</c> links with what is off (<c>off=a,b</c>).
/// </summary>
public sealed class PickBoard(string labelKey, IReadOnlyList<PickTile> tiles) : IComponent
{
    /// <summary>The page is the screen: the board takes the height left under the page's head (only for a page whose content is the board; its SumBar floats over the padding under it).</summary>
    public bool Fill { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/PickBoard.css");
        h.Use("c/PickBoard.js");
        h.Open(Tag.BPickBoard); h.Set(Attr.Role, "region"); h.Class("tboard"u8); h.Class(tiles.Count > 6 ? "four"u8 : "three"u8); if (Fill) h.Class("fill"u8); h.AttrT(Attr.AriaLabel, labelKey);
        foreach (var t in tiles) Tile(ref h, t);
        h.Close(Tag.BPickBoard);
    }

    private static readonly Attr DataCount = Attr.Data("count"), DataCat = Attr.Data("cat");

    private static void Tile(ref Html h, PickTile t)
    {
        h.Open(Tag.Div); h.Class("tboard-tile"u8); if (t.SwitchName is not null && !t.On) h.Class("off"u8);
        h.Set(DataCount, t.Count.ToString(CultureInfo.InvariantCulture)); if (t.Mark is not null) h.Set(Attr.Data("mark"), t.Mark);
        var link = t.Href is not null;
        var button = !link && t.SubmitName is not null;
        var tag = link ? Tag.A : button ? Tag.Button : Tag.Div;
        h.Open(tag); h.Class("tboard-open"u8);
        if (link) h.Set(Attr.Href, t.Href!);
        if (button)
        {
            h.Set(Attr.Type, "submit"); h.Set(Attr.NameOf, t.SubmitName!); h.Set(Attr.Value, t.SubmitValue ?? "");
            if (t.FormId is not null) h.Set(Attr.FormId, t.FormId);
        }
        h.Open(Tag.Span); h.Class("tboard-top"u8);
        h.Open(Tag.Span); h.Class("tboard-sym"u8); h.Set(DataCat, t.Cat.ToString(CultureInfo.InvariantCulture)); Icon.Write(ref h, t.Icon); h.Close(Tag.Span);
        h.Open(Tag.B); h.Text(t.Title); h.Close(Tag.B);
        h.Close(Tag.Span);
        if (t.Figure is { } figure)
        {
            h.Open(Tag.Span); h.Class("tboard-mid"u8);
            h.Open(Tag.Span); h.Class("tboard-figure"u8); h.Text(figure);
            if (t.FigureNote is { } note) { h.Gap(); h.Open(Tag.Span); h.Class("tboard-note"u8); h.Text(note); h.Close(Tag.Span); }
            h.Close(Tag.Span);
            if (t.Target is { } target)
            {
                h.Gap(); h.Open(Tag.Span); h.Class("tboard-to"u8); if (t.TargetIcon is { } icon) Icon.WriteSmall(ref h, icon); h.Text(target); h.Close(Tag.Span);
            }
            h.Close(Tag.Span);
        }
        else
        {
            h.Open(Tag.Span); h.Class("tboard-mid"u8); h.Class("none"u8); if (t.Good) h.Class("good"u8);
            if (t.EmptyIcon is { } icon) Icon.WriteSmall(ref h, icon);
            h.Text(t.Empty ?? "");
            h.Close(Tag.Span);
        }
        if (t.Examples.Count > 0)
        {
            h.Open(Tag.Span); h.Class("tboard-room"u8); if (t.All is not null) h.Class("more"u8);
            h.Open(Tag.Span); h.Class("tboard-examples"u8);
            foreach (var e in t.Examples)
            {
                h.Open(Tag.Span); h.Class("tboard-example"u8);
                new Avatar(e.Who) { Cat = e.Cat, Size = AvatarSize.Row }.Write(ref h);
                h.Open(Tag.Span); h.Class("tboard-line"u8); h.Text(e.Title); h.Close(Tag.Span);
                h.Open(Tag.Span); h.Class("tboard-when"u8); h.Text(e.When); h.Close(Tag.Span);
                h.Close(Tag.Span);
            }
            h.Close(Tag.Span);
            if (t.All is { } all) { h.Gap(); h.Open(Tag.Span); h.Class("tboard-all"u8); h.Text(all); Icon.WriteSmall(ref h, Ic.Right); h.Close(Tag.Span); }
            h.Close(Tag.Span);
        }
        h.Close(tag);
        if (t.SwitchName is { } name)
        {
            h.Open(Tag.Label); h.Class("switch"u8); h.Class("bare"u8); h.Class("tboard-switch"u8);
            h.Open(Tag.Input); h.Set(Attr.Type, "checkbox"); h.Set(Attr.Role, "switch"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, t.SwitchValue);
            if (t.On) h.Flag(Attr.Checked);
            if (t.FormId is not null) h.Set(Attr.FormId, t.FormId);
            h.Set(Attr.AriaLabel, t.SwitchLabel);
            h.Open(Tag.Span); h.Class("sw"u8); h.Close(Tag.Span);
            h.Close(Tag.Label);
        }
        h.Close(Tag.Div);
    }
}
