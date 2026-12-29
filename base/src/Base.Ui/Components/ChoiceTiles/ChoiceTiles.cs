namespace Base.Ui;

/// <summary>A tile of <see cref="ChoiceTiles"/>: the value it posts, its title and the sentence under it (both text keys).</summary>
public readonly record struct Tile(string Value, string TitleKey, string? LineKey = null)
{
    /// <summary>An icon over the title (a name of <see cref="Ic"/>), in the tile's colour; null (the default): none.</summary>
    public string? Icon { get; init; }

    /// <summary>The category colour of the tile, 0 to 9 (taken modulo ten): of the icon and of the tint of the chosen tile; null (the default): the accent.</summary>
    public int? Cat { get; init; }
}

/// <summary>
/// Two to twelve tiles with a title and a line, one chosen (<c>choiceTiles()</c> of 0.x): a bigger choice than the segmented one, for options that each need a sentence. With an icon or a colour on a tile, or with more than four,
/// they are small tiles of a kind (the icon over the name, centred, the chosen one raised) in a grid that fits as many in a row as have room (decision 948). Real radio buttons in a radio group, so the
/// arrow keys and screen readers work and the form posts the value with no script. The value is what the person entered after a failed post, else <paramref name="start"/>; a wrong choice shows its error under the tiles like every other control (FORM-02).
/// </summary>
public sealed class ChoiceTiles(string name, string labelKey, FormState state, Tile[] tiles, string start = "") : IComponent
{
    /// <summary>One under another at every width: for three tiles with a sentence each, which would stand two and one with a hole beside the last. Not for tiles of a kind.</summary>
    public bool Stacked { get; init; }

    public void Write(ref Html h)
    {
        if (tiles.Length is < 2 or > 12) throw new ArgumentException("Choice tiles are two to twelve.", nameof(tiles));
        var kinds = tiles.Length > 4;
        foreach (var t in tiles) kinds |= t.Icon is not null || t.Cat is not null;
        if (kinds) h.Use("c/ChoiceKinds.css");
        var chosen = state.ValueIn(h.FormId, name, start);
        var error = state.Error(name);
        var id = "f-" + name;
        FieldFrame.Begin(ref h, error);
        h.Open(Tag.Span); h.Class("field-label"u8); h.T(labelKey); h.Close(Tag.Span);
        h.Open(Tag.Div); h.Class("choices"u8); if (kinds) h.Class("kinds"u8); else if (Stacked) h.Class("stacked"u8); h.Set(Attr.Role, "radiogroup"); h.AttrT(Attr.AriaLabel, labelKey);
        FieldFrame.Described(ref h, id, null, error);
        for (var i = 0; i < tiles.Length; i++)
        {
            ref readonly var t = ref tiles[i];
            h.Open(Tag.Label); h.Class("choice"u8); if (t.Cat is { } cat) h.Class(PartWords.Category(cat));
            h.Open(Tag.Input); h.Set(Attr.Type, "radio"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, t.Value); if (t.Value == chosen) h.Flag(Attr.Checked); state.WhenAttr(ref h, name, t.Value);
            if (i == 0 && error is not null && state.ClaimFocus()) h.Flag(Attr.Autofocus);
            if (t.Icon is not null) new Lead(t.Icon).Write(ref h);
            h.Open(Tag.Span); h.Class("choice-title"u8); h.T(t.TitleKey); h.Close(Tag.Span);
            if (t.LineKey is not null) { h.Open(Tag.Span); h.Class("choice-line"u8); h.T(t.LineKey); h.Close(Tag.Span); }
            h.Close(Tag.Label);
        }
        h.Close(Tag.Div);
        FieldFrame.End(ref h, id, null, error);
    }
}
