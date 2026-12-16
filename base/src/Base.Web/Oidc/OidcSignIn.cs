using System.Security.Cryptography;
using System.Text;
using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Web.Auth;

namespace Base.Web;

/// <summary>
/// "Sign in through an outside OpenID Connect provider" (AUTH-19), the flow of the standard (authorization code with PKCE S256) done as strictly as the hub's (AUTH-13):
///  begin     state, nonce and verifier are made and stored, a cookie binds the flow to this browser, the person is sent to the provider with the scopes <c>openid profile email roles</c> (never offline_access: no refresh token is kept anywhere);
///  complete  the flow is taken (once), state and cookie must match, the code is exchanged at the provider's token endpoint, the ID token is checked (<see cref="OidcTokens"/>), and then the app makes its OWN session. Of the provider's tokens only the ID token stays, on the session row;
///  logout    the back-channel logout of the provider ends the matching sessions (a signed token, seen once).
/// Failures go back to the page as a fixed code (<c>?oidc_error=</c>) and are explained in the log, never to the person.
/// </summary>
public sealed class OidcSignIn(OidcConfig config, OidcDirectory directory, OidcTokens tokens, OidcFlowStore flows, OidcAccounts accounts, SessionCookie cookie, AppId app, RateLimit limit, ILogger<OidcSignIn> log)
{
    public const string Scope = "openid profile email roles";
    private const string Off = "oidc.off";

    /// <summary>Whether the outside sign-in is offered (the environment named a provider completely).</summary>
    public bool On => config.Active;

    /// <summary>What the button calls the provider.</summary>
    public string DisplayName => config.DisplayName;

    private string FlowCookie(bool https) => Cookies.Name(app, "oidcflow", https);

    private static string RedirectUri(HttpContext ctx) => $"{ctx.Request.Scheme}://{ctx.Request.Host}{OidcPaths.Callback}";

    // ---- begin: the page asks, the answer is the address of the provider to go to ----

    /// <param name="back">where the page goes after the sign-in (a path of this server, checked by the caller)</param>
    public async Task<Result<string>> BeginAsync(HttpContext ctx, string? back = null)
    {
        if (!config.Active) return Error.Conflict(Off, "The outside sign-in is off.");
        if (!limit.Allow("oidc-begin", ctx.ClientIp(), 20, out var wait)) return Error.TooMany(wait);
        // asked from memory for ten minutes (the keys and the addresses change rarely); a provider that went away is said by the button in words
        var meta = await directory.DiscoverAsync(ctx.RequestAborted);
        if (!meta.Ok) return meta.Error!;

        var state = Ids.Token(32); var nonce = Ids.Token(32); var verifier = Ids.Token(32); var browser = Ids.Token(32);
        var redirect = RedirectUri(ctx);
        await flows.CreateAsync(state, browser, nonce, verifier, redirect, back, ctx.RequestAborted);
        // Lax, not Strict: the provider sends the person back with a top-level GET from another site, and the cookie must come with it
        ctx.Response.Cookies.Append(FlowCookie(ctx.Request.IsHttps), browser, new CookieOptions
        {
            HttpOnly = true, Secure = ctx.Request.IsHttps, SameSite = SameSiteMode.Lax, Path = "/", MaxAge = OidcFlowStore.Lifetime, IsEssential = true,
        });
        var challenge = Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var query = new (string Key, string Value)[]
        {
            ("response_type", "code"), ("client_id", config.ClientId!), ("redirect_uri", redirect), ("scope", Scope), ("state", state), ("nonce", nonce),
            ("code_challenge", challenge), ("code_challenge_method", "S256"),
        };
        var at = meta.Value.AuthorizationEndpoint;
        return at + (at.Contains('?') ? "&" : "?") + string.Join('&', query.Select(kv => $"{kv.Key}={Uri.EscapeDataString(kv.Value)}"));
    }

    // ---- complete: the provider sends the person back here ----

    /// <summary>What came of the provider's answer. <see cref="Code"/> is null when it worked (a session was made and its cookie set) and else the fixed code that names the text of the failure. <see cref="Flow"/> is the flow this browser began, or null: only then may its <c>Back</c> be used.</summary>
    public sealed record OidcResult(string? Code, OidcFlow? Flow);

    public async Task<OidcResult> CompleteAsync(HttpContext ctx)
    {
        var ip = ctx.ClientIp();
        var q = ctx.Request.Query;
        string One(string key) => q[key].Count == 1 && q[key][0] is { Length: <= 2048 } v ? v : "";
        string state = One("state"), code = One("code"), error = One("error"), iss = One("iss");

        if (!limit.Allow("oidc-callback", ip, 30, out _)) return Fail("oidc.failed", "rate limit", ip);
        if (!config.Active) return Fail(Off, "switched off", ip);

        // the flow is used up by this look, whatever follows (a state works once)
        var flow = state.Length == 0 ? null : await flows.TakeAsync(state, ctx.RequestAborted);
        var browser = ctx.Request.Cookies[FlowCookie(ctx.Request.IsHttps)];
        ctx.Response.Cookies.Delete(FlowCookie(ctx.Request.IsHttps), new CookieOptions { Secure = ctx.Request.IsHttps, Path = "/", SameSite = SameSiteMode.Lax, HttpOnly = true });
        if (flow is null || string.IsNullOrEmpty(browser) || !CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(OidcFlowStore.Hash(browser)), Encoding.ASCII.GetBytes(flow.BrowserHash)))
            return Fail("oidc.state", "state unknown, used, expired, or the browser is not the one that began", ip);
        if (error.Length > 0) return Fail("oidc.denied", "the provider answered error=" + Clean(error), ip, flow);
        if (code.Length == 0) return Fail("oidc.failed", "no code", ip, flow);

        var meta = await directory.DiscoverAsync(ctx.RequestAborted);
        if (!meta.Ok) return Fail(meta.Error!.Code, meta.Error.Message, ip, flow);
        // RFC 9207: a provider that says who answered must be the provider we asked
        if (iss.Length > 0 && iss.TrimEnd('/') != meta.Value.Issuer) return Fail("oidc.failed", "the answer names another issuer", ip, flow);

        var exchanged = await directory.ExchangeAsync(meta.Value, code, flow.RedirectUri, flow.Verifier, ctx.RequestAborted);
        if (!exchanged.Ok) return Fail(exchanged.Error!.Code, exchanged.Error.Message, ip, flow);

        var id = await tokens.ValidateIdTokenAsync(exchanged.Value, meta.Value, flow.Nonce, ctx.RequestAborted);
        if (!id.Ok) return Fail("oidc.failed", id.Error!.Message, ip, flow);

        var t = id.Value;
        var signedIn = await accounts.SignInAsync(new OidcIdentity(meta.Value.Issuer, t.Sub, t.Sid, t.Name, t.RoleClaims, exchanged.Value, t.Entitlements, t.Quotas, t.AuthTime), ip, ctx.Request.Headers.UserAgent, ctx.RequestAborted);
        if (!signedIn.Ok) return Fail(signedIn.Error!.Code, signedIn.Error.Message, ip, flow);
        cookie.Write(ctx, signedIn.Value.Token);
        return new OidcResult(null, flow);
    }

    private static readonly HashSet<string> Shown = ["oidc.off", "oidc.state", "oidc.denied", "oidc.no_access", "oidc.no_admin_yet", "oidc.unreachable"];

    private OidcResult Fail(string code, string why, string ip, OidcFlow? flow = null)
    {
        if (!Shown.Contains(code)) code = "oidc.failed";                 // the person sees one of a few fixed texts; the reason is in the log
        log.LogWarning("Outside sign-in failed ({Code}) from {Ip}: {Why}", code, ip, why);
        return new OidcResult(code, flow);
    }

    /// <summary>The codes a person may be shown after a failed sign-in (every one has a text <c>err.&lt;code&gt;</c>).</summary>
    public static bool IsShown(string? code) => code is not null && (code == "oidc.failed" || Shown.Contains(code));

    private static string Clean(string s) => new([.. s.Where(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-').Take(40)]);

    // ---- back-channel logout ----

    public async Task<Result> LogoutAsync(HttpContext ctx)
    {
        if (!limit.Allow("oidc-logout", ctx.ClientIp(), 60, out var wait)) return Error.TooMany(wait);
        if (!config.Active) return Error.Invalid("oidc.token", "The outside sign-in is off.");
        if (!ctx.Request.HasFormContentType) return Error.Invalid("oidc.token", "A form with logout_token is expected.");
        var form = await ctx.Request.ReadFormAsync(ctx.RequestAborted);
        if (form["logout_token"].Count != 1 || form["logout_token"][0] is not { Length: > 0 } jwt) return Error.Invalid("oidc.token", "logout_token is missing.");

        var meta = await directory.DiscoverAsync(ctx.RequestAborted);
        if (!meta.Ok) return meta.Error!;
        var token = await tokens.ValidateLogoutTokenAsync(jwt, meta.Value, ctx.RequestAborted);
        if (!token.Ok) { log.LogWarning("A logout token of the outside sign-in was refused: {Why}", token.Error!.Message); return Error.Invalid("oidc.token", "The logout token is not valid."); }
        // the token is noted and the sessions end in ONE transaction: when either fails the jti stays unused and the provider's retry works
        var ended = await accounts.EndSessionsAsync(meta.Value.Issuer, token.Value.Sid, token.Value.Sub, (conn, tx) => flows.RememberLogoutAsync(conn, tx, token.Value.Jti, token.Value.ExpiresAt, ctx.RequestAborted), ctx.RequestAborted);
        if (ended is null)
        {
            log.LogWarning("A logout token of the outside sign-in was presented twice and ignored");
            return Error.Invalid("oidc.token", "The logout token was used before.");
        }
        return Result.Success;
    }

    /// <summary>
    /// The address to send a person to after signing out here, when they came through the provider and it has an end-session address: with the ID token as the hint and <c>post_logout_redirect_uri</c> this app's own address to come back to. Null otherwise.
    /// <paramref name="origin"/> is <c>scheme://host</c> as the client reached this server.
    /// </summary>
    public async Task<string?> EndSessionUrlAsync(string origin, string? idTokenHint, CancellationToken ct)
    {
        if (!config.Active || idTokenHint is null) return null;
        var meta = await directory.DiscoverAsync(ct);
        if (!meta.Ok || meta.Value.EndSessionEndpoint is not { } end) return null;
        return end + (end.Contains('?') ? "&" : "?") + "client_id=" + Uri.EscapeDataString(config.ClientId!) + "&id_token_hint=" + Uri.EscapeDataString(idTokenHint) + "&post_logout_redirect_uri=" + Uri.EscapeDataString(origin + OidcPaths.SignedOut);
    }
}
