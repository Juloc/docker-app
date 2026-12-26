using System.Net;
using System.Text.Json;
using Base.Accounts;
using Base.Data;
using Base.Web.Net;
using Base.Web.Settings;

namespace Base.Web;

/// <summary>
/// Where this app reaches the hub and the app key it sends there (contract stage 2). <see cref="Url"/> is the hub's public address: the one people know,
/// the browser uses and every origin check compares with. <see cref="InnerUrl"/> is optional: the address under which this app's server reaches the same hub
/// inside its own network (a service name of the stack); server calls (the AI now, later the token and notify) go there when it is set. The key is only ever used, never shown.
/// </summary>
public sealed record HubConnection(string? Url, string? Key, string? InnerUrl = null)
{
    /// <summary>Address and key are both there: the AI can be asked.</summary>
    public bool Complete => Url is not null && Key is not null;

    /// <summary>Where the server sends its calls: the inner address when it is set, else the public one. Never for the browser or an origin check.</summary>
    public string? CallUrl => InnerUrl ?? Url;

    /// <summary>The host of the address, for a line that says where the AI is (never the key).</summary>
    public string? Host => Url is not null && Uri.TryCreate(Url, UriKind.Absolute, out var u) ? u.Host : null;
}

/// <summary>
/// Where this app reaches the AI and the key it sends there (AI-01, 1.0.3). The same shape as <see cref="HubConnection"/>, with one more fact: <see cref="Own"/> says whether the AI lives at an address of its own (the system app
/// <c>ai</c>, settings <c>ai.api_url</c>, <c>ai.inner_url</c>, <c>ai.app_key</c>) or still at the hub (<c>hub.*</c>, nothing set for the AI). The two never mix: an AI address of its own with no key of its own is incomplete, it never
/// borrows the hub's key, and the hub's key never goes to an AI address.
/// </summary>
public sealed record AiConnection(string? Url, string? Key, string? InnerUrl, bool Own)
{
    public bool Complete => Url is not null && Key is not null;

    /// <summary>
    /// The AI is at the address of the hosting platform (<c>MATAI_URL</c>, <c>MATAI_KEY</c>, <c>MATAI_MODEL</c>, decision 782): an OpenAI-style <c>POST {url}/chat/completions</c> with that key and model. Only while no hub and no AI of its own is linked (<see cref="HubKeyStore.AiFrom"/>);
    /// the platform's key never goes to the hub's address nor the hub's key to the platform's.
    /// </summary>
    public bool Platform { get; init; }

    /// <summary>The model the platform names (<c>MATAI_MODEL</c>), only with <see cref="Platform"/>.</summary>
    public string? Model { get; init; }

    /// <summary>Where the server sends its AI calls: the inner address when it is set, else the public one.</summary>
    public string? CallUrl => InnerUrl ?? Url;

    public string? Host => Url is not null && Uri.TryCreate(Url, UriKind.Absolute, out var u) ? u.Host : null;
}

/// <summary>
/// The key store of the base (AI-01, contract stage 2 "by hand"): the address of the hub's API and the hub app key the hub made for this app (today it opens only
/// the AI; later the same key carries more scopes such as notify and bindings, so nothing here is named after the AI),
/// kept in <c>instance_settings</c> under keys that no generic rule knows, so the plain settings API can neither read nor write them (OPS-03). The key is encrypted
/// with the key that is not in the database (<see cref="SecretBox"/>), never sent to a browser, never logged and never read from the environment.
/// Calendar's own client kept the key as <c>ai.hub_url</c> and <c>ai.hub_key</c> with the same owner id: the base's migration <c>web/004</c> renames those rows,
/// so an app that had that client keeps its key when it switches to this one.
/// </summary>
public sealed class HubKeyStore(SettingsStore store, SecretBox box, PlatformEnv? platform = null)
{
    public const string UrlKey = "hub.api_url", InnerUrlKey = "hub.inner_url", KeyKey = "hub.app_key";

    /// <summary>Set (true) while the hub itself answers AI calls with its key (decision 1059): written with a key typed by hand and by a connect that granted <c>ai</c> without naming the AI's own address. A hub linked for the sign-in, messages or Google is no AI.</summary>
    public const string HubAiKey = "hub.ai";

    /// <summary>The settings <see cref="AiFrom"/> and <see cref="From"/> read: what a service that reads them in its own batch asks for.</summary>
    public static IReadOnlyList<string> ConnectionKeys { get; } = [UrlKey, InnerUrlKey, KeyKey, HubAiKey, AiUrlKey, AiInnerUrlKey, AiKeyKey];

    /// <summary>The AI at an address of its own (1.0.3): the same three facts under keys of their own, which no generic rule knows either.</summary>
    public const string AiUrlKey = "ai.api_url", AiInnerUrlKey = "ai.inner_url", AiKeyKey = "ai.app_key";

    // the key is bound to this fixed owner id, so it cannot be moved to another row of the table
    private static readonly Guid KeyOwner = new("3f6c2c4a-5f0e-4f4b-9d5e-0b0a4f1c7a12");
    // the AI's own key has an owner id of its own: the sealed key of the hub cannot be moved into the AI's row, nor the other way round
    private static readonly Guid AiKeyOwner = new("3f6c2c4a-5f0e-4f4b-9d5e-0b0a4f1c7a13");

    private static string? Text(IReadOnlyDictionary<string, string> all, string key) =>
        all.TryGetValue(key, out var json) && JsonDocument.Parse(json).RootElement is { ValueKind: JsonValueKind.String } e ? e.GetString() : null;

    public async Task<HubConnection> GetAsync(CancellationToken ct = default) => From(await store.GetInstanceAsync(ct));

    /// <summary>The connection from settings already read (the key decrypted here): a read service of 1.0 reads the rows on the request's own connection and asks no statement of this store.</summary>
    public HubConnection From(IReadOnlyDictionary<string, string> all)
    {
        string? key = null;
        if (Text(all, KeyKey) is { Length: > 0 } sealedKey)
        {
            try { key = box.Decrypt(Convert.FromBase64String(sealedKey), KeyOwner); }
            catch (FormatException) { /* damaged: as if not set */ }
        }
        return new HubConnection(Text(all, UrlKey), key, Text(all, InnerUrlKey));
    }

    private string? OpenKey(IReadOnlyDictionary<string, string> all, string key, Guid owner)
    {
        if (Text(all, key) is not { Length: > 0 } sealedKey) return null;
        try { return box.Decrypt(Convert.FromBase64String(sealedKey), owner); }
        catch (FormatException) { return null; }          // damaged: as if not set
    }

    /// <summary>The AI's own connection alone (the three <c>ai.*</c> rows; the key decrypted here), whether or not it is set. For the card that edits it.</summary>
    public HubConnection OwnFrom(IReadOnlyDictionary<string, string> all) =>
        new(Text(all, AiUrlKey), OpenKey(all, AiKeyKey, AiKeyOwner), Text(all, AiInnerUrlKey));

    /// <summary>
    /// The connection the AI uses, from settings already read (<see cref="ConnectionKeys"/>): the AI's own while <c>ai.api_url</c> is set (and then only its own key, never the hub's), else the hub's while the hub itself is the AI
    /// (<see cref="HubAiKey"/>). A hub linked for something else is no AI (decision 1059): incomplete, so nothing says it is set up and nothing is sent there.
    /// </summary>
    public AiConnection AiFrom(IReadOnlyDictionary<string, string> all)
    {
        var own = OwnFrom(all);
        if (own.Url is not null) return new AiConnection(own.Url, own.Key, own.InnerUrl, true);
        var hub = From(all);
        if (hub.Complete && !HubIsAi(all)) hub = new HubConnection(null, null);
        // no hub AI and none of its own: the platform's, when it set the three variables (an address with the path /v1, a key and a model); otherwise the hub's, as it always was
        if (!hub.Complete && platform is { AiOn: true } env) return new AiConnection(PlatformEnv.Joined(env.AiUrl!, ""), env.AiKey, null, false) { Platform = true, Model = env.AiModel };
        return new AiConnection(hub.Url, hub.Key, hub.InnerUrl, false);
    }

    /// <summary>Whether the hub itself answers AI calls (<see cref="HubAiKey"/>).</summary>
    public static bool HubIsAi(IReadOnlyDictionary<string, string> all) => all.TryGetValue(HubAiKey, out var json) && json == "true";

    /// <summary>The installation's settings rows (for the pieces that need both connections at once).</summary>
    public Task<IReadOnlyDictionary<string, string>> GetInstanceRowsAsync(CancellationToken ct = default) => store.GetInstanceAsync(ct);

    public async Task<AiConnection> GetAiAsync(CancellationToken ct = default) => AiFrom(await store.GetInstanceAsync(ct));

    /// <summary>
    /// Saves the AI's own connection: the public address, the optional inner one (null: none) and, when given, a new key; the one place that does it, for the connections page and later for the connect step of the system plan.
    /// As with the hub, a changed address without a new key forgets the stored key, so a key never travels to an address it was not given for.
    /// </summary>
    public async Task SaveAiAsync(string url, string? innerUrl, string? newKey, CancellationToken ct = default)
    {
        var current = OwnFrom(await store.GetInstanceAsync(ct));
        await store.SetInstanceAsync(AiUrlKey, JsonSerializer.Serialize(url), ct);
        if (innerUrl is null) await store.DeleteInstanceAsync(AiInnerUrlKey, ct); else await store.SetInstanceAsync(AiInnerUrlKey, JsonSerializer.Serialize(innerUrl), ct);
        if (newKey is not null) await store.SetInstanceAsync(AiKeyKey, JsonSerializer.Serialize(Convert.ToBase64String(box.Encrypt(newKey, AiKeyOwner))), ct);
        else if (current.Url != url || current.InnerUrl != innerUrl) await store.DeleteInstanceAsync(AiKeyKey, ct);
    }

    /// <summary>
    /// What a connect that MADE a new hub key writes, inside the one transaction that also writes the connection's row, the sign-in client and the AI's connection (decision 369): the address, the optional inner address (null: none) and the key. A key the
    /// granter KEPT writes nothing here. The key is a connect's: whether the hub is the AI as well is said by <see cref="SetHubAiInAsync"/>.
    /// </summary>
    internal async Task SaveInAsync(SqlTx tx, string url, string? innerUrl, string key, CancellationToken ct)
    {
        await SettingsStore.SetInstanceAsync(tx, UrlKey, JsonSerializer.Serialize(url), ct);
        if (innerUrl is null) await SettingsStore.DeleteInstanceAsync(tx, InnerUrlKey, ct); else await SettingsStore.SetInstanceAsync(tx, InnerUrlKey, JsonSerializer.Serialize(innerUrl), ct);
        await SettingsStore.SetInstanceAsync(tx, KeyKey, JsonSerializer.Serialize(Convert.ToBase64String(box.Encrypt(key, KeyOwner))), ct);
    }

    /// <summary>Says inside a connect's transaction whether the hub itself is the AI (<see cref="HubAiKey"/>).</summary>
    internal static async Task SetHubAiInAsync(SqlTx tx, bool isAi, CancellationToken ct)
    {
        if (isAi) await SettingsStore.SetInstanceAsync(tx, HubAiKey, "true", ct);
        else await SettingsStore.DeleteInstanceAsync(tx, HubAiKey, ct);
    }

    /// <summary>The AI's own connection a connect made (address and key, no inner address), inside the connect's one transaction.</summary>
    internal async Task SaveAiInAsync(SqlTx tx, string url, string key, CancellationToken ct)
    {
        await SettingsStore.SetInstanceAsync(tx, AiUrlKey, JsonSerializer.Serialize(url), ct);
        await SettingsStore.DeleteInstanceAsync(tx, AiInnerUrlKey, ct);
        await SettingsStore.SetInstanceAsync(tx, AiKeyKey, JsonSerializer.Serialize(Convert.ToBase64String(box.Encrypt(key, AiKeyOwner))), ct);
    }

    /// <summary>Forgets the AI's own connection inside a transaction of a connect.</summary>
    internal static async Task ClearAiInAsync(SqlTx tx, CancellationToken ct)
    {
        foreach (var key in new[] { AiUrlKey, AiInnerUrlKey, AiKeyKey }) await SettingsStore.DeleteInstanceAsync(tx, key, ct);
    }

    /// <summary>Forgets the AI's own connection: the AI is at the hub again (the hub's rows are not touched).</summary>
    public async Task ClearAiAsync(CancellationToken ct = default)
    {
        await store.DeleteInstanceAsync(AiUrlKey, ct);
        await store.DeleteInstanceAsync(AiInnerUrlKey, ct);
        await store.DeleteInstanceAsync(AiKeyKey, ct);
    }

    /// <summary>
    /// Saves the public address, the optional inner address (null: none) and, when given, a new key. The addresses and the key are separate steps on purpose:
    /// the addresses come first (typed by hand), the key after them (pasted by hand today; later handed over by the hub when the administrator links the app by
    /// signing in there). A key belongs to the hub that made it: when either address changes and no new key comes with it, the stored key is forgotten, so it
    /// never travels to an address it was not given for.
    /// </summary>
    public async Task SaveAsync(string url, string? innerUrl, string? newKey, CancellationToken ct = default)
    {
        var current = await GetAsync(ct);
        await store.SetInstanceAsync(UrlKey, JsonSerializer.Serialize(url), ct);
        if (innerUrl is null) await store.DeleteInstanceAsync(InnerUrlKey, ct); else await store.SetInstanceAsync(InnerUrlKey, JsonSerializer.Serialize(innerUrl), ct);
        if (newKey is not null) await SaveKeyAsync(newKey, ct);
        else if (current.Url != url || current.InnerUrl != innerUrl) await store.DeleteInstanceAsync(KeyKey, ct);
    }

    /// <summary>Stores a new key for the address that is set (a key without an address is no connection). A key given this way is given for the AI, so the hub counts as the AI (<see cref="HubAiKey"/>).</summary>
    public async Task SaveKeyAsync(string key, CancellationToken ct = default)
    {
        await store.SetInstanceAsync(HubAiKey, "true", ct);
        await store.SetInstanceAsync(KeyKey, JsonSerializer.Serialize(Convert.ToBase64String(box.Encrypt(key, KeyOwner))), ct);
    }

    public async Task ClearAsync(CancellationToken ct = default)
    {
        await store.DeleteInstanceAsync(UrlKey, ct);
        await store.DeleteInstanceAsync(InnerUrlKey, ct);
        await store.DeleteInstanceAsync(KeyKey, ct);
        await store.DeleteInstanceAsync(HubAiKey, ct);
    }

    /// <summary>The address as typed, without a trailing <c>/api/ai/v1</c> (the form the hub shows for its AI gateway), checked like the sign-in's (https, http only for this machine).</summary>
    public static string? NormalizeUrl(string? input)
    {
        var text = (input ?? "").Trim().TrimEnd('/');
        if (text.EndsWith("/api/ai/v1", StringComparison.OrdinalIgnoreCase)) text = text[..^"/api/ai/v1".Length];
        return HubUrl.Normalize(text);
    }

    /// <summary>
    /// The inner address: https to any host, or plain http inside the own network only, that is to this machine, to an address of a private network
    /// (10/8, 172.16/12, 192.168/16, fc00::/7) or to a name without a dot (a service of the stack, such as the hub's container). Without path, query or user.
    /// A name is judged again when it is used: plain http goes only to what it resolves to inside the own network (<see cref="Outbound"/>).
    /// </summary>
    public static string? NormalizeInnerUrl(string? input)
    {
        var text = (input ?? "").Trim().TrimEnd('/');
        if (text.EndsWith("/api/ai/v1", StringComparison.OrdinalIgnoreCase)) text = text[..^"/api/ai/v1".Length];
        if (text.Length is 0 or > 200 || !Uri.TryCreate(text, UriKind.Absolute, out var uri)) return null;
        if (uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0 || uri.AbsolutePath != "/" || uri.Host.Length == 0) return null;
        if (uri.Scheme == "https") return uri.GetLeftPart(UriPartial.Authority);
        if (uri.Scheme != "http") return null;
        var host = uri.Host.Trim('[', ']');
        var inside = HubUrl.IsLocal(uri.Host) || (IPAddress.TryParse(host, out var ip) ? Private(ip) : !host.Contains('.'));
        return inside ? uri.GetLeftPart(UriPartial.Authority) : null;
    }

    // the typed address is only the first check; the connection checks again what a name resolves to (Outbound, 0.5.1)
    private static bool Private(IPAddress ip) => Outbound.IsPrivate(ip) && Outbound.IsAllowed(ip, HubDirectory.Rules);

    /// <summary>A key as the hub gives it: 8 to 300 characters, no space or control character.</summary>
    public static bool KeyOk(string key) => key.Length is >= 8 and <= 300 && !key.Any(c => char.IsControl(c) || char.IsWhiteSpace(c));
}

/// <summary>The hub's address and key, read from the settings for <see cref="AppConnections"/> (decision 416): the one key of the one connection to the hub.</summary>
internal sealed class HubKeySource(HubKeyStore keys) : IHubKeySource
{
    public async Task<(string? Url, string? CallUrl, string? Key)> GetAsync(CancellationToken ct)
    {
        var hub = await keys.GetAsync(ct);
        return (hub.Url, hub.CallUrl, hub.Key);
    }
}
