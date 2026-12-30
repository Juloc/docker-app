using System.Text.Json;
using Base.Accounts;
using Base.Core;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Base.Web;

/// <summary>The checked statements of an ID token.</summary>
public sealed record HubIdToken(string Sub, string Sid, string? Name, string? Role, DateTimeOffset? AuthTime = null, IReadOnlyDictionary<string, string>? Look = null);

/// <summary>
/// The checked claims of the hub's statement for a tool call (SEC-07, TOOL-03): <see cref="Sub"/> the person's hub <c>sub</c>, <see cref="Azp"/> the hub's id of the connected caller (the <c>ai</c> app), <see cref="ClientId"/> and <see cref="ClientName"/> the client
/// (<c>cli</c>, for the history only), <see cref="Tool"/> and <see cref="Args"/> what the call is for (the unprefixed tool name, and <c>base64url(SHA-256(JCS(arguments)))</c>, see <see cref="ToolArgs"/>), <see cref="Mode"/> how the call claims its right, <see cref="Jti"/> its
/// one use; for the mode <c>chat</c> (decision 394) <see cref="Chat"/> the chat's id and <see cref="ChatEnds"/> the end of the chat's yes (<c>cex</c>). For a request that is not a tool call the door reads the method name as <see cref="Tool"/> and <c>params</c> as the arguments.
/// </summary>
internal sealed record HubStatement(string Sub, string Azp, string ClientId, string ClientName, string Tool, string Args, ToolMode Mode, string Jti, DateTimeOffset IssuedAt, DateTimeOffset ExpiresAt, bool Card = false, string? Chat = null, DateTimeOffset? ChatEnds = null);

/// <summary>The checked statements of a logout token. <see cref="AccessEnded"/>: the claim <c>access_ended</c> is the JSON value true and a <c>sub</c> names the person, whose access to the app is over.</summary>
public sealed record HubLogoutToken(string? Sub, string? Sid, string Jti, DateTimeOffset ExpiresAt, bool AccessEnded = false);

/// <summary>The checked statements of the hub's event that a person's settings changed (decision 1138): the person and all their values, each as the hub wrote it (not yet checked by the rules of the settings).</summary>
public sealed record HubSettingsToken(string Sub, string Jti, DateTimeOffset ExpiresAt, IReadOnlyDictionary<string, string> Look);

/// <summary>The checked statements of the hub's order about its Google grant (decision 892): the person, and whether it is to be revoked (else only asked about).</summary>
public sealed record HubGoogleGrant(string Sub, bool Revoke, string Jti, DateTimeOffset ExpiresAt);

/// <summary>The checked statements of the hub's order about a person's two AI switches (decision 1064): the person, and for <c>set</c> (<see cref="Set"/>) at least one of the two values; for <c>status</c> both are null.</summary>
public sealed record HubAiChoiceOrder(string Sub, bool Set, bool? Enabled, bool? Tools, string Jti, DateTimeOffset ExpiresAt);

/// <summary>
/// Checks the tokens of the hub, strictly (AUTH-13). The signature is checked by Microsoft's token library against the keys the hub publishes, with the algorithm
/// fixed to ES256 (never "none", never a symmetric one); issuer, audience (this app's client id) and lifetime are checked by the same call. What is left
/// is ours: the nonce of the ID token, the claims we need, and for a logout token the event, the missing nonce and a recent issue time.
/// </summary>
public sealed class HubTokens(HubDirectory directory, TimeProvider clock)
{
    public const string LogoutEvent = "http://schemas.openid.net/event/backchannel-logout";
    private static readonly TimeSpan Skew = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan LogoutMaxAge = TimeSpan.FromMinutes(5);
    private static readonly Error Invalid = Error.Conflict("hub.token", "The token of the hub is not valid.");
    private static readonly JsonWebTokenHandler Handler = new() { MapInboundClaims = false };

    /// <summary>The header <c>typ</c> of the hub's statement for a tool call (<see cref="ValidateStatementAsync"/>). The ID token and the logout token checks refuse it, and the statement check refuses anything else.</summary>
    public const string ToolType = "tool+jwt";

    /// <summary>The longest statement read (a statement holds a few short claims; the ID token's limit is twice this).</summary>
    public const int MaxStatementChars = 4096;

    /// <summary>The tolerance for clocks that differ a little, and how long a statement may live (<c>exp</c> minus <c>iat</c>): the agreed shape of the statement.</summary>
    internal static readonly TimeSpan StatementSkew = TimeSpan.FromSeconds(30), StatementLife = TimeSpan.FromSeconds(60);

    /// <summary>Whether a header <c>typ</c> says tool statement (any case, with or without the <c>application/</c> prefix): such a token is never an ID token or a logout token.</summary>
    internal static bool IsToolType(string? typ) =>
        typ is not null && (typ.Equals(ToolType, StringComparison.OrdinalIgnoreCase) || typ.Equals("application/" + ToolType, StringComparison.OrdinalIgnoreCase));

    /// <summary>The header <c>typ</c> of the hub's order about its Google grant (decision 892). The ID token, the logout token and the statement checks refuse it.</summary>
    public const string GoogleGrantType = "google-grant+jwt";

    /// <summary>The header <c>typ</c> of the hub's order about a person's two AI switches (decision 1064). The ID token, the logout token, the statement and the Google order checks refuse it.</summary>
    public const string AiChoiceType = "ai-choice+jwt";

    /// <summary>The longest an order of the hub lives (<c>exp</c> minus <c>iat</c>).</summary>
    private static readonly TimeSpan OrderLife = TimeSpan.FromMinutes(2);

    /// <summary>The header <c>typ</c> of the hub's event that a person's settings changed (decision 1138), and the name of the event in its <c>events</c> claim. Every other check of the hub's tokens refuses the type.</summary>
    public const string SettingsType = "settings+jwt";

    public const string SettingsEvent = "urn:base:event:settings";

    private static readonly string[] OrderTypes = [GoogleGrantType, AiChoiceType, SettingsType];

    /// <summary>Which of the hub's orders a header <c>typ</c> says (any case, with or without the <c>application/</c> prefix), or null.</summary>
    private static string? OrderType(string? typ) =>
        OrderTypes.FirstOrDefault(o => typ is not null && (typ.Equals(o, StringComparison.OrdinalIgnoreCase) || typ.Equals("application/" + o, StringComparison.OrdinalIgnoreCase)));

    private async Task<Result<JsonWebToken>> ValidateAsync(string jwt, HubMetadata meta, string clientId, CancellationToken ct, string? order = null)
    {
        if (string.IsNullOrEmpty(jwt) || jwt.Length > 8192) return Invalid;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var keys = await directory.KeysAsync(meta, refresh: attempt > 0, ct);
            if (!keys.Ok) return keys.Error!;
            var result = await Handler.ValidateTokenAsync(jwt, new TokenValidationParameters
            {
                ValidIssuer = meta.Issuer,
                ValidAudience = clientId,
                IssuerSigningKeys = keys.Value,
                ValidAlgorithms = [SecurityAlgorithms.EcdsaSha256],
                ValidateIssuer = true, ValidateAudience = true, ValidateLifetime = true, ValidateIssuerSigningKey = true,
                RequireSignedTokens = true, RequireExpirationTime = true,
                ClockSkew = Skew,
                // the time comes from the app's clock (CODE-05), with a minute of tolerance for clocks that differ a little
                LifetimeValidator = (notBefore, expires, _, _) => expires is { } end && end.ToUniversalTime() > clock.GetUtcNow().UtcDateTime - Skew && (notBefore is null || notBefore.Value.ToUniversalTime() < clock.GetUtcNow().UtcDateTime + Skew),
            });
            // a statement for a tool call (typ tool+jwt) is signed with the same keys but is no ID token and no logout token: a token of the hub counts for exactly what its type says (SEC-07, TOOL-03)
            if (result.IsValid && result.SecurityToken is JsonWebToken valid) return IsToolType(valid.Typ) || OrderType(valid.Typ) != order ? Invalid : valid;
            // an unknown key: the hub may have rotated, read its keys once more (the directory allows this once a minute)
            if (attempt == 0 && result.Exception is SecurityTokenSignatureKeyNotFoundException or SecurityTokenInvalidSignatureException) continue;
            return Invalid;
        }
        return Invalid;
    }

    /// <summary>The checks that cost nothing and need no network, for a statement that comes without a key: not too long, three non-empty parts, parses, header <c>typ</c> is <c>tool+jwt</c>.</summary>
    internal static bool CheapShapeOk(string jwt)
    {
        if (string.IsNullOrEmpty(jwt) || jwt.Length > MaxStatementChars) return false;
        var parts = jwt.Split('.');
        if (parts.Length != 3 || parts.Any(x => x.Length == 0)) return false;
        try { return string.Equals(new JsonWebToken(jwt).Typ, ToolType, StringComparison.Ordinal); }
        catch (Exception) { return false; }
    }

    /// <summary>The claims of a token whose signature, issuer, audience and lifetime are already checked, read from its own JSON.</summary>
    private sealed class Payload(JsonElement root)
    {
        public string? Text(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 and <= 256 } s ? s : null;
        public bool Has(string name) => root.TryGetProperty(name, out _);
        public JsonElement? Object(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Object ? v : null;
        public JsonElement? Raw(string name) => root.TryGetProperty(name, out var v) ? v : null;
        public long? Number(string name) => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : null;
    }

    private static Payload Read(JsonWebToken t, out JsonDocument doc)
    {
        doc = JsonDocument.Parse(Base64UrlEncoder.DecodeBytes(t.EncodedPayload));
        return new Payload(doc.RootElement);
    }

    public async Task<Result<HubIdToken>> ValidateIdTokenAsync(string jwt, HubMetadata meta, string clientId, string expectedNonce, CancellationToken ct = default)
    {
        var checkedToken = await ValidateAsync(jwt, meta, clientId, ct);
        if (!checkedToken.Ok) return checkedToken.Error!;
        var p = Read(checkedToken.Value, out var doc);
        using (doc)
        {
            // nonce: ties the token to the sign-in this browser started; a missing or other nonce is a replayed or foreign token
            if (p.Text("nonce") is not { } nonce || !FixedEquals(nonce, expectedNonce)) return Invalid;
            if (p.Text("sub") is not { } sub || p.Text("sid") is not { } sid) return Invalid;
            // one role as a text; anything else (a list, a number) is no role at all
            // when the person last signed in at the hub (AUTH-15); a hub that does not say gives no proof of a fresh sign-in
            var authTime = p.Number("auth_time") is { } at && at > 0 && at < 253402300799 ? DateTimeOffset.FromUnixTimeSeconds(at) : (DateTimeOffset?)null;
            return new HubIdToken(sub, sid, p.Text("preferred_username") ?? p.Text("name"), p.Text("role"), authTime, Look(p));
        }
    }

    public async Task<Result<HubLogoutToken>> ValidateLogoutTokenAsync(string jwt, HubMetadata meta, string clientId, CancellationToken ct = default)
    {
        var checkedToken = await ValidateAsync(jwt, meta, clientId, ct);
        if (!checkedToken.Ok) return checkedToken.Error!;
        var t = checkedToken.Value;
        var p = Read(t, out var doc);
        using (doc)
        {
            if (p.Object("events") is not { } events || !events.TryGetProperty(LogoutEvent, out var ev) || ev.ValueKind != JsonValueKind.Object) return Invalid;
            if (p.Has("nonce")) return Invalid;                     // an ID token is not a logout token
            var sid = p.Text("sid"); var sub = p.Text("sub");
            if (sid is null && sub is null) return Invalid;
            if (p.Text("jti") is not { } jti) return Invalid;
            var now = clock.GetUtcNow();
            if (p.Number("iat") is not { } iat) return Invalid;
            var issued = DateTimeOffset.FromUnixTimeSeconds(iat);
            if (issued > now + Skew || now - issued > LogoutMaxAge) return Invalid;
            var accessEnded = sub is not null && p.Raw("access_ended") is { ValueKind: JsonValueKind.True };
            return new HubLogoutToken(sub, sid, jti, new DateTimeOffset(t.ValidTo, TimeSpan.Zero), accessEnded);
        }
    }

    /// <summary>
    /// The settings a token carries (decision 1138), under the names of the settings: the standard claims <c>locale</c> and <c>zoneinfo</c> and the object <c>base_ui</c> with <c>scheme</c>, <c>accent</c> and <c>density</c>. Only these are read; a value that is
    /// no short text is left out. What a value may be is decided by the rule of its setting (<see cref="HubValues"/>).
    /// </summary>
    private static Dictionary<string, string> Look(Payload p)
    {
        var look = new Dictionary<string, string>(StringComparer.Ordinal);
        if (p.Text("locale") is { } locale) look["lang"] = locale;
        if (p.Text("zoneinfo") is { } zone) look["zone"] = zone;
        if (p.Object("base_ui") is { } ui)
        {
            var own = new Payload(ui);
            foreach (var key in new[] { "scheme", "accent", "density" })
                if (own.Text(key) is { } value) look[key] = value;
        }
        return look;
    }

    /// <summary>
    /// The hub's event that a person's settings changed (decision 1138): checked like the logout token by the same code (signature, issuer, audience, lifetime; here with the header <c>typ</c> exactly <see cref="SettingsType"/>), then the event
    /// <see cref="SettingsEvent"/>, no nonce, <c>sub</c>, <c>jti</c> and a recent issue time. That it is used once is the door's (it remembers the <c>jti</c>).
    /// </summary>
    public async Task<Result<HubSettingsToken>> ValidateSettingsTokenAsync(string jwt, HubMetadata meta, string clientId, CancellationToken ct = default)
    {
        var checkedToken = await ValidateAsync(jwt, meta, clientId, ct, order: SettingsType);
        if (!checkedToken.Ok) return checkedToken.Error!;
        var t = checkedToken.Value;
        if (!string.Equals(t.Typ, SettingsType, StringComparison.Ordinal)) return Invalid;
        var p = Read(t, out var doc);
        using (doc)
        {
            if (p.Object("events") is not { } events || !events.TryGetProperty(SettingsEvent, out var ev) || ev.ValueKind != JsonValueKind.Object) return Invalid;
            if (p.Has("nonce")) return Invalid;
            if (p.Text("sub") is not { } sub || p.Text("jti") is not { } jti) return Invalid;
            var now = clock.GetUtcNow();
            if (p.Number("iat") is not { } iat || iat is <= 0 or >= 253402300799) return Invalid;
            var issued = DateTimeOffset.FromUnixTimeSeconds(iat);
            if (issued > now + Skew || now - issued > LogoutMaxAge) return Invalid;
            return new HubSettingsToken(sub, jti, new DateTimeOffset(t.ValidTo, TimeSpan.Zero), Look(p));
        }
    }

    /// <summary>What every order of the hub must be, whatever it orders: the person, the one use, the end, and all its claims for the order's own checks.</summary>
    private readonly record struct HubOrderClaims(string Sub, string Jti, DateTimeOffset ExpiresAt, JsonElement Claims);

    /// <summary>
    /// The one check of an order of the hub (decisions 892 and 1064): signature, issuer, audience and lifetime as for the logout token, the header <c>typ</c> exactly <paramref name="type"/>, <c>sub</c>, <c>jti</c> and
    /// <c>exp</c> at most two minutes after <c>iat</c>. That it is used once is the door's (it remembers the <c>jti</c>).
    /// </summary>
    private async Task<Result<HubOrderClaims>> ValidateOrderAsync(string jwt, HubMetadata meta, string clientId, string type, CancellationToken ct)
    {
        var checkedToken = await ValidateAsync(jwt, meta, clientId, ct, order: type);
        if (!checkedToken.Ok) return checkedToken.Error!;
        var t = checkedToken.Value;
        if (!string.Equals(t.Typ, type, StringComparison.Ordinal)) return Invalid;
        var p = Read(t, out var doc);
        using (doc)
        {
            if (p.Text("sub") is not { } sub || p.Text("jti") is not { } jti) return Invalid;
            if (p.Number("iat") is not { } iat || p.Number("exp") is not { } exp || iat is <= 0 or >= 253402300799 || exp <= iat || exp - iat > (long)OrderLife.TotalSeconds) return Invalid;
            if (DateTimeOffset.FromUnixTimeSeconds(iat) > clock.GetUtcNow() + Skew) return Invalid;
            return new HubOrderClaims(sub, jti, DateTimeOffset.FromUnixTimeSeconds(exp), doc.RootElement.Clone());
        }
    }

    /// <summary>The hub's order about its Google grant (decision 892): an order (<c>typ</c> <c>google-grant+jwt</c>) with <c>action</c> <c>status</c> or <c>revoke</c>.</summary>
    public async Task<Result<HubGoogleGrant>> ValidateGoogleGrantAsync(string jwt, HubMetadata meta, string clientId, CancellationToken ct = default)
    {
        var order = await ValidateOrderAsync(jwt, meta, clientId, GoogleGrantType, ct);
        if (!order.Ok) return order.Error!;
        var action = new Payload(order.Value.Claims).Text("action");
        if (action is not ("status" or "revoke")) return Invalid;
        return new HubGoogleGrant(order.Value.Sub, action == "revoke", order.Value.Jti, order.Value.ExpiresAt);
    }

    /// <summary>
    /// The hub's order about a person's two AI switches (decision 1064): an order (<c>typ</c> <c>ai-choice+jwt</c>) whose claims are exactly <c>iss</c>, <c>aud</c> (one text), <c>iat</c>, <c>exp</c>, <c>jti</c>, <c>sub</c>, <c>action</c> and,
    /// only for <c>set</c>, one or both of <c>enabled</c> and <c>tools</c> as JSON booleans. Another claim, a claim twice, another action, a value that is no boolean, a <c>set</c> without a value or a <c>status</c> with one: refused.
    /// </summary>
    public async Task<Result<HubAiChoiceOrder>> ValidateAiChoiceAsync(string jwt, HubMetadata meta, string clientId, CancellationToken ct = default)
    {
        var order = await ValidateOrderAsync(jwt, meta, clientId, AiChoiceType, ct);
        if (!order.Ok) return order.Error!;
        var claims = order.Value.Claims;
        var names = new HashSet<string>(StringComparer.Ordinal);
        bool? enabled = null, tools = null;
        foreach (var claim in claims.EnumerateObject())
        {
            if (!names.Add(claim.Name)) return Invalid;
            if (claim.Name is "iss" or "aud")
            {
                if (claim.Value.ValueKind != JsonValueKind.String) return Invalid;
            }
            else if (claim.Name is "enabled" or "tools")
            {
                if (claim.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return Invalid;
                if (claim.Name == "enabled") enabled = claim.Value.GetBoolean(); else tools = claim.Value.GetBoolean();
            }
            else if (claim.Name is not ("iat" or "exp" or "jti" or "sub" or "action")) return Invalid;
        }
        var action = new Payload(claims).Text("action");
        var set = action == "set";
        if (action is not ("status" or "set") || set != (enabled is not null || tools is not null)) return Invalid;
        return new HubAiChoiceOrder(order.Value.Sub, set, enabled, tools, order.Value.Jti, order.Value.ExpiresAt);
    }

    /// <summary>What reading a statement came to: the checked claims, or a short word for what was wrong (never a value), for the history and the answer.</summary>
    internal readonly record struct StatementRead(HubStatement? Statement, string? Reason);

    /// <summary>
    /// Checks the hub's statement for a tool call (SEC-07, TOOL-03), in this order: the header <c>typ</c> is exactly <c>tool+jwt</c> (<c>typ</c>), the signature is the hub's, by Microsoft's token library against the keys the hub publishes and with ES256 fixed, and the keys are read
    /// again once when the <c>kid</c> is not known (<c>signature</c>), <c>iss</c> is the hub this app is configured with (<c>issuer</c>), <c>aud</c> is exactly one string and the address of this app the grant named when the connected app connected (<c>audience</c>, decision 352), <c>exp</c> has not passed and <c>iat</c> is not in the future, each
    /// with 30 seconds of skew, and <c>exp</c> is at most 60 seconds after <c>iat</c> (<c>expired</c>, <c>not_yet</c>, <c>lifetime</c>), then the claims the door needs are all there in their shape (<c>claims</c>), and for the mode <c>chat</c> (decision 394) the chat is 1 to 64 of letters, digits, <c>-</c> and <c>_</c> and the statement carries no <c>fp</c> and no <c>stp: true</c> (<c>chat_invalid</c>), <c>app</c> is this app's id (<c>chat_app</c>), and <c>cex</c> is after now and at most 24 hours after <c>iat</c> (<c>chat_end</c>). Whether this call is the one the statement is for, and that it is used once, are the door's
    /// (<see cref="HubStatement.Tool"/>, <see cref="HubStatement.Args"/>, <see cref="StatementReplays"/>): they need the request.
    /// </summary>
    /// <param name="audience">The address of this app the grant named when the key's app connected (<see cref="Base.Accounts.ConnectedApp.BaseUrl"/>), in the one form of <see cref="Base.Accounts.ConnectRules.OriginOf"/>: never taken from the request.</param>
    /// <param name="appId">The id of THIS app (<c>BaseAppOptions.Id</c>): the mode <c>chat</c> names the app its yes is for in <c>app</c>, and it must be this one (<c>chat_app</c>).</param>
    internal async Task<StatementRead> ValidateStatementAsync(string jwt, HubMetadata meta, string audience, string appId, CancellationToken ct)
    {
        static StatementRead No(string reason) => new(null, reason);
        if (string.IsNullOrEmpty(jwt) || jwt.Length > MaxStatementChars) return No("malformed");
        JsonWebToken parsed;
        try { parsed = new JsonWebToken(jwt); }
        catch (Exception) { return No("malformed"); }          // untrusted text: whatever the parser says, it is not a token
        if (!string.Equals(parsed.Typ, ToolType, StringComparison.Ordinal)) return No("typ");

        JsonWebToken? signed = null;
        for (var attempt = 0; attempt < 2 && signed is null; attempt++)
        {
            var keys = await directory.KeysAsync(meta, refresh: attempt > 0, ct);
            if (!keys.Ok) return No("keys");
            // only the signature here: the claims are read below, one by one, so every defect has its own word
            var result = await Handler.ValidateTokenAsync(jwt, new TokenValidationParameters
            {
                IssuerSigningKeys = keys.Value,
                ValidAlgorithms = [SecurityAlgorithms.EcdsaSha256],
                ValidateIssuer = false, ValidateAudience = false, ValidateLifetime = false, ValidateIssuerSigningKey = true,
                RequireSignedTokens = true, RequireExpirationTime = false,
            });
            if (result.IsValid && result.SecurityToken is JsonWebToken valid) { signed = valid; break; }
            // an unknown key: the hub may have rotated, read its keys once more (the directory allows this once a minute)
            if (attempt == 0 && result.Exception is SecurityTokenSignatureKeyNotFoundException or SecurityTokenInvalidSignatureException) continue;
            return No("signature");
        }
        if (signed is null) return No("signature");

        var p = Read(signed, out var doc);
        using (doc)
        {
            if (p.Text("iss") is not { } iss || !string.Equals(iss, meta.Issuer, StringComparison.Ordinal)) return No("issuer");
            if (p.Raw("aud") is not { ValueKind: JsonValueKind.String } aud || !string.Equals(aud.GetString(), audience, StringComparison.Ordinal)) return No("audience");
            if (p.Number("exp") is not { } exp || p.Number("iat") is not { } iat || exp is <= 0 or >= 253402300799 || iat is <= 0 or >= 253402300799) return No("claims");
            var now = clock.GetUtcNow();
            var expires = DateTimeOffset.FromUnixTimeSeconds(exp);
            var issued = DateTimeOffset.FromUnixTimeSeconds(iat);
            if (expires + StatementSkew < now) return No("expired");
            if (issued - StatementSkew > now) return No("not_yet");
            if (expires <= issued || expires - issued > StatementLife) return No("lifetime");

            var cli = p.Object("cli");
            var cliId = cli is { } c1 && c1.TryGetProperty("id", out var ci) && ci.ValueKind == JsonValueKind.String && ci.GetString() is { Length: > 0 and <= 64 } id ? id : null;
            var cliName = cli is { } c2 && c2.TryGetProperty("name", out var cn) && cn.ValueKind == JsonValueKind.String && cn.GetString() is { Length: > 0 and <= 100 } name ? name : null;
            var mode = p.Text("mode") switch { "read" => ToolMode.Read, "approved" => ToolMode.Approved, "freed" => ToolMode.Freed, "chat" => ToolMode.Chat, _ => (ToolMode?)null };
            if (p.Text("sub") is not { } sub || p.Text("azp") is not { } azp || cliId is null || cliName is null || mode is null
                || p.Text("tool") is not { Length: <= 64 } tool || p.Text("args") is not { } args || !ArgsShape(args) || p.Text("jti") is not { Length: >= 22 } jti || !jti.All(JtiChar))
                return No("claims");
            // stp (optional, from hubs that still send it): present, it must be a JSON boolean; the app no longer asks for it, the person's press is the confirmation (decision 610)
            if (p.Raw("stp") is { } stp && stp.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return No("claims");
            // via (optional, decision 612): where the person's yes came from; "card" is a press on a suggestion card in another app, absent or "sheet" the hub's own sheet. Any other value is refused
            var card = false;
            if (p.Raw("via") is { } via)
            {
                if (via.ValueKind != JsonValueKind.String || via.GetString() is not ("card" or "sheet")) return No("claims");
                card = via.GetString() == "card";
            }
            // the mode chat (decision 394, TOOL-03): the chat, this app and the end of the yes are checked here, before anything runs; the claims of a chat mean nothing in another mode
            string? chat = null;
            DateTimeOffset? chatEnds = null;
            if (mode == ToolMode.Chat)
            {
                if (p.Text("chat") is not { Length: <= 64 } chatId || !chatId.All(ChatChar)) return No("chat_invalid");
                if (p.Raw("fp") is not null || p.Raw("stp") is { ValueKind: JsonValueKind.True }) return No("chat_invalid");          // a chat's yes carries no approval of values and no step-up: the modes stay apart
                if (p.Raw("app") is not { ValueKind: JsonValueKind.String } forApp || !string.Equals(forApp.GetString(), appId, StringComparison.Ordinal)) return No("chat_app");
                if (p.Number("cex") is not { } cex || cex <= now.ToUnixTimeSeconds() || cex > iat + ChatMaxLife.TotalSeconds) return No("chat_end");
                chat = chatId;
                chatEnds = DateTimeOffset.FromUnixTimeSeconds(cex);
            }
            return new StatementRead(new HubStatement(sub, azp, cliId, cliName, tool, args, mode.Value, jti, issued, expires, card, chat, chatEnds), null);
        }
    }

    /// <summary><c>base64url</c> of a SHA-256 value without padding: 43 characters.</summary>
    private static bool ArgsShape(string s) => s.Length == 43 && s.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    /// <summary>A chat's yes ends with the chat, at most this long after the statement was issued (decision 394).</summary>
    internal static readonly TimeSpan ChatMaxLife = TimeSpan.FromHours(24);

    private static bool ChatChar(char c) => char.IsAsciiLetterOrDigit(c) || c is '-' or '_';

    private static bool JtiChar(char c) => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or '~';

    private static bool FixedEquals(string a, string b) =>
        a.Length == b.Length && System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(System.Text.Encoding.UTF8.GetBytes(a), System.Text.Encoding.UTF8.GetBytes(b));
}
