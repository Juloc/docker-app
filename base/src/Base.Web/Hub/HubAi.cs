using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Base.Accounts;
using Base.Core;
using Base.Data;
using Base.Service;
using Base.Ui;
using Base.Web.Settings;
using Npgsql;

namespace Base.Web;

/// <summary>The fixed codes of everything that can go wrong with an AI call; each has a text <c>err.&lt;code&gt;</c> in German and English (I18N-02).</summary>
public static class AiCodes
{
    public const string Off = "ai_off", Unavailable = "ai_unavailable", Limit = "ai_limit", UsedUp = "ai_used_up", Failed = "ai_failed",
        FilesNotAllowed = "ai_files_not_allowed", UnsupportedInput = "ai_unsupported_input",
        PicturesNotAllowed = "ai_pictures_not_allowed", OrdersOff = "ai_orders_off", OrderTooLarge = "ai_order_too_large", OrderRunning = "ai_order_running",
        OrderStopped = "ai_order_stopped", OrderSpent = "ai_order_spent";

    /// <summary>The person has not switched the AI on, or no hub is set up.</summary>
    public static Error OffError() => new Error(ErrorKind.Unavailable, "ai_off", "The AI is off.");
    /// <summary>The hub is away, answers 5xx, or its provider is off: try again later.</summary>
    public static Error UnavailableError() => new Error(ErrorKind.Unavailable, "ai_unavailable", "The AI is not available now.");
    /// <summary>The person's daily limit or the daily cap for everybody is reached; nothing went to the hub.</summary>
    public static Error LimitError() => new Error(ErrorKind.TooMany, "ai_limit", "The daily limit of AI calls is reached.");
    /// <summary>No usable answer (not JSON, no text, too large, a request the hub refused).</summary>
    public static Error FailedError() => new Error(ErrorKind.BadGateway, "ai_failed", "The AI did not give a usable answer.");

    /// <summary>The hub does not let this app send pictures (the entry of the app has "files" off): the owner of the hub has to allow them for the app. Nothing to retry.</summary>
    public static Error FilesNotAllowedError() => new Error(ErrorKind.Unavailable, "ai_files_not_allowed", "The AI is not allowed to take pictures for this app.");
    /// <summary>A picture the AI cannot take: another type, too many, one that cannot be read, too large together, or a model that reads no pictures (the hub's <c>unsupported_input</c>). Refused before any call when the base can tell.</summary>
    public static Error UnsupportedInputError() => new Error(ErrorKind.Invalid, "ai_unsupported_input", "The AI cannot take this picture.");

    /// <summary>The hub does not let this app order pictures (the app has no month limit for pictures there): the owner of the hub has to set one for the app. Nothing to retry.</summary>
    public static Error PicturesNotAllowedError() => new Error(ErrorKind.Unavailable, "ai_pictures_not_allowed", "The AI is not allowed to draw pictures for this app.");

    /// <summary>No administrator has allowed large jobs (<c>ai.order_calls</c> is 0).</summary>
    public static Error OrdersOffError() => new Error(ErrorKind.Unavailable, "ai_orders_off", "Large AI jobs are off.");
    /// <summary>The order is larger than allowed; the field <c>max</c> is the largest.</summary>
    public static Error OrderTooLargeError(int max) => new Error(ErrorKind.Invalid, "ai_order_too_large", "The AI job is too large.", new Dictionary<string, string> { ["max"] = max.ToString(CultureInfo.InvariantCulture) });
    /// <summary>The person has a running order already.</summary>
    public static Error OrderRunningError() => new Error(ErrorKind.Conflict, "ai_order_running", "An AI job is running already.");
    /// <summary>The order was stopped, finished, is over or is unknown; nothing went to the hub.</summary>
    public static Error OrderStoppedError() => new Error(ErrorKind.Conflict, "ai_order_stopped", "The AI job was stopped or is over.");
    /// <summary>All calls of the order are used; nothing went to the hub.</summary>
    public static Error OrderSpentError() => new Error(ErrorKind.Conflict, "ai_order_spent", "The AI job has used all its calls.");

    /// <summary>The hub's budget is used up for now; <paramref name="resetsAt"/> (when the hub said) is when it comes back, in the field <c>resetsAt</c>. Never retried.</summary>
    public static Error UsedUpError(DateTimeOffset? resetsAt) => new Error(ErrorKind.TooMany, "ai_used_up", "The AI is used up for now.",
        resetsAt is { } t ? new Dictionary<string, string> { ["resetsAt"] = t.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture) } : null);

    // the codes of the hub (JulOS docs/AI-GATEWAY.md, with the owner's decisions of 2026-11-30); a code wins over the HTTP status
    private static readonly HashSet<string> UsedUpCodes = ["budget_exceeded", "rate_limited", "too_many_requests", "plan_limit"];
    // the hub, its provider or this app's key is not ready: the person can only wait, the administrator can act
    private static readonly HashSet<string> UnavailableCodes =
    [
        "missing_key", "invalid_key", "app_disabled", "scope_missing", "model_not_allowed", "no_default_model", "unknown_model",
        "provider_error", "provider_unavailable", "provider_not_ready", "provider_off", "provider_unverified", "ai_disabled", "timeout",
    ];
    // the request could not be used (a bug of the app or a text too large): no answer
    private static readonly HashSet<string> FailedCodes = ["bad_request", "bad_person", "request_too_large"];

    /// <summary>A code by which the hub says that it, its provider or this app's key is not ready.</summary>
    internal static bool NotReady(string hubCode) => UnavailableCodes.Contains(hubCode);

    /// <summary>
    /// The hub's error <c>code</c> as one of ours; the HTTP status decides only for a code we do not know. The hub's message is never read.
    /// <c>budget_exceeded</c> is used up whatever its scope (<c>day</c>, <c>month</c>, <c>person_day</c>, <c>person_month</c>), with its <c>resetsAt</c>.
    /// </summary>
    public static Error FromHub(int status, string? hubCode, DateTimeOffset? resetsAt)
    {
        if (hubCode is not null && UsedUpCodes.Contains(hubCode)) return UsedUpError(resetsAt);
        if (hubCode is not null && UnavailableCodes.Contains(hubCode)) return UnavailableError();
        if (hubCode == "files_not_allowed") return FilesNotAllowedError();
        if (hubCode == "unsupported_input") return UnsupportedInputError();
        if (hubCode == "image_not_allowed") return PicturesNotAllowedError();
        if (hubCode is not null && FailedCodes.Contains(hubCode)) return FailedError();
        if (status == 429) return UsedUpError(resetsAt);
        if (status is >= 500 or 401 or 403) return UnavailableError();
        return FailedError();
    }

    /// <summary>The hub's code as it may stand in the log: a short word of a-z, digits and underscore, else "other" (never the hub's text).</summary>
    public static string LogCode(string? hubCode) => hubCode is { Length: > 0 and <= 40 } c && c.All(ch => ch is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_') ? c : "other";
}

/// <summary>The time zone a person's day is counted in. The base's own is the zone of the person's settings (<see cref="Zones"/>, the zone their times are shown in); an app that knows its people's zones another way registers its own after <c>AddBase</c>.</summary>
public delegate Task<TimeZoneInfo> PersonZone(Guid userId, CancellationToken ct);

/// <summary>The base's <see cref="PersonZone"/>: the person's two zone settings (one read of their settings) and the installation's default. A page does not use it (<see cref="ReadAiState"/> takes the zone from the caller, which costs no trip); a job of the app does.</summary>
internal sealed class StoredPersonZone(SettingsStore settings, Zones zones)
{
    public async Task<TimeZoneInfo> Read(Guid userId, CancellationToken ct)
    {
        var all = await settings.GetAllAsync(userId, ct);
        return zones.Of(Text(all, Zones.Key), Text(all, Zones.DeviceKey));
    }

    private static string? Text(IReadOnlyDictionary<string, string> all, string key)
    {
        if (!all.TryGetValue(key, out var json)) return null;
        try { using var doc = System.Text.Json.JsonDocument.Parse(json); return doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.String ? doc.RootElement.GetString() : null; }
        catch (System.Text.Json.JsonException) { return null; }
    }
}

/// <summary>One model the hub lets this app use (<c>GET /api/ai/v1/models</c>): its id ("provider/model"), its provider, a name to show, its efforts (may be empty), and whether it is the hub's default.</summary>
public sealed record AiModel(string Id, string? Provider, string? Name, string[] Efforts, bool Default);

/// <summary>
/// The answer of <c>GET /api/ai/v1/models</c> as JulOS confirmed it (0.5.1): the models, the hub's default model (null when it has none) and the providers that
/// are not available right now, which the card shows as "not available", never as an error.
/// <c>{"models":[{"id":"provider/model","provider":"…","name":"…","efforts":["low",…],"default":false}],"default":"&lt;id&gt;"|null,"unavailable":["&lt;provider id&gt;"]}</c>
/// </summary>
public sealed record AiModels(AiModel[] Models, string? Default, string[] Unavailable);

/// <summary>What a person's settings page shows: whether a hub is set up, whether the person switched the AI on, and the calls of today against the limit.</summary>
public sealed record AiState(bool Configured, bool Enabled, int UsedToday, int Limit)
{
    /// <summary>What stands between this app and the AI while <see cref="Configured"/> is false (decision 1059), for <see cref="OutsideMissing"/> with <see cref="AiLink.Name"/>; null when it is set up, and from <see cref="HubAi.StateAsync"/>.</summary>
    public OutsideWay? Way { get; init; }
}

/// <summary>
/// The one AI client of every app (AI-01): <c>await ai.AskAsync(person, "tasks.sort", system, text)</c> gives the answer text or a fixed error code, <see cref="DrawAsync(Guid, string, string, IReadOnlyList{AiImage}?, CancellationToken)"/> a picture.
/// The order: the person switched it on and a hub is set up (else <c>ai_off</c>); the call is counted BEFORE it is made, against the person's daily limit and
/// the daily cap for everybody, in one locked statement (else <c>ai_limit</c>, nothing goes to the hub); then <c>POST {hub}/api/ai/v1/chat</c> with the app key as
/// Bearer, 60 seconds at most and an answer of 200 KB at most; the hub's error code becomes <c>ai_used_up</c>, <c>ai_unavailable</c>, <c>ai_failed</c> or, for pictures, <c>ai_files_not_allowed</c> and <c>ai_unsupported_input</c>.
/// It never sends a token of the person (no <c>X-Hub-Token</c>: the key acts for the app, never as a person) and logs only the purpose and the code.
/// Unless the administrator switches <c>ai.person_header</c> off (on by default: the AI gateway of JulOS counts and limits per person across the apps), it sends <c>X-AI-Person</c>:
/// for a person of JulOS an id derived from their subject, the same in every app, for another person a random one made and kept here; the hub counts per person without knowing who it is.
/// The prompts, the context and reading the answer stay in the app.
/// </summary>
public sealed partial class HubAi : IDisposable
{
    public const int DefaultMaxTokens = 1024, MaxTokens = 16384, MaxAnswerBytes = 200_000, MaxRequestChars = 200_000;
    public const int DefaultDailyCalls = 20, DefaultCap = 60, MaxOrderCalls = 5000;
    public const string EnabledKey = "ai.enabled", CallsKey = "ai.daily_calls", CapKey = "ai.daily_calls_cap", ModelKey = "ai.model", EffortKey = "ai.effort", PersonHeaderKey = "ai.person_header", OrderCallsKey = "ai.order_calls";
    public const string PersonHeader = "X-AI-Person";
    public static readonly string[] Efforts = ["minimal", "low", "medium", "high", "xhigh"];

    [GeneratedRegex("^[a-z][a-z0-9._-]{0,39}$")]
    private static partial Regex PurposePattern();

    [GeneratedRegex("^(default|[A-Za-z0-9._-]{1,40}/[A-Za-z0-9._:-]{1,80})$")]
    private static partial Regex ModelPattern();

    [GeneratedRegex("^[A-Za-z0-9._-]{1,40}$")]
    private static partial Regex ProviderPattern();

    /// <summary>The settings of the AI (OPS-03): on or off and the daily limit per person, the cap for everybody, the level (model and effort) and the largest order for the installation.</summary>
    public static IReadOnlyList<SettingRule> Rules =>
    [
        SettingRule.Bool(EnabledKey, SettingScope.Person),
        SettingRule.Int(CallsKey, SettingScope.Person, 1, 100),
        SettingRule.Int(CapKey, SettingScope.Instance, 1, 1000),
        new SettingRule(ModelKey, SettingScope.Instance, v => v.ValueKind == JsonValueKind.String && v.GetString() is { } s && ModelPattern().IsMatch(s) ? JsonSerializer.Serialize(s) : null),
        SettingRule.OneOf(EffortKey, SettingScope.Instance, Efforts),
        SettingRule.Bool(PersonHeaderKey, SettingScope.Instance),
        SettingRule.Int(OrderCallsKey, SettingScope.Instance, 0, MaxOrderCalls),       // the largest order of a large job; 0 (the start): off
    ];

    private readonly HubKeyStore _keys;
    private readonly SettingsStore _settings;
    private readonly NpgsqlDataSource _db;
    private readonly TimeProvider _clock;
    private readonly PersonZone _zone;
    private readonly ILogger<HubAi> _log;
    private readonly HttpClient _http;
    private readonly AiPurposes? _purposes;

    public HubAi(HubKeyStore keys, SettingsStore settings, NpgsqlDataSource db, TimeProvider clock, PersonZone zone, ILogger<HubAi> log, IServiceProvider? services = null)
    {
        (_keys, _settings, _db, _clock, _zone, _log) = (keys, settings, db, clock, zone, log);
        _purposes = services?.GetService<AiPurposes>();
        // no redirect (the key must not travel on), no proxy, never to a link-local address; the time limit is ours, per call
        var handler = HubDirectory.CreateHandler();
        handler.PooledConnectionLifetime = TimeSpan.FromMinutes(5);
        _http = new HttpClient(handler) { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
    }

    public void Dispose() => _http.Dispose();

    /// <summary>How long one call may take. Settable for tests only.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>Asks the AI for the signed-in person. <paramref name="purpose"/> is a short fixed key of the app (<c>tasks.sort</c>): it is what the log says.</summary>
    public Task<Result<string>> AskAsync(SessionIdentity person, string purpose, string system, string text, CancellationToken ct = default, int maxTokens = DefaultMaxTokens) =>
        AskAsync(person.UserId, purpose, system, text, ct, maxTokens);

    /// <summary>Asks the AI for a person by id (a job of the app that runs for them). The caller's cancellation cancels the call and throws.</summary>
    public async Task<Result<string>> AskAsync(Guid userId, string purpose, string system, string text, CancellationToken ct = default, int maxTokens = DefaultMaxTokens)
    {
        CheckPurpose(purpose);
        var (result, hubCode) = await CallAsync(userId, purpose, system ?? "", text ?? "", Math.Clamp(maxTokens, 1, MaxTokens), ct, null, DayCount(userId), Timeout);
        LogCall(purpose, result.Error, hubCode);
        return result;
    }

    /// <summary>Asks the AI with pictures for the signed-in person (see the overload by id).</summary>
    public Task<Result<string>> AskAsync(SessionIdentity person, string purpose, string system, string text, IReadOnlyList<AiImage> images, CancellationToken ct = default, int maxTokens = DefaultMaxTokens) =>
        AskAsync(person.UserId, purpose, system, text, images, ct, maxTokens);

    /// <summary>
    /// Asks the AI with pictures (at most <see cref="AiImages.MaxCount"/>; png, jpeg, webp or gif): they go as image parts after the text, in this order. A picture of another type, too many, or one that cannot be read is
    /// refused with <c>ai_unsupported_input</c> before any call and before the count; the hub's refusals are <c>ai_files_not_allowed</c> (the app's entry at the hub may not send files) and <c>ai_unsupported_input</c> (the model reads no pictures).
    /// The pictures are never logged and never kept. An empty list is the text-only call.
    /// </summary>
    public async Task<Result<string>> AskAsync(Guid userId, string purpose, string system, string text, IReadOnlyList<AiImage> images, CancellationToken ct = default, int maxTokens = DefaultMaxTokens)
    {
        CheckPurpose(purpose);
        var (result, hubCode) = await CallAsync(userId, purpose, system ?? "", text ?? "", Math.Clamp(maxTokens, 1, MaxTokens), ct, images is { Count: > 0 } ? images : null, DayCount(userId), Timeout);
        LogCall(purpose, result.Error, hubCode);
        return result;
    }

    internal static bool IsPurposeKey(string? key) => key is not null && PurposePattern().IsMatch(key);

    private static void CheckPurpose(string purpose)
    {
        if (!IsPurposeKey(purpose)) throw new ArgumentException("The purpose is a short key: a-z, digits, dot, dash, underscore, at most 40 characters.", nameof(purpose));
    }

    /// <summary>The one line a call writes: the purpose and the code, never a text, a picture or a key.</summary>
    private void LogCall(string purpose, Error? error, string? hubCode)
    {
        if (hubCode is null) _log.LogInformation("AI {Purpose}: {Code}", purpose, error?.Code ?? "ok");
        else _log.LogInformation("AI {Purpose}: {Code} (hub: {HubCode})", purpose, error!.Code, AiCodes.LogCode(hubCode));
    }

    /// <summary>True when a hub is set up and the person switched the AI on: otherwise every call answers <c>ai_off</c>.</summary>
    public async Task<bool> AvailableAsync(Guid userId, CancellationToken ct = default) => await EnabledAsync(userId, ct) && (await _keys.GetAiAsync(ct)).Complete;

    public async Task<AiState> StateAsync(Guid userId, CancellationToken ct = default) =>
        new((await _keys.GetAiAsync(ct)).Complete, await EnabledAsync(userId, ct), await UsedTodayAsync(userId, ct), await LimitAsync(userId, ct));

    private async Task<bool> EnabledAsync(Guid userId, CancellationToken ct) => (await _settings.GetAllAsync(userId, ct)).TryGetValue(EnabledKey, out var v) && v == "true";

    /// <summary>The person's own limit of calls a day (their setting, 1 to 100; 20 when none).</summary>
    public async Task<int> LimitAsync(Guid userId, CancellationToken ct = default) =>
        (await _settings.GetAllAsync(userId, ct)).TryGetValue(CallsKey, out var v) && int.TryParse(v, out var n) && n is >= 1 and <= 100 ? n : DefaultDailyCalls;

    /// <summary>The cap for everybody together (the administrator's setting, 1 to 1000; 60 when none).</summary>
    public async Task<int> CapAsync(CancellationToken ct = default) =>
        (await _settings.GetInstanceAsync(ct)).TryGetValue(CapKey, out var v) && int.TryParse(v, out var n) && n is >= 1 and <= 1000 ? n : DefaultCap;

    /// <summary>The day of the person's own clock (the person's zone, <see cref="Zones"/>, unless the app registered another <see cref="PersonZone"/>): the day the limit is counted by.</summary>
    public async Task<DateOnly> DayAsync(Guid userId, CancellationToken ct = default) => DayIn(_clock, await _zone(userId, ct));

    /// <summary>The day of a clock in a zone (the day the limit is counted by).</summary>
    public static DateOnly DayIn(TimeProvider clock, TimeZoneInfo zone) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), zone).DateTime);

    /// <summary>The state of a person's card from rows already read: the key is complete, their own settings by key, the calls of today. The same rules as <see cref="StateAsync"/> (the switch is the stored <c>true</c>, the limit 1 to 100 else the default).</summary>
    public static AiState StateFrom(bool configured, IReadOnlyDictionary<string, string> person, int usedToday) =>
        new(configured, person.TryGetValue(EnabledKey, out var on) && on == "true", usedToday,
            person.TryGetValue(CallsKey, out var v) && int.TryParse(v, out var n) && n is >= 1 and <= 100 ? n : DefaultDailyCalls);

    public async Task<int> UsedTodayAsync(Guid userId, CancellationToken ct = default) =>
        await _db.ScalarAsync<int>("select coalesce((select calls from ai_calls where user_id = $1 and day = $2), 0)", ct, userId, await DayAsync(userId, ct));

    /// <summary>
    /// Counts a call before it is made (a failed call counts too). False when the person's limit or the cap of the day is reached.
    /// One statement checks and counts; the cap spans the rows of everybody, so the statements of one day wait for each other (an advisory lock for that day).
    /// </summary>
    private async Task<bool> TakeCallAsync(Guid userId, CancellationToken ct)
    {
        var day = await DayAsync(userId, ct);
        int limit = await LimitAsync(userId, ct), cap = await CapAsync(ct);
        return await _db.InTransactionAsync(async (conn, tx) =>
        {
            await conn.ExecAsync(tx, "select pg_advisory_xact_lock(hashtextextended('ai_calls:' || $1::text, 0))", ct, day);
            await using var cmd = conn.Cmd(tx, """
                insert into ai_calls (user_id, day, calls)
                select $1, $2, 1 where $3 >= 1 and (select coalesce(sum(calls), 0) from ai_calls where day = $2) < $4
                on conflict (user_id, day) do update set calls = ai_calls.calls + 1
                  where ai_calls.calls < $3 and (select coalesce(sum(calls), 0) from ai_calls where day = $2) < $4
                returning calls
                """, userId, day, limit, cap);
            return await cmd.ExecuteScalarAsync(ct) is int;
        }, ct);
    }

    /// <summary>The id of a person of JulOS towards the AI gateway, the same in every app (decision 393): "j_" and the base64url of SHA-256 of "ai-person:v1:" and the subject, without padding, cut to 32 characters (within 22 to 64 of <c>A-Z a-z 0-9 _ -</c>).</summary>
    internal static string DerivedPerson(string hubSub) =>
        ("j_" + Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes("ai-person:v1:" + hubSub))).TrimEnd('=').Replace('+', '-').Replace('/', '_'))[..32];

    /// <summary>The person's id towards the hub. A person of JulOS (<c>users.hub_sub</c>, for a joined account only at the hub it was joined at, <see cref="UserStore.AtThisHubSql"/>) has a DERIVED id, the same in every app, made on every call and never stored (<see cref="DerivedPerson"/>);
    /// a person without it has 128 random bits, made at the first call and kept (<c>ai_people</c>, one per person and app); never derived from the user id or the name.</summary>
    internal async Task<string> PseudonymAsync(Guid userId, CancellationToken ct)
    {
        // one statement (a trip counts): the subject of a person of JulOS ('h' and the subject), else the kept random id ('r' and the id, made here if there is none yet)
        var found = (await _db.ScalarAsync<string>($"""
            with s as (select hub_sub from users u where id = $1 and {UserStore.AtThisHubSql}),
            i as (
              insert into ai_people (user_id, pseudonym) select $1, $2 where not exists (select 1 from s where coalesce(hub_sub, '') <> '')
              on conflict (user_id) do update set pseudonym = ai_people.pseudonym returning pseudonym)
            select case when exists (select 1 from s where coalesce(hub_sub, '') <> '') then 'h' || (select hub_sub from s) else 'r' || (select pseudonym from i) end
            """, ct, userId, Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16))))!;
        return found[0] == 'h' ? DerivedPerson(found[1..]) : found[1..];
    }

    /// <summary>The counting of one call: <see cref="TakeAsync"/> counts it just before it is made (an error: it may not be made), and after it <see cref="NothingMade"/> says that the AI surely made nothing for it.</summary>
    private sealed class Count(Func<CancellationToken, Task<Error?>> take)
    {
        public Task<Error?> TakeAsync(CancellationToken ct) => take(ct);
        public bool NothingMade { get; set; }
    }

    /// <summary>The counting of a normal call: the person's daily limit and the cap for everybody.</summary>
    private Count DayCount(Guid userId) => new(async ct => await TakeCallAsync(userId, ct) ? null : AiCodes.LimitError());

    /// <summary>
    /// Whether a refusal surely made nothing: 401 and 403, 502 to 504 without a code of the hub (something in front of it), and the codes that say it is not ready. Not <c>timeout</c> and <c>provider_error</c>: the work may have been done.
    /// </summary>
    private static bool RefusedUnmade(int status, string? hubCode) =>
        hubCode is not ("timeout" or "provider_error") && (status is 401 or 403 || (hubCode is null ? status is 502 or 503 or 504 : AiCodes.NotReady(hubCode)));

    /// <summary>Whether a call failed before a connection to the AI stood, so nothing was sent: the connection refused, the name or the certificate wrong, no answer to the connect. Our own time limit is not one of these.</summary>
    private static bool NeverSent(Exception x, CancellationToken limit) =>
        x is HttpRequestException { HttpRequestError: HttpRequestError.ConnectionError or HttpRequestError.NameResolutionError or HttpRequestError.SecureConnectionError or HttpRequestError.ProxyTunnelError }
        || (x is OperationCanceledException { InnerException: TimeoutException } && !limit.IsCancellationRequested);       // the handler's own 5 seconds to connect

    private async Task<(Result<string> Result, string? HubCode)> CallAsync(Guid userId, string purpose, string system, string text, int maxTokens, CancellationToken ct, IReadOnlyList<AiImage>? images, Count count, TimeSpan timeout)
    {
        if (!await EnabledAsync(userId, ct)) return (AiCodes.OffError(), null);
        var hub = await _keys.GetAiAsync(ct);
        if (!hub.Complete) return (AiCodes.OffError(), null);
        if (system.Length + text.Length > MaxRequestChars) return (AiCodes.FailedError(), null);       // a bug of the caller: nothing is sent, nothing counted
        if (images is not null)
        {
            // nothing is sent and nothing counted for a picture that is not one of the four types, one too many, one that cannot be read; a large one is made to fit first
            if (!AiImages.Acceptable(images) || await AiImages.PrepareAsync(images, ct) is not { } ready) return (AiCodes.UnsupportedInputError(), null);
            images = ready;
        }
        if (await count.TakeAsync(ct) is { } refused) return (refused, null);                         // nothing goes to the hub

        if (hub.Platform) return (await CallPlatformAsync(hub, system, text, maxTokens, images, timeout, count, ct), null);
        var instance = await _settings.GetInstanceAsync(ct);
        var model = instance.TryGetValue(ModelKey, out var m) && JsonDocument.Parse(m).RootElement.GetString() is { } chosen ? chosen : "default";
        var effort = instance.TryGetValue(EffortKey, out var e) ? JsonDocument.Parse(e).RootElement.GetString() : null;

        using var req = await HubPostAsync(hub, "/api/ai/v1/chat", ChatBody(model, _purposes?.Has(purpose) == true ? purpose : null, effort, maxTokens, system, text, images), userId, instance, ct);
        return await SendAsync<string>(req, timeout, MaxAnswerBytes, body => AnswerText(Encoding.UTF8.GetString(body)) is { Length: > 0 } answer ? answer : AiCodes.FailedError(), count, ct);
    }

    /// <summary>A call to the hub for a person: the body as JSON, the app key as Bearer, and the person's pseudonym unless the administrator switched it off.</summary>
    private async Task<HttpRequestMessage> HubPostAsync(AiConnection hub, string path, byte[] body, Guid userId, IReadOnlyDictionary<string, string> instance, CancellationToken ct)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, hub.CallUrl + path) { Content = new ByteArrayContent(body) };
        req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", hub.Key);
        if (!(instance.TryGetValue(PersonHeaderKey, out var pseudonymOff) && pseudonymOff == "false")) req.Headers.Add(PersonHeader, await PseudonymAsync(userId, ct));
        return req;
    }

    /// <summary>Sends a call to the hub and reads its answer: at most <paramref name="maxBytes"/> (more is <c>ai_failed</c>), a refusal by its code, no answer within <paramref name="timeout"/> is <c>ai_unavailable</c>.</summary>
    private async Task<(Result<T> Result, string? HubCode)> SendAsync<T>(HttpRequestMessage req, TimeSpan timeout, int maxBytes, Func<byte[], Result<T>> read, Count count, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeout);
        try
        {
            using var res = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            var body = await ReadCappedAsync(res, maxBytes, limit.Token);
            if (!res.IsSuccessStatusCode)
            {
                var (code, resetsAt) = HubError(Utf8(body));
                count.NothingMade = RefusedUnmade((int)res.StatusCode, code);
                return (AiCodes.FromHub((int)res.StatusCode, code, resetsAt), code);
            }
            return (body is null ? AiCodes.FailedError() : read(body), null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }                // the caller gave up: no code, the call is cancelled
        catch (Exception x) when (x is HttpRequestException or OperationCanceledException or IOException)
        {
            count.NothingMade = NeverSent(x, limit.Token);
            return (AiCodes.UnavailableError(), null);                                                 // away, or our own time limit
        }
    }

    /// <summary>
    /// The call to the platform's AI (decision 782): the OpenAI-style <c>POST {MATAI_URL}/chat/completions</c> with the platform's key as Bearer and its model, 60 seconds at most, an answer of 200 KB at most. The text is <c>choices[0].message.content</c>.
    /// Counted before it is made like every other call; the platform's refusals become the same codes as the hub's (<see cref="AiCodes.FromHub"/> with no hub code: 429 is used up, 401, 403 and 5xx unavailable, any other failed). No question, answer or key is ever logged.
    /// </summary>
    private async Task<Result<string>> CallPlatformAsync(AiConnection ai, string system, string text, int maxTokens, IReadOnlyList<AiImage>? images, TimeSpan timeout, Count count, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, ai.Url!.TrimEnd('/') + "/chat/completions") { Content = new ByteArrayContent(PlatformChatBody(ai.Model!, maxTokens, system, text, images)) };
        req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", ai.Key);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeout);
        try
        {
            using var res = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            var body = Utf8(await ReadCappedAsync(res, MaxAnswerBytes, limit.Token));
            if (!res.IsSuccessStatusCode)
            {
                count.NothingMade = RefusedUnmade((int)res.StatusCode, null);
                return AiCodes.FromHub((int)res.StatusCode, null, null);
            }
            return body is not null && PlatformAnswerText(body) is { Length: > 0 } answer ? answer : AiCodes.FailedError();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception x) when (x is HttpRequestException or OperationCanceledException or IOException)
        {
            count.NothingMade = NeverSent(x, limit.Token);
            return AiCodes.UnavailableError();
        }
    }

    /// <summary>The body of the OpenAI-style call: the model, the messages (a system one and the person's, pictures as <c>image_url</c> parts with a data address) and the largest answer.</summary>
    internal static byte[] PlatformChatBody(string model, int maxTokens, string system, string text, IReadOnlyList<AiImage>? images)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("model", model);
            w.WriteNumber("max_tokens", maxTokens);
            w.WriteBoolean("stream", false);
            w.WriteStartArray("messages");
            if (system.Length > 0) { w.WriteStartObject(); w.WriteString("role", "system"); w.WriteString("content", system); w.WriteEndObject(); }
            w.WriteStartObject(); w.WriteString("role", "user");
            if (images is null) w.WriteString("content", text);
            else
            {
                w.WriteStartArray("content");
                if (text.Length > 0) { w.WriteStartObject(); w.WriteString("type", "text"); w.WriteString("text", text); w.WriteEndObject(); }
                foreach (var image in images)
                {
                    w.WriteStartObject(); w.WriteString("type", "image_url");
                    w.WriteStartObject("image_url"); w.WriteString("url", "data:" + image.MediaType + ";base64," + Convert.ToBase64String(image.Data)); w.WriteEndObject();
                    w.WriteEndObject();
                }
                w.WriteEndArray();
            }
            w.WriteEndObject();
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return ms.ToArray();
    }

    /// <summary>The text of an OpenAI-style answer: <c>choices[0].message.content</c> as a string, or the joined <c>text</c> parts of a list.</summary>
    internal static string? PlatformAnswerText(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("choices", out var choices) || choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() == 0) return null;
            var first = choices[0];
            if (first.ValueKind != JsonValueKind.Object || !first.TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.Object || !message.TryGetProperty("content", out var content)) return null;
            if (content.ValueKind == JsonValueKind.String) return content.GetString();
            if (content.ValueKind != JsonValueKind.Array) return null;
            return string.Concat(content.EnumerateArray().Where(p => p.ValueKind == JsonValueKind.Object && p.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String).Select(p => p.GetProperty("text").GetString()));
        }
        catch (JsonException) { return null; }
    }

    /// <summary>Tells the gateway the app's purposes (<c>PUT /api/ai/v1/purposes</c>); the status, or 0 when it did not answer within 10 seconds. The answer's body is never read.</summary>
    internal async Task<int> PutPurposesAsync(AiConnection hub, byte[] body, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Put, hub.CallUrl + "/api/ai/v1/purposes") { Content = new ByteArrayContent(body) };
        req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", hub.Key);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            using var res = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            return (int)res.StatusCode;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception x) when (x is HttpRequestException or OperationCanceledException or IOException) { return 0; }
    }

    /// <summary>The models the hub lets this app use, for the administrator's choice of the level. Not counted: it is no AI call.</summary>
    public async Task<Result<AiModels>> ModelsAsync(CancellationToken ct = default)
    {
        var hub = await _keys.GetAiAsync(ct);
        if (!hub.Complete) return AiCodes.OffError();
        if (hub.Platform) return new AiModels([new AiModel(hub.Model!, null, hub.Model, [], true)], null, []);      // the platform names the one model; nothing to ask
        using var req = new HttpRequestMessage(HttpMethod.Get, hub.CallUrl + "/api/ai/v1/models");
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", hub.Key);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            using var res = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            var body = Utf8(await ReadCappedAsync(res, MaxAnswerBytes, limit.Token));
            if (!res.IsSuccessStatusCode) { var (code, resetsAt) = HubError(body); return AiCodes.FromHub((int)res.StatusCode, code, resetsAt); }
            return body is not null && ParseModels(body) is { } models ? models : AiCodes.FailedError();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception x) when (x is HttpRequestException or OperationCanceledException or IOException) { return AiCodes.UnavailableError(); }
    }

    private static byte[] ChatBody(string model, string? purpose, string? effort, int maxTokens, string system, string text, IReadOnlyList<AiImage>? images = null)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("model", model);
            if (purpose is not null) w.WriteString("purpose", purpose);
            if (effort is not null) w.WriteString("effort", effort);
            w.WriteNumber("maxTokens", maxTokens);
            w.WriteBoolean("stream", false);
            w.WriteStartArray("messages");
            if (system.Length > 0) { w.WriteStartObject(); w.WriteString("role", "system"); w.WriteString("content", system); w.WriteEndObject(); }
            w.WriteStartObject(); w.WriteString("role", "user");
            if (images is null) w.WriteString("content", text);
            else
            {
                // the parts of the gateway: the text first, then the pictures in the order given (base64 in the body, never in a log)
                w.WriteStartArray("content");
                if (text.Length > 0) { w.WriteStartObject(); w.WriteString("type", "text"); w.WriteString("text", text); w.WriteEndObject(); }
                foreach (var image in images) { w.WriteStartObject(); w.WriteString("type", "image"); w.WriteString("mediaType", image.MediaType); w.WriteBase64String("data", image.Data); w.WriteEndObject(); }
                w.WriteEndArray();
            }
            w.WriteEndObject();
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return ms.ToArray();
    }

    /// <summary>The <c>error.code</c> and <c>error.resetsAt</c> of a refusal of the hub; its message is never read.</summary>
    private static (string? Code, DateTimeOffset? ResetsAt) HubError(string? body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body ?? "");
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("error", out var e) || e.ValueKind != JsonValueKind.Object) return (null, null);
            var code = e.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
            DateTimeOffset? resetsAt = e.TryGetProperty("resetsAt", out var r) && r.ValueKind == JsonValueKind.String
                && DateTimeOffset.TryParse(r.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t) ? t : null;
            return (code, resetsAt);
        }
        catch (JsonException) { return (null, null); }
    }

    private static string? AnswerText(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
        }
        catch (JsonException) { return null; }
    }

    /// <summary>
    /// The models in the shape JulOS confirmed (<see cref="AiModels"/>); a model needs a well-formed id, efforts may be empty and only known ones are kept,
    /// the top-level default may be null, and a provider id that is not a plain word is left out. An older bare list is still read.
    /// </summary>
    internal static AiModels? ParseModels(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            var obj = root.ValueKind == JsonValueKind.Object;
            string? defaultId = obj && root.TryGetProperty("default", out var d) && d.ValueKind == JsonValueKind.String && d.GetString() is { } dv && dv != "default" && ModelPattern().IsMatch(dv) ? dv : null;
            var list = root.ValueKind == JsonValueKind.Array ? root
                : obj && root.TryGetProperty("models", out var l) && l.ValueKind == JsonValueKind.Array ? l
                : (JsonElement?)null;
            if (list is null) return null;
            var models = new List<AiModel>();
            foreach (var item in list.Value.EnumerateArray().Take(100))
            {
                if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("id", out var idEl) || idEl.ValueKind != JsonValueKind.String || idEl.GetString() is not { } id
                    || id == "default" || !ModelPattern().IsMatch(id)) continue;
                var name = item.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
                if (name is { Length: > 80 } || name?.Any(char.IsControl) == true) name = null;
                var provider = item.TryGetProperty("provider", out var p) && p.ValueKind == JsonValueKind.String && p.GetString() is { } pv && ProviderPattern().IsMatch(pv) ? pv : id.Split('/')[0];
                var efforts = item.TryGetProperty("efforts", out var ef) && ef.ValueKind == JsonValueKind.Array
                    ? ef.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).Where(Efforts.Contains).Distinct().ToArray() : [];
                var isDefault = (item.TryGetProperty("default", out var df) && df.ValueKind == JsonValueKind.True) || id == defaultId;
                models.Add(new AiModel(id, provider, name, efforts, isDefault));
            }
            var unavailable = obj && root.TryGetProperty("unavailable", out var u) && u.ValueKind == JsonValueKind.Array
                ? u.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).Where(x => ProviderPattern().IsMatch(x)).Distinct().Take(50).ToArray() : [];
            return new AiModels([.. models], defaultId, unavailable);
        }
        catch (JsonException) { return null; }
    }

    /// <summary>The body, or null when it is longer than the cap (read with the limit, not after it).</summary>
    private static async Task<byte[]?> ReadCappedAsync(HttpResponseMessage res, int maxBytes, CancellationToken ct)
    {
        if (res.Content.Headers.ContentLength > maxBytes) return null;
        await using var s = await res.Content.ReadAsStreamAsync(ct);
        using var ms = new MemoryStream();
        var buffer = new byte[8192];
        int n;
        while ((n = await s.ReadAsync(buffer, ct)) > 0)
        {
            if (ms.Length + n > maxBytes) return null;
            ms.Write(buffer, 0, n);
        }
        return ms.ToArray();
    }

    private static string? Utf8(byte[]? body) => body is null ? null : Encoding.UTF8.GetString(body);
}
