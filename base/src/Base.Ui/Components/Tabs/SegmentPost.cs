namespace Base.Ui;

/// <summary>One choice of a <see cref="SegmentPost"/>: what it posts, its words and icon, and whether it is the chosen one.</summary>
public sealed record SegmentKey(string Value, string Text, string? IconName = null, bool On = false);

/// <summary>
/// A segmented choice whose parts are submit buttons of the form <paramref name="formId"/> (decision 990): a press posts <paramref name="name"/> with the part's value and the page is written again, with or without script.
/// The chosen part is marked (<c>aria-pressed</c>). For a choice that does something at once; <c>FormSegmented</c> is for a choice a form saves later.
/// </summary>
public sealed class SegmentPost(string name, string labelKey, string? formId, IReadOnlyList<SegmentKey> keys) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/SegmentPost.css");
        h.Open(Tag.Div); h.Class("seg-post"u8); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, labelKey);
        foreach (var k in keys)
        {
            h.Open(Tag.Button); h.Set(Attr.Type, "submit"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, k.Value);
            if (formId is not null) h.Set(Attr.FormId, formId);
            h.Set(Attr.AriaPressed, k.On ? "true" : "false");
            if (k.IconName is { } icon) Icon.WriteSmall(ref h, icon);
            h.Open(Tag.Span); h.Text(k.Text); h.Close(Tag.Span);
            h.Close(Tag.Button);
        }
        h.Close(Tag.Div);
    }
}
