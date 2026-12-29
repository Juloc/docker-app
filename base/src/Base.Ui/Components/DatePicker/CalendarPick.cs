using System.Globalization;

namespace Base.Ui;

/// <summary>
/// The base's calendar standing open in a card (the date picker's own element, <c>b-date</c> with <c>data-open</c>, <c>DatePicker.js</c>, so there is no second calendar): today marked with a ring and its name, the chosen day filled,
/// weeks from Monday, months by the arrows and by a swipe sideways. One press on a day writes the real <c>input type=date</c> (ISO) and sends its form. Without script the native field and a "Save" key.
/// The month is written finished by the server (decision 878): the chosen day's, else today's in the person's time zone; the script only wires it and draws another month when it is turned.
/// </summary>
/// <param name="name">The name of the day in the post.</param>
/// <param name="value">The chosen day, or null.</param>
/// <param name="labelKey">What the day is, for a screen reader and the native field.</param>
public sealed class CalendarPick(string name, DateOnly? value, string labelKey) : IComponent
{
    private static readonly Attr DataOpen = Attr.Data("open"), DataAtOnce = Attr.Data("at-once"), DataToday = Attr.Data("today"), DataWeek = Attr.Data("week"), DataIso = Attr.Data("iso");

    public string Id { get; init; } = "day";

    /// <summary>The first column of the calendar; Monday by default, as in <see cref="MonthGrid"/>.</summary>
    public DayOfWeek FirstDay { get; init; } = DayOfWeek.Monday;

    public void Write(ref Html h)
    {
        DateRange.OpenPicker(ref h, "whenpick.date", false);
        h.Flag(DataOpen); h.Flag(DataAtOnce);
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(h.Context.Now, h.Context.Zone).DateTime);
        h.Set(DataToday, Iso(today));
        if (FirstDay != DayOfWeek.Monday) h.Set(DataWeek, ((int)FirstDay).ToString(CultureInfo.InvariantCulture));
        h.Open(Tag.Input); h.Class("input"u8); h.Set(Attr.Id, Id); h.Set(Attr.NameOf, name); h.Set(Attr.Type, "date"); h.AttrT(Attr.AriaLabel, labelKey);
        h.Set(Attr.Value, value?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? ""); h.Close(Tag.Input);
        h.Open(Tag.Button); h.Class("btn"u8); h.Class("go"u8); h.Class("ck-save"u8); h.Set(Attr.Type, "submit"); h.T("common.save"); h.Close(Tag.Button);
        Month(ref h, today);
        h.Close(Tag.BDate);
    }

    private static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    // the calendar as DatePicker.js draws it (same elements and classes), so turning a month changes only the days
    private void Month(ref Html h, DateOnly today)
    {
        var shown = value ?? today;
        var first = new DateOnly(shown.Year, shown.Month, 1);
        var monthKey = "fmt.month_long." + first.Month.ToString(CultureInfo.InvariantCulture);
        var title = h.Plain(monthKey) + " " + first.Year.ToString(CultureInfo.InvariantCulture);
        h.Open(Tag.Div); h.Class("bd-pop"u8); h.Class("bd-inline"u8);
        h.Open(Tag.Div); h.Class("bd-head"u8);
        Turn(ref h, "datepicker.prev", Ic.Left);
        h.Open(Tag.Button); h.Class("btn"u8); h.Class("ghost"u8); h.Class("bd-title"u8); h.Set(Attr.Type, "button"); h.Set(Attr.AriaLabel, title + ", " + h.Plain("datepicker.months"));
        h.Open(Tag.Span); h.Text(title); h.Close(Tag.Span);
        Icon.Write(ref h, Ic.Down);
        h.Close(Tag.Button);
        Turn(ref h, "datepicker.next", Ic.Right);
        h.Close(Tag.Div);
        h.Open(Tag.P); h.Class("sr-only"u8); h.Set(Attr.AriaLive, "polite"); h.Text(title); h.Close(Tag.P);
        h.Open(Tag.Div); h.Class("bd-body"u8);
        h.Open(Tag.Div); h.Class("bd-days"u8);
        h.Open(Tag.Table); h.Class("mgrid"u8); h.Class("pick"u8); h.Set(Attr.AriaLabel, title);
        h.Open(Tag.Thead); h.Open(Tag.Tr);
        for (var i = 0; i < 7; i++)
        {
            var weekday = ((int)FirstDay + i + 6) % 7;       // 0 Monday ... 6 Sunday
            h.Open(Tag.Th); h.Set(Attr.Scope, "col"); h.Text(h.Texts.Format.Weekdays[weekday].TrimEnd('.')); h.Close(Tag.Th);
        }
        h.Close(Tag.Tr); h.Close(Tag.Thead);
        h.Open(Tag.Tbody);
        var from = first.AddDays(-(((int)first.DayOfWeek - (int)FirstDay + 7) % 7));
        for (var n = 0; n < 42; n++)
        {
            var day = from.AddDays(n);
            var chosen = value == day;
            var now = today == day;
            if (n % 7 == 0) h.Open(Tag.Tr);
            h.Open(Tag.Td); h.Class("mg-cell"u8);
            if (day.Month != first.Month) h.Class("out"u8);
            if (now) h.Class("today"u8);
            if (chosen) h.Class("sel"u8);
            h.Open(Tag.Button); h.Class("mg-day"u8); h.Set(Attr.Type, "button"); h.Set(DataIso, Iso(day)); h.Set(Attr.Tabindex, day == shown ? "0" : "-1");
            h.Set(Attr.AriaLabel, DateRange.Day(h.Texts, day)); h.Set(Attr.AriaPressed, chosen ? "true" : "false");
            if (now) h.Set(Attr.AriaCurrent, "date");
            h.Open(Tag.Span); h.Class("mg-num"u8); h.Number(day.Day); h.Close(Tag.Span);
            if (now) { h.Open(Tag.Span); h.Class("mg-today-word"u8); h.Set(Attr.AriaHidden, "true"); h.T("datepicker.today"); h.Close(Tag.Span); }
            h.Close(Tag.Button);
            h.Close(Tag.Td);
            if (n % 7 == 6) h.Close(Tag.Tr);
        }
        h.Close(Tag.Tbody);
        h.Close(Tag.Table);
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("bd-more"u8); h.Set(Attr.Role, "group"); h.Flag(Attr.Hidden); h.Close(Tag.Div);
        h.Close(Tag.Div);
        h.Close(Tag.Div);
    }

    private static void Turn(ref Html h, string words, string icon)
    {
        h.Open(Tag.Button); h.Class("btn"u8); h.Class("icon-only"u8); h.Set(Attr.Type, "button"); h.AttrT(Attr.AriaLabel, words);
        Icon.Write(ref h, icon);
        h.Close(Tag.Button);
    }
}
