using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Base.Accounts;
using Base.Service;

namespace Base.Web.Settings;

/// <summary>Whom a setting belongs to: one person (follows them to every device) or the whole installation (changed by an administrator).</summary>
public enum SettingScope { Person, Instance }

/// <summary>
/// One setting the server knows. <see cref="Normalize"/> checks a value and writes it anew in its stored form, or returns null when it is not allowed:
/// unknown fields fall away, lengths and counts are limited. So a browser cannot make the server store anything it likes (OPS-03).
/// </summary>
public sealed record SettingRule(string Key, SettingScope Scope, Func<JsonElement, string?> Normalize)
{
    // without escaping of + and umlauts: the result is JSON for the database and the API, not HTML
    private static readonly JsonWriterOptions Plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static string Write(Action<Utf8JsonWriter> write)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, Plain)) write(w);
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    /// <summary>One of a fixed set of words.</summary>
    public static SettingRule OneOf(string key, SettingScope scope, params string[] allowed) => new(key, scope, v =>
        v.ValueKind == JsonValueKind.String && v.GetString() is { } s && allowed.Contains(s) ? Write(w => w.WriteStringValue(s)) : null);

    public static SettingRule Bool(string key, SettingScope scope) => new(key, scope, v =>
        v.ValueKind is JsonValueKind.True or JsonValueKind.False ? (v.GetBoolean() ? "true" : "false") : null);

    public static SettingRule Int(string key, SettingScope scope, int min, int max) => new(key, scope, v =>
        v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) && n >= min && n <= max ? n.ToString() : null);

    /// <summary>A whole number of 64 bits (a size in bytes, a count that outgrows an int), stored as it is written.</summary>
    public static SettingRule Long(string key, SettingScope scope, long min, long max) => new(key, scope, v =>
        v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) && n >= min && n <= max ? n.ToString(System.Globalization.CultureInfo.InvariantCulture) : null);

    /// <summary>A colour as <c>#rrggbb</c> (0.5.1, COLOR-01), stored in lower case.</summary>
    public static SettingRule Colour(string key, SettingScope scope) => new(key, scope, v =>
        v.ValueKind == JsonValueKind.String && v.GetString() is { Length: 7 } s && s[0] == '#' && s.Skip(1).All(char.IsAsciiHexDigit) ? Write(w => w.WriteStringValue(s.ToLowerInvariant())) : null);

    /// <summary>A colour as <see cref="Colour"/> writes it, or the one other word <paramref name="other"/>.</summary>
    public static SettingRule ColourOr(string key, SettingScope scope, string other)
    {
        var colour = Colour(key, scope);
        return new(key, scope, v => v.ValueKind == JsonValueKind.String && v.GetString() == other ? Write(w => w.WriteStringValue(other)) : colour.Normalize(v));
    }

    /// <summary>The name of a zone the system knows, or the one other word <paramref name="other"/>.</summary>
    public static SettingRule ZoneOr(string key, SettingScope scope, string other) => new(key, scope, v =>
        v.ValueKind == JsonValueKind.String && v.GetString() is { } s && (s == other || Zones.IsKnown(s)) ? Write(w => w.WriteStringValue(s)) : null);

    /// <summary>The name of a time zone the system knows (<see cref="Zones.IsKnown"/>), stored as it is written.</summary>
    public static SettingRule Zone(string key, SettingScope scope) => new(key, scope, v =>
        v.ValueKind == JsonValueKind.String && v.GetString() is { } s && Zones.IsKnown(s) ? Write(w => w.WriteStringValue(s)) : null);

    /// <summary>A short text without control characters.</summary>
    public static SettingRule Text(string key, SettingScope scope, int max) => new(key, scope, v =>
        v.ValueKind == JsonValueKind.String && v.GetString() is { } s && s.Length <= max && !s.Any(char.IsControl) ? Write(w => w.WriteStringValue(s.Trim())) : null);

    /// <summary>A list of short texts, each checked by <paramref name="itemOk"/>.</summary>
    public static SettingRule TextList(string key, SettingScope scope, int maxItems, int maxLength, Func<string, bool>? itemOk = null) => new(key, scope, v =>
    {
        if (v.ValueKind != JsonValueKind.Array || v.GetArrayLength() > maxItems) return null;
        var items = new List<string>();
        foreach (var e in v.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.String || e.GetString()?.Trim() is not { Length: > 0 } s || s.Length > maxLength || s.Any(char.IsControl)) return null;
            if (itemOk is not null && !itemOk(s)) return null;
            items.Add(s);
        }
        return Write(w => { w.WriteStartArray(); foreach (var s in items) w.WriteStringValue(s); w.WriteEndArray(); });
    });
}

/// <summary>Every setting of the app, by key. There are only these.</summary>
public sealed class SettingRules
{
    /// <summary>The installation's default language (decision 802): not <c>lang</c>, which is the person's own key, so a key means one thing in each place it is read.</summary>
    public const string DefaultLanguageKey = "default_lang";

    private readonly Dictionary<(SettingScope, string), SettingRule> _rules = [];

    public SettingRules(IEnumerable<SettingRule> rules)
    {
        foreach (var r in rules)
            if (!_rules.TryAdd((r.Scope, r.Key), r)) throw new InvalidOperationException($"The setting '{r.Key}' is defined twice.");
    }

    public SettingRule? Find(SettingScope scope, string key) => _rules.GetValueOrDefault((scope, key));

    /// <summary>The setting of an app that takes people in by itself (<see cref="BaseAppOptions.Registration"/>, decision 401): one of the four words of <see cref="RegistrationWords"/>; the rule is not there for any other app.</summary>
    public static IReadOnlyList<SettingRule> OfRegistration => [SettingRule.OneOf(RegistrationPolicy.SettingKey, SettingScope.Instance, [.. RegistrationWords.All])];

    /// <summary>The two settings of the file part (decision 407, FILE-01), only for an app that sets <see cref="BaseAppOptions.Files"/>: the largest file and the space of a person, in megabytes. They are changed on <c>/settings/installation</c>.</summary>
    public static IReadOnlyList<SettingRule> OfFiles =>
    [
        SettingRule.Int(FileRules.MaxMbKey, SettingScope.Instance, 1, FileRules.MaxMbLimit),
        SettingRule.Int(FileRules.QuotaMbKey, SettingScope.Instance, 1, FileRules.QuotaMbLimit),
    ];

    /// <summary>The settings every app has: language, light or dark, the own colour (0.5.1) and the time zone (1.0) per person, the trusted proxies and the address of the app (for passkeys) for the installation, and those of the AI (<see cref="HubAi.Rules"/>).</summary>
    public static IReadOnlyList<SettingRule> OfTheBase => OfTheBaseFor(Base.Ui.Texts.Languages);

    /// <summary>The same for an app that offers these languages (decision 561): the person's <c>lang</c> is one of them or <c>system</c>.</summary>
    public static IReadOnlyList<SettingRule> OfTheBaseFor(IReadOnlyList<string> languages) =>
    [
        SettingRule.OneOf("lang", SettingScope.Person, [.. languages, "system"]),
        SettingRule.OneOf(DefaultLanguageKey, SettingScope.Instance, [.. languages]),       // the installation's language for whoever has no choice and whose browser says none the app offers (decision 802); the first start's welcome step sets it
        SettingRule.OneOf("scheme", SettingScope.Person, "auto", "light", "dark"),
        SettingRule.Bool(Base.Ui.PageKeys.Setting, SettingScope.Person),       // single-key shortcuts of the pages, on unless the person turned them off (decision 950)
        SettingRule.ColourOr("accent", SettingScope.Person, "app"),     // "app": the app's own, over a colour the hub sent (decision 1138)
        SettingRule.OneOf("density", SettingScope.Person, "app", "compact", "normal", "airy"),     // the person's density wins over the app's; "app" gives it back (COLOR-01)
        SettingRule.ZoneOr(Zones.Key, SettingScope.Person, Zones.Device),     // any zone the system knows, or "as this device"
        SettingRule.Zone(Zones.DeviceKey, SettingScope.Person),
        SettingRule.Zone(Zones.Key, SettingScope.Instance),
        new(PasskeySite.SettingKey, SettingScope.Instance, PasskeySite.NormalizeSetting),       // the address of the app, the one thing passkeys are bound to (AUTH-17): an origin with a host name, nothing else
        SettingRule.TextList(ProxyTrust.SettingKey, SettingScope.Instance, maxItems: 20, maxLength: 50, itemOk: ProxyTrust.IsEntry),
        SettingRule.Int(AiChangeJob.KeepDaysKey, SettingScope.Instance, AiChangeJob.MinKeepDays, AiChangeJob.MaxKeepDays),         // how many days the archive and the changes of an AI are kept (TOOL-06)
        SettingRule.OneOf(AiToolsSwitch.Key, SettingScope.Person, AiToolsSwitch.On, AiToolsSwitch.Off),          // "The AI may use my tools" (TOOL-02, decision 557); without a value the app's default counts
        .. Base.Web.Notifications.QuietHours.Rules,
        .. HubAi.Rules,
    ];
}
