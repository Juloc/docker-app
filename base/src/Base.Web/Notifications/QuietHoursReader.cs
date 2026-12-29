using System.Text.Json;
using Base.Data;
using Base.Service;

namespace Base.Web.Notifications;

/// <summary>A person's quiet hours with the time zone they count in (null when it is not known: then nothing is held back) and the language they read (null: the app's default), read from their own settings.</summary>
public sealed record QuietPerson(QuietSettings Settings, TimeZoneInfo? Zone, string? Language);

/// <summary>
/// Reads the quiet hours of one person for the code that has no request (the notifier that stores a notice, the worker that tells the summary): the person's own settings in one statement that names them (DATA-03), and the zone by the rule of
/// <see cref="Zones.Known"/> (their choice, else their device's, else the installation's). A value that cannot be read is the default of that part.
/// </summary>
public class QuietHoursReader(DataSources data, Zones zones)
{
    internal const string Sql = "select key, value::text from person_settings where user_id = $1 and key = any($2)";
    internal static readonly string[] Keys = [QuietHours.OnKey, QuietHours.FromKey, QuietHours.ToKey, QuietHours.DaysKey, Zones.Key, Zones.DeviceKey, "lang"];

    public virtual async Task<QuietPerson> ForAsync(Guid person, CancellationToken ct)
    {
        var rows = await data.Read.QueryAsync(Sql, static r => (r.GetString(0), r.GetString(1)), ct, person, Keys);
        return Of(rows);
    }

    /// <summary>The same inside a write that is open already (the notifier's own transaction): no trip of its own.</summary>
    public async Task<QuietPerson> ForAsync(SqlTx tx, Guid person, CancellationToken ct) =>
        Of(await tx.QueryAsync(Sql, static r => (r.GetString(0), r.GetString(1)), ct, person, Keys));

    private QuietPerson Of(IEnumerable<(string, string)> rows)
    {
        var stored = rows.ToDictionary(x => x.Item1, x => x.Item2);
        return new QuietPerson(QuietSettings.Of(stored), zones.Known(Text(stored, Zones.Key), Text(stored, Zones.DeviceKey)), Text(stored, "lang"));
    }

    private static string? Text(Dictionary<string, string> stored, string key)
    {
        if (!stored.TryGetValue(key, out var json)) return null;
        try { return JsonSerializer.Deserialize<string>(json); }
        catch (JsonException) { return null; }
    }
}
