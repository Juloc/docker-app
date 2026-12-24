namespace Base.Ui;

/// <summary>
/// A value in the head of an item (the figure at the right of the head row) that is itself a text field, tapped to edit. The head stands outside the form, so the input names it with
/// <c>form="…"</c> (<see cref="FormId"/>). Two components come from it: <see cref="Input"/> goes into the head's end slot (it also fits the end slot of a <see cref="ListRow"/>), and
/// <see cref="Note"/> goes under the head with the hint and the error in words (FORM-02). The value is what the person entered when the page answers a failed post, else the starting value;
/// the first wrong field asks for the focus. It has no script and no dependency on a row or a page pattern.
/// </summary>
public sealed class HeadField
{
    private readonly string _name, _labelKey, _start;
    private readonly FormState _state;
    private string? _id;

    /// <param name="name">The name of the field in the post.</param>
    /// <param name="labelKey">The text key of the label (for screen readers; the head shows what the value is).</param>
    /// <param name="state">The state of the form (<c>Page.Form</c>).</param>
    /// <param name="start">The value shown when nothing was entered yet.</param>
    public HeadField(string name, string labelKey, FormState state, string start = "")
    {
        _name = name; _labelKey = labelKey; _state = state; _start = start;
    }

    /// <summary>The id of the form the input belongs to (written as <c>form="…"</c>, because the head stands outside the form). Null: the input is in a form around it.</summary>
    public string? FormId { get; init; }

    /// <summary>The id of the input; default <c>f-&lt;name&gt;</c>. The hint and the error refer to it (<c>-hint</c>, <c>-error</c>).</summary>
    public string Id { get => _id ?? "f-" + _name; init => _id = value; }

    /// <summary>The text key of the hint line under the head, or null for none.</summary>
    public string? HintKey { get; init; }

    /// <summary>Plain text after the input on the same line (a currency sign), never wrapping; empty for none.</summary>
    public string Suffix { get; init; } = "";

    public string? Inputmode { get; init; }
    public string? Autocomplete { get; init; }
    public bool Required { get; init; }
    public int MaxLength { get; init; }

    /// <summary>The input with its label (for screen readers only) and the suffix: for the end slot of a head or a row.</summary>
    public IComponent Input => new InputPart(this);

    /// <summary>The hint line and the error line under the head, with the ids the input refers to; writes nothing when there is neither.</summary>
    public IComponent Note => new NotePart(this);

    private sealed class InputPart(HeadField f) : IComponent
    {
        public void Write(ref Html h)
        {
            var error = f._state.Error(f._name);
            var id = f.Id;
            h.Open(Tag.Span); h.Class("head-field"u8); if (error is not null) h.Class("invalid"u8);
            h.Open(Tag.Label); h.Class("sr-only"u8); h.Set(Attr.For, id); h.T(f._labelKey); h.Close(Tag.Label);
            h.Open(Tag.Input); h.Class("head-field-input"u8);
            h.Set(Attr.Id, id); h.Set(Attr.NameOf, f._name); h.Set(Attr.Type, "text");
            if (f.FormId is not null) h.Set(Attr.FormId, f.FormId);
            h.Set(Attr.Value, f._state.ValueIn(f.FormId ?? h.FormId, f._name, f._start));
            if (f.Autocomplete is not null) h.Set(Attr.Autocomplete, f.Autocomplete);
            if (f.Inputmode is not null) h.Set(Attr.Inputmode, f.Inputmode);
            if (f.Required) h.Flag(Attr.Required);
            if (error is not null && f._state.ClaimFocus()) h.Flag(Attr.Autofocus);
            if (f.MaxLength > 0) h.Set(Attr.Maxlength, f.MaxLength.ToString(System.Globalization.CultureInfo.InvariantCulture));
            FieldFrame.Described(ref h, id, f.HintKey, error);
            h.Close(Tag.Input);
            if (f.Suffix.Length > 0) { h.Open(Tag.Span); h.Class("head-field-suffix"u8); h.Text(f.Suffix); h.Close(Tag.Span); }
            h.Close(Tag.Span);
        }
    }

    private sealed class NotePart(HeadField f) : IComponent
    {
        public void Write(ref Html h)
        {
            var error = f._state.Error(f._name);
            if (f.HintKey is null && error is null) return;
            var id = f.Id;
            h.Open(Tag.Div); h.Class("head-field-note"u8);      // its own place under the head, apart from what follows
            if (f.HintKey is not null) { h.Open(Tag.P); h.Class("field-hint"u8); h.Set(Attr.Id, id + "-hint"); h.T(f.HintKey); h.Close(Tag.P); }
            if (error is not null)
            {
                var key = "form.error." + error;
                if (!h.Texts.Has(key)) key = "form.error.invalid";
                h.Open(Tag.P); h.Class("field-error"u8); h.Set(Attr.Id, id + "-error"); Icon.WriteSmall(ref h, Ic.Alert);
                h.Open(Tag.Span); h.T(key); h.Close(Tag.Span);
                h.Close(Tag.P);
            }
            h.Close(Tag.Div);
        }
    }
}
