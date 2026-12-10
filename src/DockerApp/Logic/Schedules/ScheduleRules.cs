namespace DockerApp.Schedules;

/// <summary>When a schedule runs, in the plain choices of the page (decision 91): every day, one weekday a week, or one day a month, always at an hour and a minute of the installation's zone. No cron text.</summary>
public sealed record ScheduleWhen(string Freq, int? Weekday, int? MonthDay, int Hour, int Minute);

/// <summary>What a moment is for a schedule: not yet, to run now, or too late to run (the app was down for more than the catch-up time) so it only goes on to the next.</summary>
public enum DueState { NotYet, Run, Missed }

/// <summary>
/// The rules of the schedules, pure (decision 91): the kinds, the choices of "when", and when the next run is. The clock and the zone come in as arguments, so every rule has a test with a made-up moment, also for the days that the clocks change.
/// </summary>
public static class ScheduleRules
{
    /// <summary>The kinds a schedule can have: only what the app already does through its services (no new powers). Each is a verb of an existing job.</summary>
    public const string CleanupImages = "cleanup_images", CheckUpdates = "check_updates", RestartStack = "restart_stack", RestartContainer = "restart_container", UpdateStack = "update_stack";

    public static readonly string[] Kinds = [CleanupImages, CheckUpdates, RestartStack, RestartContainer, UpdateStack];

    public static readonly string[] Freqs = ["daily", "weekly", "monthly"];

    public const int MaxNameLength = 50, MaxSchedules = 100, KeepRuns = 50;

    /// <summary>A run that was due while the app was down is made up when it is at most this late; a later one is skipped.</summary>
    public static readonly TimeSpan CatchUp = TimeSpan.FromHours(1);

    public static bool NeedsTarget(string kind) => kind is RestartStack or RestartContainer or UpdateStack;

    public static bool IsKind(string? kind) => kind is not null && Kinds.Contains(kind);

    /// <summary>A name a person gives: one line of 1 to 50 characters with no control character. It is part of the history line, so it is short.</summary>
    public static bool ValidName(string? name) => name is { Length: >= 1 and <= MaxNameLength } && name == name.Trim() && !name.Any(char.IsControl);

    /// <summary>Whether the choices make sense: a known frequency with the part that belongs to it and none that does not, and a real time of day.</summary>
    public static bool ValidWhen(ScheduleWhen w) =>
        Freqs.Contains(w.Freq) && w.Hour is >= 0 and <= 23 && w.Minute is >= 0 and <= 59
        && (w.Freq == "weekly") == w.Weekday.HasValue && (w.Freq == "monthly") == w.MonthDay.HasValue
        && (w.Weekday is null or >= 0 and <= 6) && (w.MonthDay is null or >= 1 and <= 31);

    /// <summary>The time of day a person typed: <c>3:00</c> or <c>03:00</c> (hours 0 to 23, minutes 00 to 59), nothing else.</summary>
    public static bool TryParseTime(string? text, out int hour, out int minute)
    {
        (hour, minute) = (0, 0);
        if (text is null) return false;
        var parts = text.Trim().Split(':');
        return parts is [{ Length: 1 or 2 } h, { Length: 2 } m] && h.All(char.IsAsciiDigit) && m.All(char.IsAsciiDigit)
            && int.TryParse(h, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out hour) && int.TryParse(m, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out minute)
            && hour <= 23 && minute <= 59;
    }

    public static string TimeText(int hour, int minute) => hour.ToString("00", System.Globalization.CultureInfo.InvariantCulture) + ":" + minute.ToString("00", System.Globalization.CultureInfo.InvariantCulture);

    private static bool Matches(ScheduleWhen w, DateOnly date) => w.Freq switch
    {
        "weekly" => (int)date.DayOfWeek == w.Weekday,
        "monthly" => date.Day == Math.Min(w.MonthDay!.Value, DateTime.DaysInMonth(date.Year, date.Month)),   // a short month runs on its last day
        _ => true,
    };

    /// <summary>
    /// The moment a day's time is in this zone. A wall time that the clocks skip (spring) is run at the end of the gap, so a task set for 02:30 runs at 03:00 on that day, once; a wall time that happens twice (autumn) is the first one,
    /// so it runs once and the second pass of the hour does not run it again (the next run is always strictly after the last).
    /// </summary>
    public static DateTimeOffset Instant(DateOnly date, int hour, int minute, TimeZoneInfo zone)
    {
        var wall = date.ToDateTime(new TimeOnly(hour, minute), DateTimeKind.Unspecified);
        while (zone.IsInvalidTime(wall)) wall = wall.AddMinutes(30);
        var offset = zone.IsAmbiguousTime(wall) ? zone.GetAmbiguousTimeOffsets(wall).Max() : zone.GetUtcOffset(wall);
        return new DateTimeOffset(wall, offset).ToUniversalTime();
    }

    /// <summary>The next run strictly after <paramref name="after"/>. A monthly day of 31 and a weekday always occur within a year, so the search is short; a bad value (which the checks keep out) falls back to a day later.</summary>
    public static DateTimeOffset NextRun(ScheduleWhen when, TimeZoneInfo zone, DateTimeOffset after)
    {
        var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(after, zone).DateTime);
        for (var i = 0; i < 400; i++, date = date.AddDays(1))
        {
            if (!Matches(when, date)) continue;
            var at = Instant(date, when.Hour, when.Minute, zone);
            if (at > after) return at;
        }
        return after.AddDays(1);
    }

    /// <summary>What a stored next run means at <paramref name="now"/>: not yet, to run (late by at most the catch-up time), or missed.</summary>
    public static DueState Due(DateTimeOffset next, DateTimeOffset now) => next > now ? DueState.NotYet : now - next <= CatchUp ? DueState.Run : DueState.Missed;
}
