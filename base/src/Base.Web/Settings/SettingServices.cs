using System.Text.Json;
using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;

namespace Base.Web.Settings;

/// <summary>
/// The stored settings of the person (language, light or dark, colour, and the app's own), by key as JSON, and only the keys the app declared for a person (OPS-03): a value left over from an old version is not shown. The id of the person is the
/// caller's, never an input (DATA-03). Any signed-in person, whatever the role (<see cref="Permissions.Session"/>).
/// </summary>
[Tool]
public sealed class ReadPersonSettings(SettingRules rules) : Service<None, IReadOnlyDictionary<string, string>>
{
    public override ServiceInfo Info => new(Op.Read, Permissions.Session);

    protected override async ValueTask<Result<IReadOnlyDictionary<string, string>>> Run(Call<None> c)
    {
        return await c.Sql.PersonAsync(rules, c.UserId, c.Ct);
    }
}

/// <summary>The stored settings of the installation (the trusted proxies), only the declared keys. For whoever holds <see cref="BasePermissions.Settings"/> (the role admin always).</summary>
[NoTool("installation settings are the administrator's page, not for an AI")]
public sealed class ReadInstallationSettings(SettingRules rules) : Service<None, IReadOnlyDictionary<string, string>>
{
    public override ServiceInfo Info => new(Op.Read, BasePermissions.Settings, Area.Admin);

    protected override async ValueTask<Result<IReadOnlyDictionary<string, string>>> Run(Call<None> c)
    {
        return await c.Sql.InstanceAsync(rules, c.Ct);
    }
}

/// <summary>
/// Writes settings of the installation. Every key must be a setting of the installation that the app declared and every value must pass the rule of its key, so a form cannot make the server store anything it likes (OPS-03); unknown keys are
/// refused before anything is written. A null value takes the setting back to its default. The trusted proxies, the default time zone, the address of the app (passkeys) and the registration mode take effect at once (the server's own memory is told, as in 0.x). It asks for no new proof, as in 0.x. Execute, not Write: the logic of the store owns its statements and the proxy list in memory is changed after them.
/// </summary>
[NoTool("changes how the whole installation is reached and trusted")]
public sealed class SaveInstallationSettings(SettingRules rules, SettingsStore store, ProxyTrust proxies, Zones zones, PasskeySite passkeys, RegistrationPolicy registration, TextCatalog texts) : Service<SaveSettingsInput, None>
{
    public override ServiceInfo Info => new(Op.Execute, BasePermissions.Settings, Area.Admin) { Danger = Danger.Dangerous };

    /// <summary>The checked values by key (null: back to the default), and the wrong keys.</summary>
    private (string[] Keys, string?[] Values, Validator Check) Clean(SaveSettingsInput input)
    {
        var v = new Validator();
        var keys = new List<string>();
        var values = new List<string?>();
        foreach (var change in input.Changes)
        {
            if (rules.Find(SettingScope.Instance, change.Key) is not { } rule) { v.Fail(change.Key, Validator.NotValid); continue; }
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
        for (var i = 0; i < keys.Length; i++)
        {
            if (values[i] is { } json) await store.SetInstanceAsync(keys[i], json, c.Ct);
            else await store.DeleteInstanceAsync(keys[i], c.Ct);
            if (keys[i] == ProxyTrust.SettingKey) proxies.Apply(values[i]);
            if (keys[i] == Zones.Key) zones.Apply(values[i]);
            if (keys[i] == SettingRules.DefaultLanguageKey) texts.ApplyDefault(values[i]);
            if (keys[i] == PasskeySite.SettingKey) passkeys.Apply(values[i]);
            if (keys[i] == RegistrationPolicy.SettingKey) registration.Apply(values[i]);
        }
        return new None();
    }
}
