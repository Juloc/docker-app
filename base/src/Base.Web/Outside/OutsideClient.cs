using System.Net;
using System.Text.Json;
using Base.Accounts;

namespace Base.Web;

/// <summary>The class of a failed call to a provider. The text the provider answered with is NEVER kept (it may name the person); only this class is.</summary>
public enum OutsideFailure { InvalidGrant, Rejected, Unavailable, Other }

public sealed class OutsideException(OutsideFailure failure) : Exception(failure.ToString())
{
    public OutsideFailure Failure { get; } = failure;
}

/// <summary>What a provider's token endpoint answered: the access token, the refresh token when it gave one, its lifetime in seconds and the scope it says it granted (empty when it says none).</summary>
public sealed record OutsideTokenResponse(string AccessToken, string? RefreshToken, int ExpiresIn, string Scope);

/// <summary>The one HttpClient that talks to the providers: no redirect is followed, a time limit, made once. A test registers its own before the app's registration (<c>TryAdd</c>).</summary>
public sealed class OutsideHttp(HttpClient client)
{
    public HttpClient Client { get; } = client;

    /// <summary>The client with the handler that notices a Google API that is off (<see cref="GoogleApiOffHandler"/>, decision 1058); <paramref name="google"/> is where it remembers, else its own.</summary>
    public static OutsideHttp Create(GoogleApiState? google = null) =>
        new(new HttpClient(new GoogleApiOffHandler(google ?? new GoogleApiState(), new SocketsHttpHandler { AllowAutoRedirect = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5) })) { Timeout = TimeSpan.FromSeconds(20) });
}

/// <summary>
/// The HTTP side of a provider (OAuth 2, RFC 6749 with PKCE S256, RFC 7009 for revoking): the authorization address, the exchange of a code, the refresh of a token and the revoke. The framework's HttpClient and TLS only (CODE-03): no cryptography here but
/// what <see cref="ConnectRules"/> already does (the random values and S256). The addresses come from the app's provider configuration, never from a request. No answer is kept: only its class (<see cref="OutsideFailure"/>) and the fields of a good one.
/// </summary>
public sealed class OutsideClient(OutsideHttp http)
{
    public const int MaxBody = 1 << 20;

    /// <summary>The address the person's browser goes to: the fields of the standard, the PKCE S256 challenge of <paramref name="verifier"/> and the provider's own extra fields.</summary>
    public string AuthorizeUrl(OutsideProvider provider, string clientId, string redirectUri, string state, string verifier)
    {
        List<(string, string?)> fields =
        [
            ("response_type", "code"), ("client_id", clientId), ("redirect_uri", redirectUri), ("scope", provider.ScopeText), ("state", state),
            ("code_challenge", ConnectRules.S256(verifier)), ("code_challenge_method", "S256"),
        ];
        fields.AddRange(provider.AuthorizeParams.Select(kv => (kv.Key, (string?)kv.Value)));
        return ConnectRules.WithQuery(provider.AuthorizeUrl, [.. fields]);
    }

    public Task<OutsideTokenResponse> ExchangeAsync(OutsideProvider provider, string clientId, string clientSecret, string code, string redirectUri, string verifier, CancellationToken ct) =>
        TokenAsync(provider, new() { ["grant_type"] = "authorization_code", ["code"] = code, ["redirect_uri"] = redirectUri, ["client_id"] = clientId, ["client_secret"] = clientSecret, ["code_verifier"] = verifier }, ct);

    public Task<OutsideTokenResponse> RefreshAsync(OutsideProvider provider, string clientId, string clientSecret, string refreshToken, CancellationToken ct) =>
        TokenAsync(provider, new() { ["grant_type"] = "refresh_token", ["refresh_token"] = refreshToken, ["client_id"] = clientId, ["client_secret"] = clientSecret }, ct);

    private async Task<OutsideTokenResponse> TokenAsync(OutsideProvider provider, Dictionary<string, string> form, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, provider.TokenUrl) { Content = new FormUrlEncodedContent(form) };
        req.Headers.Accept.ParseAdd("application/json");
        using var res = await SendAsync(req, ct);
        var body = await ReadAsync(res, ct);
        if (!res.IsSuccessStatusCode)
        {
            var error = body.ValueKind == JsonValueKind.Object && body.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;
            throw new OutsideException(error == "invalid_grant" ? OutsideFailure.InvalidGrant
                : error == "invalid_client" || res.StatusCode == HttpStatusCode.Unauthorized ? OutsideFailure.Rejected
                : res.StatusCode == HttpStatusCode.TooManyRequests || (int)res.StatusCode >= 500 ? OutsideFailure.Unavailable : OutsideFailure.Other);
        }
        if (body.ValueKind != JsonValueKind.Object || !body.TryGetProperty("access_token", out var at) || at.ValueKind != JsonValueKind.String || at.GetString() is not { Length: > 0 and <= 8192 } access) throw new OutsideException(OutsideFailure.Other);
        if (body.TryGetProperty("token_type", out var tt) && tt.ValueKind == JsonValueKind.String && !string.Equals(tt.GetString(), "Bearer", StringComparison.OrdinalIgnoreCase)) throw new OutsideException(OutsideFailure.Other);
        var refresh = body.TryGetProperty("refresh_token", out var rt) && rt.ValueKind == JsonValueKind.String && rt.GetString() is { Length: > 0 and <= 8192 } r ? r : null;
        var seconds = body.TryGetProperty("expires_in", out var ex) && ex.ValueKind == JsonValueKind.Number && ex.TryGetInt32(out var n) ? Math.Clamp(n, 60, 86400) : 3600;
        var scope = body.TryGetProperty("scope", out var sc) && sc.ValueKind == JsonValueKind.String ? sc.GetString() ?? "" : "";
        return new OutsideTokenResponse(access, refresh, seconds, scope);
    }

    /// <summary>
    /// True when the token is dead at the provider: it answered 2xx, or 400 (an invalid token is revoked already, RFC 7009). False for anything else (the network, 429, 5xx, a refusal): the caller keeps the token queued and tries again later.
    /// </summary>
    public async Task<bool> RevokeAsync(OutsideProvider provider, string token, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, provider.RevokeUrl) { Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["token"] = token }) };
            using var res = await SendAsync(req, ct);
            return res.IsSuccessStatusCode || res.StatusCode == HttpStatusCode.BadRequest;
        }
        catch (OutsideException) { return false; }
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        try { return await http.Client.SendAsync(req, ct); }
        catch (HttpRequestException) { throw new OutsideException(OutsideFailure.Unavailable); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { throw new OutsideException(OutsideFailure.Unavailable); }
    }

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage res, CancellationToken ct)
    {
        string text;
        try { await res.Content.LoadIntoBufferAsync(MaxBody, ct); text = await res.Content.ReadAsStringAsync(ct); }
        catch (HttpRequestException) { throw new OutsideException(OutsideFailure.Other); }
        if (string.IsNullOrWhiteSpace(text)) return default;
        try { return JsonDocument.Parse(text).RootElement.Clone(); }
        catch (JsonException) { return default; }
    }
}
