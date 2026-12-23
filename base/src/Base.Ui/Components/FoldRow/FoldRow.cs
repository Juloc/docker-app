using System.Globalization;

namespace Base.Ui;

/// <summary>
/// One row of a slim form (decision 946): an icon (or a colour mark), a small label, the current value in stronger text and a chevron; a tap opens its fields under it. It is the browser's own <c>details</c>, so it works without
/// script and a screen reader reads a normal disclosure. A row whose field was wrong after a refused post (<see cref="State"/> and <see cref="Names"/>) is open and says so in its head. The value is the server's words
/// (<see cref="Value"/>); with <see cref="Live"/> a small script keeps it in step with the fields while the person types, with words taken from the fields' own labels. Put the rows of a form in one <see cref="FoldRows"/>.
/// </summary>
public sealed class FoldRow(string labelKey, params IComponent[] fields) : IComponent
{
    /// <summary>The name of the icon at the left; ignored when the row has a colour mark.</summary>
    public string? Icon { get; init; }

    /// <summary>The colour mark of a category (0 to 9) instead of an icon.</summary>
    public int? Cat { get; init; }

    /// <summary>A free colour of data as <c>#rrggbb</c>, drawn with the presentation attributes of an SVG as a calendar's free colour is (never a <c>style</c>, SEC-02); anything else is ignored.</summary>
    public string? Colour { get; init; }

    /// <summary>The current value in words, in the reader's language (data); null or empty shows the quiet word <see cref="EmptyKey"/>.</summary>
    public string? Value { get; init; }

    public string EmptyKey { get; init; } = "foldrow.add";

    /// <summary>The row is open although nothing is wrong.</summary>
    public bool Open { get; init; }

    /// <summary>The state of the form and the names of the fields of this row: an error at one of them opens the row.</summary>
    public FormState? State { get; init; }

    public string[] Names { get; init; } = [];

    /// <summary>The value in the head follows the fields while they are changed (text, select, several selects, switch, check, radios).</summary>
    public bool Live { get; init; }

    private bool Wrong()
    {
        if (State is { } s)
            foreach (var name in Names)
                if (s.Error(name) is not null) return true;
        return false;
    }

    private string? Hex => Colour is { Length: 7 } c && c[0] == '#' && c.AsSpan(1).IndexOfAnyExcept("0123456789abcdefABCDEF") < 0 ? c.ToLowerInvariant() : null;

    public void Write(ref Html h)
    {
        h.Use("c/FoldRow.css");
        var wrong = Wrong();
        if (Live)
        {
            h.Use("c/FoldRow.js");
            h.Open(Tag.BFoldRow); h.AttrT(Attr.Data("none"), EmptyKey);
        }
        h.Open(Tag.Details); h.Class("fr"u8); if (wrong) h.Class("invalid"u8); if (Open || wrong) h.Flag(Attr.Open);
        h.Open(Tag.Summary);
        h.Open(Tag.Span); h.Class("fr-i"u8); h.Set(Attr.AriaHidden, "true"); Mark(ref h); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("fr-g"u8);
        h.Open(Tag.Span); h.Class("fr-l"u8); h.T(labelKey);
        if (wrong)
        {
            h.Open(Tag.Span); h.Class("fr-bad"u8); Base.Ui.Icon.Write(ref h, Ic.Alert); h.T("foldrow.check"); h.Close(Tag.Span);
        }
        h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("fr-v"u8);
        if (string.IsNullOrWhiteSpace(Value)) { h.Class("none"u8); h.T(EmptyKey); }
        else h.Text(Value);
        h.Close(Tag.Span);
        h.Close(Tag.Span);
        Base.Ui.Icon.Write(ref h, Ic.Down, "fr-c");
        h.Close(Tag.Summary);
        h.Open(Tag.Div); h.Class("fr-b"u8);
        foreach (var field in fields) field.Write(ref h);
        h.Close(Tag.Div);
        h.Close(Tag.Details);
        if (Live) h.Close(Tag.BFoldRow);
    }

    private void Mark(ref Html h)
    {
        if (Hex is { } hex)
        {
            h.Open(Tag.Svg); h.Class("fr-dot"u8); h.Set(Attr.Viewbox, "0 0 16 16"); h.Set(Attr.Focusable, "false");
            h.Open(Tag.Circle); h.Set(Attr.Cx, "8"); h.Set(Attr.Cy, "8"); h.Set(Attr.R, "8"); h.Set(Attr.Fill, hex); h.Close(Tag.Circle);
            h.Close(Tag.Svg);
        }
        else if (Cat is { } cat)
        {
            h.Open(Tag.I); h.Class("fr-dot"u8); h.Class("cat-" + Math.Clamp(cat, 0, 9).ToString(CultureInfo.InvariantCulture)); h.Close(Tag.I);
        }
        else if (Icon is { Length: > 0 } icon) Base.Ui.Icon.Write(ref h, icon);
    }
}

/// <summary>The rows of a form as one group with even gaps (decision 946). For two columns from 900 px put two groups into a <see cref="DialogCols"/> with <see cref="DialogCols.LateColumns"/>.</summary>
public sealed class FoldRows(params IComponent[] rows) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/FoldRow.css");
        h.Open(Tag.Div); h.Class("fr-list"u8);
        foreach (var row in rows) row.Write(ref h);
        h.Close(Tag.Div);
    }
}
