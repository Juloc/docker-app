using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Base.Core;
using Base.Service;
using Base.Web;
using Base.Web.Net;
using DockerApp.Stacks;

namespace DockerApp.Install;

/// <summary>What the hub's link-code door answered (decision 177): the hub's origin, the one-time code (a secret: it is never printed), the optional inner address and the rights that wait for the owner's tap on JulOS's tile.</summary>
public sealed record LinkCodeAnswer(string Hub, string Code, string? Inner, IReadOnlyList<string> Pending)
{
    private bool PrintMembers(StringBuilder builder) { builder.Append("Hub = ").Append(Hub).Append(", Code = ***"); return true; }
}

/// <summary>What the hub's link-state door answered for one origin.</summary>
public sealed record LinkStateAnswer(bool Linked, string? App, IReadOnlyList<string> Scopes);

/// <summary>
/// The client of JulOS's door for the docker app's own tools (decision 177, <c>/api/store/v1</c>): a one-time link code for an app's origin, and whether an origin is linked. The bearer is this app's own hub connect key (<see cref="HubKeyStore"/>,
/// never shown, never logged); the call goes to the inner address when one is set. Every call has a time limit, no redirect is followed, the body is read through a bounded stream, and every failure is a fixed code: <c>hub_not_connected</c>,
/// <c>hub_no_install_right</c> (401: the key lacks the right <c>install</c>; the owner gives it once when the docker app is linked to JulOS again), <c>link_&lt;code&gt;</c> (the hub's own code, a short word), <c>hub_unreachable</c>, <c>hub_bad_answer</c>.
/// The answers are data: the hub and the inner address are checked as origins and the code as a short token before they are used.
/// </summary>
public sealed class HubStoreClient(HubKeyStore keys, ILogger<HubStoreClient> log) : IDisposable
{
    public const int MaxBody = 16 * 1024;
    public static readonly TimeSpan CallLimit = TimeSpan.FromSeconds(10);

    private static SocketsHttpHandler Handler()
    {
        var handler = Outbound.CreateHandler(new OutboundRules(AllowPrivate: true, AllowLiterals: true, AllowLocalNames: true, SkipRefused: true));
        handler.PooledConnectionLifetime = TimeSpan.FromMinutes(5);
        return handler;
    }

    private readonly HttpClient _http = new(Handler()) { Timeout = Timeout.InfiniteTimeSpan };

    public void Dispose() => _http.Dispose();

    /// <summary>One call: the status and the answer's JSON, or a fixed code.</summary>
    private async Task<Result<JsonElement>> CallAsync(HttpMethod method, string pathAndQuery, string? body, CancellationToken ct, Func<int, Error?>? byStatus = null)
    {
        HubConnection hub;
        try { hub = await keys.GetAsync(ct); }
        catch (Exception e) when (e is Npgsql.NpgsqlException or InvalidOperationException or JsonException) { return Error.Conflict("hub_not_connected", "The hub connection cannot be read."); }
        if (!hub.Complete || hub.CallUrl is not { } baseUrl) return Error.Conflict("hub_not_connected", "The docker app is not connected to the hub.");
        using var request = new HttpRequestMessage(method, baseUrl.TrimEnd('/') + pathAndQuery);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", hub.Key);
        request.Headers.TryAddWithoutValidation("Accept", "application/json");
        if (body is not null) request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(CallLimit);
        try
        {
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            var status = (int)response.StatusCode;
            if (byStatus?.Invoke(status) is { } special) return special;
            if (status == 401) return Error.Conflict("hub_no_install_right", "The hub does not accept this key for the right install: the owner gives it once by linking the docker app to JulOS again.");
            var bytes = await ReadBoundedAsync(await response.Content.ReadAsStreamAsync(limit.Token), limit.Token);
            if (bytes is null) return Error.Conflict("hub_bad_answer", "The hub's answer is not understood.");
            using var doc = JsonDocument.Parse(bytes.Length == 0 && status is 200 or 204 ? "{}"u8.ToArray() : bytes);
            var root = doc.RootElement.Clone();
            if (status == 200) return root;
            return Error.Conflict(HubCode(root), "The hub refused the link.");
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return Error.Conflict("hub_unreachable", "The hub does not answer."); }
        catch (Exception e) when (e is HttpRequestException or IOException) { log.LogWarning("The hub cannot be reached: {Reason}", e.GetType().Name); return Error.Conflict("hub_unreachable", "The hub does not answer."); }
        catch (JsonException) { return Error.Conflict("hub_bad_answer", "The hub's answer is not understood."); }
    }

    /// <summary>The hub's own error code as <c>link_&lt;code&gt;</c>; anything that is not a short lowercase word is <c>link_failed</c>. Its message is never read.</summary>
    private static string HubCode(JsonElement root) =>
        root.ValueKind == JsonValueKind.Object && root.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.Object && e.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String
        && c.GetString() is { Length: >= 2 and <= 30 } code && code.All(ch => ch is >= 'a' and <= 'z' or '_') ? "link_" + code : "link_failed";

    private static async Task<byte[]?> ReadBoundedAsync(Stream stream, CancellationToken ct)
    {
        await using var _ = stream;
        using var ms = new MemoryStream();
        var buffer = new byte[4096];
        int n;
        while ((n = await stream.ReadAsync(buffer, ct)) > 0)
        {
            if (ms.Length + n > MaxBody) return null;
            ms.Write(buffer, 0, n);
        }
        return ms.ToArray();
    }

    private static string? Str(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

    /// <summary>An origin of the hub as data: http or https, a host, no user, path, query or fragment, at most 200 characters.</summary>
    internal static bool IsOrigin(string? s) =>
        s is { Length: > 8 and <= 200 } && s.All(c => c is > ' ' and < '\u007f') && Uri.TryCreate(s, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" && u.UserInfo.Length == 0 && u.Query.Length == 0 && u.Fragment.Length == 0
        && u.Host.Length > 0 && s == u.GetLeftPart(UriPartial.Authority);

    private static bool IsWord(string s) => s.Length is >= 2 and <= 30 && s.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_' or '-' or ':');

    /// <summary>Asks for a one-time code for the origin <c>https://&lt;host&gt;</c> of the app (the catalog id), with the catalog's label as the name. The body has exactly these fields.</summary>
    public async Task<Result<LinkCodeAnswer>> CodeAsync(string app, string host, string? label, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("app", app);
            w.WriteString("origin", "https://" + host);
            if (label is { Length: > 0 }) w.WriteString("label", label);
            w.WriteEndObject();
        }
        var r = await CallAsync(HttpMethod.Post, "/api/store/v1/link-code", Encoding.UTF8.GetString(ms.ToArray()), ct);
        if (!r.Ok) return r.Error!;
        var j = r.Value;
        var inner = j.ValueKind == JsonValueKind.Object && j.TryGetProperty("inner", out var i) && i.ValueKind == JsonValueKind.String ? i.GetString() : null;
        var pending = new List<string>();
        if (j.ValueKind == JsonValueKind.Object && j.TryGetProperty("pending", out var p))
        {
            if (p.ValueKind != JsonValueKind.Array || p.GetArrayLength() > 16) return Error.Conflict("hub_bad_answer", "The hub's answer is not understood.");
            foreach (var item in p.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String || item.GetString() is not { } word || !IsWord(word)) return Error.Conflict("hub_bad_answer", "The hub's answer is not understood.");
                pending.Add(word);
            }
        }
        if (Str(j, "hub") is not { } hub || !IsOrigin(hub) || inner is not null && !IsOrigin(inner)
            || Str(j, "code") is not { Length: >= 20 and <= 200 } code || !code.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-'))
            return Error.Conflict("hub_bad_answer", "The hub's answer is not understood.");
        return new LinkCodeAnswer(hub, code, inner, pending);
    }

    /// <summary>Whether the origin <c>https://&lt;host&gt;</c> is linked, by which app and with which rights, as the hub says it.</summary>
    public async Task<Result<LinkStateAnswer>> StateAsync(string host, CancellationToken ct)
    {
        var r = await CallAsync(HttpMethod.Get, "/api/store/v1/link-state?origin=" + Uri.EscapeDataString("https://" + host), null, ct);
        if (!r.Ok) return r.Error!;
        var j = r.Value;
        if (j.ValueKind != JsonValueKind.Object || !j.TryGetProperty("linked", out var linked) || linked.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return Error.Conflict("hub_bad_answer", "The hub's answer is not understood.");
        var app = Str(j, "app");
        if (app is not null && !StackNames.IsValid(app)) return Error.Conflict("hub_bad_answer", "The hub's answer is not understood.");
        var scopes = new List<string>();
        if (j.TryGetProperty("scopes", out var s))
        {
            if (s.ValueKind != JsonValueKind.Array || s.GetArrayLength() > 32) return Error.Conflict("hub_bad_answer", "The hub's answer is not understood.");
            foreach (var item in s.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String || item.GetString() is not { } word || !IsWord(word)) return Error.Conflict("hub_bad_answer", "The hub's answer is not understood.");
                scopes.Add(word);
            }
        }
        return new LinkStateAnswer(linked.GetBoolean(), linked.GetBoolean() ? app : null, scopes);
    }

    // ---- the sign-in client of an app (decision 184)

    private static Error NeedsLink() => Error.Conflict("needs_hub_link", "The hub gives no sign-in client: connect this app to the hub and give it the install right.");

    /// <summary>No link to the hub, no right for the door, or no such door: the app cannot sign in through the hub.</summary>
    private static Error? NoLinkStatus(int status) => status is 401 or 403 or 404 ? NeedsLink() : null;

    private static bool Token(string? s, int max) => s is { Length: > 0 } && s.Length <= max && s.All(c => c is > ' ' and < '\u007f');

    /// <summary>
    /// Asks the hub for the sign-in client of the app (<c>POST /api/store/v1/oidc-client</c>): the body is <c>{app, origin}</c> and, when given, <c>callback</c>, <c>signedOut</c> and <c>backchannel</c> (paths of the app). The answer is
    /// <c>{authority, internalUrl, clientId, clientSecret, notifyUrl, notifyToken}</c>; the secret and the token come once (a repeat call answers null for both; <paramref name="rotate"/> gives new ones). No link, no right (401, 403) or no such door (404) is <c>needs_hub_link</c>. The secrets are checked as short tokens and never printed.
    /// </summary>
    public async Task<Result<OidcClientAnswer>> OidcClientAsync(string app, string host, string? callback, string? signedOut, string? backchannel, bool rotate, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("app", app);
            w.WriteString("origin", "https://" + host);
            // an absent path means the hub's default; "" means none, except for the callback, which must be set: it is sent only when the entry gives one
            if (!string.IsNullOrEmpty(callback)) w.WriteString("callback", callback);
            if (signedOut is not null) w.WriteString("signedOut", signedOut);
            if (backchannel is not null) w.WriteString("backchannel", backchannel);
            if (rotate) w.WriteBoolean("rotate", true);
            w.WriteEndObject();
        }
        var r = await CallAsync(HttpMethod.Post, "/api/store/v1/oidc-client", Encoding.UTF8.GetString(ms.ToArray()), ct, NoLinkStatus);
        if (!r.Ok) return r.Error!.Code == "hub_not_connected" ? NeedsLink() : r.Error!;
        var j = r.Value;
        var bad = Error.Conflict("hub_bad_answer", "The hub's answer is not understood.");
        string? authority = Str(j, "authority"), inner = Str(j, "internalUrl"), id = Str(j, "clientId"), secret = Str(j, "clientSecret"), notifyUrl = Str(j, "notifyUrl"), notifyToken = Str(j, "notifyToken");
        if (!IsOrigin(authority) || inner is not null && !IsOrigin(inner) || !Token(id, 200) || secret is not null && !Token(secret, 500)) return bad;
        // the secret and the notice token come once: a repeat call for an existing client has null for both
        if (notifyToken is not null && (notifyUrl is null || !Token(notifyToken, 500)) || notifyUrl is not null && !IsUrl(notifyUrl)) return bad;
        return new OidcClientAnswer(authority!, inner, id!, secret!, notifyUrl, notifyToken);
    }

    /// <summary>An address of the hub's door for notices: http or https with a host, no user, no fragment, at most 300 characters.</summary>
    private static bool IsUrl(string? s) =>
        s is { Length: > 8 and <= 300 } && s.All(c => c is > ' ' and < '\u007f') && Uri.TryCreate(s, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" && u.UserInfo.Length == 0 && u.Fragment.Length == 0 && u.Host.Length > 0;

    /// <summary>Takes the sign-in client of the app away again (<c>DELETE /api/store/v1/oidc-client?app=</c>). A client the hub does not know (404) is what was wanted.</summary>
    public async Task<Result<None>> DeleteOidcClientAsync(string app, CancellationToken ct)
    {
        var r = await CallAsync(HttpMethod.Delete, "/api/store/v1/oidc-client?app=" + Uri.EscapeDataString(app), null, ct, s => s == 404 ? Gone : s is 401 or 403 ? NeedsLink() : null);
        if (r.Ok) return default(None);
        return r.Error!.Code == Gone.Code ? default(None) : r.Error!.Code == "hub_not_connected" ? NeedsLink() : r.Error!;
    }

    private static readonly Error Gone = Error.Conflict("already_gone", "Nothing to take away.");
}

/// <summary>What the hub's sign-in door answered (decision 184). The secrets are never printed.</summary>
public sealed record OidcClientAnswer(string Authority, string? InternalUrl, string ClientId, string? ClientSecret, string? NotifyUrl, string? NotifyToken)
{
    private bool PrintMembers(StringBuilder builder) { builder.Append("Authority = ").Append(Authority).Append(", ClientId = ").Append(ClientId).Append(", ClientSecret = ***"); return true; }
}
