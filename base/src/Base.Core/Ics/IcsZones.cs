namespace Base.Core.Ics;

/// <summary>The zone names of calendar files: IANA names, the Windows names of Outlook, and the VTIMEZONE a file brings with it.</summary>
public static class IcsZones
{
    // the names Outlook and Exchange write, with the IANA zone of each (CLDR windowsZones, territory 001); invariant globalization has no such table of its own
    private static readonly (string Windows, string Iana)[] Names =
    [
        ("Dateline Standard Time", "Etc/GMT+12"), ("Hawaiian Standard Time", "Pacific/Honolulu"), ("Alaskan Standard Time", "America/Anchorage"), ("Pacific Standard Time", "America/Los_Angeles"),
        ("US Mountain Standard Time", "America/Phoenix"), ("Mountain Standard Time", "America/Denver"), ("Central America Standard Time", "America/Guatemala"), ("Central Standard Time", "America/Chicago"),
        ("Central Standard Time (Mexico)", "America/Mexico_City"), ("Canada Central Standard Time", "America/Regina"), ("SA Pacific Standard Time", "America/Bogota"), ("Eastern Standard Time", "America/New_York"),
        ("US Eastern Standard Time", "America/Indianapolis"), ("Atlantic Standard Time", "America/Halifax"), ("SA Western Standard Time", "America/La_Paz"), ("Newfoundland Standard Time", "America/St_Johns"),
        ("E. South America Standard Time", "America/Sao_Paulo"), ("Argentina Standard Time", "America/Buenos_Aires"), ("SA Eastern Standard Time", "America/Cayenne"), ("Greenland Standard Time", "America/Godthab"),
        ("Azores Standard Time", "Atlantic/Azores"), ("Cape Verde Standard Time", "Atlantic/Cape_Verde"), ("UTC", "Etc/UTC"), ("GMT Standard Time", "Europe/London"), ("Greenwich Standard Time", "Atlantic/Reykjavik"),
        ("Morocco Standard Time", "Africa/Casablanca"), ("W. Europe Standard Time", "Europe/Berlin"), ("Central Europe Standard Time", "Europe/Budapest"), ("Romance Standard Time", "Europe/Paris"),
        ("Central European Standard Time", "Europe/Warsaw"), ("W. Central Africa Standard Time", "Africa/Lagos"), ("GTB Standard Time", "Europe/Bucharest"), ("FLE Standard Time", "Europe/Kiev"),
        ("E. Europe Standard Time", "Europe/Chisinau"), ("Egypt Standard Time", "Africa/Cairo"), ("South Africa Standard Time", "Africa/Johannesburg"), ("Israel Standard Time", "Asia/Jerusalem"),
        ("Jordan Standard Time", "Asia/Amman"), ("Middle East Standard Time", "Asia/Beirut"), ("Turkey Standard Time", "Europe/Istanbul"), ("Arabic Standard Time", "Asia/Baghdad"), ("Arab Standard Time", "Asia/Riyadh"),
        ("E. Africa Standard Time", "Africa/Nairobi"), ("Belarus Standard Time", "Europe/Minsk"), ("Russian Standard Time", "Europe/Moscow"), ("Iran Standard Time", "Asia/Tehran"), ("Arabian Standard Time", "Asia/Dubai"),
        ("Caucasus Standard Time", "Asia/Yerevan"), ("Afghanistan Standard Time", "Asia/Kabul"), ("West Asia Standard Time", "Asia/Tashkent"), ("Pakistan Standard Time", "Asia/Karachi"),
        ("India Standard Time", "Asia/Calcutta"), ("Sri Lanka Standard Time", "Asia/Colombo"), ("Nepal Standard Time", "Asia/Katmandu"), ("Central Asia Standard Time", "Asia/Bishkek"),
        ("Bangladesh Standard Time", "Asia/Dhaka"), ("Myanmar Standard Time", "Asia/Rangoon"), ("SE Asia Standard Time", "Asia/Bangkok"), ("China Standard Time", "Asia/Shanghai"),
        ("Singapore Standard Time", "Asia/Singapore"), ("W. Australia Standard Time", "Australia/Perth"), ("Taipei Standard Time", "Asia/Taipei"), ("Tokyo Standard Time", "Asia/Tokyo"),
        ("Korea Standard Time", "Asia/Seoul"), ("Cen. Australia Standard Time", "Australia/Adelaide"), ("AUS Central Standard Time", "Australia/Darwin"), ("E. Australia Standard Time", "Australia/Brisbane"),
        ("AUS Eastern Standard Time", "Australia/Sydney"), ("West Pacific Standard Time", "Pacific/Port_Moresby"), ("Tasmania Standard Time", "Australia/Hobart"), ("Vladivostok Standard Time", "Asia/Vladivostok"),
        ("Central Pacific Standard Time", "Pacific/Guadalcanal"), ("New Zealand Standard Time", "Pacific/Auckland"), ("Fiji Standard Time", "Pacific/Fiji"), ("Tonga Standard Time", "Pacific/Tongatapu"),
    ];

    private static readonly Dictionary<string, string> Windows = Names.ToDictionary(n => n.Windows, n => n.Iana, StringComparer.OrdinalIgnoreCase);

    /// <summary>The zone of an IANA or Windows name, or null. A name is never taken as a path into the file system.</summary>
    public static TimeZoneInfo? Find(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 128) return null;
        var id = name.Trim().Trim('"');
        if (id is "UTC" or "Etc/UTC" or "GMT" or "Etc/GMT" or "Z") return TimeZoneInfo.Utc;
        if (Windows.TryGetValue(id, out var iana)) return iana == "Etc/UTC" ? TimeZoneInfo.Utc : System(iana);
        if (System(id) is { } zone) return zone;
        // some programs put their own path in front: /mozilla.org/20050126_1/Europe/Berlin
        if (id.StartsWith('/'))
        {
            var segments = id.Split('/', StringSplitOptions.RemoveEmptyEntries);
            for (var take = Math.Min(3, segments.Length); take >= 2; take--)
                if (System(string.Join('/', segments[^take..])) is { } inner) return inner;
        }
        return null;
    }

    private static TimeZoneInfo? System(string id)
    {
        if (id.Length is 0 or > 64 || id[0] == '/') return null;
        foreach (var c in id)
            if (!char.IsAsciiLetterOrDigit(c) && c is not ('_' or '+' or '-' or '/')) return null;          // no dot: no way up out of the zone folder
        return TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone) ? zone : null;
    }

    /// <summary>One STANDARD or DAYLIGHT of a VTIMEZONE.</summary>
    internal sealed record Observance(bool Daylight, DateTime Start, TimeSpan OffsetTo, IcsRule? Rule);

    /// <summary>
    /// A zone from the VTIMEZONE of a file: the newest STANDARD and the newest DAYLIGHT, when both repeat every year on a weekday of a month (what Outlook and the others write), or one fixed offset. Null when it says something else.
    /// </summary>
    internal static TimeZoneInfo? FromObservances(string id, IReadOnlyList<Observance> observances)
    {
        var standard = observances.Where(o => !o.Daylight).MaxBy(o => o.Start);
        var daylight = observances.Where(o => o.Daylight).MaxBy(o => o.Start);
        if ((standard ?? daylight) is not { } any) return null;
        try
        {
            if (standard is null || daylight is null || (standard.Rule is null && standard.Start > daylight.Start) || standard.OffsetTo == daylight.OffsetTo)
                return TimeZoneInfo.CreateCustomTimeZone(id, (standard ?? any).OffsetTo, id, id);
            if (Transition(standard) is not { } back || Transition(daylight) is not { } forward) return null;
            var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(DateTime.MinValue.Date, DateTime.MaxValue.Date, daylight.OffsetTo - standard.OffsetTo, forward, back);
            return TimeZoneInfo.CreateCustomTimeZone(id, standard.OffsetTo, id, id, id, [rule]);
        }
        catch (Exception e) when (e is ArgumentException or InvalidTimeZoneException)
        {
            return null;
        }
    }

    private static TimeZoneInfo.TransitionTime? Transition(Observance o)
    {
        if (o.Rule is not { Frequency: IcsFrequency.Yearly, Until: null, Count: null, ByMonth.Count: 1, ByDay.Count: 1 } r) return null;
        var day = r.ByDay[0];
        var week = day.Ordinal == -1 ? 5 : day.Ordinal;
        if (week is < 1 or > 5) return null;
        var time = new DateTime(1, 1, 1, o.Start.Hour, o.Start.Minute, 0);
        return TimeZoneInfo.TransitionTime.CreateFloatingDateRule(time, r.ByMonth[0], week, day.Day);
    }
}
