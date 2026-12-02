using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Base.Service;

/// <summary>A request of a signed-in person that has been answered: who, and where from.</summary>
public readonly record struct PersonRequest(Guid UserId, ClientInfo Client);

/// <summary>
/// The hook "after a request of a signed-in person" (for what an app records about activity, such as a last-seen time): it runs after the answer has gone out and can never slow or fail the request.
/// How it is kept away from the request: <see cref="Publish"/> only puts the news into a small bounded queue (no await, no trip, no lock held long; a full queue refuses the news (TryWrite is false) and it is counted in <see cref="Dropped"/>, an overloaded
/// handler never grows the memory), and a background loop of the host (<see cref="PersonRequestPump"/>) hands the queue to the handlers one after the other, each with its own time limit and its own try, so a handler that throws or hangs only
/// loses its own news. A handler gets the person and the client, never the request's scope or connection: it uses connections of its own, so it adds nothing to the request's trips. It lives in this process only.
/// </summary>
public sealed class PersonRequestNotifier
{
    /// <summary>The longest a handler may take for one piece of news before it is given up (its work is abandoned, the next news goes on).</summary>
    public static readonly TimeSpan HandlerLimit = TimeSpan.FromSeconds(5);

    private readonly Channel<PersonRequest> _queue = Channel.CreateBounded<PersonRequest>(new BoundedChannelOptions(512) { FullMode = BoundedChannelFullMode.Wait, SingleReader = true });
    private Func<PersonRequest, ValueTask>[] _handlers = [];
    private readonly object _gate = new();
    private long _dropped, _failed;

    /// <summary>News that was dropped because the queue was full (the handlers were slower than the requests).</summary>
    public long Dropped => Interlocked.Read(ref _dropped);

    /// <summary>News a handler failed on (it threw or ran over its limit).</summary>
    public long Failed => Interlocked.Read(ref _failed);

    /// <summary>Calls <paramref name="handler"/> for every request of a signed-in person until the returned object is disposed.</summary>
    public IDisposable Subscribe(Func<PersonRequest, ValueTask> handler)
    {
        lock (_gate) _handlers = [.. _handlers, handler];
        return new Off(this, handler);
    }

    /// <summary>Hands the news on without waiting. Never throws; with no handler nothing is queued.</summary>
    public void Publish(PersonRequest request)
    {
        if (Volatile.Read(ref _handlers).Length == 0) return;
        if (!_queue.Writer.TryWrite(request)) Interlocked.Increment(ref _dropped);
    }

    /// <summary>The loop that hands the queue to the handlers; runs until <paramref name="stop"/>.</summary>
    public async Task RunAsync(CancellationToken stop, ILogger? log = null, TimeSpan? limit = null)
    {
        try
        {
            await foreach (var news in _queue.Reader.ReadAllAsync(stop))
            {
                foreach (var handler in Volatile.Read(ref _handlers))
                {
                    try { await handler(news).AsTask().WaitAsync(limit ?? HandlerLimit, stop); }
                    catch (OperationCanceledException) when (stop.IsCancellationRequested) { return; }
                    catch (Exception e)
                    {
                        Interlocked.Increment(ref _failed);
                        log?.LogWarning(e, "A handler of the requests of signed-in persons failed; the request it was told about is not affected.");
                    }
                }
            }
        }
        catch (OperationCanceledException) { /* the host is stopping */ }
    }

    private sealed class Off(PersonRequestNotifier owner, Func<PersonRequest, ValueTask> handler) : IDisposable
    {
        public void Dispose()
        {
            lock (owner._gate) owner._handlers = [.. owner._handlers.Where(h => h != handler)];
        }
    }
}

/// <summary>Runs <see cref="PersonRequestNotifier.RunAsync"/> in the host (registered by <c>AddServices</c>).</summary>
public sealed class PersonRequestPump(PersonRequestNotifier notifier, ILogger<PersonRequestPump> log) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => notifier.RunAsync(stoppingToken, log);
}
