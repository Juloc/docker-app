using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>The parts beside a calendar (decision 910): the small month, the list of calendars and the swipe. The same rules as in <c>CatalogueExamples.cs</c>; the moments are fixed.</summary>
internal static partial class CatalogueExamples
{
    [Example("Calendar", "Small month", "A small month beside a calendar: back and forward, seven columns of round days, today filled, the shown week marked softly, a dot where something is. Every day and arrow is a link the page gives; no script.", typeof(MiniMonth))]
    private static IComponent KitMiniMonthExample()
    {
        // show
        return new El(Tag.Div, new MiniMonth(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 23), d => "/base/catalog?day=" + d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                "/base/catalog?month=2026-11", "/base/catalog?month=2027-01")
            { Shown = (new(2026, 12, 21), new(2026, 12, 27)), Dots = new HashSet<DateOnly> { new(2026, 12, 4), new(2026, 12, 29) },
              Colours = new Dictionary<DateOnly, IReadOnlyList<int>> { [new(2026, 12, 10)] = [3], [new(2026, 12, 17)] = [0, 2], [new(2026, 12, 23)] = [0, 5, 6], [new(2026, 12, 24)] = [1, 8] } });
        // end
    }

    [Example("Calendar", "Calendar list", "Calendars in foldable groups: a box in the calendar's colour (a category colour, or a free one such as Google's), ticked while it is shown, a small mark for one that needs attention, its settings on a \"⋮\" that comes on hover or keyboard focus, on a right click and on a long press (CalendarRow.Menu for more entries), and a last line to add one. A row is a small form, so it works without script; with script only the row and the parts named in SwapParts change (here the catalogue keeps no choice, so the row comes back as it was).", typeof(CalendarList), typeof(CalendarGroup), typeof(CalendarRow), typeof(CalendarColour))]
    private static IComponent KitCalendarListExample()
    {
        // show
        CalendarRow Row(string key, string name, bool on, CalendarColour colour) => new(key, name, on, colour) { Action = "/base/catalog?from=calendar-list", Fields = [("id", key)] };
        return new El(Tag.Div, new CalendarList("cals",
                new CalendarGroup("alex@example.com", [
                    Row("main", "Alex", true, CalendarColour.Free("#3f51b5")),
                    Row("family", "Family", true, CalendarColour.Free("#f6bf26")),
                    Row("team", "Team at the office with a long name", false, CalendarColour.Free("#0b8043")),
                    Row("old", "Old club", true, CalendarColour.Free("#d50000")) with { Mark = "No longer read", SettingsHref = "/base/catalog?calendar=old" },
                ]) { SettingsHref = "/base/catalog?account=alex" },
                new CalendarGroup("From this app", [Row("dates", "Dates", true, CalendarColour.Category(2)), Row("tasks", "Tasks", false, CalendarColour.Category(8))]),
                new CalendarGroup("sam@example.com", [Row("sam", "Sam", true, CalendarColour.Category(6))]) { Open = false, Mark = "No longer read" })
            { AddHref = "/base/catalog?add=1" });
        // end
    }

    [Example("Calendar", "Swipe to the next page", "On a touch screen a swipe to the left opens the next page, to the right the previous one. The part writes the two links itself (unseen until a keyboard reaches them, not there from 900 px), so nothing is missing without script; the swipe leaves alone a vertical move, a place that scrolls sideways, a field, selected text and the screen's edges.", typeof(SwipeNav))]
    private static IComponent KitSwipeNavExample()
    {
        // show
        return new SwipeNav("/base/catalog?group=calendar&week=51", "/base/catalog?group=calendar&week=53",
            new Card(null, new Text("Week 52: swipe here on a phone.")));
        // end
    }

    [Example("Calendar", "Calendar in the frame", "What only a whole page shows: PageBody.SideSlot puts the small month and the calendars under the places of the side menu, and CalendarBar { InTopBar = true } stands in a phone's top bar, with the views and the calendars in a sheet from below and the small month behind the date. The sample page is made up.", typeof(CalendarBar))]
    private static IComponent KitCalendarFrameExample()
    {
        // show
        // page.HeadUnseen().SideSlot(sideParts).Add(new CalendarBar(...) { InTopBar = true, Month = month, MenuExtra = calendars });
        return new LinkButton("/base/catalog/calendar", "catalog.calpage");
        // end
    }

    [Example("Calendar", "Month with bars and times", "An entry with a time is a dot, the time and the title; one without is a bar over the day. An entry over several days is one bar: the same chip with a Span key on each day, one lane in each week, the title once per week. Past days are a little quieter, the days of the neighbouring months paler. A phone leaves the times out. Edge puts the colour of the calendar as a stripe at the left.", typeof(MonthGrid), typeof(MonthChip), Wide = true)]
    private static IComponent KitMonthLanesExample()
    {
        // show
        var month = Period.Of(PeriodKind.Month, new DateOnly(2026, 12, 1));
        var days = new Dictionary<DateOnly, List<MonthChip>>();
        void Add(int day, MonthChip chip) => (days.TryGetValue(new DateOnly(2026, 12, day), out var list) ? list : days[new DateOnly(2026, 12, day)] = []).Add(chip);
        void Over(int from, int to, string title, int cat) { for (var d = from; d <= to; d++) Add(d, new(title, d < 17, cat) { Span = title }); }
        Over(3, 9, "Winter fair", 1);
        Over(14, 16, "Workshop in the north", 6);
        Over(15, 22, "Cat sitting for Sam", 2);
        Over(24, 27, "Holidays", 8);
        Add(2, new("Yoga", true, 4) { Time = "07:00" });
        Add(15, new("Dentist appointment at the clinic", true, 3) { Time = "08:30" });
        Add(17, new("Call with Mia", false, 0) { Time = "14:00" });
        Add(17, new("Biotonne", false, 7));
        Add(18, new("Stand-up", false, 0) { Time = "09:00" });
        Add(18, new("Choir", false, 6) { Time = "19:30" });
        Add(18, new("Pay the invoice", false, 5));
        Add(18, new("Run", false, 2) { Time = "17:00" });
        Add(31, new("New year's eve", false, 9));
        Add(10, new("Parents' evening", false, 3) { Edge = 0 });
        Add(10, new("Physio", false, 2) { Time = "16:00", Edge = 5 });
        return new Card(null, new MonthGrid("catalog.month.lanes", month, new DateOnly(2026, 12, 17),
            days.ToDictionary(d => d.Key, d => new MonthDay(d.Value.Count, d.Value, "/base/catalog?day=" + d.Key.ToString("yyyy-MM-dd")))) { MaxChips = 3, Neighbours = true });
        // end
    }
}
