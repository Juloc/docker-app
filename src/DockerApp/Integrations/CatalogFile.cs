using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using DockerApp.Machine;

namespace DockerApp;

/// <summary>One version of an app that the catalog names (DESIGN section 3: what the machine's copy holds per version).</summary>
public sealed record CatalogVersion(string AppId, string Version, string Fingerprint, DateTimeOffset? MayRunFrom, bool Vetoed, bool AllowedNow);

/// <summary>The catalog as read: its state and all its versions.</summary>
public sealed record CatalogData(CatalogState State, IReadOnlyList<CatalogVersion> Versions)
{
    public static readonly CatalogData Missing = new(CatalogState.Missing, []);
    public static readonly CatalogData Refused = new(CatalogState.Refused, []);
}

/// <summary>
/// Reads the catalog file of this machine, strictly, once per look. Step D1 has no network: the file is a local one (<c>DOCKER_CATALOG</c>, else <c>catalog.json</c> in the data folder; the example is
/// <c>docs/catalog.example.json</c>). Later the machine's own copy, written by root, stands here (DESIGN section 3). Valid UTF-8 JSON, at most 256 KiB, every value by its pattern; a file that breaks one
/// rule is refused as a whole and the page says so. A description, a name or a note is never read: only what a guard would read.
/// </summary>
public sealed partial class CatalogFile(IConfiguration configuration)
{
    private const int MaxBytes = 256 * 1024;

    [GeneratedRegex(@"^[a-z][a-z0-9-]{0,31}$")] private static partial Regex AppPattern();
    [GeneratedRegex(@"^\d{1,5}\.\d{1,5}\.\d{1,5}$")] private static partial Regex VersionPattern();
    [GeneratedRegex(@"^sha256:[0-9a-f]{64}$")] private static partial Regex FingerprintPattern();

    public string Path => configuration["DOCKER_CATALOG"] is { Length: > 0 } p ? p : System.IO.Path.Combine(configuration["BASE_DATA"] is { Length: > 0 } d ? d : "data", "catalog.json");

    public CatalogData Read()
    {
        try
        {
            var info = new FileInfo(Path);
            if (!info.Exists) return CatalogData.Missing;
            if (info.Length > MaxBytes) return CatalogData.Refused;
            var bytes = File.ReadAllBytes(Path);
            return Parse(bytes);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return CatalogData.Refused; }
    }

    /// <summary>Strict reading of the file's bytes. Public for the tests.</summary>
    public static CatalogData Parse(byte[] bytes)
    {
        try
        {
            if (HasKeyTwice(bytes)) return CatalogData.Refused;
            using var doc = JsonDocument.Parse(bytes, new JsonDocumentOptions { AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow, MaxDepth = 8 });
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("apps", out var apps) || apps.ValueKind != JsonValueKind.Array) return CatalogData.Refused;
            var found = new List<CatalogVersion>();
            var seen = new HashSet<string>();
            foreach (var app in apps.EnumerateArray())
            {
                if (app.ValueKind != JsonValueKind.Object || Text(app, "id") is not { } id || !AppPattern().IsMatch(id) || !app.TryGetProperty("versions", out var versions) || versions.ValueKind != JsonValueKind.Array) return CatalogData.Refused;
                foreach (var v in versions.EnumerateArray())
                {
                    if (v.ValueKind != JsonValueKind.Object) return CatalogData.Refused;
                    var version = Text(v, "version"); var fingerprint = Text(v, "fingerprint");
                    if (version is null || fingerprint is null || !VersionPattern().IsMatch(version) || !FingerprintPattern().IsMatch(fingerprint)) return CatalogData.Refused;
                    // the history only grows (T6): a version or a fingerprint named twice is a catalog that contradicts itself
                    if (!seen.Add(id + "/" + version) || !seen.Add(fingerprint)) return CatalogData.Refused;
                    DateTimeOffset? from = null;
                    if (v.TryGetProperty("may_run_from", out var f))
                    {
                        if (f.ValueKind != JsonValueKind.String || !DateTimeOffset.TryParse(f.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t)) return CatalogData.Refused;
                        from = t;
                    }
                    found.Add(new CatalogVersion(id, version, fingerprint, from, Flag(v, "vetoed"), Flag(v, "allowed_now")));
                }
            }
            return new CatalogData(CatalogState.Ok, found);
        }
        catch (JsonException) { return CatalogData.Refused; }
    }

    /// <summary>A key twice in one object is refused (the same strictness as the filter's front door): the parser would silently take one of them.</summary>
    private static bool HasKeyTwice(byte[] bytes)
    {
        var reader = new Utf8JsonReader(bytes, new JsonReaderOptions { MaxDepth = 8 });
        var keys = new Stack<HashSet<string>>();
        while (reader.Read())
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.StartObject: keys.Push([]); break;
                case JsonTokenType.EndObject: keys.Pop(); break;
                case JsonTokenType.PropertyName: if (!keys.Peek().Add(reader.GetString()!)) return true; break;
            }
        }
        return false;
    }

    private static string? Text(JsonElement o, string name) => o.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
    private static bool Flag(JsonElement o, string name) => o.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.True;

    /// <summary>"1.4.2" to a comparable number; the patterns above keep every part below 100000.</summary>
    public static long Order(string version)
    {
        var p = version.Split('.');
        return long.Parse(p[0]) * 10_000_000_000L + long.Parse(p[1]) * 100_000L + long.Parse(p[2]);
    }
}
