using System.Text.Json;
using Base.Accounts;
using Base.Service;
using Base.Ui;
using Base.Web.Settings;

namespace Base.Web.Door;

/// <summary>
/// Keeps the two answers of the welcome step of the first start (decision 802) once the first account exists: the language and the time zone become the installation's defaults (the settings <c>lang</c> and <c>zone</c> of the installation, OPS-03: each goes through its rule, so only a language
/// the app offers and a zone this system knows are stored) and the language also becomes the new administrator's own <c>lang</c>, so their pages speak what they chose. A word the rules refuse is left out; the account does not depend on it.
/// </summary>
internal sealed class FirstStartDefaults(SettingRules rules, SettingsStore store, Zones zones, TextCatalog texts) : IFirstStartDefaults
{
    public async Task ApplyAsync(Guid person, string? language, string? zone, CancellationToken ct)
    {
        if (Stored(SettingScope.Instance, SettingRules.DefaultLanguageKey, language) is { } lang)
        {
            await store.SetInstanceAsync(SettingRules.DefaultLanguageKey, lang, ct);
            texts.ApplyDefault(lang);
            if (Stored(SettingScope.Person, "lang", language) is { } own) await store.SetAsync(person, "lang", own, ct);
        }
        if (Stored(SettingScope.Instance, Zones.Key, zone) is { } zoneJson)
        {
            await store.SetInstanceAsync(Zones.Key, zoneJson, ct);
            zones.Apply(zoneJson);
        }
    }

    /// <summary>The value as the rule of that setting stores it, or null when it is empty or the rule refuses it.</summary>
    private string? Stored(SettingScope scope, string key, string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 60 || rules.Find(scope, key) is not { } rule) return null;
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(value.Trim()));
        return rule.Normalize(doc.RootElement.Clone());
    }
}
