namespace Base.Ui;

/// <summary>A tile of <see cref="ChoiceTiles"/>: the value it posts, its title and the sentence under it (both text keys).</summary>
public readonly record struct Tile(string Value, string TitleKey, string? LineKey = null);

/// <summary>
/// Two to four tiles with a title and a line, one chosen (<c>choiceTiles()</c> of 0.x): a bigger choice than the segmented one, for options that each need a sentence. Real radio buttons in a radio group, so the
/// arrow keys and screen readers work and the form posts the value with no script. The value is what the person entered after a failed post, else <paramref name="start"/>; a wrong choice shows its error under the tiles like every other control (FORM-02).
/// </summary>
public sealed class ChoiceTiles(string name, string labelKey, FormState state, Tile[] tiles, string start = "") : IComponent
{
    public void Write(ref Html h)
    {
        if (tiles.Length is < 2 or > 4) throw new ArgumentException("Choice tiles are two to four.", nameof(tiles));
        var chosen = state.ValueIn(h.FormId, name, start);
        var error = state.Error(name);
        var id = "f-" + name;
        FieldFrame.Begin(ref h, error);
        h.Open(Tag.Span); h.Class("field-label"u8); h.T(labelKey); h.Close(Tag.Span);
        h.Open(Tag.Div); h.Class("choices"u8); h.Set(Attr.Role, "radiogroup"); h.AttrT(Attr.AriaLabel, labelKey);
        FieldFrame.Described(ref h, id, null, error);
        for (var i = 0; i < tiles.Length; i++)
        {
            ref readonly var t = ref tiles[i];
            h.Open(Tag.Label); h.Class("choice"u8);
            h.Open(Tag.Input); h.Set(Attr.Type, "radio"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, t.Value); if (t.Value == chosen) h.Flag(Attr.Checked); state.WhenAttr(ref h, name, t.Value);
            if (i == 0 && error is not null && state.ClaimFocus()) h.Flag(Attr.Autofocus);
            h.Open(Tag.Span); h.Class("choice-title"u8); h.T(t.TitleKey); h.Close(Tag.Span);
            if (t.LineKey is not null) { h.Open(Tag.Span); h.Class("choice-line"u8); h.T(t.LineKey); h.Close(Tag.Span); }
            h.Close(Tag.Label);
        }
        h.Close(Tag.Div);
        FieldFrame.End(ref h, id, null, error);
    }
}
