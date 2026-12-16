using System.Text.Json;
using Base.Accounts;
using Base.Core;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Base.Web;

/// <summary>The checked statements of an ID token of the outside provider.</summary>
public sealed record OidcIdToken(string Sub, string? Sid, string? Name, IReadOnlyList<string> RoleClaims, IReadOnlyList<string> Entitlements, IReadOnlyDictionary<string, double> Quotas, DateTimeOffset? AuthTime);

/// <summary>The checked statements of a logout token of the outside provider. <see cref="ExpiresAt"/> is the later of its own end and five minutes after it was issued: how long it is remembered.</summary>
public sealed record OidcLogoutToken(string? Sub, string? Sid, string Jti, DateTimeOffset ExpiresAt);

/// <summary>
/// Checks the tokens of the outside provider, strictly (AUTH-19). The signature is checked by Microsoft's token library against the keys the provider publishes, with the algorithm fixed to RS256 or ES256 (never "none", never a symmetric one); issuer (with or without a trailing slash),
/// audience (this app's client id) and lifetime are checked by the same call, with 60 seconds of skew taken from the app's clock (CODE-05). What is left is ours: <c>iat</c> not in the future, the nonce of the ID token, the claims we need, and for a logout token the type, the event,
/// the missing nonce and a recent issue time. No cryptography is written here.
/// </summary>
public sealed class OidcTokens(OidcConfig config, OidcDirectory directory, TimeProvider clock, ILogger<OidcTokens> log)
{
    public const string LogoutEvent = "http://schemas.openid.net/event/backchannel-logout";
    private static readonly TimeSpan Skew = TimeSpan.FromSeconds(60), LogoutMaxAge = TimeSpan.FromMinutes(5);
    private static readonly Error Invalid = Error.Conflict("oidc.token", "The token of the provider is not valid.");
    private static readonly JsonWebTokenHandler Handler = new() { MapInboundClaims = false };
    private const int MaxLength = 16384;

    private static readonly string[] Algorithms = [SecurityAlgorithms.RsaSha256, SecurityAlgorithms.EcdsaSha256];

    private async Task<Result<JsonWebToken>> ValidateAsync(string jwt, OidcMetadata meta, bool requireExpiry, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(jwt) || jwt.Length > MaxLength) return Invalid;
        var issuer = meta.Issuer.TrimEnd('/');
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var keys = await directory.KeysAsync(meta, refresh: attempt > 0, ct);
            if (!keys.Ok) return keys.Error!;
            TokenValidationResult result;
            try
            {
                result = await Handler.ValidateTokenAsync(jwt, new TokenValidationParameters
                {
                    ValidIssuers = [issuer, issuer + "/"],
                    ValidAudience = config.ClientId,
                    IssuerSigningKeys = keys.Value,
                    ValidAlgorithms = Algorithms,
                    ValidateIssuer = true, ValidateAudience = true, ValidateLifetime = true, ValidateIssuerSigningKey = true,
                    RequireSignedTokens = true, RequireExpirationTime = requireExpiry,
                    ClockSkew = Skew,
                    // the time comes from the app's clock (CODE-05), with a minute of tolerance for clocks that differ a little
                    LifetimeValidator = (notBefore, expires, _, _) =>
                        (expires is { } end ? end.ToUniversalTime() > clock.GetUtcNow().UtcDateTime - Skew : !requireExpiry) && (notBefore is null || notBefore.Value.ToUniversalTime() < clock.GetUtcNow().UtcDateTime + Skew),
                });
            }
            catch (Exception e) when (e is not OperationCanceledException)          // untrusted text: whatever the library says, it is not a token
            {
                log.LogDebug("A token of the outside provider could not be read by the token library: {Kind}", e.GetType().Name);
                return Invalid;
            }
            if (result.IsValid && result.SecurityToken is JsonWebToken valid) return valid;
            // an unknown key: the provider may have rotated, read its keys once more (the directory allows this once a minute)
            if (attempt == 0 && result.Exception is SecurityTokenSignatureKeyNotFoundException or SecurityTokenInvalidSignatureException) continue;
            log.LogDebug("A token of the outside provider was refused by the token library: {Kind}", result.Exception?.GetType().Name);          // the kind only, never the text (it may hold claims)
            return Invalid;
        }
        return Invalid;
    }

    private sealed class Payload(JsonElement root)
    {
        public string? Text(string name, int max = 256) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s && s.Length <= max ? s : null;
        public bool Has(string name) => root.TryGetProperty(name, out _);
        public JsonElement? Raw(string name) => root.TryGetProperty(name, out var v) ? v : null;
        public JsonElement? Object(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Object ? v : null;
        public long? Number(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : null;
    }

    private static Payload Read(JsonWebToken t, out JsonDocument doc)
    {
        doc = JsonDocument.Parse(Base64UrlEncoder.DecodeBytes(t.EncodedPayload));
        return new Payload(doc.RootElement);
    }

    private static bool IsType(string? typ, string wanted) =>
        typ is not null && (typ.Equals(wanted, StringComparison.OrdinalIgnoreCase) || typ.Equals("application/" + wanted, StringComparison.OrdinalIgnoreCase));

    private DateTimeOffset? IssuedOk(Payload p)
    {
        if (p.Number("iat") is not { } iat || iat <= 0 || iat >= 253402300799) return null;
        var issued = DateTimeOffset.FromUnixTimeSeconds(iat);
        return issued > clock.GetUtcNow() + Skew ? null : issued;
    }

    public async Task<Result<OidcIdToken>> ValidateIdTokenAsync(string jwt, OidcMetadata meta, string expectedNonce, CancellationToken ct = default)
    {
        var checkedToken = await ValidateAsync(jwt, meta, requireExpiry: true, ct);
        if (!checkedToken.Ok) return checkedToken.Error!;
        // a token of another kind (a logout token, a statement for a tool call) is never an ID token
        if (IsType(checkedToken.Value.Typ, "logout+jwt") || IsType(checkedToken.Value.Typ, "tool+jwt")) return Invalid;
        var p = Read(checkedToken.Value, out var doc);
        using (doc)
        {
            if (IssuedOk(p) is null) return Invalid;
            // nonce: ties the token to the sign-in this browser started; a missing or other nonce is a replayed or foreign token
            if (p.Text("nonce") is not { } nonce || !FixedEquals(nonce, expectedNonce)) return Invalid;
            if (p.Text("sub", 255) is not { } sub) return Invalid;
            // several audiences: the token must say it was issued to this client (the ID token validation of OpenID Connect Core)
            if (p.Raw("aud") is { ValueKind: JsonValueKind.Array } aud && aud.GetArrayLength() > 1 && !FixedEquals(p.Text("azp") ?? "", config.ClientId!)) return Invalid;
            var authTime = p.Number("auth_time") is { } at && at > 0 && at < 253402300799 ? DateTimeOffset.FromUnixTimeSeconds(at) : (DateTimeOffset?)null;
            return new OidcIdToken(sub, p.Text("sid"), p.Text("preferred_username") ?? p.Text("name"), RoleValues(config.RoleClaimName, p.Raw(config.RoleClaimName)), OidcClaims.List(p.Raw("entitlements")), OidcClaims.Map(p.Raw("mat_quotas")), authTime);
        }
    }

    /// <summary>
    /// The values of the claim the roles come from (<see cref="OidcConfig.RoleClaimName"/>), in the provider's order: <c>role</c> is a text; <c>roles</c> and <c>groups</c> are a text or a list of texts.
    /// Anything else (a number, an object, a list under <c>role</c>) and every value that is empty or longer than 64 characters is no value; at most 100 are read. Pure: the app picks the first it knows.
    /// </summary>
    public static IReadOnlyList<string> RoleValues(string claim, JsonElement? value)
    {
        static string? One(JsonElement e) => e.ValueKind == JsonValueKind.String && e.GetString() is { Length: > 0 and <= 64 } text ? text : null;
        if (value is not { } v) return [];
        if (v.ValueKind == JsonValueKind.String) return One(v) is { } one ? [one] : [];
        if (v.ValueKind != JsonValueKind.Array || claim == "role") return [];
        return v.EnumerateArray().Take(100).Select(One).OfType<string>().ToArray();
    }

    public async Task<Result<OidcLogoutToken>> ValidateLogoutTokenAsync(string jwt, OidcMetadata meta, CancellationToken ct = default)
    {
        var checkedToken = await ValidateAsync(jwt, meta, requireExpiry: false, ct);
        if (!checkedToken.Ok) return checkedToken.Error!;
        var t = checkedToken.Value;
        // the type is logout+jwt; a token with no type is tolerated, one with another type (an ID token's JWT, a tool statement) is not
        if (!string.IsNullOrEmpty(t.Typ) && !IsType(t.Typ, "logout+jwt")) return Invalid;
        var p = Read(t, out var doc);
        using (doc)
        {
            if (p.Object("events") is not { } events || !events.TryGetProperty(LogoutEvent, out var ev) || ev.ValueKind != JsonValueKind.Object) return Invalid;
            if (p.Has("nonce")) return Invalid;                     // an ID token is not a logout token
            var sid = p.Text("sid"); var sub = p.Text("sub", 255);
            if (sid is null && sub is null) return Invalid;
            if (p.Text("jti") is not { } jti) return Invalid;
            if (IssuedOk(p) is not { } issued || clock.GetUtcNow() - issued > LogoutMaxAge) return Invalid;
            var end = p.Number("exp") is { } exp && exp > 0 && exp < 253402300799 ? DateTimeOffset.FromUnixTimeSeconds(exp) : issued;
            var until = issued + LogoutMaxAge;
            return new OidcLogoutToken(sub, sid, jti, end > until ? end : until);
        }
    }

    private static bool FixedEquals(string a, string b) =>
        a.Length == b.Length && System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(System.Text.Encoding.UTF8.GetBytes(a), System.Text.Encoding.UTF8.GetBytes(b));
}
