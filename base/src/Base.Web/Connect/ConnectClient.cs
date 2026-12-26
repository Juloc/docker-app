using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Base.Accounts;
using Base.Core;
using Base.Web.Net;

namespace Base.Web;

/// <summary>The sign-in client a hub made for this app (the <c>signin</c> field of the answer): its issuer, the client id and the secret (kept only to be stored, never shown or logged).</summary>
public sealed record ConnectSignIn(string Issuer, string ClientId, string ClientSecret);

/// <summary>The AI's own connection the hub handed over (<c>ai: {base, key}</c> or <c>ai: {base, keyKept: true}</c>, an extra field of JulOS): <see cref="Key"/> is null when the hub kept the key this app already holds (decision 369).</summary>
public sealed record ConnectAiLink(string Base, string? Key)
{
    public bool KeyKept => Key is null;
}

/// <summary>
/// What the exchange of a code gave, checked: the key (once; null when the granter KEPT the key this app already holds and only added rights, <c>keyKept: true</c>, decision 369), the public address of the granter to send it to, what the key holds now,
/// and the optional sign-in client and AI connection.
/// </summary>
public sealed record ConnectAnswer(string AppId, string[] Scopes, string? Key, string Base, ConnectSignIn? SignIn, ConnectAiLink? Ai, IReadOnlyList<ConnectMissing>? Missing = null)
{
    public bool KeyKept => Key is null;
}

/// <summary>The words of the codes a connect can end with (texts <c>ask.r.&lt;code&gt;</c> in German and English). The page shows only these, never a text of the granter.</summary>
public static class ConnectOutcome
{
    public const string Ok = "ok", Denied = "denied", Expired = "expired", Mixup = "mixup", Origin = "origin", Invalid = "invalid", InvalidGrant = "invalid_grant", InvalidRequest = "invalid_request", RateLimited = "rate_limited",
        Unreachable = "unreachable", GranterError = "granter_error", BadAnswer = "bad_answer", OtherHub = "other_hub", Unlinked = "unlinked", Forgotten = "forgotten",
        KeyMissing = "key_missing", OtherKind = "other_kind", Unavailable = "unavailable";

    /// <summary>The start of the code of an error of the asking half: <c>connect.&lt;word&gt;</c>, with its text <c>err.connect.&lt;word&gt;</c>.</summary>
    public const string Prefix = "connect.";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        Ok, Denied, Expired, Mixup, Origin, Invalid, InvalidGrant, InvalidRequest, RateLimited, Unreachable, GranterError, BadAnswer, OtherHub, Unlinked, Forgotten, KeyMissing, OtherKind, Unavailable,
    };

    /// <summary>The outcome word of an error of the asking half (<c>connect.&lt;word&gt;</c>), or <c>granter_error</c> for anything else.</summary>
    public static string Of(Error error) => error.Code.StartsWith(Prefix, StringComparison.Ordinal) && All.Contains(error.Code[Prefix.Length..]) ? error.Code[Prefix.Length..] : GranterError;
}

/// <summary>
/// The calls from this server to a granter of connect (CONTRACT-03, the asking half): the exchange of the code (<c>POST {granter}/api/connect/token</c>) and the unlink (<c>DELETE {base}/api/connect/me</c>). The guards are the hub's, one copy
/// (<see cref="Outbound"/>, with the rules of <see cref="HubDirectory.Rules"/>): five seconds to connect, no redirect, no proxy, no cookie, an answer of at most 128 KiB, https (plain http only to this machine or, judged on what the name resolves to, a private network) and never
/// to a link-local or metadata address. The key travels only in a body or in <c>Authorization</c>, never in an address. A failure is a code of <see cref="ConnectOutcome"/>, never the granter's text.
/// </summary>
public sealed class ConnectClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly TimeSpan _limit;

    /// <summary>
    /// A test passes a handler that reaches a granter in memory; the real one connects through the guard. <paramref name="limit"/> bounds the WHOLE call, the body of the answer included (ten seconds): the client's own timeout stops at the headers,
    /// and a granter that sends them and then one byte at a time would otherwise hold the request open.
    /// </summary>
    public ConnectClient(HttpMessageHandler? handler = null, TimeSpan? limit = null)
    {
        _limit = limit ?? TimeSpan.FromSeconds(10);
        _http = new HttpClient(handler ?? HubDirectory.CreateHandler())
        { Timeout = Timeout.InfiniteTimeSpan };
    }

    public void Dispose() => _http.Dispose();

    private static Error Fail(string outcome, string message, ErrorKind kind = ErrorKind.Conflict, int retryAfter = 0) => new(kind, ConnectOutcome.Prefix + outcome, message, RetryAfter: retryAfter);

    private static Error Unreachable(Exception e) => Fail(ConnectOutcome.Unreachable, "The other app cannot be reached (" + e switch
    {
        OperationCanceledException => "no answer in time",
        HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError } => "the name is not known",
        HttpRequestException { HttpRequestError: HttpRequestError.ConnectionError } => "nothing answers at that address",
        HttpRequestException { HttpRequestError: HttpRequestError.SecureConnectionError } => "the secure connection failed",
        _ => "no valid answer",
    } + ").");

    /// <summary>The error code the granter named in <c>{"error":{"code":…}}</c> as one of ours; any other code (or none) is <c>granter_error</c>. The granter's message is never read.</summary>
    private static Error FromGranter(HttpStatusCode status, string body, HttpResponseMessage response)
    {
        string? code = null;
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.Object && e.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String) code = c.GetString();
        }
        catch (JsonException) { /* not JSON: no code */ }
        return code switch
        {
            "invalid_grant" => Fail(ConnectOutcome.InvalidGrant, "The code is not valid (anymore).", ErrorKind.Invalid),
            "invalid_request" => Fail(ConnectOutcome.InvalidRequest, "The other app did not understand the request.", ErrorKind.Invalid),
            "unavailable" => Fail(ConnectOutcome.Unavailable, "The other app can give none of the rights now.", ErrorKind.Invalid),
            "rate_limited" => Fail(ConnectOutcome.RateLimited, "The other app asks to wait.", ErrorKind.TooMany, response.Headers.RetryAfter?.Delta is { } d ? (int)Math.Clamp(d.TotalSeconds, 1, 3600) : 60),
            _ => Fail(ConnectOutcome.GranterError, $"The other app answered {(int)status}."),
        };
    }

    /// <summary>Exchanges the code for the key, server to server. With <paramref name="heldKey"/> (the key this app holds for this granter) it sends the marker <c>keyKeep=1</c> and the key as Bearer, so the granter may KEEP it (decision 369). <paramref name="granter"/> is the origin the person was sent to; the answer is checked (<see cref="Parse"/>).</summary>
    public async Task<Result<ConnectAnswer>> ExchangeAsync(string granter, string code, string verifier, string returnUri, CancellationToken ct, string? heldKey = null)
    {
        if (HubUrl.Normalize(granter) is not { } origin) return Fail(ConnectOutcome.Invalid, "The address of the other app is not valid.", ErrorKind.Invalid);
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer))
        {
            w.WriteStartObject(); w.WriteString("code", code); w.WriteString("code_verifier", verifier); w.WriteString("return", returnUri);
            if (heldKey is not null) w.WriteString("keyKeep", "1");          // the marker (decision 369): this app holds a key for this granter and sends it as Bearer, so the granter may keep it
            w.WriteEndObject();
        }
        return await PostTokenAsync(origin, buffer.ToArray(), heldKey, _limit, ct);      // the held key goes only to the granter the flow was started with (origin above), in Authorization and never in an address
    }

    /// <summary>
    /// The install link of a hub (decision 370, the contract of the hub 5.2): <c>POST {hub}/api/connect/token</c> with <c>{grant:"install", code, origin}</c>, nothing else: no marker, no Bearer (the code is the proof, single use and bound to
    /// <paramref name="origin"/>). Through the same guarded connection and the same checked answer as <see cref="ExchangeAsync"/>; the whole call is bound by <paramref name="limit"/>, so the start of the app never hangs. The code is never in an error, a log or an address.
    /// </summary>
    public async Task<Result<ConnectAnswer>> InstallAsync(string hub, string code, string origin, TimeSpan limit, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer))
        {
            w.WriteStartObject(); w.WriteString("grant", "install"); w.WriteString("code", code); w.WriteString("origin", origin);
            w.WriteEndObject();
        }
        return await PostTokenAsync(hub, buffer.ToArray(), null, limit, ct);
    }

    private async Task<Result<ConnectAnswer>> PostTokenAsync(string granterOrigin, byte[] body, string? bearer, TimeSpan bound, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(bound);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, granterOrigin + ConnectPaths.Token) { Content = new ByteArrayContent(body) };
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            if (bearer is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            var text = await HubDirectory.ReadAsync(response, limit.Token);
            return response.IsSuccessStatusCode ? Parse(text) : FromGranter(response.StatusCode, text, response);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException) { return Unreachable(e); }
    }

    /// <summary>
    /// Tells the granter this app unlinks itself: <c>DELETE {base}/api/connect/me</c> with the key as Bearer. True: the granter took the key back (204); false: the granter did not know the key any more (<c>401 invalid_key</c>, already gone, which is
    /// what the person wants); an error when it could not be told (the key stays here, so the person can try again or forget it on purpose).
    /// </summary>
    public async Task<Result<bool>> UnlinkAsync(string baseUrl, string key, CancellationToken ct)
    {
        if (HubUrl.Normalize(baseUrl) is not { } origin) return Fail(ConnectOutcome.Invalid, "The address of the other app is not valid.", ErrorKind.Invalid);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(_limit);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Delete, origin + ConnectPaths.Me);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            if (response.StatusCode == HttpStatusCode.NoContent) return true;
            var body = await HubDirectory.ReadAsync(response, limit.Token);
            if (response.StatusCode == HttpStatusCode.Unauthorized && Code(body) == "invalid_key") return false;
            return FromGranter(response.StatusCode, body, response);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException) { return Unreachable(e); }
    }

    private static string? Code(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.TryGetProperty("error", out var e) && e.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
        }
        catch (JsonException) { return null; }
        catch (InvalidOperationException) { return null; }
    }

    /// <summary>
    /// The key of an object of the answer: exactly one of <c>key</c> (a key as the family gives it) and <c>keyKept: true</c> (then <paramref name="key"/> is null). Both, none, a <c>keyKept</c> that is not the boolean <c>true</c>, or a bad key: false.
    /// </summary>
    private static bool KeyOrKept(JsonElement o, out string? key)
    {
        key = null;
        var hasKey = o.TryGetProperty("key", out var k) && k.ValueKind != JsonValueKind.Null;
        var hasKept = o.TryGetProperty("keyKept", out var kept) && kept.ValueKind != JsonValueKind.Null;
        if (hasKey == hasKept) return false;
        if (hasKept) return kept.ValueKind == JsonValueKind.True;
        key = Str(o, "key", 300);
        return key is not null && HubKeyStore.KeyOk(key);
    }

    /// <summary>What the granter could not give now (<c>missing: [{scope, code}]</c>, decision 1057): only entries whose right and code have the fixed shapes, anything else is passed over (the field is an addition and never fails a connect). Never a text of the granter.</summary>
    private static List<ConnectMissing>? MissingOf(JsonElement root)
    {
        if (!root.TryGetProperty("missing", out var list) || list.ValueKind != JsonValueKind.Array) return null;
        var missing = new List<ConnectMissing>();
        foreach (var m in list.EnumerateArray().Take(ConnectOptions.MaxScopes))
            if (Str(m, "scope", 40) is { } scope && Str(m, "code", 40) is { } code && ConnectRules.ScopeNameOk(scope) && ConnectRules.MissingCodeOk(code))
                missing.Add(new ConnectMissing(scope, code));
        return missing.Count == 0 ? null : missing;
    }

    private static string? Str(JsonElement o, string name, int max) =>
        o.ValueKind == JsonValueKind.Object && o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s && s.Length <= max ? s : null;

    /// <summary>
    /// Checks the answer of the exchange: <c>{appId, scopes, key, base, signin: {issuer, clientId, clientSecret} | null}</c> and optionally <c>ai: {base, key}</c>; a granter that kept the key this app holds sends <c>keyKept: true</c> instead of <c>key</c>
    /// (and <c>ai: {base, keyKept: true}</c> instead of the AI's key), never both (decision 369). The key is a key as the family gives it, the base an address of the shape of an origin
    /// (https, http only for this machine), the sign-in client has a plain client id and a secret; fields that are not known are ignored, <c>missing</c> (decision 1057) is read leniently. Anything that is not like this is <c>bad_answer</c>: nothing of it is stored.
    /// </summary>
    internal static Result<ConnectAnswer> Parse(string body)
    {
        var bad = Fail(ConnectOutcome.BadAnswer, "The answer of the other app is not valid.");
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return bad;
            var baseUrl = HubUrl.Normalize(Str(root, "base", 200));
            var appId = Str(root, "appId", 100);
            if (!KeyOrKept(root, out var key)) return bad;
            if (baseUrl is null || appId is null) return bad;
            if (!root.TryGetProperty("scopes", out var sc) || sc.ValueKind != JsonValueKind.Array || sc.GetArrayLength() > ConnectOptions.MaxScopes) return bad;
            var scopes = new List<string>();
            foreach (var s in sc.EnumerateArray())
            {
                if (s.ValueKind != JsonValueKind.String || !ConnectRules.ScopeNameOk(s.GetString())) return bad;
                scopes.Add(s.GetString()!);
            }
            ConnectSignIn? signin = null;
            if (root.TryGetProperty("signin", out var si) && si.ValueKind == JsonValueKind.Object)
            {
                var issuer = HubUrl.Normalize(Str(si, "issuer", 200));
                var clientId = Str(si, "clientId", 100);
                var secret = Str(si, "clientSecret", 200);
                if (issuer is null || clientId is null || secret is null || !ConnectionRules.SecretOk(secret) || ConnectionRules.ClientIdOf(clientId).Error is not null) return bad;
                signin = new ConnectSignIn(issuer, clientId, secret);
            }
            ConnectAiLink? ai = null;
            if (root.TryGetProperty("ai", out var a) && a.ValueKind == JsonValueKind.Object)
            {
                var aiBase = HubKeyStore.NormalizeUrl(Str(a, "base", 200));
                if (aiBase is null || !KeyOrKept(a, out var aiKey)) return bad;
                ai = new ConnectAiLink(aiBase, aiKey);
            }
            return new ConnectAnswer(appId, [.. scopes], key, baseUrl, signin, ai, MissingOf(root));
        }
        catch (JsonException) { return bad; }
    }
}
