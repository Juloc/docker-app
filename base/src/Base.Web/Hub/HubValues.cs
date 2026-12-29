using System.Text.Json;
using Base.Accounts;
using Base.Web.Settings;

namespace Base.Web;

/// <summary>What the hub sent about a person, checked like a value the person types (decision 1138): the same rule of the same setting, and only the five keys of <see cref="HubLayer.Keys"/>.</summary>
public static class HubValues
{
    /// <summary>
    /// Key to stored JSON, for every value that may count; a value the rule refuses is left out. So is a word that means "not set" at the hub (<c>system</c>, <c>device</c>, <c>app</c>): then the app's default counts, as with no value.
    /// The hub's <c>locale</c> may carry a region (<c>de-DE</c>): the language is its first part.
    /// </summary>
    public static Dictionary<string, string> Clean(SettingRules rules, IReadOnlyDictionary<string, string>? sent)
    {
        var clean = new Dictionary<string, string>(StringComparer.Ordinal);
        if (sent is null) return clean;
        foreach (var key in HubLayer.Keys)
        {
            if (!sent.TryGetValue(key, out var value)) continue;
            if (key == "lang") value = value.Split('-', '_')[0].ToLowerInvariant();
            if (value is "system" or "device" or "app") continue;
            if (rules.Find(SettingScope.Person, key)?.Normalize(JsonSerializer.SerializeToElement(value)) is { } json) clean[key] = json;
        }
        return clean;
    }
}
