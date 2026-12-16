using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;
using Base.Web.Auth;
using Microsoft.Extensions.Logging;

namespace Base.Web;

/// <summary>
/// The management contract of a hosting platform beside the app's own <c>/api/about</c> (decision 782, CONTRACT-05): <c>GET /api</c> (anonymous, the description), and with the key of the platform in <c>X-Api-Key</c> the state of the app, its connections, its settings and its buttons.
/// The key is <c>MAT_API_KEY</c>, compared in constant time; while it is not set every private endpoint answers 401. A wrong or missing key is counted per address like every other door. Bearer tokens of the platform are not built yet.
/// Errors are 400 <c>{"errors":{key:message}}</c>, 401, 403, 404 or 409, their texts by <c>Accept-Language</c>; every answer is JSON in camelCase and is never kept (<c>Cache-Control: no-store</c>), except the description, which has an ETag and <c>no-cache</c>.
/// </summary>
internal static class PlatformApi
{
    public const string Root = "/api", State = "/api/state", StateKey = "/api/state/{key}", Connections = "/api/connections", Configure = "/api/configure", Action = "/api/actions/{id}";
    public const string KeyHeader = "X-Api-Key";

    /// <summary>The address a button of kind <c>post</c> is posted to.</summary>
    public static string ActionPath(string id) => "/api/actions/" + id;

    /// <summary>How long the whole answer of the state may take: a number that is not there by then shows as an error and the rest is told.</summary>
    private static readonly TimeSpan StateBudget = TimeSpan.FromSeconds(4);

    public static void MapPlatform(this IEndpointRouteBuilder app, PlatformOptions? platform)
    {
        app.MapGet(Root, DescribeAsync);
        app.MapGet(State, (Delegate)((HttpContext ctx) => StateAsync(ctx, null)));
        app.MapGet(StateKey, (Delegate)((HttpContext ctx, string key) => StateAsync(ctx, key)));
        app.MapGet(Connections, (Delegate)ConnectionsAsync);
        app.MapPost(Action, (Delegate)ActionAsync);
        if (platform is { Configure.Count: > 0 })
        {
            app.MapGet(Configure, (Delegate)GetConfigureAsync);
            app.MapPut(Configure, (Delegate)PutConfigureAsync);
        }
    }

    // ---- the answers ----

    private static IResult Json(byte[] bytes, int status = StatusCodes.Status200OK) => new JsonBytes(bytes, status);

    private sealed class JsonBytes(byte[] bytes, int status) : IResult
    {
        public async Task ExecuteAsync(HttpContext ctx)
        {
            ctx.Response.StatusCode = status;
            ctx.Response.ContentType = "application/json; charset=utf-8";
            ctx.Response.ContentLength = bytes.Length;
            await ctx.Response.Body.WriteAsync(bytes, ctx.RequestAborted);
        }
    }

    private static IResult Errors(int status, IReadOnlyDictionary<string, string> errors)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteStartObject("errors");
            foreach (var (k, v) in errors) w.WriteString(k, v);
            w.WriteEndObject();
            w.WriteEndObject();
        }
        return Json(ms.ToArray(), status);
    }

    private static IResult Refusal(int status, string code, string message)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms)) { w.WriteStartObject(); w.WriteString("error", code); w.WriteString("message", message); w.WriteEndObject(); }
        return Json(ms.ToArray(), status);
    }

    private static readonly Localized NotAllowed = new("Not allowed: the key of the platform is missing or wrong.", "Nicht erlaubt: der Schlüssel der Plattform fehlt oder ist falsch.");
    private static readonly Localized NoSuch = new("Not found.", "Nicht gefunden.");
    private static readonly Localized Done = new("Done.", "Erledigt.");
    private static readonly Localized Failed = new("The action did not work.", "Die Aktion hat nicht geklappt.");
    private static readonly Localized TooBig = new("The body is too large.", "Der Inhalt ist zu groß.");
    private static readonly Localized NotJson = new("The body is not JSON.", "Der Inhalt ist kein JSON.");

    /// <summary>How many wrong keys one address may send in a minute before it is told to wait (only a wrong key counts), and how many calls with the right key it may make (a platform that polls many things).</summary>
    private const int WrongKeysPerMinute = 30, RightKeyPerMinute = 1200;

    /// <summary>Whether the header holds the key of the platform: both sides are hashed first and compared in constant time, so neither the key nor its length is a clue. False while no key is set.</summary>
    private static bool KeyIsRight(HttpContext ctx, PlatformEnv env)
    {
        var given = SHA256.HashData(Encoding.UTF8.GetBytes(ctx.Request.Headers[KeyHeader].ToString()));
        var expected = SHA256.HashData(Encoding.UTF8.GetBytes(env.ApiKey ?? ""));
        var same = CryptographicOperations.FixedTimeEquals(given, expected);
        return env.HasApiKey && same;
    }

    private static IResult TooMany(HttpContext ctx, int wait)
    {
        ctx.Response.Headers.RetryAfter = wait.ToString(CultureInfo.InvariantCulture);
        return Refusal(StatusCodes.Status429TooManyRequests, "too_many", "Too many requests.");
    }

    /// <summary>The key of the platform. Null when it is right; else the answer. Only a WRONG key is counted per address (at most 30 a minute, then 429): a stranger's junk never uses up what the platform may do, which has a bucket of its own.</summary>
    private static IResult? Refused(HttpContext ctx, TextSet text)
    {
        var env = ctx.RequestServices.GetRequiredService<PlatformEnv>();
        var limit = ctx.RequestServices.GetRequiredService<RateLimit>();
        var ip = ctx.ClientIp();
        if (KeyIsRight(ctx, env)) return limit.Allow("platform-key", ip, RightKeyPerMinute, out var wait) ? null : TooMany(ctx, wait);
        if (limit.IsOver("platform-wrong", ip, WrongKeysPerMinute, out var over)) return TooMany(ctx, over);
        limit.Allow("platform-wrong", ip, WrongKeysPerMinute, out _);
        return Refusal(StatusCodes.Status401Unauthorized, "unauthorized", NotAllowed.For(text.Language));
    }

    // ---- GET /api ----

    private static IResult DescribeAsync(HttpContext ctx, RateLimit limit, PlatformDocs docs, PlatformEnv env)
    {
        // without the key the public description; with it the full one (the administrator's pages, the patterns, what the environment fixes). A wrong key is a wrong key (it counts) but is answered as no key.
        var keyed = ctx.Request.Headers.ContainsKey(KeyHeader);
        var full = keyed && KeyIsRight(ctx, env);
        if (keyed && !full && !limit.IsOver("platform-wrong", ctx.ClientIp(), WrongKeysPerMinute, out _)) limit.Allow("platform-wrong", ctx.ClientIp(), WrongKeysPerMinute, out _);
        if (!limit.Allow(full ? "platform-key" : "platform-doc", ctx.ClientIp(), full ? RightKeyPerMinute : 120, out var wait)) return Base.Core.Error.TooMany(wait).ToHttp();
        var doc = docs.For(docs.TextsOf(ctx), full);
        var h = ctx.Response.Headers;
        h.CacheControl = full ? "private, no-cache" : "no-cache";         // the platform may keep it, but asks every time (the ETag makes that cheap)
        h.ETag = doc.ETag;
        h.Vary = "Accept-Language, X-Api-Key";
        if (ctx.Request.Headers.IfNoneMatch.Any(v => v is not null && v.Split(',').Select(x => x.Trim()).Contains(doc.ETag, StringComparer.Ordinal))) return Results.StatusCode(StatusCodes.Status304NotModified);
        return Json(doc.Bytes);
    }

    // ---- GET /api/state, /api/state/{key} ----

    private static async Task<IResult> StateAsync(HttpContext ctx, string? key)
    {
        var docs = ctx.RequestServices.GetRequiredService<PlatformDocs>();
        var text = docs.TextsOf(ctx);
        if (Refused(ctx, text) is { } refused) return refused;
        var entries = key is null ? docs.Platform.State : [.. docs.Platform.State.Where(s => s.Key == key)];
        if (key is not null && entries.Count == 0) return Refusal(StatusCodes.Status404NotFound, "not_found", NoSuch.For(text.Language));
        var clock = ctx.RequestServices.GetRequiredService<TimeProvider>();
        var log = ctx.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Base.Platform");
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
        budget.CancelAfter(StateBudget);
        var values = new List<(PlatformState Entry, PlatformValue? Value)>();
        if (entries.Count > 0)
        {
            await using var call = new PlatformCall(ctx.RequestServices, budget.Token, ctx.ClientIp());
            foreach (var entry in entries)
            {
                try { values.Add((entry, await entry.Read(call).AsTask().WaitAsync(budget.Token))); }
                catch (Exception e) when (e is not OperationCanceledException || !ctx.RequestAborted.IsCancellationRequested)
                {
                    log.LogWarning("Platform state '{Key}' could not be read ({Type}).", entry.Key, e.GetType().Name);          // the type only, never a message that may hold a value
                    values.Add((entry, null));
                }
            }
        }
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("time", Time(clock.GetUtcNow()));
            w.WriteStartObject("values");
            foreach (var (entry, value) in values)
            {
                w.WriteStartObject(entry.Key);
                var (json, level) = Shape(entry, value);
                w.WritePropertyName("value");
                json.WriteTo(w);
                if (level is not null) w.WriteString("level", level);
                if (value?.Text is { Length: > 0 } t) w.WriteString("text", t.Length > 500 ? t[..500] : t);
                w.WriteEndObject();
            }
            w.WriteEndObject();
            w.WriteEndObject();
        }
        return Json(ms.ToArray());
    }

    private static string Time(DateTimeOffset t) => t.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    /// <summary>The value as JSON of the entry's widget and its level: the app's own, else <c>warn</c> or <c>error</c> by the limits of a number or a meter. A value that could not be read is null and <c>error</c>.</summary>
    private static (JsonElement Json, string? Level) Shape(PlatformState entry, PlatformValue? read)
    {
        if (read is null) return (Null(), "error");
        var level = read.Level is "ok" or "warn" or "error" ? read.Level : null;
        var raw = read.Value;
        JsonElement json;
        switch (entry.Widget)
        {
            case "number" or "meter":
                if (raw is null) { json = Null(); break; }
                double n;
                try { n = raw is IConvertible c ? c.ToDouble(CultureInfo.InvariantCulture) : double.NaN; } catch (Exception e) when (e is FormatException or InvalidCastException or OverflowException) { n = double.NaN; }
                if (double.IsNaN(n) || double.IsInfinity(n)) return (Null(), "error");
                json = JsonSerializer.SerializeToElement(entry.Decimals is { } d ? Math.Round(n, Math.Clamp(d, 0, 10)) : n);
                if (level is null && entry.ErrorAbove is { } limitError && n > limitError) level = "error";
                else if (level is null && entry.WarnAbove is { } limitWarn && n > limitWarn) level = "warn";
                break;
            case "bool":
                json = raw is bool b ? JsonSerializer.SerializeToElement(b) : Null();
                break;
            case "time":
                json = raw switch { DateTimeOffset t => JsonSerializer.SerializeToElement(Time(t)), DateTime t => JsonSerializer.SerializeToElement(Time(new DateTimeOffset(t.ToUniversalTime()))), string s => JsonSerializer.SerializeToElement(s), _ => Null() };
                break;
            default:      // text, status
                json = raw is null ? Null() : JsonSerializer.SerializeToElement(Cap(Convert.ToString(raw, CultureInfo.InvariantCulture) ?? ""));
                break;
        }
        return (json, level);
    }

    private static string Cap(string s) => s.Length > 500 ? s[..500] : s;

    private static JsonElement Null() => JsonSerializer.SerializeToElement<string?>(null);

    // ---- GET /api/connections ----

    private static async Task<IResult> ConnectionsAsync(HttpContext ctx)
    {
        var sp = ctx.RequestServices;
        var docs = sp.GetRequiredService<PlatformDocs>();
        var text = docs.TextsOf(ctx);
        if (Refused(ctx, text) is { } refused) return refused;
        var env = sp.GetRequiredService<PlatformEnv>();
        var options = sp.GetRequiredService<BaseAppOptions>();
        var keys = sp.GetRequiredService<HubKeyStore>();
        var ct = ctx.RequestAborted;
        var hub = await keys.GetAsync(ct);
        var ai = await keys.GetAiAsync(ct);
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteStartArray("uses");
            Use(w, "hub", hub.Complete, hub.Host);
            Use(w, "ai", ai.Complete, ai.Host, ai.Platform ? "platform" : ai.Own ? "own" : "hub");
            if (env.NotifyOn) Use(w, "notify", true, env.NotifyUrl!.Host, "platform");
            w.WriteEndArray();
            w.WriteStartArray("offers");
            foreach (var s in options.Connect?.Scopes ?? [])
            {
                w.WriteStartObject();
                w.WriteString("key", s.Key);
                w.WriteString("label", text.TryGet(s.TextKey, out var label) ? Encoding.UTF8.GetString(label) : s.Key);
                w.WriteEndObject();
            }
            foreach (var p in docs.Platform.Provides.Where(p => options.Connect?.Scopes.Any(s => s.Key == p) != true).Distinct(StringComparer.Ordinal)) { w.WriteStartObject(); w.WriteString("key", p); w.WriteEndObject(); }
            w.WriteEndArray();
            w.WriteStartObject("contributes");
            foreach (var (name, list) in docs.Platform.Contributes) { w.WriteStartArray(name); foreach (var item in list) w.WriteStringValue(item); w.WriteEndArray(); }
            w.WriteEndObject();
            w.WriteEndObject();
        }
        return Json(ms.ToArray());

        static void Use(Utf8JsonWriter w, string key, bool linked, string? host, string? via = null)
        {
            w.WriteStartObject();
            w.WriteString("key", key);
            w.WriteBoolean("linked", linked);
            if (linked && via is not null) w.WriteString("via", via);
            if (linked && host is not null) w.WriteString("host", host);
            w.WriteEndObject();
        }
    }

    // ---- GET and PUT /api/configure ----

    private static async Task<IResult> GetConfigureAsync(HttpContext ctx)
    {
        if (Refused(ctx, ctx.RequestServices.GetRequiredService<PlatformDocs>().TextsOf(ctx)) is { } refused) return refused;
        return Json(await ctx.RequestServices.GetRequiredService<PlatformConfig>().ValuesAsync(ctx.RequestAborted));
    }

    private static async Task<IResult> PutConfigureAsync(HttpContext ctx)
    {
        var text = ctx.RequestServices.GetRequiredService<PlatformDocs>().TextsOf(ctx);
        if (Refused(ctx, text) is { } refused) return refused;
        var config = ctx.RequestServices.GetRequiredService<PlatformConfig>();
        var ct = ctx.RequestAborted;
        if (ctx.Request.ContentLength > PlatformConfig.MaxBody) return Errors(StatusCodes.Status400BadRequest, new Dictionary<string, string> { ["body"] = TooBig.For(text.Language) });
        JsonElement body;
        try
        {
            using var ms = new MemoryStream();
            var buffer = new byte[8192];
            int n;
            while ((n = await ctx.Request.Body.ReadAsync(buffer, ct)) > 0)
            {
                if (ms.Length + n > PlatformConfig.MaxBody) return Errors(StatusCodes.Status400BadRequest, new Dictionary<string, string> { ["body"] = TooBig.For(text.Language) });
                ms.Write(buffer, 0, n);
            }
            using var doc = JsonDocument.Parse(ms.ToArray());
            body = doc.RootElement.Clone();
        }
        catch (JsonException) { return Errors(StatusCodes.Status400BadRequest, new Dictionary<string, string> { ["body"] = NotJson.For(text.Language) }); }
        var errors = await config.PutAsync(body, text.Language, ctx.ClientIp(), ct);
        return errors.Count > 0 ? Errors(StatusCodes.Status400BadRequest, errors) : Json(await config.ValuesAsync(ct));
    }

    // ---- POST /api/actions/{id} ----

    private static readonly MethodInfo RunTypedMethod = typeof(PlatformApi).GetMethod(nameof(RunTyped), BindingFlags.NonPublic | BindingFlags.Static)!;

    private static async Task<IResult> ActionAsync(HttpContext ctx, string id)
    {
        var sp = ctx.RequestServices;
        var docs = sp.GetRequiredService<PlatformDocs>();
        var text = docs.TextsOf(ctx);
        if (Refused(ctx, text) is { } refused) return refused;
        if (docs.Platform.Actions.FirstOrDefault(a => a.Id == id && a.Service is not null) is not { } action) return Refusal(StatusCodes.Status404NotFound, "not_found", NoSuch.For(text.Language));
        var log = sp.GetRequiredService<ILoggerFactory>().CreateLogger("Base.Platform");
        var lang = text.Language;
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
        budget.CancelAfter(TimeSpan.FromSeconds(30));
        var outcome = "failed";
        IResult answer;
        try
        {
            await using var call = new PlatformCall(sp, budget.Token, ctx.ClientIp());
            var service = sp.GetRequiredService(action.Service!);
            PlatformChecks.OutputOf(action.Service!, out var output);
            var run = (Task<(bool Ok, string? Message)>)RunTypedMethod.MakeGenericMethod(output).Invoke(null, [call, service])!;
            var (ok, said) = await run;
            outcome = ok ? "ok" : "failed";
            answer = ok ? ActionAnswer(StatusCodes.Status200OK, true, said ?? Done.For(lang)) : ActionAnswer(StatusCodes.Status409Conflict, false, said ?? Failed.For(lang));
        }
        catch (Exception e) when (e is not OperationCanceledException || !ctx.RequestAborted.IsCancellationRequested)
        {
            outcome = e is OperationCanceledException ? "timeout" : "failed";
            log.LogWarning("Platform action '{Id}' ended as {Outcome} ({Type}).", action.Id, outcome, e.GetType().Name);
            answer = ActionAnswer(StatusCodes.Status409Conflict, false, Failed.For(lang));
        }
        finally
        {
            // the line of the history is written whatever came of it, and a failure to write it never turns an action that was done into a 409 (the call may be over: no token of the request)
            try { await sp.GetRequiredService<AuditStore>().AddAsync(PlatformCall.CallerName, "platform.action", ctx.ClientIp(), action.Id + " " + outcome, CancellationToken.None); }
            catch (Exception e) { log.LogWarning("The history line of the platform action '{Id}' could not be written ({Type}).", action.Id, e.GetType().Name); }
        }
        return answer;
    }

    private static async Task<(bool Ok, string? Message)> RunTyped<TOut>(PlatformCall call, Service<None, TOut> service)
    {
        var result = await call.Run(service, default);
        if (!result.Ok) return (false, Cap(result.Error!.Message));
        return (true, result.Value is string s && s.Length > 0 ? Cap(s) : null);
    }

    private static IResult ActionAnswer(int status, bool ok, string message)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms)) { w.WriteStartObject(); w.WriteBoolean("ok", ok); w.WriteString("message", message); w.WriteEndObject(); }
        return Json(ms.ToArray(), status);
    }
}
