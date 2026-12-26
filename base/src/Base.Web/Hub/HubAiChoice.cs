using Base.Accounts;
using Base.Core;
using Base.Web.Auth;
using Base.Service;
using Base.Web.Settings;

namespace Base.Web;

/// <summary>
/// The hub reads and sets a person's two AI switches (decision 1064, CONTRACT.md "A person's AI switches from the hub"): <c>POST /api/auth/hub/ai-choice</c> with the form field <c>token</c> and nothing else, an order the hub signed
/// (<see cref="HubTokens.ValidateAiChoiceAsync"/>: <c>typ</c> <c>ai-choice+jwt</c>, two minutes at most, one use). It answers <c>{ai, linked, enabled, tools}</c>, after <c>set</c> with what is stored then. It writes only <see cref="HubAi.EnabledKey"/> and
/// <see cref="AiToolsSwitch.Key"/> of the one person the token names, through <see cref="SaveSettings"/> (the service of the app's own pages), with one history line in the same transaction. A person without a usable account: 404, nothing is made.
/// The signature is the only way in: no session, no access token and no tool reach it, and there is no CORS.
/// </summary>
internal sealed class HubAiChoice(HubSettingsStore settings, HubDirectory directory, HubTokens tokens, HubFlowStore seen, SettingsStore stored, HubKeyStore keys, BaseAppOptions options, AiUse ai, ToolCatalog tools,
    AuditStore audit, RateLimit limit, ILogger<HubAiChoice> log)
{
    public const string Event = "hub.ai_choice";

    private static readonly Error Bad = Error.Invalid("hub.token", "The token of the hub is not valid.");
    private static readonly Error NoHub = Error.NotFound();
    private static readonly Error NoPerson = Error.NotFound("hub.no_person", "This person has no account in this app.");

    public async Task<IResult> HandleAsync(HttpContext ctx)
    {
        var ct = ctx.RequestAborted;
        // the switched-off link is no hub: this door turns things on, and a write asks for the link again inside its transaction (AUTH-12)
        var order = await HubOrderPost.ReadAsync(ctx, "hub-ai-choice", limit, settings, directory, Bad, NoHub, static cfg => cfg is { Complete: true, Enabled: true });
        if (order.Refused is { } refused) return refused;
        // nothing beside the signed token: no other field, no query
        if (ctx.Request.Form.Count != 1 || ctx.Request.Form.Files.Count != 0 || ctx.Request.QueryString.HasValue) return Bad.ToHttp();
        var token = await tokens.ValidateAiChoiceAsync(order.Jwt!, order.Meta!, order.Cfg!.ClientId!, ct);
        if (!token.Ok) { log.LogWarning("An ai-choice token was refused"); return Bad.ToHttp(); }
        if (!await seen.RememberAiChoiceAsync(token.Value.Jti, token.Value.ExpiresAt, ct)) { log.LogWarning("An ai-choice token was presented twice and ignored"); return Bad.ToHttp(); }

        var request = ctx.RequestServices.GetRequiredService<RequestScope>();
        request.Enter();
        var person = await HubCallerReader.ReadAsync(request.Sql, token.Value.Sub, HubCallerReader.HubAiApp, "JulOS", false, ct, order.Cfg.Url);
        if (person is null) return NoPerson.ToHttp();

        var usesAi = ai.Uses;
        var changesData = tools.All.Any(t => !t.IsRead);
        if (token.Value.Set)
        {
            // only what this app has: a switch that would do nothing here is not stored
            var changes = new List<SettingChange>();
            var detail = new List<string>();
            if (token.Value.Enabled is { } on && usesAi)
            {
                changes.Add(SettingChange.Flag(HubAi.EnabledKey, on));
                detail.Add("enabled=" + (on ? AiToolsSwitch.On : AiToolsSwitch.Off));
            }
            if (token.Value.Tools is { } may && changesData)
            {
                var value = may ? AiToolsSwitch.On : AiToolsSwitch.Off;
                changes.Add(SettingChange.Text(AiToolsSwitch.Key, value));
                detail.Add("tools=" + value);
            }
            if (changes.Count > 0)
            {
                var address = ctx.ClientIp();
                request.UseCaller(person);
                request.NextWrite = new WriteHooks(After: async (tx, by, _, c) => await audit.AddAsync(tx, by.Name, Event, address, string.Join(' ', detail), c));
                var saved = await request.Run(ctx.RequestServices.GetRequiredService<SaveSettings>(), new SaveSettingsInput(changes), ct);
                if (!saved.Ok) return saved.Error!.ToHttp();
            }
        }

        var mine = await stored.GetAllAsync(person.UserId, ct);
        bool? toolsOn = changesData ? AiToolsSwitch.IsOn(mine.GetValueOrDefault(AiToolsSwitch.Key)?.Trim('"'), options.AiToolsOffByDefault) : null;
        return Results.Json(new { ai = usesAi, linked = (await keys.GetAiAsync(ct)).Complete, enabled = mine.GetValueOrDefault(HubAi.EnabledKey) == "true", tools = toolsOn });
    }
}
