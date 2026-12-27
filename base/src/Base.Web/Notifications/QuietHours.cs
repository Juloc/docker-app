using System.Globalization;
using System.Text.Json;
using Base.Service;

namespace Base.Web.Notifications;

/// <summary>
/// A person's quiet hours as they are stored (decision 783): on or off, the start and the end of the window as minutes after midnight (the end may be smaller than the start: the window then crosses midnight), and the weekdays the window STARTS on
/// as a mask (bit 0 Monday to bit 6 Sunday; for a window over midnight the start day counts, so "Friday 22:00 to 07:00" ends on Saturday morning).
/// </summary>
public sealed record QuietSettings(bool On, int From, int To, int Days)
{
    public const int AllDays = 0b1111111;

    /// <summary>The settings of a person who never chose: off, 22:00 to 07:00, every day.</summary>
    public static readonly QuietSettings Default = new(false, 22 * 60, 7 * 60, AllDays);

    /// <summary>The bit of an ISO weekday (1 Monday to 7 Sunday).</summary>
    public static int Bit(int isoDay) => 1 << (isoDay - 1);

    public static int Bit(DayOfWeek day) => Bit(day == DayOfWeek.Sunday ? 7 : (int)day);

    public bool Has(int isoDay) => (Days & Bit(isoDay)) != 0;

    /// <summary>The settings from the stored values of the person's settings (JSON by key); a missing or unreadable value is the default of that part.</summary>
    public static QuietSettings Of(IReadOnlyDictionary<string, string> stored)
    {
        var on = stored.TryGetValue(QuietHours.OnKey, out var o) && o == "true";
        var from = Clock(stored, QuietHours.FromKey) ?? Default.From;
        var to = Clock(stored, QuietHours.ToKey) ?? Default.To;
        var days = Default.Days;
        if (stored.TryGetValue(QuietHours.DaysKey, out var list))
        {
            try
            {
                days = 0;
                foreach (var d in JsonSerializer.Deserialize<string[]>(list) ?? []) if (int.TryParse(d, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n is >= 1 and <= 7) days |= Bit(n);
            }
            catch (JsonException) { days = Default.Days; }
        }
        return new QuietSettings(on, from, to, days);
    }

    private static int? Clock(IReadOnlyDictionary<string, string> stored, string key)
    {
        if (!stored.TryGetValue(key, out var json)) return null;
        try { return JsonSerializer.Deserialize<string>(json) is { } text && QuietHours.TryParseClock(text, out var minute) ? minute : null; }
        catch (JsonException) { return null; }
    }
}

/// <summary>
/// The rule of the quiet hours (decision 783), pure: whether a moment lies inside a person's window and when that window ends, and which notices are urgent and pass at once. The time zone is the person's (their own choice, else their device's, else the installation's:
/// <see cref="Zones.Of"/>); a window is wall-clock time of that zone. Inside a window a notice that is not urgent is stored (the bell shows it at once) and its push waits for the window's end, where ONE summary tells how many are waiting.
/// </summary>
public static class QuietHours
{
    /// <summary>The keys of the person's settings.</summary>
    public const string OnKey = "quiet_on", FromKey = "quiet_from", ToKey = "quiet_to", DaysKey = "quiet_days";

    /// <summary>
    /// The kinds of notification that pass the quiet hours at once, the ONE list: the approvals of an AI, security and sign-in. A kind counts when it is one of these words or starts with one followed by a dot
    /// (<c>security.new-device</c>, <c>signin.code</c>, <c>ai.approval.asked</c>).
    /// </summary>
    public static readonly IReadOnlyList<string> UrgentKinds = ["ai.approval", "security", "signin", Test];

    /// <summary>The message that shows a device works, sent when push is switched on there: the person waits for it, also at night.</summary>
    public const string Test = "push.test";

    /// <summary>The settings of the quiet hours as rules (OPS-03): the switch, the two times as <c>HH:MM</c> and the weekdays as a list of <c>1</c> to <c>7</c>.</summary>
    public static IReadOnlyList<Base.Web.Settings.SettingRule> Rules { get; } =
    [
        Base.Web.Settings.SettingRule.Bool(OnKey, Base.Web.Settings.SettingScope.Person),
        new(FromKey, Base.Web.Settings.SettingScope.Person, ClockRule), new(ToKey, Base.Web.Settings.SettingScope.Person, ClockRule),
        Base.Web.Settings.SettingRule.TextList(DaysKey, Base.Web.Settings.SettingScope.Person, 7, 1, s => s.Length == 1 && s[0] is >= '1' and <= '7'),
    ];

    private static string? ClockRule(JsonElement v) => v.ValueKind == JsonValueKind.String && v.GetString() is { } s && TryParseClock(s, out _) ? JsonSerializer.Serialize(s) : null;

    public static bool Urgent(string kind)
    {
        foreach (var urgent in UrgentKinds)
            if (kind == urgent || kind.StartsWith(urgent + ".", StringComparison.Ordinal)) return true;
        return false;
    }

    /// <summary>A time of day written <c>HH:MM</c> in 24 hours (00:00 to 23:59, two digits each) as minutes after midnight.</summary>
    public static bool TryParseClock(string? text, out int minute)
    {
        minute = 0;
        if (text is not { Length: 5 } || text[2] != ':' || !char.IsAsciiDigit(text[0]) || !char.IsAsciiDigit(text[1]) || !char.IsAsciiDigit(text[3]) || !char.IsAsciiDigit(text[4])) return false;
        var h = (text[0] - '0') * 10 + (text[1] - '0');
        var m = (text[3] - '0') * 10 + (text[4] - '0');
        if (h > 23 || m > 59) return false;
        minute = h * 60 + m;
        return true;
    }

    /// <summary>Minutes after midnight written <c>HH:MM</c>.</summary>
    public static string Clock(int minute) => (minute / 60).ToString("00", CultureInfo.InvariantCulture) + ":" + (minute % 60).ToString("00", CultureInfo.InvariantCulture);

    /// <summary>
    /// When the window that holds <paramref name="now"/> ends, or null when the moment is outside every window (or the quiet hours are off, have no day, or start and end at the same time, which is no window). The window of the day before is looked at too,
    /// because one that crossed midnight is still going: it counts for the weekday it STARTED on.
    /// </summary>
    public static DateTimeOffset? WindowEnd(QuietSettings s, DateTimeOffset now, TimeZoneInfo? zone)
    {
        if (zone is null) return null;          // a zone nobody knows would put the window off by hours: nothing is held
        if (!s.On || s.From == s.To || (s.Days & QuietSettings.AllDays) == 0) return null;
        var local = TimeZoneInfo.ConvertTime(now, zone).DateTime;
        for (var back = 0; back <= 1; back++)
        {
            var day = local.Date.AddDays(-back);
            if ((s.Days & QuietSettings.Bit(day.DayOfWeek)) == 0) continue;
            var start = day.AddMinutes(s.From);
            var end = s.To > s.From ? day.AddMinutes(s.To) : day.AddDays(1).AddMinutes(s.To);
            if (local >= start && local < end) return ToUtc(end, zone);
        }
        return null;
    }

    /// <summary>The end of the window a notice of this kind must wait for, or null when it is told at once (urgent, or outside the quiet hours).</summary>
    public static DateTimeOffset? HoldUntil(QuietSettings s, string kind, DateTimeOffset now, TimeZoneInfo? zone) => Urgent(kind) ? null : WindowEnd(s, now, zone);

    private static DateTimeOffset ToUtc(DateTime wall, TimeZoneInfo zone)
    {
        wall = DateTime.SpecifyKind(wall, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(wall)) wall = wall.AddHours(1);        // a wall time the clock skips (spring forward) is the hour after it
        return new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(wall, zone), TimeSpan.Zero);
    }
}
