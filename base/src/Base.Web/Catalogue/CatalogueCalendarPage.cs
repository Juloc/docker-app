using System.Globalization;
using Base.Service;
using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>
/// The made-up calendar page at <c>/base/catalog/calendar</c> (decision 910): what only a whole page shows, the part of the side menu (small month, calendars) and the calendar's bar in a phone's top bar with its two sheets.
/// <c>?count=25</c> gives that many calendars, <c>?long=1</c> long account names, <c>?view=month</c> a month grid instead of the week. It keeps nothing: a tick changes the row it was made on. English only, like the catalogue.
/// </summary>
[Page("/base/catalog/calendar", Permissions.Session)]
[Budget(Kb = 120)]   // two lists of up to 40 calendars, each a small form with its token
internal sealed class CatalogueCalendarPage : Page
{
    private static readonly DateOnly Today = new(2026, 12, 23);
    private const string Here = "/base/catalog/calendar";

    private int _count = 5;
    private bool _long;
    private DateOnly _day = Today;
    private string? _off;
    private string? _view;

    public override ValueTask Load(PageContext c)
    {
        _count = Math.Clamp(c.QueryInt("count") ?? 5, 1, 40);
        _long = c.QueryFlag("long") == true;
        _off = c.Query("off");
        _view = c.Query("view");
        if (DateOnly.TryParseExact(c.Query("day"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)) _day = day;
        return ValueTask.CompletedTask;
    }

    public override ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        // only a row's own key goes back into the address: c0 to c39
        var id = form.Get("id");
        var key = id is { Length: > 1 and <= 3 } && id[0] == 'c' && id.AsSpan(1).IndexOfAnyExceptInRange('0', '9') < 0 ? id : null;
        return ValueTask.FromResult(PageResult.Redirect(Here + "?count=" + (c.QueryInt("count") ?? 5).ToString(CultureInfo.InvariantCulture) + (c.QueryFlag("long") == true ? "&long=1" : "") + (key is not null && !CalendarList.Wanted(form) ? "&off=" + key : ""), "catalog.hint"));
    }

    private string Query(DateOnly day) => Here + "?day=" + day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "&count=" + _count.ToString(CultureInfo.InvariantCulture) + (_long ? "&long=1" : "");

    private MiniMonth Month()
    {
        var monday = _day.AddDays(-(((int)_day.DayOfWeek + 6) % 7));
        return new MiniMonth(_day, Today, Query, Query(_day.AddMonths(-1)), Query(_day.AddMonths(1)))
        { Shown = (monday, monday.AddDays(6)), Dots = new HashSet<DateOnly> { Today, Today.AddDays(1), Today.AddDays(6) } };
    }

    private CalendarList Calendars(string id)
    {
        string[] colours = ["#3f51b5", "#f6bf26", "#0b8043", "#d50000", "#8e24aa", "#039be5"];
        var action = Here + "?count=" + _count.ToString(CultureInfo.InvariantCulture) + (_long ? "&long=1" : "");
        var rows = Enumerable.Range(0, _count).Select(i => new CalendarRow("c" + i.ToString(CultureInfo.InvariantCulture),
                i % 4 == 2 ? "Team at the office with a rather long name " + i.ToString(CultureInfo.InvariantCulture) : "Calendar " + (i + 1).ToString(CultureInfo.InvariantCulture),
                _off != "c" + i.ToString(CultureInfo.InvariantCulture) && i % 5 != 4, i % 7 == 6 ? CalendarColour.Category(i % 10) : CalendarColour.Free(colours[i % colours.Length]))
            { Action = action, Fields = [("id", "c" + i.ToString(CultureInfo.InvariantCulture))], Mark = i == 3 ? "No longer read" : null, SettingsHref = i == 3 ? Here : null }).ToArray();
        var first = _long ? "alexandra.meier-lindenberger.private@example.com" : "alex@example.com";
        var own = rows.Skip(Math.Max(1, _count - 2)).ToArray();
        return new CalendarList(id,
            new CalendarGroup(first, rows.Take(_count - own.Length).ToArray()) { SettingsHref = Here },
            new CalendarGroup("From this app", own)) { AddHref = Here };
    }

    public override void Define(PageBody page)
    {
        var monday = _day.AddDays(-(((int)_day.DayOfWeek + 6) % 7));
        MenuItem[] views = [.. new[] { "day", "three", "week", "month", "year", "overview" }.Select(v => MenuItem.Link("catalog.calbar." + v, Query(_day) + "&view=" + v, current: v == "overview"))];
        var days = Enumerable.Range(0, 7).Select(i => new DayHead(i + 1, monday.AddDays(i).Day, Today: monday.AddDays(i) == Today)).ToArray();

        page.Title("catalog.title").HeadUnseen()
            .SideSlot(new SideParts(Month(), Calendars("side")))
            .Add(new ActionBar(null, null, new LinkButton(Here, "catalog.btn.primary", ButtonKind.Primary) { IconName = Ic.Plus }, new LinkButton(Here, "catalog.btn.quiet", ButtonKind.Quiet) { IconName = Ic.Refresh, InMenu = true }))
            .Add(new CalendarBar(Query(Today), Query(_day.AddDays(-7)), Query(_day.AddDays(7)), "28 December 2026 – 3 January 2027 · week 53", "28 Dec – 3 Jan", Query(_day), "catalog.calbar.overview", views)
            { InTopBar = true, Month = Month(), MenuExtra = Calendars("sheet") })
            .Add(_view == "month" ? MonthView() : new WeekGrid("catalog.kp2.week", days, [(0, new TimeBlock("Stand-up", 9 * 60, 30, 0)), (1, new TimeBlock("Design review", 10 * 60, 90, 6)), (2, new TimeBlock("Lunch", 12 * 60, 60, 2)), (4, new TimeBlock("Release", 14 * 60, 90, 5))])
            { FromHour = 8, ToHour = 18, Now = 11 * 60 });
    }

    // a made-up month: bars over days, entries with a time, a calendar's stripe
    private static IComponent MonthView()
    {
        var days = new Dictionary<DateOnly, MonthDay>();
        for (var d = 1; d <= 31; d++)
        {
            var chips = new List<MonthChip>();
            if (d is >= 3 and <= 9) chips.Add(new("Winter fair", d < 23, 1) { Span = "fair" });
            if (d is >= 21 and <= 27) chips.Add(new("Holidays", d < 23, 8) { Span = "holidays" });
            if (d % 3 == 0) chips.Add(new("Dentist appointment", d < 23, 3) { Time = "08:30" });
            if (d % 4 == 0) chips.Add(new("Biotonne", d < 23, 7) { Edge = 0 });
            if (d % 6 == 0) chips.Add(new("Run", d < 23, 2) { Time = "17:00", Edge = 5 });
            if (chips.Count > 0) days[new DateOnly(2026, 12, d)] = new MonthDay(chips.Count, chips, Here + "?view=month");
        }
        return new Card(null, new MonthGrid("catalog.month.lanes", Period.Of(PeriodKind.Month, new DateOnly(2026, 12, 1)), Today, days) { MaxChips = 3, Neighbours = true, Add = static _ => Here + "?view=month" });
    }

    private sealed class SideParts(IComponent month, IComponent list) : IComponent
    {
        public void Write(ref Html h) { month.Write(ref h); list.Write(ref h); }
    }
}
