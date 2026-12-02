using Base.Data;

namespace Base.Web.Settings;

/// <summary>
/// Reading the stored settings over the request's own read connection (<c>c.Sql</c>), so a service of an app that needs a setting of the installation or of the person can be a real <see cref="Service.Op.Read"/> (SVC-01) and
/// not an <c>Execute</c> that goes round it through <see cref="SettingsStore"/> (which has its own connection). The base keeps no copy of the settings in memory (only the trusted proxies, which are applied at once), so a read is one
/// statement: one trip alone, or no trip of its own when it travels in the batch of a read the service makes anyway (<see cref="AddInstance"/>, <see cref="AddPerson"/>; PERF-02 counts trips). Only the keys the app declared
/// are returned (OPS-03): a value left over from an old version is not shown. The id of the person is the caller's, never an input (DATA-03).
/// </summary>
public static class SettingsRead
{
    /// <summary>The settings of the installation by key, as JSON: one statement on the read connection.</summary>
    public static async ValueTask<Dictionary<string, string>> InstanceAsync(this SqlScope sql, SettingRules rules, CancellationToken ct) =>
        Declared(await sql.QueryAsync(SettingsStore.InstanceSql, Pair, ct), rules, SettingScope.Instance);

    /// <summary>The stored settings of a person by key, as JSON: one statement on the read connection.</summary>
    public static async ValueTask<Dictionary<string, string>> PersonAsync(this SqlScope sql, SettingRules rules, Guid userId, CancellationToken ct) =>
        Declared(await sql.QueryAsync(SettingsStore.PersonSql, Pair, ct, userId), rules, SettingScope.Person);

    /// <summary>Adds the read of the installation's settings to a batch that travels in one trip with the service's other reads; make the map with <see cref="Declared"/> after <c>RunAsync</c>.</summary>
    public static SqlBatch.Rows<(string Key, string Json)> AddInstance(this SqlBatch batch) => batch.Add(SettingsStore.InstanceSql, Pair);

    /// <summary>The same for the stored settings of a person.</summary>
    public static SqlBatch.Rows<(string Key, string Json)> AddPerson(this SqlBatch batch, Guid userId) => batch.Add(SettingsStore.PersonSql, Pair, userId);

    /// <summary>The rows of one of the reads above as a map, with only the keys the app declared for the scope.</summary>
    public static Dictionary<string, string> Declared(SqlBatch.Rows<(string Key, string Json)> rows, SettingRules rules, SettingScope scope) => Declared(rows.Items, rules, scope);

    private static Dictionary<string, string> Declared(List<(string Key, string Json)> rows, SettingRules rules, SettingScope scope)
    {
        var map = new Dictionary<string, string>(rows.Count);
        foreach (var (key, json) in rows) if (rules.Find(scope, key) is not null) map[key] = json;
        return map;
    }

    private static (string Key, string Json) Pair(Npgsql.NpgsqlDataReader r) => (r.GetString(0), r.GetString(1));
}
