using System.Text.Json;

namespace Base.Web;

/// <summary>What Google's client file holds that the base uses: the id, the secret and the return addresses. The secret never leaves the server again.</summary>
public sealed record OutsideClientFileContent(string ClientId, string ClientSecret, string[] RedirectUris);

/// <summary>
/// Reads the file an administrator downloads for a web client in the Google console ("Download JSON"): <c>{"web": {"client_id", "client_secret", "redirect_uris", ...}}</c>.
/// Strict on purpose: at most 16 KB, plain JSON of shallow depth with no comments or trailing commas, and ONLY the three fields are read (nothing else of the file is kept or looked at).
/// A failure is a short code (<c>outside.file_*</c>) with a text of its own; the content is never put in a message.
/// </summary>
public static class OutsideClientFile
{
    public const int MaxBytes = 16 * 1024;

    private const int MaxUris = 20, MaxUriLength = 300;

    private static readonly JsonDocumentOptions Strict = new() { MaxDepth = 8, AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow };

    /// <summary>The codes a refused file or upload can come back with (each has its text <c>err.&lt;code&gt;</c>).</summary>
    public static readonly IReadOnlyList<string> Codes = ["outside.file_type", "outside.file_too_big", "outside.file_missing", "outside.file_json", "outside.file_fields"];

    /// <summary>The check that needs no content: a name that ends in <c>.json</c>.</summary>
    public static string? RefuseName(string? fileName) =>
        fileName is { Length: > 0 and <= 255 } && fileName.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? null : "outside.file_type";

    public static (OutsideClientFileContent? Content, string? Error) Parse(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length == 0) return (null, "outside.file_missing");
        if (bytes.Length > MaxBytes) return (null, "outside.file_too_big");
        JsonDocument doc;
        try { doc = JsonDocument.Parse(bytes.ToArray(), Strict); }
        catch (JsonException) { return (null, "outside.file_json"); }
        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return (null, "outside.file_json");
            // the console also offers "installed" (desktop) clients; an app is a web server, so only "web" is taken
            if (!doc.RootElement.TryGetProperty("web", out var web) || web.ValueKind != JsonValueKind.Object) return (null, "outside.file_fields");
            var id = Text(web, "client_id");
            var secret = Text(web, "client_secret");
            if (id is null || secret is null) return (null, "outside.file_fields");
            var uris = new List<string>();
            if (web.TryGetProperty("redirect_uris", out var list))
            {
                if (list.ValueKind != JsonValueKind.Array) return (null, "outside.file_fields");
                foreach (var u in list.EnumerateArray())
                {
                    if (u.ValueKind != JsonValueKind.String || u.GetString() is not { Length: > 0 and <= MaxUriLength } s || s.Any(char.IsControl) || s.Any(char.IsWhiteSpace) || !IsReturnAddress(s)) return (null, "outside.file_fields");
                    if (uris.Count >= MaxUris) return (null, "outside.file_fields");
                    uris.Add(s);
                }
            }
            return (new OutsideClientFileContent(id, secret, [.. uris]), null);
        }
    }

    /// <summary>An absolute https address, or http for this machine only (what Google itself accepts for a web client).</summary>
    private static bool IsReturnAddress(string s) =>
        Uri.TryCreate(s, UriKind.Absolute, out var u) && u.UserInfo.Length == 0 && u.Host.Length > 0
        && (u.Scheme == Uri.UriSchemeHttps || (u.Scheme == Uri.UriSchemeHttp && (u.IsLoopback || u.Host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase))));

    private static string? Text(JsonElement o, string name) =>
        o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 and <= 200 } s && !s.Any(char.IsWhiteSpace) && !s.Any(char.IsControl) ? s : null;

    /// <summary>
    /// Does the list hold this app's own callback address? Scheme and host without regard to case, the default port written out or left away,
    /// the path and the query exactly (Google matches the path as written, so <c>/Outside/Google/Callback</c> is another address), a trailing slash ignored.
    /// </summary>
    public static bool HoldsCallback(IEnumerable<string> uris, string callback) =>
        Key(callback) is { } want && uris.Any(u => Key(u) == want);

    private static string? Key(string address) =>
        Uri.TryCreate(address.TrimEnd('/'), UriKind.Absolute, out var u)
            ? $"{u.Scheme.ToLowerInvariant()}://{u.Host.ToLowerInvariant()}:{u.Port}{u.GetComponents(UriComponents.PathAndQuery, UriFormat.UriEscaped).TrimEnd('/')}"
            : null;

    /// <summary>The id for the page: the head and the tail, so it can be recognised and not copied (<c>4821…6f3q.apps.googleusercontent.com</c>).</summary>
    public static string Shorten(string clientId)
    {
        const string Tail = ".apps.googleusercontent.com";
        var core = clientId.EndsWith(Tail, StringComparison.Ordinal) ? clientId[..^Tail.Length] : clientId;
        var suffix = core.Length == clientId.Length ? "" : Tail;
        return core.Length <= 10 ? clientId : core[..4] + "…" + core[^4..] + suffix;
    }
}
