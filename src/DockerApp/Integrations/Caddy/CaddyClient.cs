using System.Net;
using System.Text;
using System.Text.Json;
using Base.Core;
using Base.Data;
using Base.Service;
using Base.Web.Settings;
using DockerApp.Install;
using Npgsql;

namespace DockerApp.Caddy;

/// <summary>Caddy's proposal for an app's address: the full name, the label part (the person may change it) and the domain it lies under; <see cref="Adopt"/> says Caddy would take the owner's hand route on that name (decision 172).</summary>
public sealed record AddressProposal(string Host, string Label, string Domain, bool Adopt = false);

/// <summary>The state of a route as Caddy answers it: <c>asked</c>, <c>cert_pending</c>, <c>active</c>, <c>refused</c> (with <see cref="Reason"/>, a code, and <see cref="Why"/> for a name that is held: <c>held_by_hand</c>, <c>held_by_app</c>), <c>removing</c>; <see cref="Adopted"/> when Caddy took a hand route (decision 172).</summary>
public sealed record RouteState(string Host, string State, string? Reason, string? Why = null, bool Adopted = false);

/// <summary>
/// The client of Caddy's door for installed apps (decision 73, <c>/api/apps/v1</c>): the proposal of an address, the route for it, the state of the route and its removal. The key is the one of Caddy's connection of the kind "Installation"
/// (<see cref="CaddyKeyStore"/>), the base address is the setting <see cref="AddressKey"/> (default the internal address of Caddy's app). Every call has a time limit, no redirect is followed, an answer is read through a bounded stream and parsed
/// field by field, and every failure is a fixed code (<c>caddy_not_connected</c>, <c>caddy_unreachable</c>, <c>caddy_unauthorized</c>, <c>caddy_rate_limited</c>, <c>caddy_bad_answer</c>, <c>caddy_failed</c>); the key and Caddy's words are never in a message or a log.
/// </summary>
public sealed class CaddyClient(NpgsqlDataSource db, CaddyKeyStore keys, SettingsStore settings, ILogger<CaddyClient> log) : IDisposable
{
    public const string AddressKey = "install.caddyUrl", DefaultAddress = "http://caddy-app:8080/api/apps/v1";
    public const int MaxBody = 64 * 1024;
    public static readonly TimeSpan CallLimit = TimeSpan.FromSeconds(10);

    private readonly HttpClient _http = new(new SocketsHttpHandler { AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(5), UseProxy = false }) { Timeout = Timeout.InfiniteTimeSpan };

    /// <summary>The check of the setting's value (a rule of OPS-03): an http or https address with a host, no user, no query, at most 200 characters.</summary>
    public static string? NormalizeAddress(JsonElement v) =>
        v.ValueKind == JsonValueKind.String && v.GetString()?.Trim().TrimEnd('/') is { Length: > 0 and <= 200 } s && Uri.TryCreate(s, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" && u.UserInfo.Length == 0 && u.Query.Length == 0 && u.Fragment.Length == 0 && !s.Any(char.IsControl)
            ? JsonSerializer.Serialize(s) : null;

    public async Task<bool> ConnectedAsync(CancellationToken ct)
    {
        await using var tx = await SqlTx.BeginAsync(db, ct);
        return await keys.IsSetAsync(tx, ct);
    }

    private async Task<(string? Base, string? Key)> ConfigAsync(CancellationToken ct)
    {
        string? key;
        await using (var tx = await SqlTx.BeginAsync(db, ct)) key = await keys.OpenAsync(tx, ct);
        if (key is null) return (null, null);
        var stored = await settings.GetInstanceAsync(ct);
        var address = stored.TryGetValue(AddressKey, out var json) && JsonSerializer.Deserialize<string>(json) is { Length: > 0 } a ? a : DefaultAddress;
        return (address.TrimEnd('/'), key);
    }

    /// <summary>One call. The answer's JSON (null for no content) and the status, or a fixed code.</summary>
    private async Task<Result<(int Status, JsonElement? Json)>> CallAsync(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        string? baseUrl, key;
        try { (baseUrl, key) = await ConfigAsync(ct); }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException or JsonException) { return Error.Conflict("caddy_failed", "The connection to Caddy cannot be read."); }
        if (key is null || baseUrl is null) return Error.Conflict("caddy_not_connected", "Caddy is not connected.");
        using var request = new HttpRequestMessage(method, baseUrl + path);
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + key);
        request.Headers.TryAddWithoutValidation("Accept", "application/json");
        if (body is not null) request.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(CallLimit);
        try
        {
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            var status = (int)response.StatusCode;
            if (status == 401) return Error.Conflict("caddy_unauthorized", "Caddy does not accept the key.");
            if (status == 429) return Error.Conflict("caddy_rate_limited", "Caddy asks to wait.");
            if (status is 204) return (status, null);
            if (status is not (200 or 201 or 202 or 404 or 400)) return Error.Conflict("caddy_failed", "Caddy could not do that.");
            var bytes = await ReadBoundedAsync(await response.Content.ReadAsStreamAsync(limit.Token), limit.Token);
            if (bytes is null) return Error.Conflict("caddy_bad_answer", "Caddy's answer is not understood.");
            if (bytes.Length == 0) return (status, null);
            using var doc = JsonDocument.Parse(bytes);
            return (status, doc.RootElement.Clone());
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return Error.Conflict("caddy_unreachable", "Caddy does not answer."); }
        catch (Exception e) when (e is HttpRequestException or IOException) { log.LogWarning("Caddy cannot be reached: {Reason}", e.GetType().Name); return Error.Conflict("caddy_unreachable", "Caddy does not answer."); }
        catch (JsonException) { return Error.Conflict("caddy_bad_answer", "Caddy's answer is not understood."); }
    }

    private static async Task<byte[]?> ReadBoundedAsync(Stream stream, CancellationToken ct)
    {
        await using var _ = stream;
        using var ms = new MemoryStream();
        var buffer = new byte[8192];
        int n;
        while ((n = await stream.ReadAsync(buffer, ct)) > 0)
        {
            if (ms.Length + n > MaxBody) return null;
            ms.Write(buffer, 0, n);
        }
        return ms.ToArray();
    }

    private static string? Str(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

    /// <summary>The proposal for an app's address (a name taken by another gets a number from -2 to -9 on Caddy's side).</summary>
    public async Task<Result<AddressProposal>> ProposalAsync(string app, CancellationToken ct, string? upstream = null, string? sameAs = null)
    {
        var query = (upstream, sameAs) switch
        {
            (null, null) => "",
            (_, null) => "?upstream=" + Uri.EscapeDataString(upstream!),
            (null, _) => "?same_as=" + Uri.EscapeDataString(sameAs),
            _ => "?upstream=" + Uri.EscapeDataString(upstream) + "&same_as=" + Uri.EscapeDataString(sameAs),
        };
        var r = await CallAsync(HttpMethod.Get, "/proposal/" + Uri.EscapeDataString(app) + query, null, ct);
        if (!r.Ok) return r.Error!;
        var (status, json) = r.Value;
        if (status != 200 || json is not { } j || Str(j, "host") is not { } host || Str(j, "label") is not { } label || Str(j, "domain") is not { } domain || !InstallRules.IsHost(host) || label.Length is 0 or > 63 || label.Any(char.IsControl) || !InstallRules.IsHost(domain))
            return Error.Conflict("caddy_bad_answer", "Caddy's answer is not understood.");
        return new AddressProposal(host, label, domain, j.TryGetProperty("adopt", out var adopt) && adopt.ValueKind == JsonValueKind.True);
    }

    /// <summary>Asks for a route: the host to the upstream, for the home network or the internet, protected by Caddy's sign-in or not. Idempotent by host on Caddy's side.</summary>
    public async Task<Result<RouteState>> PutRouteAsync(string host, string upstream, string reach, bool isProtected, CancellationToken ct, bool adopt = false, string? sameAs = null)
    {
        if (!InstallRules.IsHost(host)) return Error.Invalid("invalid", "That is not a host name.");
        // adopt and same_as only when the proposal said adopt: an older Caddy may refuse a field it does not know (decision 172)
        object body = !adopt ? new { upstream, reach, @protected = isProtected }
            : sameAs is null ? new { upstream, reach, @protected = isProtected, adopt = true }
            : new { upstream, reach, @protected = isProtected, adopt = true, same_as = sameAs };
        var r = await CallAsync(HttpMethod.Put, "/routes/" + host, body, ct);
        return Route(r, host);
    }

    public async Task<Result<RouteState>> GetRouteAsync(string host, CancellationToken ct)
    {
        if (!InstallRules.IsHost(host)) return Error.Invalid("invalid", "That is not a host name.");
        return Route(await CallAsync(HttpMethod.Get, "/routes/" + host, null, ct), host);
    }

    /// <summary>The route is not needed any more. Caddy answers 202 (the route is "removing", the apply follows); a host that is gone is fine (404).</summary>
    public async Task<Result<None>> DeleteRouteAsync(string host, CancellationToken ct)
    {
        if (!InstallRules.IsHost(host)) return Error.Invalid("invalid", "That is not a host name.");
        var r = await CallAsync(HttpMethod.Delete, "/routes/" + host, null, ct);
        if (!r.Ok) return r.Error!;
        return r.Value.Status is 200 or 202 or 204 or 404 ? default(None) : Error.Conflict("caddy_failed", "Caddy could not do that.");
    }

    private static Result<RouteState> Route(Result<(int Status, JsonElement? Json)> r, string host)
    {
        if (!r.Ok) return r.Error!;
        var (status, json) = r.Value;
        if (status == 404) return Error.NotFound();
        if (status == 400) return Error.Conflict("caddy_failed", "Caddy could not do that.");
        if (json is not { } j || Str(j, "state") is not { } state || state is not ("asked" or "cert_pending" or "active" or "refused" or "removing")) return Error.Conflict("caddy_bad_answer", "Caddy's answer is not understood.");
        var reason = Str(j, "reason");
        var why = Str(j, "why");
        return new RouteState(host, state, reason is { Length: <= 60 } && reason.All(ch => ch is >= 'a' and <= 'z' or '_' or '.') ? reason : null,
            why is { Length: <= 60 } && why.All(ch => ch is >= 'a' and <= 'z' or '_' or '.') ? why : null, j.TryGetProperty("adopted", out var adopted) && adopted.ValueKind == JsonValueKind.True);
    }

    public void Dispose() => _http.Dispose();
}
