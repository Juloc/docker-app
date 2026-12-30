using System.Text;
using System.Threading.Channels;
using Base.Core;
using Base.Service;
using Microsoft.AspNetCore.Routing;

namespace Base.Web;

/// <summary>One event of a live stream: a name (<c>changed</c>) and a text the page defines (often JSON).</summary>
public readonly record struct LiveEvent(string Name, string Data);

/// <summary>What a stream holds while it waits; disposing it ends the wait and frees its room.</summary>
public sealed class LiveSubscription : IDisposable
{
    private readonly Action _off;
    internal LiveSubscription(Channel<LiveEvent> channel, Action off) { Reader = channel.Reader; _off = off; }
    public ChannelReader<LiveEvent> Reader { get; }
    public void Dispose() => _off();
}

/// <summary>
/// The live channel of the server (1.0 step 7d): topics in this process, which a stream subscribes to and a write or a job publishes to. A subscriber keeps at most <see cref="Backlog"/> events; when a slow reader falls behind the OLDEST are dropped,
/// so a publisher never waits and never grows memory. In this process only; with several instances the news must cross by the database's <c>NOTIFY</c> (see <see cref="WriteNotifier"/>), which is not built.
/// </summary>
public sealed class LiveHub
{
    public const int Backlog = 64;
    private readonly Dictionary<string, List<Channel<LiveEvent>>> _topics = [];
    private readonly object _gate = new();

    private static bool Plain(string name) => name.Length is > 0 and <= 40 && name.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '.' or '_' or '-');

    public void Publish(string topic, string name, string data = "")
    {
        if (!Plain(name)) throw new ArgumentException("An event name is 1 to 40 characters of a-z, 0-9, dot, dash, underscore.", nameof(name));
        Channel<LiveEvent>[] targets;
        lock (_gate) targets = _topics.TryGetValue(topic, out var list) ? [.. list] : [];
        foreach (var t in targets) t.Writer.TryWrite(new LiveEvent(name, data));
    }

    /// <summary>Tells the streams of a topic that a region of the page changed (<see cref="Base.Ui.LiveRegion"/>): the event <c>region</c> with the region's name; the region asks its part again.</summary>
    public void PublishRegion(string topic, string region)
    {
        if (!Base.Ui.LiveRegion.IsName(region)) throw new ArgumentException("A region name is 1 to 40 characters of a-z, 0-9, dot, dash, underscore.", nameof(region));
        Publish(topic, Base.Ui.LiveRegion.EventName, region);
    }

    /// <summary>
    /// Tells the streams of a topic that a cell of a live table changed (<see cref="Base.Ui.TableLive{TRow}"/>, decision 446): the event <c>cell</c> with <c>{row, col, text, state}</c>. <paramref name="text"/> is the cell's new words in the
    /// person's language (encoded where the script puts them: as text); <paramref name="state"/> (ok, warn, blocked, hidden, waiting) makes the cell a state tag with those words; null leaves it plain text.
    /// </summary>
    public void PublishCell(string topic, string row, string col, string text, string? state = null, string? icon = null)
    {
        if (icon is not null && (state is null || !Base.Ui.LiveRegion.IsName(icon))) throw new ArgumentException("An icon is a name of the icon file (a-z, 0-9, dash), and only with a state.", nameof(icon));
        if (!Base.Ui.LiveRegion.IsName(col)) throw new ArgumentException("A live key is 1 to 40 characters of a-z, 0-9, dot, dash, underscore.", nameof(col));
        if (state is not null && state is not ("ok" or "warn" or "blocked" or "hidden" or "waiting")) throw new ArgumentException("A state is ok, warn, blocked, hidden or waiting.", nameof(state));
        var data = System.Text.Json.JsonSerializer.Serialize(new CellEvent(row, col, text, state, icon), CellJson);
        Publish(topic, "cell", data);
    }

    /// <summary>
    /// Tells the streams of a topic the mark of the list a live table is part of (<see cref="Base.Ui.TableLive{TRow}"/>, decision 838): the event <c>rows</c> with <see cref="Base.Ui.TableRows.Mark"/> of the ids, never an id. A table whose
    /// page was written with another mark shows its "The list has changed." notice with a link that reloads; the same mark hides it again. Publish with the same list the page counts (<c>TableLive.AllIds</c>); if people see different lists,
    /// use one topic per person or per right.
    /// </summary>
    public void PublishRows(string topic, IEnumerable<string> ids) => Publish(topic, "rows", Base.Ui.TableRows.Mark(ids));

    /// <summary>
    /// Appends a line to the live logs of a topic (<see cref="Base.Ui.LiveLog"/>, decision 447): the event <c>log</c> with <c>{t, text, level}</c>. <paramref name="time"/> is shown as it is (the app writes it in the person's zone, or null);
    /// <paramref name="level"/> is debug, info, warn or error. The script puts every value in as text.
    /// </summary>
    public void PublishLog(string topic, string text, string? time = null, string level = "info")
    {
        if (level is not ("debug" or "info" or "warn" or "error")) throw new ArgumentException("A level is debug, info, warn or error.", nameof(level));
        Publish(topic, "log", System.Text.Json.JsonSerializer.Serialize(new LogEvent(time, null, text, level), CellJson));
    }

    /// <summary>
    /// The same with the moment of the line instead of a written time (decision 448): the stream is shared by people in different zones, so the event carries the moment (<c>at</c>, ISO 8601 in UTC) and each person's log writes it as
    /// hours, minutes and seconds in that person's zone (the zone the page was written in, <c>data-zone</c> of the log).
    /// </summary>
    public void PublishLog(string topic, string text, DateTimeOffset at, string level = "info")
    {
        if (level is not ("debug" or "info" or "warn" or "error")) throw new ArgumentException("A level is debug, info, warn or error.", nameof(level));
        Publish(topic, "log", System.Text.Json.JsonSerializer.Serialize(new LogEvent(null, at.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture), text, level), CellJson));
    }

    private sealed record LogEvent(string? t, string? at, string text, string level);
    private sealed record CellEvent(string row, string col, string text, string? state, string? icon);
    private static readonly System.Text.Json.JsonSerializerOptions CellJson = new() { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

    public LiveSubscription Subscribe(string topic)
    {
        var channel = Channel.CreateBounded<LiveEvent>(new BoundedChannelOptions(Backlog) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
        lock (_gate)
        {
            if (!_topics.TryGetValue(topic, out var list)) _topics[topic] = list = [];
            list.Add(channel);
        }
        return new LiveSubscription(channel, () =>
        {
            lock (_gate)
            {
                if (_topics.TryGetValue(topic, out var list) && list.Remove(channel) && list.Count == 0) _topics.Remove(topic);
            }
            channel.Writer.TryComplete();
        });
    }

    /// <summary>The names of the topics that have a subscriber now and start with <paramref name="prefix"/> (the activity ring tells every person who is connected).</summary>
    public string[] TopicsStartingWith(string prefix) { lock (_gate) return [.. _topics.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal))]; }

    /// <summary>How many subscribers a topic has (for tests and the page of performance).</summary>
    public int Subscribers(string topic) { lock (_gate) return _topics.TryGetValue(topic, out var l) ? l.Count : 0; }
}

/// <summary>How a live stream behaves; the defaults are the ones to keep, and a test shortens the times.</summary>
public sealed record LiveOptions
{
    /// <summary>A comment line every so often keeps a proxy from closing a quiet stream.</summary>
    public TimeSpan Heartbeat { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>A stream ends after this long and the browser reconnects, so the session is looked at again (a person who was blocked or signed out is not kept for ever).</summary>
    public TimeSpan MaxAge { get; init; } = TimeSpan.FromMinutes(15);

    /// <summary>Open streams one person may have; one more is refused with 429. A page keeps one stream for the bell and one or two of its own, so four were two tabs (K12) and twelve about five. A desk page shares its streams with its windows and a window opens no bell (stream.js, Notify.js), but a person has a desk, a few tabs and apps of another origin, which cannot share: twenty-four leaves room for them; the 429 carries Retry-After and the client backs off.</summary>
    public int PerPerson { get; init; } = 24;
}

/// <summary>The streams the host maps, and how many each person has open. One list, so a test can compare it with the endpoints the host really maps (SEC-03).</summary>
public sealed class LiveStreams
{
    private readonly Dictionary<Guid, int> _open = [];
    private readonly List<(string Method, string Path)> _mapped = [];

    public IReadOnlyList<(string Method, string Path)> Mapped { get { lock (_open) return [.. _mapped]; } }

    internal void Add(string path) { lock (_open) _mapped.Add(("GET", path)); }

    public int Open(Guid person) { lock (_open) return _open.GetValueOrDefault(person); }

    internal bool TryOpen(Guid person, int max)
    {
        lock (_open)
        {
            var n = _open.GetValueOrDefault(person);
            if (n >= max) return false;
            _open[person] = n + 1;
            return true;
        }
    }

    internal void Close(Guid person)
    {
        lock (_open)
        {
            var n = _open.GetValueOrDefault(person) - 1;
            if (n <= 0) _open.Remove(person); else _open[person] = n;
        }
    }
}

/// <summary>
/// A value of a stream's address the app declares: a route value (<c>{name}</c> in the path) or a query value, with the check that decides what it may be. The topic of a stream is made of such values, never of free text: a value that is not
/// allowed answers 404 and nothing is subscribed. The check must be a closed list or an exact shape (<see cref="OneOf"/>, <see cref="Id"/>, or <see cref="Check"/> with a function that looks the value up among what the app has); a value is at most 100 characters.
/// </summary>
public sealed record LiveValue(string Name, Func<string, bool> Allowed, bool Optional)
{
    public const int MaxLength = 100;

    /// <summary>One of a closed list of words (a filter). A query value that is missing is empty (no filter) unless <paramref name="optional"/> is false.</summary>
    public static LiveValue OneOf(string name, string[] allowed, bool optional = true) => new(name, v => Array.IndexOf(allowed, v) >= 0, optional);

    /// <summary>An id in its canonical form (a thing of the app).</summary>
    public static LiveValue Id(string name, bool optional = true) => new(name, v => Guid.TryParseExact(v, "D", out _), optional);

    /// <summary>Any value the function allows (look it up among what the app has: a host it knows, a name from its list).</summary>
    public static LiveValue Check(string name, Func<string, bool> allowed, bool optional = true) => new(name, allowed, optional);
}

/// <summary>What the topic of a stream is made from: who asks, the language of the answer, and the checked values of the address by name (a query value that was not sent is empty).</summary>
/// <param name="Language">The language the person is answered in, resolved as a page resolves it (<c>de</c> or <c>en</c>; a person with <c>system</c> gets the one their browser asks for).</param>
public sealed record LiveCall(Caller Caller, string Language, IReadOnlyDictionary<string, string> Values)
{
    public string this[string name] => Values.TryGetValue(name, out var v) ? v : "";
}

public static class LiveChannel
{
    /// <summary>
    /// Maps a server-sent event stream (<c>GET path</c>) guarded as a page is: a session, the permission, the same-origin fetch; the answer is <c>text/event-stream</c>, never kept (<c>no-store</c>), with a heartbeat. The request's read connection
    /// is given back BEFORE the stream waits (a stream must not hold it, design 1.0 risk 10), a person has at most <see cref="LiveOptions.PerPerson"/> streams (429 beyond), a stream looks at its session once a heartbeat and ends when the session ended, and it ends after <see cref="LiveOptions.MaxAge"/> anyway. <paramref name="topic"/> names the topic of a caller (<c>"items:" + caller.UserId</c>); what it publishes to is the app's own (<see cref="LiveHub.Publish"/>, a <see cref="WriteNotifier"/> handler).
    /// The path is on the one list a test compares (<see cref="LiveStreams.Mapped"/>); keep it under <c>/api/live/</c>.
    /// </summary>
    public static IEndpointRouteBuilder MapLiveStream(this IEndpointRouteBuilder endpoints, string path, string permission, Func<Caller, string> topic) =>
        endpoints.MapLiveStream(path, permission, call => topic(call.Caller), []);

    /// <summary>
    /// The same, with the topic made from the request: the caller, the language the person is answered in (as a page resolves it) and the <paramref name="values"/> the app declares, each checked (<see cref="LiveValue"/>): a stream per filter or per
    /// thing (<c>/api/live/feed/{host}</c> with <c>LiveValue.Check("host", known)</c>, or <c>?level=</c> with <c>LiveValue.OneOf</c>). A name in <c>{braces}</c> of the path is a route value and must be declared; a declared name that is not in the path is a query
    /// value. A value that fails its check, or a required one that is missing, answers 404 (after the session and the permission are looked at, so nobody learns the values from outside). Still on the one list <see cref="LiveStreams.Mapped"/> with its pattern.
    /// </summary>
    public static IEndpointRouteBuilder MapLiveStream(this IEndpointRouteBuilder endpoints, string path, string permission, Func<LiveCall, string> topic, LiveValue[] values)
    {
        if (!path.StartsWith("/api/live/", StringComparison.Ordinal)) throw new ArgumentException("A live stream lies under /api/live/.", nameof(path));
        var routeNames = new List<string>();
        foreach (var segment in path.Split('/'))
        {
            if (!segment.StartsWith('{')) continue;
            var name = segment.Trim('{', '}');
            if (!segment.EndsWith('}') || name.Length == 0 || name.Contains('*') || name.Contains(':') || name.Contains('?')) throw new ArgumentException($"The route value '{segment}' must be a plain {{name}}.", nameof(path));
            if (!values.Any(v => v.Name == name)) throw new ArgumentException($"The route value '{{{name}}}' of the stream has no declared LiveValue.", nameof(path));
            routeNames.Add(name);
        }
        if (values.Select(v => v.Name).Distinct().Count() != values.Length) throw new ArgumentException("A value is declared twice.", nameof(values));
        var textCatalog = endpoints.ServiceProvider.GetRequiredService<Base.Ui.TextCatalog>();
        var sp = endpoints.ServiceProvider;
        var hub = sp.GetRequiredService<LiveHub>();
        var streams = sp.GetRequiredService<LiveStreams>();
        var options = sp.GetService<LiveOptions>() ?? new LiveOptions();
        var app = sp.GetRequiredService<AppId>();
        streams.Add(path);
        endpoints.MapGroup("").WithMetadata(Base.Ui.BaseEndpoint.Mark).MapGet(path, async (HttpContext ctx) =>
        {
            Base.Service.SecurityHeaders.Apply(ctx);
            var request = ctx.Request;
            var ct = ctx.RequestAborted;
            if (!RequestChecks.FetchSiteOk(request)) { await HttpErrors.WriteAsync(ctx, Error.Forbidden("request.refused", "Request refused.")); return; }
            var scope = ctx.RequestServices.GetRequiredService<RequestScope>();
            scope.Enter();
            var caller = await scope.ResolveCallerAsync(Cookies.ReadSession(app, request).Value, ct);
            if (caller is null) { await HttpErrors.WriteAsync(ctx, Error.Unauthorized()); return; }
            if (!scope.Allows(permission)) { await HttpErrors.WriteAsync(ctx, Error.Forbidden()); return; }
            // the values of the address: each declared one is checked; a value that is not one of the app's is no such stream
            var read = new Dictionary<string, string>(values.Length);
            foreach (var v in values)
            {
                if (!routeNames.Contains(v.Name) && request.Query.TryGetValue(v.Name, out var many) && many.Count > 1) { await HttpErrors.WriteAsync(ctx, Error.NotFound()); return; }          // a name sent twice is not one value
                string? raw = routeNames.Contains(v.Name) ? Convert.ToString(request.RouteValues[v.Name], System.Globalization.CultureInfo.InvariantCulture) : request.Query.TryGetValue(v.Name, out var q) && q.Count == 1 ? q[0] : null;
                if (string.IsNullOrEmpty(raw))
                {
                    if (!v.Optional || routeNames.Contains(v.Name)) { await HttpErrors.WriteAsync(ctx, Error.NotFound()); return; }
                    raw = "";
                }
                else if (raw.Length > LiveValue.MaxLength || !v.Allowed(raw)) { await HttpErrors.WriteAsync(ctx, Error.NotFound()); return; }
                read[v.Name] = raw;
            }
            var language = textCatalog.For(caller.Language, request.Headers.AcceptLanguage).Language;
            var call = new LiveCall(caller, language, read);
            await scope.Sql.ReleaseAsync();          // the stream waits for a long time: it holds no connection while it does
            if (!streams.TryOpen(caller.UserId, options.PerPerson)) { await HttpErrors.WriteAsync(ctx, Error.TooMany(5)); return; }
            try
            {
                using var sub = hub.Subscribe(topic(call));
                var response = ctx.Response;
                response.StatusCode = StatusCodes.Status200OK;
                response.ContentType = "text/event-stream; charset=utf-8";
                response.Headers.CacheControl = "no-store";
                response.Headers["X-Accel-Buffering"] = "no";            // a proxy in front must not hold the events back
                await WriteAsync(response, ": ready\n\n", ct);
                using var age = CancellationTokenSource.CreateLinkedTokenSource(ct);
                age.CancelAfter(options.MaxAge);
                // the session is looked at again once a heartbeat, also while events keep coming (as a stream of a service does): a person whose session ended is not told anything more
                var looked = System.Diagnostics.Stopwatch.GetTimestamp();
                async ValueTask<bool> HoldsAsync()
                {
                    if (System.Diagnostics.Stopwatch.GetElapsedTime(looked) < options.Heartbeat) return true;
                    looked = System.Diagnostics.Stopwatch.GetTimestamp();
                    return await scope.CallerStillHoldsAsync(age.Token);
                }
                try
                {
                    while (!age.IsCancellationRequested)
                    {
                        using var beat = CancellationTokenSource.CreateLinkedTokenSource(age.Token);
                        beat.CancelAfter(options.Heartbeat);
                        try
                        {
                            if (!await sub.Reader.WaitToReadAsync(beat.Token) || !await HoldsAsync()) break;
                            while (sub.Reader.TryRead(out var e)) await WriteAsync(response, Frame(e), ct);
                        }
                        catch (OperationCanceledException) when (beat.IsCancellationRequested && !age.IsCancellationRequested)
                        {
                            if (!await HoldsAsync()) break;
                            await WriteAsync(response, ": ping\n\n", ct);
                        }
                    }
                }
                catch (OperationCanceledException) { /* the person left, or the stream is old: the browser reconnects */ }
            }
            finally { streams.Close(caller.UserId); }
        }).ExcludeFromDescription();
        return endpoints;
    }

    private static async Task WriteAsync(HttpResponse response, string text, CancellationToken ct)
    {
        await response.WriteAsync(text, Encoding.UTF8, ct);
        await response.Body.FlushAsync(ct);
    }

    /// <summary>The wire form of one event: its name, and its data one <c>data:</c> line per line of text (a line break in data must not end the event).</summary>
    internal static string Frame(LiveEvent e)
    {
        var b = new StringBuilder("event: ").Append(e.Name).Append('\n');
        foreach (var line in e.Data.Split('\n')) b.Append("data: ").Append(line.TrimEnd('\r')).Append('\n');
        return b.Append('\n').ToString();
    }
}
