namespace Base.Ui;

/// <summary>
/// A range of two days in ONE field with ONE calendar (owner, 19 Dec: "it should not open both, rather a range selector"): the label above, then a single field that shows "any", "1 – 30 Dec 2026" or
/// "1 Dec 2026 – 5 Jan 2027" (in the language of the page) with a calendar icon. The first press in the calendar is the start, the second the end (an end before the start swaps), the days between show as a
/// set-in band and a hover previews it. It is the date picker's own element (<c>b-date</c> with <c>data-range</c>, <c>DatePicker.js</c>), so nothing is built twice: the two real <c>input type=date</c> stay in the form
/// under their own names (ISO, <c>yyyy-mm-dd</c>), so an address and a server read them as before; without script the two native date fields stand side by side.
/// </summary>
/// <param name="fromName">The name of the first day in the address (<c>due_from</c>).</param>
/// <param name="toName">The name of the last day in the address (<c>due_to</c>).</param>
/// <param name="labelKey">The label above the field (a text key).</param>
/// <param name="from">The first day, ISO or empty.</param>
/// <param name="to">The last day, ISO or empty.</param>
public sealed class DateRange(string fromName, string toName, string labelKey, string from = "", string to = "") : IComponent
{
    private static readonly Attr DataIcons = Attr.Data("icons"), DataPack = Attr.Data("pack"), DataPrev = Attr.Data("prev"), DataNext = Attr.Data("next"), DataClear = Attr.Data("clear"), DataEmpty = Attr.Data("empty"), DataRange = Attr.Data("range"), DataPrefix = Attr.Data("prefix");

    /// <summary>The id of the first input (the button of the script takes it, so the label names the field).</summary>
    public string? Id { get; init; }

    /// <summary>The label stands inside the field ("Due: any") instead of above it: with script the field writes it before its value and the label element is only for a screen reader; without script the label stays above.</summary>
    public bool LabelInside { get; init; }

    internal static void OpenPicker(ref Html h, string emptyKey, bool range)
    {
        h.Use("c/DatePicker.js");
        h.Open(Tag.BDate); h.Class("bd"u8); h.Set(DataIcons, h.Icons.File);
        if (range) h.Flag(DataRange);
        if (h.Icons.Filled) h.Set(DataPack, "filled");
        h.AttrT(DataPrev, "datepicker.prev"); h.AttrT(DataNext, "datepicker.next"); h.AttrT(DataClear, "datepicker.clear");
        h.AttrT(DataEmpty, emptyKey);
    }

    public void Write(ref Html h)
    {
        var id = Id ?? "f-" + fromName;
        FieldFrame.Begin(ref h, null);
        h.Open(Tag.Label); if (LabelInside) h.Class("in-label"u8); h.Set(Attr.For, id); h.T(labelKey); h.Close(Tag.Label);
        OpenPicker(ref h, "datepicker.any", true);
        if (LabelInside) h.AttrT(DataPrefix, labelKey);
        h.Open(Tag.Input); h.Class("input"u8); h.Set(Attr.Id, id); h.Set(Attr.NameOf, fromName); h.Set(Attr.Type, "date"); h.Set(Attr.Value, from); h.AttrT(Attr.AriaLabel, "filterbar.range_from"); h.Close(Tag.Input);
        h.Open(Tag.Span); h.Class("bd-dash"u8); h.Set(Attr.AriaHidden, "true"); h.Text("–"); h.Close(Tag.Span);
        h.Open(Tag.Input); h.Class("input"u8); h.Set(Attr.Id, id + "-to"); h.Set(Attr.NameOf, toName); h.Set(Attr.Type, "date"); h.Set(Attr.Value, to); h.AttrT(Attr.AriaLabel, "filterbar.range_to"); h.Close(Tag.Input);
        h.Close(Tag.BDate);
        FieldFrame.End(ref h, id, null, null);
    }
}
