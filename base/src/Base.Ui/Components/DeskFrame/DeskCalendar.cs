using System.Globalization;

namespace Base.Ui;

/// <summary>
/// The card under the notices in the popover of the taskbar's clock (decision 817, the owner's reference of 18 Dec): the time with seconds over the long date, then the weeks of the current month in the person's zone, Monday first,
/// today in a round mark. A real table, written by the server; it holds no entries (the calendar app has its own page), it is for "what day is it". The arrows and "Today" (hidden without script) let <c>Clock.js</c> show another
/// month. The words are the base's own (<c>fmt.weekday.n</c>, <c>fmt.month.n</c>).
/// </summary>
internal static class DeskCalendar
{
    public static void Write(ref Html h, TrayData? clock = null)
    {
        h.Use("c/DeskFrame.css");
        var now = TimeZoneInfo.ConvertTime(h.Context.Now, h.Context.Zone);
        var today = DateOnly.FromDateTime(now.DateTime);
        var first = new DateOnly(today.Year, today.Month, 1);
        var lead = ((int)first.DayOfWeek + 6) % 7;                        // Monday first
        var days = DateTime.DaysInMonth(today.Year, today.Month);
        var weeks = (lead + days + 6) / 7;
        h.Open(Tag.Section); h.Class("d-cal"u8); h.AttrT(Attr.AriaLabel, "desk.calendar");
        Tray.WriteClock(ref h, clock ?? new TrayData(), "d-cal-now", longDate: true, seconds: true);
        h.Open(Tag.Div); h.Class("d-cal-head"u8);
        h.Open(Tag.H3); h.Class("d-cal-t"u8); h.T("fmt.month." + today.Month.ToString(CultureInfo.InvariantCulture)); h.Text(" "); h.Text(today.Year.ToString(CultureInfo.InvariantCulture)); h.Close(Tag.H3);
        h.Open(Tag.Span); h.Class("d-cal-nav"u8); h.Flag(Attr.Hidden);
        Step(ref h, "-1", "desk.month_prev", Ic.Left);
        h.Open(Tag.Button); h.Class("d-cal-today"u8); h.Set(Attr.Type, "button"); h.Set(Attr.Data("cal"), "0"); h.T("fmt.today"); h.Close(Tag.Button);
        Step(ref h, "1", "desk.month_next", Ic.Right);
        h.Close(Tag.Span);
        h.Close(Tag.Div);
        h.Open(Tag.Table); h.Class("d-calt"u8); h.Set(Attr.Data("year"), today.Year.ToString(CultureInfo.InvariantCulture)); h.Set(Attr.Data("month"), today.Month.ToString(CultureInfo.InvariantCulture)); h.Set(Attr.Data("day"), today.Day.ToString(CultureInfo.InvariantCulture));
        h.Open(Tag.Thead); h.Open(Tag.Tr);
        for (var i = 1; i <= 7; i++) { h.Open(Tag.Th); h.Set(Attr.Scope, "col"); h.T("fmt.weekday." + i.ToString(CultureInfo.InvariantCulture)); h.Close(Tag.Th); }
        h.Close(Tag.Tr); h.Close(Tag.Thead);
        h.Open(Tag.Tbody);
        for (var w = 0; w < weeks; w++)
        {
            h.Open(Tag.Tr);
            for (var i = 0; i < 7; i++)
            {
                var n = w * 7 + i - lead + 1;
                h.Open(Tag.Td);
                if (n >= 1 && n <= days)
                {
                    if (n == today.Day) { h.Class("today"u8); h.Set(Attr.AriaCurrent, "date"); }
                    h.Number(n);
                }
                h.Close(Tag.Td);
            }
            h.Close(Tag.Tr);
        }
        h.Close(Tag.Tbody); h.Close(Tag.Table);
        h.Close(Tag.Section);
    }

    private static void Step(ref Html h, string by, string labelKey, string icon)
    {
        h.Open(Tag.Button); h.Class("d-cal-step"u8); h.Set(Attr.Type, "button"); h.Set(Attr.Data("cal"), by); h.AttrT(Attr.AriaLabel, labelKey); h.AttrT(Attr.Title, labelKey);
        Icon.WriteSmall(ref h, icon);
        h.Close(Tag.Button);
    }
}
