using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Base.Core;
using Microsoft.IdentityModel.Tokens;

namespace Base.Web;

/// <summary>
/// What the outside provider says about itself at <c>/.well-known/openid-configuration</c>, checked, with the addresses the right side of the wire gets: the browser-facing ones (<see cref="AuthorizationEndpoint"/>, <see cref="EndSessionEndpoint"/>) on the public authority,
/// the server-to-server ones (<see cref="TokenEndpoint"/>, <see cref="JwksUri"/>) on the internal address. <see cref="PostAuth"/>: the client secret goes in the form (<c>client_secret_post</c>) because the provider says it takes only that; else it goes in the Basic header.
/// </summary>
public sealed record OidcMetadata(string Issuer, string AuthorizationEndpoint, string TokenEndpoint, string JwksUri, string? EndSessionEndpoint, bool PostAuth)
{
    /// <summary>The shape <see cref="HubDirectory.KeysAsync"/> reads the keys by: only the issuer (the cache's name) and the address of the keys count.</summary>
    internal HubMetadata ForKeys => new(Issuer, AuthorizationEndpoint, TokenEndpoint, JwksUri, EndSessionEndpoint);
}

/// <summary>
/// The calls from this server to the outside provider (AUTH-19): its description, its keys, the exchange of the code. Bounded as the hub's are (<see cref="HubDirectory"/>: five to eight seconds, no redirect, at most 128 KiB, never to a link-local or metadata address,
/// plain http only to an address inside the own network), and the keys are kept by the same code: ten minutes, and an unknown <c>kid</c> triggers one new reading at most once a minute. The issuer in the description must be the authority, with or without a trailing slash.
/// </summary>
public sealed class OidcDirectory : IDisposable
{
    private static readonly TimeSpan Keep = TimeSpan.FromMinutes(10);
    private const int MaxIdToken = 16384;

    private readonly OidcConfig _config;
    private readonly TimeProvider _clock;
    private readonly HttpClient _http;
    private readonly HubDirectory _keys;
    private (OidcMetadata Meta, DateTimeOffset At)? _meta;

    public OidcDirectory(OidcConfig config, TimeProvider clock)
    {
        _config = config;
        _clock = clock;
        _http = new HttpClient(HubDirectory.CreateHandler()) { Timeout = TimeSpan.FromSeconds(8) };
        _keys = new HubDirectory(clock);          // its keys part only: the cache and the rate limit of the reading of the keys
    }

    public void Dispose() { _http.Dispose(); _keys.Dispose(); }

    /// <summary>Forgets what was read.</summary>
    public void Forget() { _meta = null; _keys.Forget(); }

    private static readonly Error Unreachable = Error.Conflict("oidc.unreachable", "The provider cannot be reached.");
    private static readonly Error Metadata = Error.Conflict("oidc.metadata", "The description of the provider is not valid.");

    /// <summary>The address <paramref name="url"/> of the other side with its beginning changed from one base to the other, or as it is when it does not begin with <paramref name="from"/>.</summary>
    internal static string Swap(string url, string from, string to) =>
        from != to && (url == from || url.StartsWith(from + "/", StringComparison.Ordinal) || url.StartsWith(from + "?", StringComparison.Ordinal)) ? to + url[from.Length..] : url;

    private static bool Plain(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" && u.UserInfo.Length == 0 && u.Fragment.Length == 0 && url.All(c => c >= 0x20 && c != 0x7f && c != '\\');

    private static string Origin(string url) => new Uri(url).GetLeftPart(UriPartial.Authority);

    /// <summary>
    /// An address of the description, only when it is the provider's own (AUTH-19): its origin is the authority's or the internal address's (checked before the swap, so a description cannot send the code, the secret
    /// or the key reading to another host), and it is not plain http while the authority is https (the internal address, which the administrator named, may be http).
    /// </summary>
    internal static string? Endpoint(JsonElement root, string name, string authority, string inner)
    {
        if (!root.TryGetProperty(name, out var e) || e.ValueKind != JsonValueKind.String || e.GetString() is not { Length: <= 2000 } text || !Plain(text)) return null;
        var origin = Origin(text);
        var own = origin == Origin(authority) || origin == Origin(inner);
        var https = Uri.UriSchemeHttps;
        return own && (new Uri(text).Scheme == https || !authority.StartsWith(https + "://", StringComparison.Ordinal) || origin == Origin(inner)) ? text : null;
    }

    public async Task<Result<OidcMetadata>> DiscoverAsync(CancellationToken ct = default, TimeSpan? maxAge = null)
    {
        if (!_config.Active) return Error.Conflict("oidc.off", "The outside sign-in is off.");
        if (_meta is { } m && _clock.GetUtcNow() - m.At < (maxAge ?? Keep)) return m.Meta;
        try
        {
            using var response = await _http.GetAsync(_config.Internal + "/.well-known/openid-configuration", HttpCompletionOption.ResponseHeadersRead, ct);
            if (!response.IsSuccessStatusCode) return Unreachable;
            using var doc = JsonDocument.Parse(await HubDirectory.ReadAsync(response, ct));
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return Metadata;
            var authority = _config.Authority!;
            // the issuer in the description must be the authority we are configured with (with or without a trailing slash): otherwise a description could vouch for another provider
            if (!root.TryGetProperty("issuer", out var i) || i.ValueKind != JsonValueKind.String || i.GetString()?.TrimEnd('/') != authority) return Metadata;
            var inner = _config.Internal;
            var auth = Endpoint(root, "authorization_endpoint", authority, inner); var token = Endpoint(root, "token_endpoint", authority, inner); var jwks = Endpoint(root, "jwks_uri", authority, inner);
            if (auth is null || token is null || jwks is null) return Metadata;
            if (Has(root, "code_challenge_methods_supported") == false) return Error.Conflict("oidc.metadata", "The provider does not support PKCE S256.");
            if (Has(root, "id_token_signing_alg_values_supported") == false) return Error.Conflict("oidc.metadata", "The provider signs ID tokens with neither RS256 nor ES256.");
            var methods = root.TryGetProperty("token_endpoint_auth_methods_supported", out var tm) && tm.ValueKind == JsonValueKind.Array ? tm.EnumerateArray().Select(x => x.GetString()).ToHashSet() : null;
            // client_secret_basic unless the provider says it takes only client_secret_post
            var post = methods is { Count: > 0 } && !methods.Contains("client_secret_basic") && methods.Contains("client_secret_post");
            // an end-session address that is not the provider's is left out (the person is signed out here only), the others make the description invalid
            var end = Endpoint(root, "end_session_endpoint", authority, inner);
            var meta = new OidcMetadata(authority, Swap(auth, inner, authority), Swap(token, authority, inner), Swap(jwks, authority, inner), end is null ? null : Swap(end, inner, authority), post);
            _meta = (meta, _clock.GetUtcNow());
            return meta;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException) { return Unreachable; }
    }

    /// <summary>What the claim of the description lists, checked against RS256 and ES256 (code_challenge_methods_supported: S256): true when it lists one the base uses, false when it lists none, null when it is not there.</summary>
    private static bool? Has(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var list) || list.ValueKind != JsonValueKind.Array) return null;
        var wanted = name == "code_challenge_methods_supported" ? new[] { "S256" } : new[] { "RS256", "ES256" };
        return list.EnumerateArray().Any(x => x.ValueKind == JsonValueKind.String && wanted.Contains(x.GetString()));
    }

    /// <summary>The signing keys of the provider. <paramref name="refresh"/> asks again, but never more often than once a minute.</summary>
    public async Task<Result<SecurityKey[]>> KeysAsync(OidcMetadata meta, bool refresh, CancellationToken ct = default)
    {
        var keys = await _keys.KeysAsync(meta.ForKeys, refresh, ct);
        return keys.Ok ? keys : Unreachable;
    }

    /// <summary>Exchanges the code for the ID token at the token endpoint (the internal address): the PKCE verifier, the redirect address, and the client secret by the method the provider takes. Returns the raw ID token; the access token is not used and not kept.</summary>
    public async Task<Result<string>> ExchangeAsync(OidcMetadata meta, string code, string redirectUri, string verifier, CancellationToken ct = default)
    {
        try
        {
            var form = new Dictionary<string, string> { ["grant_type"] = "authorization_code", ["code"] = code, ["redirect_uri"] = redirectUri, ["code_verifier"] = verifier };
            using var request = new HttpRequestMessage(HttpMethod.Post, meta.TokenEndpoint);
            if (meta.PostAuth) { form["client_id"] = _config.ClientId!; form["client_secret"] = _config.ClientSecret!; }
            // RFC 6749: the id and the secret are form-encoded before they are joined for Basic
            else request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{Uri.EscapeDataString(_config.ClientId!)}:{Uri.EscapeDataString(_config.ClientSecret!)}")));
            request.Content = new FormUrlEncodedContent(form);
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            var body = await HubDirectory.ReadAsync(response, ct);
            if (!response.IsSuccessStatusCode) return Error.Conflict("oidc.exchange", $"The provider refused the code ({(int)response.StatusCode}).");
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("id_token", out var t) && t.ValueKind == JsonValueKind.String && t.GetString() is { Length: > 0 } jwt && jwt.Length <= MaxIdToken
                ? jwt : Error.Conflict("oidc.exchange", "The answer of the provider has no ID token.");
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException) { return Unreachable; }
    }
}
