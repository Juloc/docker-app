using System.Globalization;

namespace Base.Ui;

/// <summary><c>Small</c> is a card among others (<see cref="ColorCardGrid"/>); <c>Large</c> is the head of the thing's own page; <c>Compact</c> is a large one that becomes a short head below 1200 px.</summary>
public enum ColorCardSize { Small, Large, Compact }

/// <summary>A few words on a card with their symbol: how the thing stands.</summary>
public sealed record ColorState(string Icon, IComponent Words);

/// <summary>What keeps a thing from working, as a white label on its card that leads where it is put right. <see cref="Beside"/>: on a phone it stands beside the figure and adds no height.</summary>
public sealed record ColorNote(string Icon, IComponent Words, string Href)
{
    public bool Beside { get; init; }
}

/// <summary>
/// A thing as one coloured surface with white writing (an account, a loyalty card, a storage place, a device): a plate at the top left and keys, a sign or a state at the right, the name, one large figure, up to two facts in a line
/// at the foot. <see cref="Color"/> is a class of the app that sets <c>--card-color</c> (or a category, <c>cat-0</c> to <c>cat-9</c>); the part caps its lightness so the words stay readable, in light and dark alike.
/// With <see cref="Href"/> the name is a link over the whole card; keys, notes and links in the foot stay usable above it.
/// </summary>
public sealed class ColorCard(string name) : IComponent
{
    public string? Color { get; init; }

    /// <summary>Classes of the app, written first, for what only the app needs.</summary>
    public string? Class { get; init; }

    public ColorCardSize Size { get; init; }
    public string? Href { get; init; }

    /// <summary>The thing is left out or switched off: the colour is greyed.</summary>
    public bool Off { get; init; }

    /// <summary>The plate at the top left (<see cref="ColorPlate"/>).</summary>
    public IComponent? Plate { get; init; }

    /// <summary>The sign at the top right of a large card (<see cref="ColorSign"/>).</summary>
    public IComponent? Sign { get; init; }

    /// <summary>Keys at the top right, above the link of the card (a <see cref="TickButton"/>).</summary>
    public IComponent? Keys { get; init; }

    /// <summary>How the thing stands, at the top right.</summary>
    public ColorState? State { get; init; }

    public ColorNote? Note { get; init; }

    /// <summary>A key after the name of a large card (rename).</summary>
    public IComponent? NameKey { get; init; }

    /// <summary>A large card: the name takes as many lines as it needs.</summary>
    public bool NameWraps { get; init; }

    /// <summary>What the figure is, over it.</summary>
    public IComponent? Label { get; init; }

    public IComponent? Figure { get; init; }

    /// <summary>A line under the figure.</summary>
    public IComponent? Line { get; init; }

    /// <summary>The line at the foot, left and right. With neither there is no foot.</summary>
    public IComponent? Foot { get; init; }

    public IComponent? Tail { get; init; }

    /// <summary>What the app adds under all of this, each a row of the card.</summary>
    public IReadOnlyList<IComponent> Extra { get; init; } = [];

    /// <summary>The name of the card as a part of the page that a post swaps (<see cref="Swap"/>).</summary>
    public string? SwapPart { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/ColorCard.css");
        h.Open(Tag.Section); if (Class is not null) h.Class(Class); h.Class("color-card"u8); if (Color is not null) h.Class(Color);
        if (Size != ColorCardSize.Small) h.Class("colc-big"u8); if (Size == ColorCardSize.Compact) h.Class("colc-compact"u8); if (Off) h.Class("colc-off"u8);
        if (SwapPart is not null) h.Set(Swap.PartAttr, SwapPart);
        h.Open(Tag.Div); h.Class("colc-top"u8);
        Plate?.Write(ref h);
        Sign?.Write(ref h);
        if (Keys is not null) { h.Open(Tag.Div); h.Class("colc-keys"u8); Keys.Write(ref h); h.Close(Tag.Div); }
        if (State is { } s) { h.Open(Tag.Span); h.Class("colc-state"u8); Icon.WriteSmall(ref h, s.Icon); h.Open(Tag.Span); s.Words.Write(ref h); h.Close(Tag.Span); h.Close(Tag.Span); }
        h.Close(Tag.Div);
        if (Note is { } note)
        {
            h.Open(Tag.A); h.Class("colc-note"u8); if (note.Beside) h.Class("colc-beside"u8); h.Set(Attr.Href, note.Href); Icon.WriteSmall(ref h, note.Icon);
            h.Open(Tag.Span); note.Words.Write(ref h); h.Close(Tag.Span); h.Close(Tag.A);
        }
        if (Href is not null) { h.Open(Tag.A); h.Class("colc-name"u8); h.Set(Attr.Href, Href); h.Text(name); h.Close(Tag.A); }
        else
        {
            h.Open(Tag.H2); h.Class("colc-name"u8); if (NameWraps) h.Class("colc-wrap"u8);
            if (NameKey is null) h.Text(name); else { h.Open(Tag.Span); h.Text(name); h.Close(Tag.Span); NameKey.Write(ref h); }
            h.Close(Tag.H2);
        }
        if (Label is not null) { h.Open(Tag.Span); h.Class("colc-label"u8); Label.Write(ref h); h.Close(Tag.Span); }
        if (Figure is not null) { h.Open(Tag.B); h.Class("colc-sum"u8); Figure.Write(ref h); h.Close(Tag.B); }
        if (Line is not null) { h.Open(Tag.Span); h.Class("colc-line"u8); Line.Write(ref h); h.Close(Tag.Span); }
        if (Foot is not null || Tail is not null)
        {
            h.Open(Tag.Div); h.Class("colc-foot"u8);
            h.Open(Tag.Span); Foot?.Write(ref h); h.Close(Tag.Span);
            if (Tail is not null) { h.Open(Tag.Span); h.Class("colc-tail"u8); Tail.Write(ref h); h.Close(Tag.Span); }
            h.Close(Tag.Div);
        }
        foreach (var more in Extra) more.Write(ref h);
        h.Close(Tag.Section);
    }
}

/// <summary>
/// The white plate with the sign of a thing: a short name in its colour (<see cref="Color"/>, as on <see cref="ColorCard"/>). <see cref="Small"/> is the plate of a row, of one width in every row.
/// With a <see cref="Picture"/> (an address the app serves) the large plate shows it before the sign and the small one shows it alone, with the whole name for a screen reader.
/// </summary>
public sealed class ColorPlate(string sign, string name) : IComponent
{
    public string? Color { get; init; }

    /// <summary>Classes of the app, written first.</summary>
    public string? Class { get; init; }

    public bool Small { get; init; }
    public string? Picture { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/ColorCard.css");
        h.Open(Tag.Span); if (Class is not null) h.Class(Class); h.Class("color-plate"u8); if (Small) h.Class("colc-small"u8); if (Picture is not null) h.Class("colc-pic"u8); if (Color is not null) h.Class(Color);
        h.Set(Attr.Title, name);
        if (Picture is not null)
        {
            var side = Small ? "28" : "26";
            h.Open(Tag.Img); h.Set(Attr.Src, Picture); h.Set(Attr.Alt, ""); h.Set(Attr.Width, side); h.Set(Attr.Height, side); h.Close(Tag.Img);
        }
        h.Open(Tag.Span);
        if (Picture is not null && Small) { h.Class("sr-only"u8); h.Text(name); } else h.Text(sign);
        h.Close(Tag.Span);
        h.Close(Tag.Span);
    }
}

/// <summary>The sign of a thing on a white tile at the top of its large card (<see cref="ColorCard.Sign"/>). With <see cref="Href"/> it is a link with a pencil on its corner; <see cref="LabelKey"/> names it then.</summary>
public sealed class ColorSign(Avatar mark) : IComponent
{
    public string? Href { get; init; }
    public string? LabelKey { get; init; }

    /// <summary>The link opens in a dialog over the page.</summary>
    public bool Dialog { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/ColorCard.css");
        var link = Href is not null;
        h.Open(link ? Tag.A : Tag.Span); h.Class("colc-sign"u8);
        if (link)
        {
            h.Set(Attr.Href, Href!);
            if (LabelKey is not null) { h.AttrT(Attr.AriaLabel, LabelKey); h.AttrT(Attr.Title, LabelKey); }
            if (Dialog) { h.Use("c/DialogHost.js"); h.Flag(Attr.DataDialog); }
        }
        mark.Write(ref h);
        if (link) { h.Open(Tag.Span); h.Class("colc-pen"u8); Icon.WriteSmall(ref h, Ic.Edit); h.Close(Tag.Span); }
        h.Close(link ? Tag.A : Tag.Span);
    }
}

/// <summary>
/// Cards (<see cref="ColorCard"/>, or an app's component that writes one) beside each other, as many as fit at 300 px (<see cref="CardGrid"/>); from 1700 px and from 2000 px of window as many columns as leave no card alone in the last row. Up to eight cards are tall on a screen of
/// 2000 by 1200 px or more.
/// </summary>
public sealed class ColorCardGrid(IReadOnlyList<IComponent> cards) : IComponent
{
    /// <summary>The columns from 1700 px.</summary>
    internal static int Columns(int n) => n <= 3 || n % 3 == 0 ? 3 : n % 4 != 1 ? 4 : 5;

    /// <summary>The columns from 2000 px: up to eight cards stand four beside each other, more of them five or six, whichever makes fewer rows and leaves no card alone.</summary>
    internal static int BigColumns(int n) => n <= 8 ? 4 : new[] { 6, 5 }.OrderBy(c => n % c == 1).ThenBy(c => (n + c - 1) / c).ThenBy(c => (c - n % c) % c).First();

    public void Write(ref Html h)
    {
        h.Use("c/CardColumns.css"); h.Use("c/ColorCard.css");
        h.Open(Tag.Div); h.Class("card-grid"u8); h.Class("color-cards"u8);
        h.Class("colc-w" + Columns(cards.Count).ToString(CultureInfo.InvariantCulture)); h.Class("colc-x" + BigColumns(cards.Count).ToString(CultureInfo.InvariantCulture));
        if (cards.Count <= 8) h.Class("colc-few"u8);
        foreach (var card in cards) card.Write(ref h);
        h.Close(Tag.Div);
    }
}
