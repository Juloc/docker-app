using System.Collections.Concurrent;
using System.Text.Json;
using Base.Web;

namespace DockerApp;

/// <summary>One line of a log: when Docker wrote it, whether it came from the error stream, and the text (cut and cleaned by the filter).</summary>
public sealed record LogLine(string Time, bool Err, string Text);

/// <summary>What the page of a container shows of its log: the last lines, whether they are followed live, and a fixed code when the filter could not give them.</summary>
public sealed record LogsView(string? Error, IReadOnlyList<LogLine> Lines, bool Live)
{
    public static readonly LogsView None = new("not_read", [], false);
}

/// <summary>
/// The logs of the containers a person is looking at. While a container's page is open (a live stream is listening, or the page was asked for in the last minute) one follower holds the filter's <c>logs.follow</c> and keeps the last 200
/// lines in memory; a changed log tells the live page (<see cref="LiveNames.RegionLogs"/>). At most two followers run (the filter's own limit); a third page shows the last lines and no more. A follower with nobody listening ends by itself,
/// and nothing is written anywhere (DECISIONS 36).
/// </summary>
public sealed class LogFeed(FilterClient filter, LiveHub hub, TimeProvider time, ILogger<LogFeed> log) : IDisposable
{
    public const int Keep = 200, First = 100, MaxFollowers = 2;
    private static readonly TimeSpan Idle = TimeSpan.FromSeconds(60), Beat = TimeSpan.FromMilliseconds(500);

    private sealed class Feed(string name, bool trusted)
    {
        public readonly string Name = name;
        public readonly bool Trusted = trusted;
        public readonly object Gate = new();
        public readonly List<LogLine> Lines = [];
        public readonly CancellationTokenSource Stop = new();
        public long Touched;
        public bool Dirty, Fresh = true;
        public string? Error;
    }

    private readonly ConcurrentDictionary<string, Feed> _feeds = new();
    private readonly CancellationTokenSource _all = new();

    /// <summary>The last lines of a container's log. The first page asks the filter at once (so it is not empty); the follower that keeps it up to date is started when there is room.</summary>
    public async Task<LogsView> OpenAsync(string name, bool trusted, CancellationToken ct)
    {
        var key = Key(name, trusted);
        if (!_feeds.TryGetValue(key, out var feed))
        {
            var answer = await filter.LogsAsync(name, First, trusted, ct);
            if (!answer.Ok) return new LogsView(answer.Code, [], false);
            var first = ParseLines(answer.Data);
            feed = Start(name, trusted);
            if (feed is null) return new LogsView(null, first, false);
            lock (feed.Gate) if (feed.Lines.Count == 0) feed.Lines.AddRange(first);       // until the follower's own first lines come
        }
        Interlocked.Exchange(ref feed.Touched, time.GetUtcNow().UtcTicks);
        lock (feed.Gate) return new LogsView(feed.Error, [.. feed.Lines], true);
    }

    /// <summary>A feed of a person who may read protected logs is a feed of its own: what the filter gave to them is never shown to another.</summary>
    private static string Key(string name, bool trusted) => trusted ? name + "+" : name;

    private readonly object _cap = new();

    private Feed? Start(string name, bool trusted)
    {
        var feed = new Feed(name, trusted) { Touched = time.GetUtcNow().UtcTicks };
        lock (_cap)                                         // the count and the add are one step: two pages at once cannot both take the last place
        {
            var key = Key(name, trusted);
            if (_feeds.TryGetValue(key, out var other)) return other;
            if (_feeds.Count >= MaxFollowers) return null;
            _feeds[key] = feed;
        }
        _ = Task.Run(() => FollowAsync(feed));
        _ = Task.Run(() => WatchAsync(feed));
        return feed;
    }

    /// <summary>Holds the follow open; when it ends (the filter ends it after two minutes) it asks again, until the feed is stopped. The first lines of every follow replace the old ones.</summary>
    private async Task FollowAsync(Feed feed)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(feed.Stop.Token, _all.Token);
        try
        {
            while (!linked.IsCancellationRequested)
            {
                lock (feed.Gate) feed.Fresh = true;
                var began = time.GetTimestamp();
                var answer = await filter.FollowAsync(feed.Name, First, feed.Trusted, line => Add(feed, line), linked.Token);
                lock (feed.Gate) { feed.Error = answer.Ok ? null : answer.Code; feed.Dirty = true; }
                // a follow that ends at once (the container is stopped, the filter is away) is not asked for again in a tight loop
                if (!answer.Ok) await Task.Delay(TimeSpan.FromSeconds(10), linked.Token);
                else if (time.GetElapsedTime(began) < TimeSpan.FromSeconds(10)) await Task.Delay(TimeSpan.FromSeconds(5), linked.Token);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { log.LogWarning(e, "Following the log of a container failed"); }
        finally { _feeds.TryRemove(new KeyValuePair<string, Feed>(Key(feed.Name, feed.Trusted), feed)); feed.Stop.Cancel(); }
    }

    private static void Add(Feed feed, JsonElement line)
    {
        var parsed = ParseLine(line);
        if (parsed is null) return;
        lock (feed.Gate)
        {
            if (feed.Fresh) { feed.Lines.Clear(); feed.Fresh = false; }
            feed.Lines.Add(parsed);
            if (feed.Lines.Count > Keep) feed.Lines.RemoveRange(0, feed.Lines.Count - Keep);
            feed.Dirty = true;
        }
    }

    /// <summary>Tells the live page about new lines (at most twice a second) and stops the feed when nobody has looked or listened for a minute.</summary>
    private async Task WatchAsync(Feed feed)
    {
        try
        {
            using var timer = new PeriodicTimer(Beat);
            while (await timer.WaitForNextTickAsync(feed.Stop.Token))
            {
                bool dirty;
                lock (feed.Gate) { dirty = feed.Dirty; feed.Dirty = false; }
                if (dirty) hub.PublishRegion(LiveNames.LogsTopic(feed.Name), LiveNames.RegionLogs);
                var silent = time.GetUtcNow().UtcTicks - Interlocked.Read(ref feed.Touched) > Idle.Ticks;
                if (silent && hub.Subscribers(LiveNames.LogsTopic(feed.Name)) == 0) { feed.Stop.Cancel(); return; }
            }
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>The lines of a <c>logs</c> answer.</summary>
    public static List<LogLine> ParseLines(JsonElement data)
    {
        var lines = new List<LogLine>();
        if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty("lines", out var list) && list.ValueKind == JsonValueKind.Array)
            foreach (var l in list.EnumerateArray())
                if (ParseLine(l) is { } line) lines.Add(line);
        return lines;
    }

    /// <summary>One {t, s, m} line; null when it is not one. A wrong kind of field counts as empty, so nothing odd becomes markup (the page writes it as text).</summary>
    public static LogLine? ParseLine(JsonElement l)
    {
        if (l.ValueKind != JsonValueKind.Object) return null;
        string Text(string n) => l.TryGetProperty(n, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString()! : "";
        return new LogLine(Text("t"), Text("s") == "err", Text("m"));
    }

    public void Dispose() { _all.Cancel(); _all.Dispose(); }
}
