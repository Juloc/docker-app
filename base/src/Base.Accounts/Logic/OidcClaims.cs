using System.Text.Json;

namespace Base.Accounts;

/// <summary>
/// What an outside provider says about a person's rights, in the shape the base keeps (AUTH-19): <c>entitlements</c> a list of words (at most 100, each 1 to 64 characters), quotas a map of names (1 to 64 characters) to finite numbers (at most 50). Anything else is left out, not repaired.
/// The base gives them no effect; they are stored on the person at every sign-in and an app reads them through the Caller.
/// </summary>
public static class OidcClaims
{
    public const int MaxEntitlements = 100, MaxQuotas = 50, MaxName = 64;

    public static IReadOnlyList<string> List(JsonElement? claim)
    {
        if (claim is not { ValueKind: JsonValueKind.Array } array) return [];
        var list = new List<string>();
        foreach (var e in array.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.String || e.GetString() is not { Length: > 0 and <= MaxName } word || word.Any(char.IsControl) || list.Contains(word)) continue;
            list.Add(word);
            if (list.Count == MaxEntitlements) break;
        }
        return list;
    }

    public static IReadOnlyDictionary<string, double> Map(JsonElement? claim)
    {
        var map = new Dictionary<string, double>();
        if (claim is not { ValueKind: JsonValueKind.Object } obj) return map;
        foreach (var p in obj.EnumerateObject())
        {
            if (p.Name.Length is 0 or > MaxName || p.Name.Any(char.IsControl) || p.Value.ValueKind != JsonValueKind.Number || !p.Value.TryGetDouble(out var n) || !double.IsFinite(n)) continue;
            map[p.Name] = n;
            if (map.Count == MaxQuotas) break;
        }
        return map;
    }

    internal static string Write(IReadOnlyList<string> list) => JsonSerializer.Serialize(list);

    internal static string Write(IReadOnlyDictionary<string, double> map) => JsonSerializer.Serialize(map);

    /// <summary>The stored list again; a value that is not one is an empty list.</summary>
    public static IReadOnlyList<string> ReadList(string? json)
    {
        if (string.IsNullOrEmpty(json)) return [];
        try { using var doc = JsonDocument.Parse(json); return List(doc.RootElement.Clone()); }
        catch (JsonException) { return []; }
    }

    /// <summary>The stored map again; a value that is not one is an empty map.</summary>
    public static IReadOnlyDictionary<string, double> ReadMap(string? json)
    {
        if (string.IsNullOrEmpty(json)) return new Dictionary<string, double>();
        try { using var doc = JsonDocument.Parse(json); return Map(doc.RootElement.Clone()); }
        catch (JsonException) { return new Dictionary<string, double>(); }
    }
}
