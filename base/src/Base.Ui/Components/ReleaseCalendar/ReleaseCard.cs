using System.Globalization;

namespace Base.Ui;

/// <summary>
/// THE card of a release, one part for the week, the day and the phone (so it is changed in one place): a raised plate with the small cover, the title in two lines and under it the sign of the state (<see cref="MediaState.Look"/> with the icons of
/// <see cref="MediaCard"/>), the time and what comes out ("S2 · F5"). The whole card is one link to the title's page. A release has a <see cref="Time"/> only where a source names one, in the person's own time zone.
/// </summary>
public sealed record ReleaseCard(string Title, string Href) : IComponent
{
    public TimeOnly? Time { get; init; }

    /// <summary>The address of the cover; null: the icon of the kind.</summary>
    public string? Image { get; init; }

    public string KindIcon { get; init; } = Ic.Film;

    public MediaAvailability State { get; init; }

    /// <summary>What comes out: the episode or volume, else the word for the kind.</summary>
    public string? Line { get; init; }

    public void Write(ref Html h)
    {
        ReleaseParts.Use(ref h);
        Write(ref h, time: true);
    }

    // the view of a day says the time beside its cards, so they leave it out
    internal void Write(ref Html h, bool time, bool lazy = false)
    {
        h.Open(Tag.A); h.Class("rk-card"u8); h.Set(Attr.Href, Href);
        ReleaseParts.Picture(ref h, Image, KindIcon, lazy);
        h.Open(Tag.Span); h.Class("rk-words"u8);
        h.Open(Tag.B); h.Class("rk-title"u8); h.Text(Title); h.Close(Tag.B);
        Under(ref h, time);
        h.Close(Tag.Span);
        h.Close(Tag.A);
    }

    // the sign of the state, the time and what comes out: the second line of the card and of the month's tile
    internal void Under(ref Html h, bool time)
    {
        h.Open(Tag.Span); h.Class("rk-under"u8);
        if (State != MediaAvailability.None)
        {
            var (cls, icon, _) = MediaState.Look(State);
            h.Open(Tag.Span); h.Class("rk-sign"u8); h.Class(cls); h.Set(Attr.Role, "img"); MediaState.Name(ref h, State, null, null);
            MediaCard.WriteSign(ref h, State, icon, null, null);
            h.Close(Tag.Span);
        }
        if (time && Time is { } at) ReleaseParts.Time(ref h, at);
        if (Line is not null) { h.Open(Tag.Span); h.Class("rk-line"u8); h.Text(Line); h.Close(Tag.Span); }
        h.Close(Tag.Span);
    }
}

/// <summary>
/// One day of a calendar of releases: the day and what comes out, in any order (the parts put those without a time first, then by the time; equal times keep the order given). <see cref="Href"/> is the view of that day alone, where "+n more" and the number of a day of a month lead;
/// <see cref="PickHref"/> is the address of the shown view with this day chosen, for the press on a phone.
/// </summary>
public sealed record ReleaseDate(DateOnly Day, IReadOnlyList<ReleaseCard> Releases)
{
    public required string Href { get; init; }
    public required string PickHref { get; init; }

    internal List<ReleaseCard> Ordered() => [.. Releases.OrderBy(r => r.Time is not null).ThenBy(r => r.Time)];
}

/// <summary>What the parts of a calendar of releases share.</summary>
internal static class ReleaseParts
{
    private static readonly string[] ShortWeekdays = ["", "fmt.weekday.1", "fmt.weekday.2", "fmt.weekday.3", "fmt.weekday.4", "fmt.weekday.5", "fmt.weekday.6", "fmt.weekday.7"];
    private static readonly string[] LongWeekdays = ["day.wd.0", "day.wd.1", "day.wd.2", "day.wd.3", "day.wd.4", "day.wd.5", "day.wd.6"];
    private static readonly string[] Months = [.. Enumerable.Range(0, 13).Select(i => "day.mon." + i.ToString(CultureInfo.InvariantCulture))];

    /// <summary>The classes of the columns of a grid, from 1.</summary>
    public static readonly string[] Columns = [.. Enumerable.Range(0, 9).Select(i => "rk-c" + i.ToString(CultureInfo.InvariantCulture))];

    public static void Use(ref Html h) => h.Use("c/ReleaseCalendar.css");

    public static int Weekday(DateOnly day) => ((int)day.DayOfWeek + 6) % 7 + 1;

    public static string ShortWeekday(DateOnly day) => ShortWeekdays[Weekday(day)];

    /// <summary>The short weekday without the dot of the abbreviation ("Mo"): the strip and the heads of a month.</summary>
    public static void ShortWeekdayWord(ref Html h, DateOnly day) => h.Text(h.Plain(ShortWeekday(day)).TrimEnd('.'));

    public static string LongWeekday(DateOnly day) => LongWeekdays[(int)day.DayOfWeek];

    public static string Clock(TimeOnly at) => at.ToString("HH:mm", CultureInfo.InvariantCulture);

    public static void Time(ref Html h, TimeOnly at)
    {
        h.Open(Tag.B); h.Class("rk-time"u8); h.Text(Clock(at)); h.Close(Tag.B);
    }

    public static void Picture(ref Html h, string? image, string kindIcon, bool lazy)
    {
        h.Open(Tag.Span); h.Class("rk-pic"u8);
        if (image is null) Icon.WriteSmall(ref h, kindIcon);
        else
        {
            h.Open(Tag.Img); h.Set(Attr.Src, image); h.Set(Attr.Alt, ""); h.Set(Attr.Of("decoding"), "async");
            if (lazy) h.Set(Attr.Of("loading"), "lazy");
        }
        h.Close(Tag.Span);
    }

    public static void Number(ref Html h, DateOnly day, bool today)
    {
        h.Open(Tag.Span); h.Class("rk-nr"u8); if (today) h.Class("today"u8); h.Number(day.Day); h.Close(Tag.Span);
    }

    /// <summary>"Today, Wednesday, 23 December", "Tomorrow, ...", else the day without a word before it.</summary>
    public static void DayName(ref Html h, DateOnly day, DateOnly today)
    {
        var key = day == today ? "releases.day_today" : day == today.AddDays(1) ? "releases.day_tomorrow" : "releases.day_name";
        h.T(key, ("weekday", h.Plain(LongWeekday(day))), ("day", day.Day.ToString(CultureInfo.InvariantCulture)), ("month", h.Plain(Months[day.Month])));
    }

    public static void None(ref Html h, string key, string? cls = null)
    {
        h.Open(Tag.P); h.Class("rk-none"u8); if (cls is not null) h.Class(cls); h.T(key); h.Close(Tag.P);
    }

    public static void More(ref Html h, int more, string href)
    {
        h.Open(Tag.A); h.Class("rk-more"u8); h.Set(Attr.Href, href); h.T("releases.more", ("n", more)); h.Close(Tag.A);
    }
}
