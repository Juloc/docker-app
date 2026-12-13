using System.Collections.Concurrent;
using Base.Web;
using DockerApp.Docker;
using DockerApp.Machine;

namespace DockerApp;

/// <summary>One line of a log: when Docker wrote it, whether it came from the error stream, and the text (cut and cleaned when it was read).</summary>
public sealed record LogLine(string Time, bool Err, string Text);

/// <summary>What the page of a container shows of its log: the last lines, whether they are followed live, and a fixed code when Docker could not give them.</summary>
public sealed record LogsView(string? Error, IReadOnlyList<LogLine> Lines, bool Live)
{
    public static readonly LogsView None = new("not_read", [], false);
}

/// <summary>
/// The logs of the containers a person is looking at. While a container's page is open (a live stream is listening, or the page was asked for in the last minute) one follower follows the log and keeps the last 200
/// lines in memory; each new line is published as the event <c>log</c> on the container's topic (<see cref="LogEvents"/>, base decision 447), so a page that follows it appends the line. At most two followers run (the same limit as before: Docker is asked for two live streams at most); a third page shows the last lines and no more. A follower with nobody listening ends by itself,
/// and nothing is written anywhere (DECISIONS 36).
/// </summary>
public sealed class LogFeed(DockerAccess docker, LiveHub hub, TimeProvider time, ILogger<LogFeed> log) : IDisposable
{
    public const int Keep = 200, First = 100, MaxFollowers = 2;
    private static readonly TimeSpan Idle = TimeSpan.FromSeconds(60), Beat = TimeSpan.FromSeconds(5);

    private sealed class Feed(string name, bool trusted)
    {
        public readonly string Name = name;
        public readonly bool Trusted = trusted;
        public readonly object Gate = new();
        public readonly List<LogLine> Lines = [];
        public readonly CancellationTokenSource Stop = new();
        public long Touched;
        public bool Fresh = true;
        public string Published = "";               // the time of the last line sent to the live pages; only followed by the one follower of the feed
        public string? Error;
    }

    private readonly ConcurrentDictionary<string, Feed> _feeds = new();
    private readonly CancellationTokenSource _all = new();

    /// <summary>The last lines of a container's log. The first page asks Docker at once (so it is not empty); the follower that keeps it up to date is started when there is room.</summary>
    public async Task<LogsView> OpenAsync(string name, bool trusted, CancellationToken ct)
    {
        var key = Key(name, trusted);
        if (!_feeds.TryGetValue(key, out var feed))
        {
            var answer = await docker.LogsAsync(name, First, trusted, ct);
            if (!answer.Ok) return new LogsView(answer.Code, [], false);
            var first = answer.Value!.Lines;
            feed = Start(name, trusted);
            if (feed is null) return new LogsView(null, first, false);
            lock (feed.Gate) if (feed.Lines.Count == 0) feed.Lines.AddRange(first);       // until the follower's own first lines come
        }
        Interlocked.Exchange(ref feed.Touched, time.GetUtcNow().UtcTicks);
        lock (feed.Gate) return new LogsView(feed.Error, [.. feed.Lines], true);
    }

    /// <summary>
    /// The last lines of several containers as one log (decision 90): each is asked once and merged by time (<see cref="LogMerge"/>), nothing is followed, so it takes none of the two followers. A container Docker will not give
    /// (gone, protected for this person) is left out; when none can be read the answer is the first one's code, and any other failure (busy) is the answer for the whole view.
    /// </summary>
    public async Task<LogsView> MergedAsync(IReadOnlyList<string> names, bool trusted, CancellationToken ct)
    {
        var answers = await Task.WhenAll(names.Select(async n => (Name: n, Answer: await docker.LogsAsync(n, First, trusted, ct))));
        // a container that is gone or protected is left out; any other failure (busy above all: the log reads are limited) is not a missing container, so the view says so instead of showing a log with a part silently missing
        if (answers.Where(a => !a.Answer.Ok && a.Answer.Code is not ("not_found" or "protected")).Select(a => a.Answer.Code).FirstOrDefault() is { } failure)
            return new LogsView(failure, [], false);
        var read = answers.Where(a => a.Answer.Ok).ToList();
        if (read.Count == 0) return new LogsView(answers.Length == 0 ? "not_found" : answers[0].Answer.Code, [], false);
        return new LogsView(null, LogMerge.Merge(read.Select(a => (a.Name, a.Answer.Value!.Lines))), false);
    }

    /// <summary>A feed of a person who may read protected logs is a feed of its own: what Docker gave to them is never shown to another.</summary>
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

    /// <summary>Holds the follow open; when it ends (Docker is asked for two minutes at a time) it asks again, until the feed is stopped. The first lines of every follow replace the old ones.</summary>
    private async Task FollowAsync(Feed feed)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(feed.Stop.Token, _all.Token);
        try
        {
            while (!linked.IsCancellationRequested)
            {
                lock (feed.Gate) feed.Fresh = true;
                var began = time.GetTimestamp();
                var answer = await docker.FollowAsync(feed.Name, First, feed.Trusted, line => Add(feed, line), linked.Token);
                lock (feed.Gate) feed.Error = answer.Ok ? null : answer.Code;
                // a follow that ends at once (the container is stopped, Docker is away) is not asked for again in a tight loop
                if (!answer.Ok) await Task.Delay(TimeSpan.FromSeconds(10), linked.Token);
                else if (time.GetElapsedTime(began) < TimeSpan.FromSeconds(10)) await Task.Delay(TimeSpan.FromSeconds(5), linked.Token);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { log.LogWarning(e, "Following the log of a container failed"); }
        finally { _feeds.TryRemove(new KeyValuePair<string, Feed>(Key(feed.Name, feed.Trusted), feed)); feed.Stop.Cancel(); }
    }

    private void Add(Feed feed, LogLine parsed)
    {
        lock (feed.Gate)
        {
            if (feed.Fresh) { feed.Lines.Clear(); feed.Fresh = false; }
            feed.Lines.Add(parsed);
            if (feed.Lines.Count > Keep) feed.Lines.RemoveRange(0, feed.Lines.Count - Keep);
        }
        // a follow that starts again repeats the last lines (Docker's tail): only a line newer than the last one sent goes out, so a page never gets one twice. Docker's time has a fixed width, so the text order is the time order.
        if (parsed.Time.Length > 0 && string.CompareOrdinal(parsed.Time, feed.Published) <= 0) return;
        if (parsed.Time.Length > 0) feed.Published = parsed.Time;
        // base decision 448: the time goes as a moment, the page shows it in the person's zone
        if (DateTimeOffset.TryParse(parsed.Time, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var at)) hub.PublishLog(LiveNames.LogsTopic(feed.Name, feed.Trusted), parsed.Text, at, LogEvents.Level(parsed));
        else hub.PublishLog(LiveNames.LogsTopic(feed.Name, feed.Trusted), parsed.Text, null, LogEvents.Level(parsed));
    }

    /// <summary>Stops the feed when nobody has looked or listened for a minute.</summary>
    private async Task WatchAsync(Feed feed)
    {
        try
        {
            using var timer = new PeriodicTimer(Beat);
            while (await timer.WaitForNextTickAsync(feed.Stop.Token))
            {
                var silent = time.GetUtcNow().UtcTicks - Interlocked.Read(ref feed.Touched) > Idle.Ticks;
                if (silent && hub.Subscribers(LiveNames.LogsTopic(feed.Name, feed.Trusted)) == 0) { feed.Stop.Cancel(); return; }
            }
        }
        catch (OperationCanceledException) { }
    }

    public void Dispose() { _all.Cancel(); _all.Dispose(); }
}
