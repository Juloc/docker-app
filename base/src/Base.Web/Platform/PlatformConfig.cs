using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Base.Accounts;
using Base.Core;
using Base.Data;
using Base.Web.Settings;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Base.Web;

/// <summary>
/// The settings the platform may read and change (<c>GET</c> and <c>PUT /api/configure</c>, decision 782, CONTRACT-05), kept where the app keeps its settings (OPS-03): a field is an installation setting of the app, whose rule checks and stores the value, or a <c>secret</c>, which is sealed
/// with the key that is not in the database (<see cref="SecretBox"/>) under a row no rule knows. A change is all or nothing: every key is checked first and every write is one transaction. The values of secrets never leave: the platform sees only <c>{"isSet":true}</c>.
/// An app reads a value with <see cref="GetTextAsync"/> and a secret with <see cref="GetSecretAsync"/>; while an environment variable fixes a field (<see cref="PlatformField.Env"/>) they answer with it.
/// </summary>
public sealed class PlatformConfig(BaseAppOptions options, SettingsStore store, SettingRules rules, SecretBox box, NpgsqlDataSource db, IConfiguration cfg, AuditStore audit)
{
    public const int MaxBody = 64 * 1024, MaxText = 1000;

    private static readonly Regex Email = new("^[^@\\s]+@[^@\\s]+\\.[^@\\s]+$", RegexOptions.CultureInvariant | RegexOptions.Compiled, TimeSpan.FromMilliseconds(250));

    internal IReadOnlyList<PlatformField> Fields => options.Platform?.Configure ?? [];

    /// <summary>Whether the platform's environment fixes this setting right now (its variable is set).</summary>
    public bool IsFixed(string key) => Fields.FirstOrDefault(f => f.Key == key) is { } f && PlatformEnv.Read(cfg, f.Env) is not null;

    private static Guid Owner(string key) => new(SHA256.HashData(Encoding.UTF8.GetBytes("platform.secret:" + key))[..16]);

    /// <summary>The value of a setting of text, number or choice as text: the environment's while it fixes it, else the stored one; null when none.</summary>
    public async Task<string?> GetTextAsync(string key, CancellationToken ct = default)
    {
        var f = Field(key);
        if (PlatformEnv.Read(cfg, f.Env) is { } fixedValue) return fixedValue;
        var all = await store.GetInstanceAsync(ct);
        if (!all.TryGetValue(f.Type == "secret" ? PlatformChecks.SecretRow(key) : key, out var json)) return null;
        using var doc = JsonDocument.Parse(json);
        return f.Type == "secret" ? box.OpenText(doc.RootElement.ValueKind == JsonValueKind.String ? doc.RootElement.GetString() : null, Owner(key)) : doc.RootElement.ValueKind == JsonValueKind.String ? doc.RootElement.GetString() : doc.RootElement.GetRawText();
    }

    /// <summary>The value of a secret in the clear, for the app's own code (never for an answer); null when none is set.</summary>
    public Task<string?> GetSecretAsync(string key, CancellationToken ct = default) => Field(key).Type == "secret" ? GetTextAsync(key, ct) : throw new ArgumentException($"'{key}' is not a secret of the platform settings.", nameof(key));

    private PlatformField Field(string key) => Fields.FirstOrDefault(f => f.Key == key) ?? throw new ArgumentException($"'{key}' is not a platform setting of this app.", nameof(key));

    /// <summary>The answer of <c>GET /api/configure</c>: <c>{"values":{key: value | null | {"isSet":bool}}}</c>.</summary>
    public async Task<byte[]> ValuesAsync(CancellationToken ct)
    {
        var all = await store.GetInstanceAsync(ct);
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteStartObject("values");
            foreach (var f in Fields)
            {
                w.WritePropertyName(f.Key);
                var env = PlatformEnv.Read(cfg, f.Env);
                if (f.Type == "secret")
                {
                    var set = env is not null || (all.TryGetValue(PlatformChecks.SecretRow(f.Key), out var s) && Opened(s, f.Key) is { Length: > 0 });
                    w.WriteStartObject(); w.WriteBoolean("isSet", set); w.WriteEndObject();
                }
                else if (env is not null) WriteEnv(w, f, env);
                else if (all.TryGetValue(f.Key, out var json)) { using var doc = JsonDocument.Parse(json); doc.RootElement.WriteTo(w); }
                else w.WriteNullValue();
            }
            w.WriteEndObject();
            w.WriteEndObject();
        }
        return ms.ToArray();
    }

    private string? Opened(string json, string key)
    {
        using var doc = JsonDocument.Parse(json);
        try { return box.OpenText(doc.RootElement.ValueKind == JsonValueKind.String ? doc.RootElement.GetString() : null, Owner(key)); }
        catch (Exception e) when (e is FormatException or CryptographicException) { return null; }
    }

    private static void WriteEnv(Utf8JsonWriter w, PlatformField f, string text)
    {
        if (f.Type == "number" && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var n)) w.WriteNumberValue(n);
        else if (f.Type == "bool" && bool.TryParse(text, out var b)) w.WriteBooleanValue(b);
        else w.WriteStringValue(text);
    }

    /// <summary>One change: the key, the setting's row, the stored JSON, or null to clear the row.</summary>
    private sealed record Change(string Row, string? Json);

    /// <summary>
    /// <c>PUT /api/configure</c>: checks every given key, and when all are fine writes them in ONE transaction (nothing is written when one is not). Errors are by key: <c>unknown</c>, <c>fixed</c>, <c>required</c>, or <c>invalid</c> with what is expected.
    /// An empty text (or null) clears a setting that is not required, and a secret. The history line names the keys, never a value.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, string>> PutAsync(JsonElement body, string lang, string? ip, CancellationToken ct)
    {
        var errors = new Dictionary<string, string>(StringComparer.Ordinal);
        var changes = new List<Change>();
        if (body.ValueKind != JsonValueKind.Object) return new Dictionary<string, string> { ["body"] = Msg.Object.For(lang) };
        foreach (var p in body.EnumerateObject())
        {
            if (Fields.FirstOrDefault(f => f.Key == p.Name) is not { } f) { errors[p.Name] = Msg.Unknown.For(lang); continue; }
            if (PlatformEnv.Read(cfg, f.Env) is not null) { errors[f.Key] = Msg.Fixed.For(lang); continue; }
            var (change, error) = Check(f, p.Value, lang);
            if (error is not null) errors[f.Key] = error; else changes.Add(change!);
        }
        if (errors.Count > 0) return errors;
        if (changes.Count == 0) return errors;
        // the writes of the settings store itself (the statements the installation page's service uses), all in one transaction; only settings of the app's own get here (PlatformChecks), none of the base's that need a live hook
        await using var tx = await SqlTx.BeginAsync(db, ct);
        foreach (var c in changes)
        {
            if (c.Json is null) await SettingsStore.DeleteInstanceAsync(tx, c.Row, ct);
            else await SettingsStore.SetInstanceAsync(tx, c.Row, c.Json, ct);
        }
        await audit.AddAsync(tx, PlatformCall.CallerName, "platform.configure", ip, string.Join(",", changes.Select(c => c.Row)), ct);
        await tx.CommitAsync(ct);
        return errors;
    }

    private (Change? Change, string? Error) Check(PlatformField f, JsonElement v, string lang)
    {
        var secret = f.Type == "secret";
        var row = secret ? PlatformChecks.SecretRow(f.Key) : f.Key;
        var clear = v.ValueKind == JsonValueKind.Null || v.ValueKind == JsonValueKind.String && v.GetString() is { Length: 0 };
        if (clear) return f.Required ? (null, Msg.Required.For(lang)) : (new Change(row, null), null);
        var wrong = (null as Change, Msg.Invalid.For(lang));
        string? json;
        switch (f.Type)
        {
            case "secret":
                if (v.ValueKind != JsonValueKind.String || v.GetString() is not { Length: <= MaxText } text || text.Any(char.IsControl)) return wrong;
                json = JsonSerializer.Serialize(box.SealText(text, Owner(f.Key)));
                return (new Change(row, json), null);
            case "bool":
                if (v.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return wrong;
                break;
            case "number":
                if (v.ValueKind != JsonValueKind.Number || !v.TryGetDouble(out var n) || double.IsNaN(n) || double.IsInfinity(n) || n < f.Min || n > f.Max) return wrong;
                break;
            case "select":
                if (v.ValueKind != JsonValueKind.String || !f.Options.Any(o => o.Value == v.GetString())) return wrong;
                break;
            default:      // text, url, email
                if (v.ValueKind != JsonValueKind.String || v.GetString() is not { Length: <= MaxText } t || t.Any(char.IsControl)) return wrong;
                if (f.Type == "url" && !(Uri.TryCreate(t, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && uri.Host.Length > 0 && uri.UserInfo.Length == 0)) return wrong;
                try
                {
                    if (f.Type == "email" && !Email.IsMatch(t)) return wrong;
                    if (f.Pattern is { } pattern && !Regex.IsMatch(t, pattern, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(250))) return wrong;
                }
                catch (RegexMatchTimeoutException) { return wrong; }
                break;
        }
        // the rule of the app's own setting decides the stored form (and may refuse what the type allowed)
        json = rules.Find(SettingScope.Instance, f.Key)!.Normalize(v);
        return json is null ? wrong : (new Change(row, json), null);
    }

    /// <summary>The texts of the answers, by language (the same two languages as everything the platform reads).</summary>
    private static class Msg
    {
        public static readonly Localized Object = new("The body is a JSON object of the changed keys.", "Der Inhalt ist ein JSON-Objekt der geänderten Schlüssel.");
        public static readonly Localized Unknown = new("This setting does not exist.", "Diese Einstellung gibt es nicht.");
        public static readonly Localized Fixed = new("The environment fixes this value; it cannot be changed here.", "Dieser Wert ist durch die Umgebung festgelegt und lässt sich hier nicht ändern.");
        public static readonly Localized Required = new("A value is required.", "Ein Wert ist nötig.");
        public static readonly Localized Invalid = new("The value is not valid for this setting.", "Der Wert ist für diese Einstellung nicht gültig.");
    }
}
