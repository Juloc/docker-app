namespace Base.Service;

/// <summary>A write service committed: which one, and for whom it ran (null for a public service).</summary>
public readonly record struct WriteDone(Type Service, Guid? UserId);

/// <summary>
/// "After a successful write" (1.0 step 7d): the framework tells it, after the commit and never for a refused or rolled-back call, that a write service ran. An app's live stream waits on it to push "something changed" to whoever watches. It lives
/// in this process only: a handler is called on the thread that committed, so it must be quick and never throw (it only hands the news on, see <c>LiveHub</c>). With more than one server instance a write on one is not seen by the stream on another; the way
/// across is the database's own <c>NOTIFY</c> sent after the commit and a <c>LISTEN</c> in every instance that calls <see cref="Publish"/> here; that is not built, because the base has one instance (OPS).
/// </summary>
public sealed class WriteNotifier
{
    private Action<WriteDone>[] _handlers = [];
    private readonly object _gate = new();

    /// <summary>Calls <paramref name="handler"/> after every committed write until the returned object is disposed.</summary>
    public IDisposable Subscribe(Action<WriteDone> handler)
    {
        lock (_gate) _handlers = [.. _handlers, handler];
        return new Off(this, handler);
    }

    public void Publish(WriteDone done)
    {
        foreach (var h in Volatile.Read(ref _handlers))
        {
            try { h(done); }
            catch { /* a handler that fails must never fail the write that already committed */ }
        }
    }

    private sealed class Off(WriteNotifier owner, Action<WriteDone> handler) : IDisposable
    {
        public void Dispose()
        {
            lock (owner._gate) owner._handlers = [.. owner._handlers.Where(h => h != handler)];
        }
    }
}
