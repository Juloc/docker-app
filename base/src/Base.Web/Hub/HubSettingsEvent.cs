using Base.Accounts;
using Base.Core;
using Base.Web.Auth;
using Base.Web.Settings;

namespace Base.Web;

/// <summary>
/// The hub's word that a person's settings changed (decision 1138), on the address of the back-channel logout with the form field <see cref="Field"/>. The token is checked like a logout token (<see cref="HubTokens.ValidateSettingsTokenAsync"/>),
/// used once, and its values replace what the hub had sent for that person; a value that is not there is cleared. A person the app does not know is answered the same way and nothing changes.
/// </summary>
public sealed class HubSettingsEvent(HubSettingsStore settings, HubDirectory directory, HubTokens tokens, HubFlowStore flows, UserStore users, SettingRules rules, Npgsql.NpgsqlDataSource db, RateLimit limit, ILogger<HubSettingsEvent> log)
{
    public const string Field = "settings_token";

    public async Task<Result> HandleAsync(HttpContext ctx)
    {
        if (!limit.Allow("hub-settings", ctx.ClientIp(), 60, out var wait)) return Error.TooMany(wait);
        var form = await ctx.Request.ReadFormAsync(ctx.RequestAborted);
        if (form.ContainsKey("logout_token") || form[Field].Count != 1 || form[Field][0] is not { Length: > 0 } jwt) return Error.Invalid("hub.token", "One settings_token is expected.");
        var cfg = await settings.GetAsync(ctx.RequestAborted);
        if (!cfg.Complete) return Error.Invalid("hub.token", "No hub is set up.");
        var meta = await directory.DiscoverAsync(cfg.Url!, ctx.RequestAborted);
        if (!meta.Ok) return meta.Error!;
        var token = await tokens.ValidateSettingsTokenAsync(jwt, meta.Value, cfg.ClientId!, ctx.RequestAborted);
        if (!token.Ok) { log.LogWarning("A settings token was refused: {Why}", token.Error!.Message); return Error.Invalid("hub.token", "The settings token is not valid."); }
        if (!await flows.RememberLogoutAsync("settings\n" + token.Value.Jti, token.Value.ExpiresAt, ctx.RequestAborted))
        {
            log.LogWarning("A settings token was presented twice and ignored");
            return Error.Invalid("hub.token", "The settings token was used before.");
        }
        if (await users.FindByHubSubHereAsync(token.Value.Sub, ctx.RequestAborted) is { } person)
            await HubLayer.ReplaceAsync(db, person.Id, token.Value.Sub, HubValues.Clean(rules, token.Value.Look), ctx.RequestAborted);
        return Result.Success;
    }
}
