namespace Base.Ui;

/// <summary>
/// A text field whose recognised words an app's script can mark, with an optional row for chips under it (decision 844; made for To-Do's quick add and its add row, which then need no CSS of their own).
/// The field is a plain <c>input</c> (<see cref="Rows"/> = 1) or <c>textarea</c> that posts under <c>name</c> and works without script. With script (<c>&lt;b-marked&gt;</c>, MarkedField.js) a quiet
/// highlight is painted UNDER the typed words: the script keeps an <c>aria-hidden</c> mirror of the text behind the field (same font, padding and line height; text set with <c>textContent</c> only)
/// and asks the app which words to mark. The field's own text, caret and placeholder are never hidden, and a field nobody listens to looks and behaves like a plain one.
/// <para>
/// The script protocol (one sample, in the app's script): <c>field.addEventListener('marks', (e) =&gt; { for (const m of e.detail.text.matchAll(/#\S+/g)) e.detail.marks.push({ from: m.index, length: m[0].length }); });</c>
/// The event <c>marks</c> (a <c>CustomEvent</c>, bubbles, not cancelable) is fired on the field after every <c>input</c> and once at the start; <c>detail = { text, marks: [] }</c>. A listener pushes
/// <c>{ from, length }</c> ranges (character positions in <c>text</c>) into <c>detail.marks</c> synchronously; the base paints them (ranges out of the text are cut, overlaps and empty ranges dropped).
/// An app that sets <c>field.value</c> from script dispatches <c>input</c> afterwards, as for any field.
/// </para>
/// <para>
/// <see cref="Chips"/> writes an empty row under the field (<c>div.chips.mf-chips</c>, hidden while empty, wraps on a phone too). The app's script fills it with the base's <c>button.chip</c> buttons
/// (<c>type="button"</c>, class <c>on</c> for a chosen one) and keeps it in step with the marks; the base writes nothing into it.
/// </para>
/// </summary>
/// <param name="name">The name of the field in the post.</param>
/// <param name="labelKey">The text key of the label; it is for screen readers only (visually hidden).</param>
/// <param name="state">The state of the form (<c>Page.Form</c>) like every field of the base: after a failed post the entered text is written back and the error stands under the field in words (FORM-02), the field marked <c>aria-invalid</c>. Null: a first visit.</param>
public sealed class MarkedField(string name, string labelKey, FormState? state = null) : IComponent
{
    private readonly FormState _state = state ?? FormState.Empty;
    private string? _id;

    /// <summary>The lines of the field: 1 (default) is an <c>input</c>, more is a <c>textarea</c> of that many lines.</summary>
    public int Rows { get; init; } = 1;

    /// <summary>One line that grows with what is written, also over several lines (a <c>textarea</c>); <see cref="Rows"/> does not count (decision 1031).</summary>
    public bool Grows { get; init; }

    /// <summary>The key that sends, at the end of the line beside the field (an icon-only <see cref="Button"/>), or null: it stands elsewhere in the form (decision 1031).</summary>
    public IComponent? Send { get; init; }

    /// <summary>The id of the field (the label points at it); default <c>f-&lt;name&gt;</c>. Give each field its own on a page that holds two (a sheet and a row).</summary>
    public string Id { get => _id ?? "f-" + name; init => _id = value; }

    /// <summary>The text key of the placeholder, or null for none.</summary>
    public string? PlaceholderKey { get; init; }

    /// <summary>The most characters the field takes; 0 for no limit.</summary>
    public int MaxLength { get; init; }

    public bool Required { get; init; }

    /// <summary>Write an empty chip row under the field for the app's script to fill.</summary>
    public bool Chips { get; init; }

    public void Write(ref Html h)
    {
        var area = Rows > 1 || Grows;
        var error = _state.Error(name);
        h.Use("c/MarkedField.js");
        h.Open(Tag.BMarked); h.Class("marked-field"u8); h.Class("field"u8); if (error is not null) h.Class("invalid"u8);
        h.Open(Tag.Label); h.Class("sr-only"u8); h.Set(Attr.For, Id); h.T(labelKey); h.Close(Tag.Label);
        if (Send is not null) { h.Open(Tag.Div); h.Class("mf-line"u8); }
        h.Open(Tag.Div); h.Class("mf-box"u8); if (Grows) h.Class("grows"u8);
        h.Open(Tag.Div); h.Class("mf-mirror"u8); h.Set(Attr.AriaHidden, "true"); h.Close(Tag.Div);      // where the marks are painted: it stands from the start (decision 878)
        h.Open(area ? Tag.Textarea : Tag.Input); h.Class("mf-input"u8);
        h.Set(Attr.Id, Id); h.Set(Attr.NameOf, name);
        if (area) h.Set(Attr.Rows, (Grows ? 1 : Rows).ToString(System.Globalization.CultureInfo.InvariantCulture)); else h.Set(Attr.Type, "text");
        if (PlaceholderKey is not null) h.AttrT(Attr.Placeholder, PlaceholderKey);
        h.Set(Attr.Autocomplete, "off");
        if (Required) h.Flag(Attr.Required);
        if (MaxLength > 0) h.Set(Attr.Maxlength, MaxLength.ToString(System.Globalization.CultureInfo.InvariantCulture));
        FieldFrame.Described(ref h, Id, null, error);
        if (error is not null && _state.ClaimFocus()) h.Flag(Attr.Autofocus);
        var value = _state.ValueIn(h.FormId, name);
        if (area) { h.Text("\n"); h.Text(value); } else if (value.Length > 0) h.Set(Attr.Value, value);
        h.Close(area ? Tag.Textarea : Tag.Input);
        h.Close(Tag.Div);
        if (Send is not null) { Send.Write(ref h); h.Close(Tag.Div); }
        if (error is not null)
        {
            var key = "form.error." + error;
            if (!h.Texts.Has(key)) key = "form.error.invalid";
            h.Open(Tag.P); h.Class("field-error"u8); h.Set(Attr.Id, Id + "-error"); Icon.WriteSmall(ref h, Ic.Alert);
            h.Open(Tag.Span); h.T(key); h.Close(Tag.Span);
            h.Close(Tag.P);
        }
        if (Chips) { h.Open(Tag.Div); h.Class("chips"u8); h.Class("mf-chips"u8); h.Close(Tag.Div); }
        h.Close(Tag.BMarked);
    }
}
