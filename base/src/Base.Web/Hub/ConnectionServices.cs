using System.Text.RegularExpressions;
using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Web.Settings;

namespace Base.Web;

/// <summary>
/// The services under the connections page (step 6b): the hub for signing in (AUTH-13) and the hub for the AI (AI-01), for whoever holds <see cref="BasePermissions.Settings"/> (the role admin always). They are thin: the checks of an address, the stores that
/// keep a secret or a key encrypted, the check of a connection and the history are the 0.x classes and rules (<c>HubUrl</c>, <c>HubKeyStore</c>, <c>HubSettingsStore</c>, <c>HubDirectory</c>, <c>HubAi</c>), the same as <c>HubEndpoints</c> and <c>HubAiEndpoints</c> use for
/// the 0.x card. Every one but the read is <see cref="Op.Execute"/>: the stores own their statements, and a check calls another server, which is exempt from the time budget (PERF-01). A secret or a key never leaves a service and never goes into a log or a history.
/// A secret and a key are saved by services of their own that declare a step-up (AUTH-15): a stolen session cannot point the app's sign-in or AI at another hub.
/// </summary>
internal static partial class ConnectionRules
{
    [GeneratedRegex("^[A-Za-z0-9._-]{1,100}$")]
    private static partial Regex ClientIdPattern();

    public static Error Wrong(string field, string code, string message) => new(ErrorKind.Invalid, code, message, new Dictionary<string, string> { [field] = code });

    /// <summary>The checked address of the hub for signing in (null: none given), or the error at the field <c>url</c>.</summary>
    public static (string? Url, Error? Error) HubUrlOf(string? text) =>
        string.IsNullOrWhiteSpace(text) ? (null, null)
        : HubUrl.Normalize(text) is { } url ? (url, null)
        : (null, Wrong("url", "hub.url", "The address must be https (http only for this machine), without path."));

    public static (string? ClientId, Error? Error) ClientIdOf(string? text) =>
        string.IsNullOrWhiteSpace(text) ? (null, null)
        : ClientIdPattern().IsMatch(text.Trim()) ? (text.Trim(), null)
        : (null, Wrong("clientId", "hub.client_id", "The client id has 1 to 100 characters of a-z, A-Z, 0-9, dot, dash, underscore."));

    /// <summary>The checked public and inner address of an AI connection (the hub's and the AI's own follow the same rules: https, http only inside, never a link-local address; the connection judges a name again when it is used).</summary>
    public static (string? Url, string? Inner, Error? Error) Addresses(string? urlText, string? innerText)
    {
        if (HubKeyStore.NormalizeUrl(urlText) is not { } url) return (null, null, ConnectionRules.Wrong("url", "hub.url", "The address must be https (http only for this machine), without path."));
        string? inner = null;
        if (!string.IsNullOrWhiteSpace(innerText) && (inner = HubKeyStore.NormalizeInnerUrl(innerText)) is null)
            return (null, null, ConnectionRules.Wrong("innerUrl", "hub.inner_url", "The inner address is https, or http inside the own network (a private address or a name without a dot), without path."));
        return (url, inner == url ? null : inner, null);          // the same as the public one: nothing to add
    }

    public static bool SecretOk(string? secret) => secret is { Length: >= 8 and <= 200 } && !secret.Any(char.IsControl);
}

/// <summary>What the page of the hub for signing in sends, apart from the secret: the address, the client id and the switch. <see cref="SecretComing"/> says that a secret is saved right after (its own step), so the switch may be set on a first save.</summary>
public sealed record HubSignInInput(string? Url, string? ClientId, bool Enabled, bool SecretComing);

/// <summary>What the page of the AI connection sends, apart from the key: the public address and the optional inner one.</summary>
public sealed record AiAddressInput(string? Url, string? InnerUrl);

/// <summary>The AI at an address of its own (1.0.3): the public address, the optional inner one and, when given, the key (null keeps the stored one). What a later connect step hands over.</summary>
public sealed record AiConnectionInput(string? Url, string? InnerUrl, string? Key);

/// <summary>What the connections page shows: the hub for signing in and the hub for the AI as the 0.x card read them (a secret or a key only as "set"), and the installation's settings of the level of the AI (as stored JSON by key).</summary>
/// <remarks><see cref="Own"/> is the AI's own connection (1.0.3, "the AI lives at its own address"; the address is null while the AI uses the hub's), <see cref="AiHost"/> the host the AI really calls (the own one, else the hub's), <see cref="Messages"/> the state of the messages to the hub (null for an app that does not send them).</remarks>
public sealed record ConnectionsView(HubSettingsDto Hub, HubConnectionDto Ai, IReadOnlyDictionary<string, string> Level, HubConnectionDto? Own = null, string? AiHost = null, HubMessagesState? Messages = null, bool HubIsAi = false);

/// <summary>The settings, the connections and the level: one read for the page of the connections. The level is only the four keys of the AI (never a key of the hub's settings).</summary>
[NoTool("connection settings are the administrator's page")]
public sealed class ReadConnections(HubSettingsStore hub, HubKeyStore ai, BaseAppOptions options) : Service<None, ConnectionsView>
{
    private static readonly string[] LevelKeys = [HubAi.ModelKey, HubAi.EffortKey, HubAi.CapKey, HubAi.PersonHeaderKey];

    /// <summary>A real read (1.0 step 7d): the instance's rows are read once on the request's read connection, and the two connections and the level are made from them in memory (the secret and the key are decrypted here, never sent). An app that sends messages through the hub (decision 404) adds the state of its outbox to the same trip.</summary>
    public override ServiceInfo Info => new(Op.Read, BasePermissions.Settings, Area.Admin);

    protected override async ValueTask<Result<ConnectionsView>> Run(Call<None> c)
    {
        var batch = c.Sql.Batch();
        var probe = new HubMessageProbe(batch, options.SendsHubMessages);
        await batch.RunAsync(c.Ct);
        var instance = probe.Instance;
        return new ConnectionsView(HubModule.Dto(hub.From(instance)), HubAiModule.Dto(ai.From(instance)), instance.Where(kv => LevelKeys.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value),
            HubAiModule.Dto(ai.OwnFrom(instance)), ai.AiFrom(instance).Host, probe.State(ai), HubKeyStore.HubIsAi(instance));
    }
}

/// <summary>
/// What the outbox of messages to the hub says (decision 404): whether this app holds the right to send them, how many wait and the last problem as a fixed word. For an app's own settings page and for the card on the connections page; the
/// administrator's, in one trip.
/// </summary>
[NoTool("the state of the outbox is the administrator's page")]
public sealed class ReadHubMessages(HubKeyStore keys) : Service<None, HubMessagesState>
{
    public override ServiceInfo Info => new(Op.Read, BasePermissions.Settings, Area.Admin);

    protected override async ValueTask<Result<HubMessagesState>> Run(Call<None> c)
    {
        var batch = c.Sql.Batch();
        var probe = new HubMessageProbe(batch, messages: true);
        await batch.RunAsync(c.Ct);
        return probe.State(keys)!;
    }
}

/// <summary>
/// Saves the hub for signing in, without its secret: the address, the client id and the switch (what <c>PUT /api/hub-settings</c> did, in the same words). A wrong address or id stands at its field; the switch on needs all three (the secret may be the one
/// that is saved right after). The name the hub gives itself is read once when the address changes. No step-up: nothing here is a secret, and the way it could be misused (pointing the sign-in at another hub) needs the secret, whose service asks for it.
/// </summary>
[NoTool("points the sign-in at another server")]
public sealed class SaveHubSettings(HubSettingsStore store, HubDirectory directory, AuditStore audit) : Service<HubSignInInput, None>
{
    public override ServiceInfo Info => new(Op.Execute, BasePermissions.Settings, Area.Admin) { Danger = Danger.Dangerous };

    protected override Error? Validate(HubSignInInput input) => ConnectionRules.HubUrlOf(input.Url).Error ?? ConnectionRules.ClientIdOf(input.ClientId).Error;

    protected override async ValueTask<Result<None>> Run(Call<HubSignInInput> c)
    {
        var url = ConnectionRules.HubUrlOf(c.In.Url).Url;
        var clientId = ConnectionRules.ClientIdOf(c.In.ClientId).ClientId;
        var current = await store.GetAsync(c.Ct);
        if (c.In.Enabled && (url is null || clientId is null || (!c.In.SecretComing && current.Secret is null)))
            return ConnectionRules.Wrong("enabled", "hub.incomplete", "Address, client id and secret are needed before it can be switched on.");
        await store.SaveAsync(url, clientId, null, c.In.Enabled, c.Ct);
        directory.Forget();
        // the name for the button: asked once here (best effort), and again by "check"
        if (url is not null && url != current.Url) await store.SetNameAsync(await directory.ReadNameAsync(url, c.Ct), c.Ct);
        await audit.AddAsync(c.Caller.Name, "hub.settings", c.Client.Address, "enabled=" + c.In.Enabled, c.Ct);
        return new None();
    }
}

/// <summary>
/// Saves the secret the hub made for this app: stored encrypted, never shown again, never in a log or the history. A dangerous step, so it asks the administrator to confirm it is them first (AUTH-15, <c>hub.secret</c>): without a fresh proof nothing is
/// stored and the page leads to the confirm page and back.
/// </summary>
[NoTool("handles a secret, guarded by a step-up")]
public sealed class SetHubSecret(HubSettingsStore store, HubDirectory directory, AuditStore audit) : Service<string, None>
{
    public override ServiceInfo Info => new(Op.Execute, BasePermissions.Settings, Area.Admin) { StepUp = "hub.secret", Secret = true };

    protected override Error? Validate(string input) => ConnectionRules.SecretOk(input) ? null : ConnectionRules.Wrong("secret", "hub.secret", "The secret has 8 to 200 characters.");

    protected override async ValueTask<Result<None>> Run(Call<string> c)
    {
        await store.SaveSecretAsync(c.In, c.Ct);
        await store.RefreshAsync(c.Ct);
        directory.Forget();
        await audit.AddAsync(c.Caller.Name, "hub.settings", c.Client.Address, "secret changed", c.Ct);
        return new None();
    }
}

/// <summary>Reads the description of the hub with the saved address, checks that its keys can be read and keeps the name it gives itself for the button (what <c>POST /api/hub-settings/check</c> did). A hub that is away says so and health says <c>degraded</c>.</summary>
[NoTool("a check run from the connections page")]
public sealed class CheckHubSignIn(HubSettingsStore store, HubDirectory directory, HealthState health) : Service<None, HubCheckDto>
{
    public override ServiceInfo Info => new(Op.Execute, BasePermissions.Settings, Area.Admin);

    protected override async ValueTask<Result<HubCheckDto>> Run(Call<None> c)
    {
        var cfg = await store.GetAsync(c.Ct);
        if (cfg.Url is null) return Error.Invalid("hub.not_configured", "Enter the address of the hub first.");
        directory.Forget();
        var meta = await directory.DiscoverAsync(cfg.Url, c.Ct);
        health.Set("hub", !meta.Ok && meta.Error!.Code == "hub.unreachable");
        if (!meta.Ok) return meta.Error!;
        var keys = await directory.KeysAsync(meta.Value, refresh: false, c.Ct);
        if (!keys.Ok) return keys.Error!;
        var name = await directory.ReadNameAsync(cfg.Url, c.Ct);
        await store.SetNameAsync(name, c.Ct);
        return new HubCheckDto(name ?? (cfg with { Name = null }).DisplayName, meta.Value.Issuer, meta.Value.EndSessionEndpoint is not null);
    }
}

/// <summary>Removes the address, the client id and the secret of the hub for signing in. People who sign in only through it cannot get in afterwards (the page says so before it asks).</summary>
[NoTool("removes the hub sign-in")]
public sealed class RemoveHubSignIn(HubSettingsStore store, HubDirectory directory, AuditStore audit) : Service<None, None>
{
    public override ServiceInfo Info => new(Op.Execute, BasePermissions.Settings, Area.Admin) { Danger = Danger.Dangerous };

    protected override async ValueTask<Result<None>> Run(Call<None> c)
    {
        await store.ClearAsync(c.Ct);
        directory.Forget();
        await audit.AddAsync(c.Caller.Name, "hub.settings", c.Client.Address, "removed", c.Ct);
        return new None();
    }
}

/// <summary>
/// Saves the addresses of the hub for the AI: the public one and the optional inner one (what <c>PUT /api/hub-connection</c> did). A key belongs to the hub that made it: a changed address forgets the stored key (<c>HubKeyStore.SaveAsync</c>), so it never
/// travels to an address it was not given for. No step-up here (the address alone sends nothing anywhere); the key has its own service.
/// </summary>
[NoTool("points the AI traffic at another address")]
public sealed class SaveAiAddress(HubKeyStore keys, AuditStore audit) : Service<AiAddressInput, None>
{
    public override ServiceInfo Info => new(Op.Execute, BasePermissions.Settings, Area.Admin) { Danger = Danger.Dangerous };

    protected override Error? Validate(AiAddressInput input) => ConnectionRules.Addresses(input.Url, input.InnerUrl).Error;

    protected override async ValueTask<Result<None>> Run(Call<AiAddressInput> c)
    {
        var (url, inner, _) = ConnectionRules.Addresses(c.In.Url, c.In.InnerUrl);
        var current = await keys.GetAsync(c.Ct);
        await keys.SaveAsync(url!, inner, null, c.Ct);
        var moved = url != current.Url || inner != current.InnerUrl;
        await audit.AddAsync(c.Caller.Name, "hub.connection", c.Client.Address, moved && current.Key is not null ? "address, key forgotten" : "address", c.Ct);
        return new None();
    }
}

/// <summary>Saves the app key the hub made for this app: encrypted, never shown again, never in a log or the history. A dangerous step (AUTH-15, <c>ai.key</c>): without a fresh proof nothing is stored. It needs an address first (a key without an address is no connection).</summary>
[NoTool("handles a secret, guarded by a step-up")]
public sealed class SetAiKey(HubKeyStore keys, AuditStore audit) : Service<string, None>
{
    public override ServiceInfo Info => new(Op.Execute, BasePermissions.Settings, Area.Admin) { StepUp = "ai.key", Secret = true };

    protected override Error? Validate(string input) => HubKeyStore.KeyOk(input.Trim()) ? null : ConnectionRules.Wrong("key", "hub.key", "The key has 8 to 300 characters without spaces.");

    protected override async ValueTask<Result<None>> Run(Call<string> c)
    {
        if ((await keys.GetAsync(c.Ct)).Url is null) return Error.Invalid("hub.not_configured", "Enter the address of the hub first.");
        await keys.SaveKeyAsync(c.In.Trim(), c.Ct);
        await audit.AddAsync(c.Caller.Name, "hub.connection", c.Client.Address, "key", c.Ct);
        return new None();
    }
}

/// <summary>Asks the hub which models this app may use (what <c>POST /api/hub-connection/check</c> did): it shows that address and key work, and fills the choice of the level. Not counted: it is no AI call.</summary>
[NoTool("a check run from the connections page")]
public sealed class CheckAiConnection(HubAi ai) : Service<None, AiModels>
{
    public override ServiceInfo Info => new(Op.Execute, BasePermissions.Settings, Area.Admin);

    protected override async ValueTask<Result<AiModels>> Run(Call<None> c) => await ai.ModelsAsync(c.Ct);
}

/// <summary>Removes the address and the key of the hub for the AI. Every AI feature then says it is not available; everything else works.</summary>
[NoTool("removes the AI connection")]
public sealed class RemoveAiConnection(HubKeyStore keys, AuditStore audit) : Service<None, None>
{
    public override ServiceInfo Info => new(Op.Execute, BasePermissions.Settings, Area.Admin) { Danger = Danger.Dangerous };

    protected override async ValueTask<Result<None>> Run(Call<None> c)
    {
        await keys.ClearAsync(c.Ct);
        await audit.AddAsync(c.Caller.Name, "hub.connection", c.Client.Address, "removed", c.Ct);
        return new None();
    }
}

/// <summary>
/// Saves the AI's own address without a key (1.0.3, AI-01): the public address and the optional inner one, under the same guards as the hub's. A changed address forgets the AI's stored key (<c>HubKeyStore.SaveAiAsync</c>); the hub's rows are never touched.
/// No step-up: the address alone sends nothing anywhere. The key has <see cref="SaveAiConnection"/>.
/// </summary>
[NoTool("points the AI traffic at another address")]
public sealed class SaveAiOwnAddress(HubKeyStore keys, AuditStore audit) : Service<AiAddressInput, None>
{
    public override ServiceInfo Info => new(Op.Execute, BasePermissions.Settings, Area.Admin) { Danger = Danger.Dangerous };

    protected override Error? Validate(AiAddressInput input) => ConnectionRules.Addresses(input.Url, input.InnerUrl).Error;

    protected override async ValueTask<Result<None>> Run(Call<AiAddressInput> c)
    {
        var (url, inner, _) = ConnectionRules.Addresses(c.In.Url, c.In.InnerUrl);
        var current = keys.OwnFrom(await keys.GetInstanceRowsAsync(c.Ct));
        await keys.SaveAiAsync(url!, inner, null, c.Ct);
        var moved = url != current.Url || inner != current.InnerUrl;
        await audit.AddAsync(c.Caller.Name, "ai.connection", c.Client.Address, moved && current.Key is not null ? "address, key forgotten" : "address", c.Ct);
        return new None();
    }
}

/// <summary>
/// Saves the whole connection of the AI at its own address in one step: address, inner address and key (the key encrypted, never shown again, never in a log or the history). The one service a later connect step of the system plan calls too. A dangerous step
/// (AUTH-15, <c>ai.key</c>): without a fresh proof nothing is stored, not even the address. A null key keeps the stored one (a changed address still forgets it).
/// </summary>
[NoTool("handles a secret, guarded by a step-up")]
public sealed class SaveAiConnection(HubKeyStore keys, AuditStore audit) : Service<AiConnectionInput, None>
{
    public override ServiceInfo Info => new(Op.Execute, BasePermissions.Settings, Area.Admin) { StepUp = "ai.key", Secret = true };

    protected override Error? Validate(AiConnectionInput input) =>
        ConnectionRules.Addresses(input.Url, input.InnerUrl).Error
        ?? (input.Key is not null && !HubKeyStore.KeyOk(input.Key.Trim()) ? ConnectionRules.Wrong("key", "hub.key", "The key has 8 to 300 characters without spaces.") : null);

    protected override async ValueTask<Result<None>> Run(Call<AiConnectionInput> c)
    {
        var (url, inner, _) = ConnectionRules.Addresses(c.In.Url, c.In.InnerUrl);
        await keys.SaveAiAsync(url!, inner, c.In.Key?.Trim(), c.Ct);
        await audit.AddAsync(c.Caller.Name, "ai.connection", c.Client.Address, c.In.Key is null ? "address" : "address, key", c.Ct);
        return new None();
    }
}

/// <summary>Removes the AI's own address and key: the AI uses the connection of the hub again (or none, when the hub has none). The hub's address and key stay as they are.</summary>
[NoTool("removes the AI connection")]
public sealed class RemoveAiOwnConnection(HubKeyStore keys, AuditStore audit) : Service<None, None>
{
    public override ServiceInfo Info => new(Op.Execute, BasePermissions.Settings, Area.Admin) { Danger = Danger.Dangerous };

    protected override async ValueTask<Result<None>> Run(Call<None> c)
    {
        await keys.ClearAiAsync(c.Ct);
        await audit.AddAsync(c.Caller.Name, "ai.connection", c.Client.Address, "removed", c.Ct);
        return new None();
    }
}
