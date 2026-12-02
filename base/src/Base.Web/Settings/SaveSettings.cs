using System.Text.Json;
using Base.Core;
using Base.Service;

namespace Base.Web.Settings;

/// <summary>
/// One setting to write: its key, and its value as JSON as the server stores it (the rule of the key checks and rewrites it, OPS-03). A null value takes the setting back to its default (the person's colour:
/// the app's own again).
/// </summary>
public sealed record SettingChange(string Key, string? Json)
{
    public static SettingChange Text(string key, string value) => new(key, JsonSerializer.Serialize(value));
    public static SettingChange Flag(string key, bool value) => new(key, value ? "true" : "false");
    public static SettingChange Reset(string key) => new(key, null);

    /// <summary>A list of texts: a JSON array (a <see cref="SettingRule.TextList"/> setting).</summary>
    public static SettingChange List(string key, IEnumerable<string> values) => new(key, JsonSerializer.Serialize(values));
}

public sealed record SaveSettingsInput(IReadOnlyList<SettingChange> Changes);

/// <summary>
/// Writes the person's own settings (language, light or dark, colour, and the app's own): one call, one transaction, with the session still checked inside it (AUTH-12). Every key must be a
/// setting of the person that the app declared, and every value must pass the rule of its key, so a form cannot make the server store anything it likes (OPS-03). Any signed-in person may change their own
/// settings, whatever the role (<see cref="Permissions.Session"/>); the statements name the person (DATA-03).
/// </summary>
[NoTool("a person's own settings are changed on the settings page")]
public sealed class SaveSettings(SettingRules rules) : Service<SaveSettingsInput, None>
{
    public override ServiceInfo Info => new(Op.Write, Permissions.Session);

    /// <summary>The checked values by key (null: back to the default), and the wrong keys.</summary>
    private (string[] Keys, string?[] Values, Validator Check) Clean(SaveSettingsInput input)
    {
        var v = new Validator();
        var keys = new List<string>();
        var values = new List<string?>();
        foreach (var change in input.Changes)
        {
            if (rules.Find(SettingScope.Person, change.Key) is not { } rule) { v.Fail(change.Key, Validator.NotValid); continue; }
            if (change.Json is null) { keys.Add(change.Key); values.Add(null); continue; }
            string? stored = null;
            try { using var doc = JsonDocument.Parse(change.Json); stored = rule.Normalize(doc.RootElement.Clone()); }
            catch (JsonException) { /* not JSON at all: the same as a value the rule refuses */ }
            if (stored is null) { v.Fail(change.Key, Validator.NotValid); continue; }
            keys.Add(change.Key);
            values.Add(stored);
        }
        return ([.. keys], [.. values], v);
    }

    protected override Error? Validate(SaveSettingsInput input) => Clean(input).Check.Error;

    protected override async ValueTask<Result<None>> Run(Call<SaveSettingsInput> c)
    {
        var (keys, values, _) = Clean(c.In);
        var setKeys = new List<string>();
        var setValues = new List<string>();
        var resetKeys = new List<string>();
        for (var i = 0; i < keys.Length; i++)
        {
            if (values[i] is { } json) { setKeys.Add(keys[i]); setValues.Add(json); }
            else resetKeys.Add(keys[i]);
        }
        if (setKeys.Count > 0) await c.Tx.ExecAsync(SettingsStore.UpsertManySql, c.Ct, c.UserId, setKeys.ToArray(), setValues.ToArray());
        if (resetKeys.Count > 0) await c.Tx.ExecAsync(SettingsStore.DeleteManySql, c.Ct, c.UserId, resetKeys.ToArray());
        return new None();
    }
}
