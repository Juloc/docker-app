using System.Globalization;

namespace Base.Ui;

/// <summary>
/// A range of two days in ONE field with ONE calendar (owner, 19 Dec: "it should not open both, rather a range selector"): the label above, then two texts to type into with one calendar key; in a filter bar a single button that shows "any", "1 – 30 Dec 2026" or
/// "1 Dec 2026 – 5 Jan 2027" (in the language of the page), whose calendar holds the two texts. The first press in the calendar is the start, the second the end (an end before the start swaps), the days between show as a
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
    private static readonly Attr DataIcons = Attr.Data("icons"), DataPack = Attr.Data("pack"), DataPrev = Attr.Data("prev"), DataNext = Attr.Data("next"), DataClear = Attr.Data("clear"), DataEmpty = Attr.Data("empty"), DataRange = Attr.Data("range"), DataPrefix = Attr.Data("prefix"), DataMonths = Attr.Data("months"), DataWords = Attr.Data("words"), DataLabel = Attr.Data("label");

    /// <summary>The id of the first input (the button of the script takes it, so the label names the field).</summary>
    public string? Id { get; init; }

    /// <summary>The label stands inside the field ("Due: any") instead of above it: with script the field writes it before its value and the label element is only for a screen reader; without script the label stays above.</summary>
    public bool LabelInside { get; init; }

    /// <summary>A field of a filter bar: the symbol in front, the name instead of "any" while nothing is chosen.</summary>
    internal FieldWords? Words { get; init; }

    // the words DatePicker.js needs only once the calendar is open or a text is no day, in ONE attribute and in the order of its WORDS
    private static readonly string[] WordKeys = ["datepicker.open", "datepicker.type", "datepicker.months", "datepicker.years", "datepicker.prev_year", "datepicker.next_year", "datepicker.prev_years", "datepicker.next_years",
        "datepicker.wrong", "datepicker.none", "datepicker.early", "datepicker.late", "datepicker.order", "datepicker.today"];

    internal static void OpenPicker(ref Html h, string emptyKey, bool range)
    {
        h.Use("c/DatePicker.js");
        h.Open(Tag.BDate); h.Class("bd"u8); h.Set(DataIcons, h.Icons.File);
        if (range) h.Flag(DataRange);
        if (h.Icons.Filled) h.Set(DataPack, "filled");
        h.AttrT(DataPrev, "datepicker.prev"); h.AttrT(DataNext, "datepicker.next"); h.AttrT(DataClear, "datepicker.clear");
        h.AttrT(DataEmpty, emptyKey);
        var words = new string[WordKeys.Length];
        for (var i = 0; i < words.Length; i++) words[i] = h.Plain(WordKeys[i]);
        h.Set(DataWords, string.Join('|', words));
        if (h.Texts.Language is not ("de" or "en")) h.Set(DataMonths, string.Join(',', h.Texts.Format.Months));      // the names the server wrote the day with, so a picked day reads the same
    }

    private static bool Numeric(TextSet set) => set.Language == "de";      // a day as 19.12.2026; every other language writes the month as a short name (19 Dec 2026)

    private static string Two(int n) => n.ToString("00", CultureInfo.InvariantCulture);

    private static string Number(int n) => n.ToString(CultureInfo.InvariantCulture);

    private static DateOnly? Parse(string value) => DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    internal static string Day(TextSet set, DateOnly d) => Numeric(set) ? Two(d.Day) + "." + Two(d.Month) + "." + Number(d.Year) : Number(d.Day) + " " + set.Format.Months[d.Month - 1] + " " + Number(d.Year);

    /// <summary>A day in few words ("Do, 24. Dez", "Thu, 24 Dec"; the year only when it is not <paramref name="year"/>), as DatePicker.js writes it for <c>data-day</c> (WhenRow).</summary>
    internal static string ShortDay(TextSet set, DateOnly d, int year) =>
        set.Format.Weekdays[((int)d.DayOfWeek + 6) % 7].TrimEnd('.') + ", " + Number(d.Day) + (Numeric(set) ? ". " : " ") + set.Format.Months[d.Month - 1].TrimEnd('.') + (d.Year == year ? "" : " " + Number(d.Year));

    /// <summary>The words of the field, the same as DatePicker.js writes them: a day, a range ("1 – 30 Dec 2026"), or "any"/"choose" (<paramref name="empty"/>) for none.</summary>
    internal static (string Text, bool None) Say(TextSet set, string from, string to, bool range, string empty)
    {
        var s = Parse(from);
        if (!range) return s is { } one ? (Day(set, one), false) : (empty, true);
        var e = Parse(to);
        if (s is null && e is null) return (empty, true);
        if (s is { } a && e is { } b)
        {
            if (a == b) return (Day(set, a), false);
            if (a.Year == b.Year && a.Month == b.Month) return (Numeric(set) ? Number(a.Day) + ".–" + Number(b.Day) + "." + Two(b.Month) + "." + Number(b.Year) : Number(a.Day) + " – " + Day(set, b), false);
        }
        return ((s is { } f ? Day(set, f) : "…") + " – " + (e is { } t ? Day(set, t) : "…"), false);
    }

    /// <summary>
    /// The field a person types into, with the key that opens the calendar, written finished (DatePicker.js only wires it); without script the stylesheet shows the native fields instead. The text has no name: only the native input is sent.
    /// </summary>
    internal static void WriteField(ref Html h, string from, string? to, string emptyKey, string? id, string? hintKey, string? error, string? toLabelKey = null)
    {
        Text(ref h, from, emptyKey);
        if (id is not null) FieldFrame.Described(ref h, id, hintKey, error);
        h.Close(Tag.Input);
        if (to is not null)
        {
            h.Open(Tag.Span); h.Class("bd-to"u8); h.Set(Attr.AriaHidden, "true"); h.Text("–"); h.Close(Tag.Span);
            Text(ref h, to, emptyKey);
            if (toLabelKey is not null) h.AttrT(Attr.AriaLabel, toLabelKey);
            h.Close(Tag.Input);
        }
        h.Open(Tag.Button); h.Class("bd-key"u8); h.Set(Attr.Type, "button"); h.AttrT(Attr.AriaLabel, "datepicker.open"); h.AttrT(Attr.Title, "datepicker.open");
        Icon.WriteSmall(ref h, Ic.Calendar);
        h.Close(Tag.Button);

        static void Text(ref Html h, string value, string emptyKey)
        {
            h.Open(Tag.Input); h.Class("input"u8); h.Class("bd-text"u8); h.Set(Attr.Type, "text"); h.Set(Attr.Inputmode, "decimal"); h.Set(Attr.Autocomplete, "off"); h.Set(Attr.Spellcheck, "false");
            h.Set(Attr.Value, Parse(value) is { } day ? Day(h.Texts, day) : ""); h.AttrT(Attr.Placeholder, emptyKey);
        }
    }

    /// <summary>The button of a narrow field (a filter bar, a row of day and times), written finished (DatePicker.js only wires it); its calendar holds the text to type in. Without script the stylesheet shows the native fields instead.</summary>
    internal static void WriteButton(ref Html h, string from, string to, bool range, string emptyKey, string? prefix, string? id, string? hintKey, string? error, string? label = null, string? iconName = null, bool shortDay = false)
    {
        var (text, none) = Say(h.Texts, from, to, range, h.Plain(emptyKey));
        if (shortDay && Parse(from) is { } day) text = ShortDay(h.Texts, day, TimeZoneInfo.ConvertTime(h.Context.Now, h.Context.Zone).Year);
        h.Open(Tag.Button); h.Class("input"u8); h.Class("bd-button"u8); h.Set(Attr.Type, "button");     // the dialog attributes come with the script (DatePicker.js)
        if (id is not null) FieldFrame.Described(ref h, id, hintKey, error);
        if (label is not null) { var full = none ? label : label + ": " + text; h.Set(Attr.Title, full); h.Set(Attr.AriaLabel, full); }
        if (iconName is not null) { h.Open(Tag.Span); h.Class("fb-sign"u8); Icon.WriteSmall(ref h, iconName); h.Close(Tag.Span); }
        h.Open(Tag.Span); h.Class("bd-value"u8); if (none) h.Class("none"u8);
        if (prefix is not null)
        {
            h.Open(Tag.Span); h.Class("bd-prefix"u8); h.Text(prefix + ": "); h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("bd-v"u8); h.Text(text); h.Close(Tag.Span);
        }
        else h.Text(text);
        h.Close(Tag.Span);
        Icon.WriteSmall(ref h, shortDay ? Ic.Down : Ic.Calendar);
        h.Close(Tag.Button);
    }

    public void Write(ref Html h)
    {
        var id = Id ?? "f-" + fromName;
        FieldFrame.Begin(ref h, null);
        h.Open(Tag.Label); if (LabelInside) h.Class("in-label"u8); h.Set(Attr.For, id); h.T(labelKey); h.Close(Tag.Label);
        // in a filter bar the symbol says the field, and the empty field its own name
        var emptyKey = Words is null ? "datepicker.any" : labelKey;
        var prefix = LabelInside && Words is null;
        OpenPicker(ref h, emptyKey, true);
        if (prefix) h.AttrT(DataPrefix, labelKey);
        var words = Words is not null ? h.Plain(labelKey) : null;
        if (words is not null) h.Set(DataLabel, words);
        if (Words is null && !LabelInside) WriteField(ref h, from, to, emptyKey, null, null, null, "filterbar.range_to");
        else WriteButton(ref h, from, to, true, emptyKey, prefix ? h.Plain(labelKey) : null, null, null, null, words, Words?.IconName);
        h.Open(Tag.Input); h.Class("input"u8); h.Set(Attr.Id, id); h.Set(Attr.NameOf, fromName); h.Set(Attr.Type, "date"); h.Set(Attr.Value, from); h.AttrT(Attr.AriaLabel, "filterbar.range_from"); h.Close(Tag.Input);
        h.Open(Tag.Span); h.Class("bd-dash"u8); h.Set(Attr.AriaHidden, "true"); h.Text("–"); h.Close(Tag.Span);
        h.Open(Tag.Input); h.Class("input"u8); h.Set(Attr.Id, id + "-to"); h.Set(Attr.NameOf, toName); h.Set(Attr.Type, "date"); h.Set(Attr.Value, to); h.AttrT(Attr.AriaLabel, "filterbar.range_to"); h.Close(Tag.Input);
        h.Close(Tag.BDate);
        FieldFrame.End(ref h, id, null, null);
    }
}
