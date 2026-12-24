using System.Globalization;

namespace Base.Ui;

/// <summary>The names of the fields a <see cref="WhenRow"/> posts; the app's own when it has them already.</summary>
public sealed record WhenNames(string Date = "date", string From = "start", string To = "end", string LastDay = "endDate", string AllDay = "allDay", string Days = "days");

/// <summary>What a <see cref="WhenRow"/> said: the first and the last day (the same for one day) and the times; both times are midnight for a whole day.</summary>
public readonly record struct WhenTimes(DateOnly Day, DateOnly LastDay, TimeOnly From, TimeOnly To, bool AllDay);

/// <summary>
/// Day, from and to of something that has a start and an end, in ONE line (decision 958): the day reads "Tue, 22 Dec" in the person's language (with the year only when it is another one) and opens the date
/// picker; the two times are typed ("1830", "18:30", "18.30", "18"), a numeric keyboard on a phone. Below the line, each a line of its own with the switch at the right: "All day" (the times go away) and
/// "Several days" (the last day shows). With script the end follows the start and the day and keeps the length, a change of the end sets a new length, and past midnight the last day follows
/// (<c>WhenRow.js</c>). Without script the day is the browser's date field and <see cref="TryRead(FormData, out WhenTimes, out Dictionary{string, string}, WhenNames?)"/> says what is wrong; an error stands
/// below the whole line and marks its field. Where the line is too narrow (very large text), the times go under the day, whole.
/// </summary>
public sealed class WhenRow(FormState state) : IComponent
{
    private static readonly Attr DataWhen = Attr.Data("when"), DataDay = Attr.Data("day"), DataUnless = Attr.Data("unless"), DataIf = Attr.Data("if");

    public WhenNames Names { get; init; } = new();

    /// <summary>The values shown while nothing was entered: ISO dates, times as <c>HH:mm</c>.</summary>
    public string Date { get; init; } = "";

    public string LastDay { get; init; } = "";
    public string From { get; init; } = "";
    public string To { get; init; } = "";
    public bool AllDay { get; init; }
    public bool SeveralDays { get; init; }

    /// <summary>The line "All day" is offered (default).</summary>
    public bool WithAllDay { get; init; } = true;

    /// <summary>The line "Several days" is offered (default).</summary>
    public bool WithSeveralDays { get; init; } = true;

    public bool Autofocus { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/WhenRow.css"); h.Use("c/WhenRow.js");
        var allDay = WithAllDay ? state.When(Names.AllDay, ["1"]) : null;
        var several = WithSeveralDays ? state.When(Names.Days, ["1"]) : null;
        h.Open(Tag.BWhen); h.Class("wr"u8);

        h.Open(Tag.Div); h.Class("wr-line"u8);
        DayField(ref h, Names.Date, "whenrow.date", Date, "day", Autofocus);
        h.Open(Tag.Div); h.Class("wr-end"u8);
        h.Open(Tag.Div); if (allDay is not null) h.Set(DataUnless, allDay);
        h.Open(Tag.Div); h.Class("wr-times"u8);
        Time(ref h, Names.From, "whenrow.from", From, "from");
        h.Open(Tag.Span); h.Class("wr-dash"u8); h.Set(Attr.AriaHidden, "true"); h.Text("–"); h.Close(Tag.Span);
        Time(ref h, Names.To, "whenrow.to", To, "to");
        h.Close(Tag.Div); h.Close(Tag.Div); h.Close(Tag.Div);
        h.Close(Tag.Div);
        Wrong(ref h, Names.Date, "whenrow.date");
        Wrong(ref h, Names.From, "whenrow.from");
        Wrong(ref h, Names.To, "whenrow.to");

        if (WithAllDay) Switch(ref h, Names.AllDay, "whenrow.all_day", AllDay, "all");
        if (WithSeveralDays)
        {
            Switch(ref h, Names.Days, "whenrow.several_days", SeveralDays, "many");
            h.Open(Tag.Div); h.Set(DataIf, several!);
            h.Open(Tag.Div); h.Class("wr-last"u8);
            h.Open(Tag.Span); h.Set(Attr.AriaHidden, "true"); h.T("whenrow.last_day"); h.Close(Tag.Span);
            DayField(ref h, Names.LastDay, "whenrow.last_day", LastDay.Length > 0 ? LastDay : Date, "last", false);
            h.Close(Tag.Div);
            Wrong(ref h, Names.LastDay, "whenrow.last_day");
            h.Close(Tag.Div);
        }
        h.Close(Tag.BWhen);
    }

    private void DayField(ref Html h, string name, string labelKey, string start, string part, bool focus)
    {
        var id = "f-" + name;
        var error = state.Error(name);
        h.Open(Tag.Div); h.Class("wr-day"u8);
        h.Open(Tag.Label); h.Class("sr-only"u8); h.Set(Attr.For, id); h.T(labelKey); h.Close(Tag.Label);
        DateRange.OpenPicker(ref h, "datepicker.empty", false);
        h.Flag(DataDay);
        var value = state.ValueIn(h.FormId, name, start);
        DateRange.WriteButton(ref h, value, "", false, "datepicker.empty", null, id, null, error, shortDay: true);
        h.Open(Tag.Input); h.Class("input"u8); h.Set(Attr.Id, id); h.Set(Attr.NameOf, name); h.Set(Attr.Type, "date"); h.Set(Attr.Value, value);
        h.Set(DataWhen, part);
        if (focus || error is not null && state.ClaimFocus()) h.Flag(Attr.Autofocus);
        FieldFrame.Described(ref h, id, null, error);
        h.Close(Tag.Input);
        h.Close(Tag.BDate);
        h.Close(Tag.Div);
    }

    private void Time(ref Html h, string name, string labelKey, string start, string part)
    {
        var id = "f-" + name;
        var error = state.Error(name);
        h.Open(Tag.Label); h.Class("sr-only"u8); h.Set(Attr.For, id); h.T(labelKey); h.Close(Tag.Label);
        h.Open(Tag.Input); h.Class("input"u8); h.Class("wr-t"u8); h.Set(Attr.Id, id); h.Set(Attr.NameOf, name); h.Set(Attr.Type, "text"); h.Set(Attr.Value, state.ValueIn(h.FormId, name, start));
        h.Set(Attr.Inputmode, "numeric"); h.Set(Attr.Autocomplete, "off"); h.Set(Attr.Maxlength, "5"); h.Set(DataWhen, part);
        if (error is not null && state.ClaimFocus()) h.Flag(Attr.Autofocus);
        FieldFrame.Described(ref h, id, null, error);
        h.Close(Tag.Input);
    }

    // below the whole line, in full width: which field and what is wrong with it
    private void Wrong(ref Html h, string name, string labelKey)
    {
        if (state.Error(name) is not { } code) return;
        var key = "form.error." + code;
        if (!h.Texts.Has(key)) key = "form.error.invalid";
        h.Open(Tag.P); h.Class("field-error"u8); h.Set(Attr.Id, "f-" + name + "-error"); Icon.WriteSmall(ref h, Ic.Alert);
        h.Open(Tag.Span); h.T(labelKey); h.Text(": "); h.T(key); h.Close(Tag.Span);
        h.Close(Tag.P);
    }

    private void Switch(ref Html h, string name, string labelKey, bool start, string part)
    {
        var on = state.Owns(h.FormId) ? state.ValueIn(h.FormId, name) == "1" : start;
        h.Open(Tag.Label); h.Class("switch"u8); h.Class("reverse"u8); h.Class("wr-line-switch"u8);
        h.Open(Tag.Input); h.Set(Attr.Type, "checkbox"); h.Set(Attr.Role, "switch"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, "1"); h.Set(DataWhen, part); if (on) h.Flag(Attr.Checked); state.WhenAttr(ref h, name, "1");
        h.Open(Tag.Span); h.Class("sw"u8); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("switch-text"u8); h.Open(Tag.Span); h.T(labelKey); h.Close(Tag.Span); h.Close(Tag.Span);
        h.Close(Tag.Label);
    }

    /// <summary>A typed time as a <see cref="WhenRow"/> writes it: "9", "930", "18.30" and "18:30" become "HH:mm"; anything else comes back as it was typed (and is refused by <c>TryRead</c>).</summary>
    public static string Written(string text) => Clock(text) is { } t ? t.ToString("HH:mm", CultureInfo.InvariantCulture) : text;

    private static TimeOnly? Clock(string? text)
    {
        var t = (text ?? "").Trim().Replace('.', ':');
        var at = t.IndexOf(':', StringComparison.Ordinal);
        var (hours, minutes) = at >= 0 ? (t[..at], t[(at + 1)..]) : t.Length > 2 ? (t[..^2], t[^2..]) : (t, "00");
        return hours.Length is 1 or 2 && minutes.Length == 2 && int.TryParse(hours, NumberStyles.None, CultureInfo.InvariantCulture, out var h) && h < 24 && int.TryParse(minutes, NumberStyles.None, CultureInfo.InvariantCulture, out var m) && m < 60
            ? new TimeOnly(h, m) : null;
    }

    /// <summary>What the row posted. False with every wrong field in <paramref name="wrong"/> (field name to code: <c>required</c>, <c>invalid</c>, <c>end_not_after_start</c>).</summary>
    public static bool TryRead(FormData form, out WhenTimes times, out Dictionary<string, string> wrong, WhenNames? names = null)
    {
        var n = names ?? new WhenNames();
        return TryRead(form.Get(n.Date), form.Get(n.Days) == "1" ? form.Get(n.LastDay) : "", form.Get(n.From), form.Get(n.To), form.Get(n.AllDay) == "1", out times, out wrong, n);
    }

    /// <summary>The same for values an app holds as text (kept over a question in between). An empty <paramref name="lastDay"/> is the day itself.</summary>
    public static bool TryRead(string date, string lastDay, string from, string to, bool allDay, out WhenTimes times, out Dictionary<string, string> wrong, WhenNames? names = null)
    {
        var n = names ?? new WhenNames();
        var found = new Dictionary<string, string>(StringComparer.Ordinal);
        DateOnly? Day(string name, string text, bool needed)
        {
            if (string.IsNullOrWhiteSpace(text)) { if (needed) found[name] = "required"; return null; }
            if (DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) && d.Year is > 1 and < 9999) return d;
            found[name] = "invalid";
            return null;
        }
        TimeOnly? Time(string name, string text)
        {
            if (allDay) return TimeOnly.MinValue;
            if (Clock(text) is { } t) return t;
            found[name] = string.IsNullOrWhiteSpace(text) ? "required" : "invalid";
            return null;
        }
        var first = Day(n.Date, date, true);
        var last = Day(n.LastDay, lastDay, false) ?? first;
        var a = Time(n.From, from);
        var b = Time(n.To, to);
        if (first is { } f && last is { } l)
        {
            if (l < f) found[n.LastDay] = "end_not_after_start";
            else if (!allDay && l == f && a is { } x && b is { } y && y <= x) found[n.To] = "end_not_after_start";
        }
        wrong = found;
        times = found.Count == 0 ? new WhenTimes(first!.Value, last!.Value, a!.Value, b!.Value, allDay) : default;
        return found.Count == 0;
    }
}
