using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Base.Accounts;
using Base.Core;
using Microsoft.Extensions.Hosting;

namespace Base.Web;

/// <summary>
/// The switch and the guard of the stand-in provider (decision 367), a small OAuth server inside the app for tests and local runs without any account at a real provider. It is on only when the environment variable <c>BASE_OUTSIDE_STANDIN</c> is set AND the
/// environment is <c>Development</c>; only a local Compose file for development and the tests set it, never a <c>docker-compose.yml</c> of a deployment (a test reads every Compose file of the repository and fails if one names it). The value is the origin the app
/// reaches itself at (<c>http://localhost:8080</c>; <c>1</c> means that one) and its host must be this machine, else the start stops. It breaks OPS-03 ("from outside an app reads only BASE_*" in the rule's own list) on purpose and says so there. With it on, only a client
/// whose id starts with <c>standin-</c> is taken, and the start stops when a real client is stored.
/// </summary>
public sealed class OutsideStandInGuard(string? origin)
{
    public const string Variable = "BASE_OUTSIDE_STANDIN", DefaultOrigin = "http://localhost:8080", ClientPrefix = "standin-", Secret = "standin-secret";

    /// <summary>Where the app reaches itself; null while the stand-in is off.</summary>
    public string? Origin => origin;

    public bool On => origin is not null;

    /// <param name="value">The value of <c>BASE_OUTSIDE_STANDIN</c>.</param>
    public static OutsideStandInGuard From(string? value, IHostEnvironment env)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Trim() == "0" || !env.IsDevelopment()) return new(null);       // not Development: the variable is ignored, nothing is switched on
        var text = value.Trim() == "1" ? DefaultOrigin : value.Trim();
        if (!Uri.TryCreate(text, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https") || u.UserInfo.Length > 0 || u.AbsolutePath != "/" || u.Query.Length > 0 || !IsLoopbackHost(u.IdnHost) || ConnectRules.OriginOf(text) is not { } o)
            throw new InvalidOperationException($"{Variable} must be 1 or the origin of this app on this machine (http://localhost:8080): the stand-in never talks to another host.");
        return new(o);
    }

    /// <summary>This machine by name or address: the hosts the stand-in answers under (and, with a port, the only addresses <see cref="Base.Ui.OutRedirect"/> lets Development reach over http).</summary>
    public static bool IsLoopbackHost(string host) => host is "localhost" or "127.0.0.1" or "::1" or "[::1]";

    /// <summary>A real client is refused while the stand-in is on: a real secret must never be sent to a made-up server.</summary>
    public bool Refuses(string clientId) => On && !clientId.StartsWith(ClientPrefix, StringComparison.Ordinal);

    /// <summary>The provider as the app sees it while the stand-in is on: the addresses are the stand-in's, everything else is the app's own.</summary>
    public OutsideProvider Swap(OutsideProvider p) => !On ? p : p with
    {
        AuthorizeUrl = $"{origin}/standin/outside/{p.Name}/auth", TokenUrl = $"{origin}/standin/outside/{p.Name}/token", RevokeUrl = $"{origin}/standin/outside/{p.Name}/revoke",
    };
}

/// <summary>A code the stand-in handed out: whose account, what it was asked for, the PKCE challenge and the redirect address it is bound to.</summary>
public sealed record StandCode(string Account, string Challenge, string Redirect, string Scope);

/// <summary>
/// What the stand-in remembers: the codes, the tokens it handed out and every revoke and exchange it received (the verifier it was sent among them). Tests read and change it directly, as the provider would change on its own. A singleton that exists only while the
/// stand-in is on.
/// </summary>
public sealed class OutsideStandInState
{
    public readonly object Gate = new();
    public Dictionary<string, StandCode> Codes { get; } = [];
    public Dictionary<string, string> Access { get; } = [];                  // access token -> account
    public Dictionary<string, string> Refresh { get; } = [];                 // refresh token -> account
    public HashSet<string> Revoked { get; } = [];
    public List<Dictionary<string, string>> Exchanges { get; } = [];         // the fields of every token request (grant, verifier, redirect), secrets left out
    public List<string> RevokeCalls { get; } = [];                           // the token of every revoke request
    public string Account { get; set; } = "account-1";                       // the account the next consent signs in
    public string? GrantedScope { get; set; }                                // null: what was asked; else what the stand-in says it granted
    public bool NoRefreshToken { get; set; }                                 // a grant without a refresh token
    public bool RotateRefreshTokens { get; set; }                            // a refresh answers with a NEW refresh token and the old one stops working (as some providers do)
    public int? FailRevoke { get; set; }                                     // the next revoke answers with this status, once
    public string? FailRefresh { get; set; }                                 // the next refresh answers "invalid_grant", or a status such as "503", once
    private int _n;

    public string NewId(string prefix) => prefix + Interlocked.Increment(ref _n).ToString(CultureInfo.InvariantCulture) + RandomNumberGenerator.GetHexString(8).ToLowerInvariant();

    /// <summary>The account an access token belongs to (null: unknown or revoked). What a test's <c>ReadAccount</c> hook asks, as a real provider's account call would answer.</summary>
    public string? AccountOf(string accessToken) { lock (Gate) return Access.TryGetValue(accessToken, out var a) && !Revoked.Contains(accessToken) ? a : null; }
}

/// <summary>
/// The stand-in provider: the consent (it approves at once and goes back), the token and the revoke doors, all in memory, so tests and local runs need no account. Mapped only while <see cref="OutsideStandInGuard.On"/> and a provider is named. It answers 404
/// under any host name but <c>localhost</c>, <c>127.0.0.1</c>, <c>::1</c> or <c>*.localhost</c>.
/// </summary>
internal static class OutsideStandIn
{
    public static void MapOutsideStandIn(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/standin/outside/{provider}").ExcludeFromDescription();
        g.AddEndpointFilter(async (ctx, next) => LocalHost(ctx.HttpContext.Request.Host.Host) ? await next(ctx) : Results.NotFound());

        g.MapGet("/auth", (HttpContext ctx, OutsideStandInState s, OutsideRegistry registry, string provider) =>
        {
            var q = ctx.Request.Query;
            var redirect = q["redirect_uri"].ToString();
            // only the app's own callback for this provider: the stand-in is not an open redirect
            if (registry.Find(provider) is null || !Uri.TryCreate(redirect, UriKind.Absolute, out var uri) || uri.AbsolutePath != OutsidePaths.Callback(provider) || !string.Equals(uri.Authority, ctx.Request.Host.Value, StringComparison.OrdinalIgnoreCase)) return Results.BadRequest();
            if (q["response_type"] != "code" || q["code_challenge_method"] != "S256" || !ConnectRules.ChallengeOk(q["code_challenge"].ToString()) || !q["client_id"].ToString().StartsWith(OutsideStandInGuard.ClientPrefix, StringComparison.Ordinal)) return Results.BadRequest();
            string code;
            lock (s.Gate) { code = s.NewId("code"); s.Codes[code] = new(s.Account, q["code_challenge"].ToString(), redirect, q["scope"].ToString()); }
            return Results.Redirect(ConnectRules.WithQuery(redirect, ("code", code), ("state", q["state"].ToString())));
        });

        g.MapPost("/token", async (HttpContext ctx, OutsideStandInState s) =>
        {
            var f = await ctx.Request.ReadFormAsync();
            if (!f["client_id"].ToString().StartsWith(OutsideStandInGuard.ClientPrefix, StringComparison.Ordinal) || f["client_secret"] != OutsideStandInGuard.Secret) return Json(401, new JsonObject { ["error"] = "invalid_client" });
            lock (s.Gate)
            {
                string account, scope;
                string? refresh = null;
                if (f["grant_type"] == "authorization_code")
                {
                    s.Exchanges.Add(new() { ["grant_type"] = "authorization_code", ["code_verifier"] = f["code_verifier"].ToString(), ["redirect_uri"] = f["redirect_uri"].ToString() });
                    if (!s.Codes.Remove(f["code"].ToString(), out var c) || c.Redirect != f["redirect_uri"].ToString()
                        || Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(f["code_verifier"].ToString()))).TrimEnd('=').Replace('+', '-').Replace('/', '_') != c.Challenge)
                        return Json(400, new JsonObject { ["error"] = "invalid_grant" });
                    account = c.Account;
                    scope = s.GrantedScope ?? c.Scope;
                    if (!s.NoRefreshToken) { refresh = "standin-refresh-" + s.NewId("r"); s.Refresh[refresh] = account; }
                }
                else if (f["grant_type"] == "refresh_token")
                {
                    s.Exchanges.Add(new() { ["grant_type"] = "refresh_token" });
                    if (s.FailRefresh is { } fail) { s.FailRefresh = null; return fail == "invalid_grant" ? Json(400, new JsonObject { ["error"] = "invalid_grant" }) : Json(int.Parse(fail, CultureInfo.InvariantCulture), new JsonObject { ["error"] = "temporarily_unavailable" }); }
                    var rt = f["refresh_token"].ToString();
                    if (!s.Refresh.TryGetValue(rt, out var a) || s.Revoked.Contains(rt)) return Json(400, new JsonObject { ["error"] = "invalid_grant" });
                    account = a;
                    scope = s.GrantedScope ?? "";
                    if (s.RotateRefreshTokens) { s.Refresh.Remove(rt); refresh = "standin-refresh-" + s.NewId("r"); s.Refresh[refresh] = account; }
                }
                else return Json(400, new JsonObject { ["error"] = "unsupported_grant_type" });
                var access = "standin-access-" + s.NewId("a");
                s.Access[access] = account;
                var body = new JsonObject { ["access_token"] = access, ["expires_in"] = 3600, ["token_type"] = "Bearer" };
                if (scope.Length > 0) body["scope"] = scope;
                if (refresh is not null) body["refresh_token"] = refresh;
                return Json(200, body);
            }
        });

        g.MapPost("/revoke", async (HttpContext ctx, OutsideStandInState s) =>
        {
            var token = (await ctx.Request.ReadFormAsync())["token"].ToString();
            lock (s.Gate)
            {
                s.RevokeCalls.Add(token);
                if (s.FailRevoke is { } status) { s.FailRevoke = null; return Results.StatusCode(status); }
                if (!s.Refresh.ContainsKey(token) && !s.Access.ContainsKey(token)) return Results.BadRequest();       // an invalid token: the provider says 400
                s.Revoked.Add(token);
                // revoking by grant: the refresh token and every access token of that account's grant die together
                if (s.Refresh.TryGetValue(token, out var account) || s.Access.TryGetValue(token, out account))
                    foreach (var k in s.Refresh.Where(k => k.Value == account).Select(k => k.Key).Concat(s.Access.Where(k => k.Value == account).Select(k => k.Key))) s.Revoked.Add(k);
            }
            return Results.Ok();
        });
    }

    private static bool LocalHost(string host) => OutsideStandInGuard.IsLoopbackHost(host) || host.EndsWith(".localhost", StringComparison.Ordinal);

    private static IResult Json(int status, JsonObject body) => Results.Text(body.ToJsonString(), "application/json", Encoding.UTF8, status);
}

/// <summary>Stops the start while the stand-in is on and a real client is stored: a real secret must never be sent to a made-up server.</summary>
internal sealed class OutsideStandInCheck(OutsideStore store, OutsideStandInGuard guard) : IHostedService
{
    public async Task StartAsync(CancellationToken ct)
    {
        if (guard.On && await store.HasRealClientAsync(ct))
            throw new InvalidOperationException($"The outside stand-in is on ({OutsideStandInGuard.Variable}) but a real client is stored: switch it off or remove the client.");
    }

    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;
}
