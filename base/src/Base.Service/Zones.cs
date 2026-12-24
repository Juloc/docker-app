using System.Collections.Concurrent;
using System.Text.Json;

namespace Base.Service;

/// <summary>
/// The time zone a person's times are shown in (the formats of the pages, the day of the AI's limits). Three sources, in this order: the person's own choice from a short list (<c>zone</c>), "as this device" (the default: the zone the person's browser
/// told the server once, <c>zone_device</c>, which needs the small script of <c>&lt;b-zone&gt;</c>), and the installation's default (the installation setting <c>zone</c>, UTC until an administrator sets one). Without script a device cannot be known on the server,
/// so a person on "as this device" who never ran the script sees the installation's zone. The zone data is the operating system's (<see cref="TimeZoneInfo"/> reads <c>/usr/share/zoneinfo</c>; the apps run with <c>InvariantGlobalization</c>, which does not affect
/// it); the runtime image of the apps has it. Everything is in memory: the caller statement already brings the two person settings, and the default is read at start and when it is saved (as the trusted proxies are).
/// </summary>
public sealed class Zones
{
    /// <summary>The key of the person's choice and of the installation's default (two scopes, one name), and the key of the zone a device told.</summary>
    public const string Key = "zone", DeviceKey = "zone_device";

    /// <summary>The value of the person's choice that means "the zone of this device".</summary>
    public const string Device = "device";

    /// <summary>The short list a person chooses from (a person elsewhere chooses "as this device", which can be any zone). Names of the IANA database.</summary>
    public static readonly IReadOnlyList<string> Offered =
    [
        "UTC", "Europe/London", "Europe/Lisbon", "Europe/Berlin", "Europe/Athens", "Europe/Moscow", "Africa/Cairo", "Africa/Johannesburg", "Asia/Dubai", "Asia/Kolkata", "Asia/Bangkok",
        "Asia/Shanghai", "Asia/Tokyo", "Australia/Perth", "Australia/Sydney", "Pacific/Auckland", "America/Sao_Paulo", "America/New_York", "America/Chicago", "America/Denver", "America/Los_Angeles", "America/Anchorage", "Pacific/Honolulu",
    ];

    /// <summary>The part of the world a zone stands under in the picker.</summary>
    public enum Group { Europe, NorthAmerica, SouthAmerica, Asia, Africa, Oceania }

    /// <summary>One zone of the system's list: its IANA name, the country it lies in (ISO 3166 alpha-2 in capitals, empty when the system has no list of them) and its part of the world.</summary>
    public readonly record struct Entry(string Id, string Country, Group Part);

    private static readonly Lazy<IReadOnlyList<Entry>> Listed = new(ReadList);

    /// <summary>Every zone of the system, each once: the lines of the tz database's <c>zone.tab</c> (the file the runtime's zone data comes with), else the short list without countries.</summary>
    public static IReadOnlyList<Entry> All => Listed.Value;

    private static IReadOnlyList<Entry> ReadList()
    {
        const string file = "/usr/share/zoneinfo/zone.tab";
        var lines = File.Exists(file) ? File.ReadAllLines(file) : [];
        var entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
        foreach (var line in lines)
        {
            var cells = line.Split('\t');
            if (line.StartsWith('#') || cells.Length < 3 || cells[0].Length != 2 || !IsKnown(cells[2])) continue;
            entries.TryAdd(cells[2], new Entry(cells[2], cells[0], PartOf(cells[2], cells[0])));
        }
        if (entries.Count == 0)
            foreach (var id in Offered)
                if (id != "UTC" && IsKnown(id)) entries.TryAdd(id, new Entry(id, "", PartOf(id, "")));
        return [.. entries.Values];
    }

    private static readonly HashSet<string> South = new(StringComparer.Ordinal) { "AR", "BO", "BR", "CL", "CO", "EC", "FK", "GF", "GS", "GY", "PE", "PY", "SR", "UY", "VE" };

    /// <summary>The part of the world of a zone: by its name, and by its country where the name's first word is an ocean or "America".</summary>
    public static Group PartOf(string id, string country) => id[..Math.Max(0, id.IndexOf('/'))] switch
    {
        "Europe" or "Arctic" => Group.Europe,
        "Asia" => Group.Asia,
        "Africa" => Group.Africa,
        "America" => South.Contains(country) ? Group.SouthAmerica : Group.NorthAmerica,
        "Atlantic" => id is "Atlantic/Bermuda" ? Group.NorthAmerica : South.Contains(country) ? Group.SouthAmerica : id is "Atlantic/Cape_Verde" or "Atlantic/St_Helena" ? Group.Africa : Group.Europe,
        "Indian" => id is "Indian/Maldives" or "Indian/Chagos" ? Group.Asia : id is "Indian/Christmas" or "Indian/Cocos" ? Group.Oceania : Group.Africa,
        "Pacific" => country == "EC" ? Group.SouthAmerica : Group.Oceania,
        _ => Group.Oceania,       // Australia, and the stations of Antarctica
    };

    private static readonly ConcurrentDictionary<string, TimeZoneInfo?> Found = new(StringComparer.Ordinal);

    private volatile TimeZoneInfo _default = TimeZoneInfo.Utc;
    private volatile bool _defaultSet;

    /// <summary>The installation's zone: what a person sees on "as this device" until their device has told.</summary>
    public TimeZoneInfo Default => _default;

    /// <summary>Takes over the stored installation setting (a JSON string); null, unreadable or a zone this system does not know means UTC.</summary>
    public void Apply(string? json)
    {
        string? id = null;
        if (json is not null)
        {
            try { using var doc = JsonDocument.Parse(json); id = doc.RootElement.ValueKind == JsonValueKind.String ? doc.RootElement.GetString() : null; }
            catch (JsonException) { /* an unreadable value counts as not set */ }
        }
        _defaultSet = id is not null && TryFind(id, out _);
        _default = id is not null && TryFind(id, out var zone) ? zone : TimeZoneInfo.Utc;
    }

    /// <summary>
    /// The zone of a person when it is really known: their own choice, else the zone their device told, else the installation's when an administrator set one; null when none of the three is there (the installation's UTC is then only a fallback for display, not a fact).
    /// What must happen at the person's wall-clock time (quiet hours) uses this and does nothing when it is null.
    /// </summary>
    public TimeZoneInfo? Known(string? choice, string? device)
    {
        if (choice is { Length: > 0 } && choice != Device && TryFind(choice, out var chosen)) return chosen;
        if (device is { Length: > 0 } && TryFind(device, out var told)) return told;
        return _defaultSet ? _default : null;
    }

    /// <summary>The zone of a request's person: their choice, else the device's, else the installation's (a person without a session sees the installation's).</summary>
    public TimeZoneInfo For(Caller? caller) => caller is null ? _default : Of(caller.Zone, caller.DeviceZone);

    /// <summary>The same from the two stored values (the person's choice and the device's zone, either may be null).</summary>
    public TimeZoneInfo Of(string? choice, string? device)
    {
        if (choice is { Length: > 0 } && choice != Device) return TryFind(choice, out var chosen) ? chosen : _default;
        return device is { Length: > 0 } && TryFind(device, out var told) ? told : _default;
    }

    /// <summary>Whether this is the name of a zone the system knows (checked by letters, digits and <c>/ _ + -</c> first, so a name never reaches the file system as a path).</summary>
    public static bool IsKnown(string? id) => id is not null && TryFind(id, out _);

    public static bool TryFind(string id, out TimeZoneInfo zone)
    {
        zone = TimeZoneInfo.Utc;
        if (id.Length is 0 or > 40 || !Shaped(id)) return false;
        var found = Found.GetOrAdd(id, static name =>
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(name); }
            catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException) { return null; }
        });
        if (found is null) return false;
        zone = found;
        return true;
    }

    // "Area/Place" or "Area/Region/Place" of letters, digits, underscore, plus and minus; no dot, so no ".." and no hidden file
    private static bool Shaped(string id)
    {
        var slashes = 0;
        for (var i = 0; i < id.Length; i++)
        {
            var c = id[i];
            if (c == '/') { if (i == 0 || i == id.Length - 1 || id[i - 1] == '/' || ++slashes > 2) return false; }
            else if (!(char.IsAsciiLetterOrDigit(c) || c is '_' or '+' or '-')) return false;
        }
        return true;
    }
}
