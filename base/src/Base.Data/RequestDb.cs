using System.Diagnostics;
using System.Runtime.CompilerServices;
using Npgsql;

namespace Base.Data;

/// <summary>
/// What one request asked of the database through connections the framework did not open itself: a service declared <c>Execute</c> that opens its own
/// connection (an app wrapping its 0.x stores does), or any code that takes a connection from the base's data sources while a request runs (PERF-02). Counted by
/// <see cref="RequestDb"/>; read by <c>RequestScope</c> and told in <c>X-Base-Counts</c>.
/// </summary>
public sealed class DbCounter
{
    private readonly HashSet<NpgsqlConnection> _seen = [];
    private int _trips, _statements, _anonymous;

    /// <summary>Connections other than the request's read connection and the write transactions, that ran at least one statement.</summary>
    public int Connections { get { lock (_seen) return _seen.Count + _anonymous; } }

    /// <summary>Sends to the server on those connections: one per command and one per batch (a transaction's own commit and rollback are not counted, they are no command).</summary>
    public int Trips => Volatile.Read(ref _trips);

    public int Statements => Volatile.Read(ref _statements);

    internal void Add(NpgsqlConnection? connection, int statements)
    {
        // a command made by the data source itself (<c>source.CreateCommand</c>, the one-shot helpers of <see cref="Db"/>) takes and gives back its own connection and shows none: it counts as one
        if (connection is not null) lock (_seen) _seen.Add(connection);
        else Interlocked.Increment(ref _anonymous);
        Interlocked.Increment(ref _trips);
        Interlocked.Add(ref _statements, statements);
    }
}

/// <summary>
/// Counts every statement a request runs on a connection from the base's data sources, in every pool (the write source and the read source), whoever opened it.
/// The hook is the command and batch filter of Npgsql's tracing, which the driver calls in the caller's own context for every command; a listener
/// that samples nothing makes the driver ask the filter without making a span of its own. The filter always answers "yes", so an app's own tracing keeps all its spans.
/// A request is the <see cref="DbCounter"/> that is current in the async flow; work outside a request (start, background) has none and is not counted. The read connection of the
/// request and the write transactions are counted by <see cref="SqlScope"/> and <see cref="SqlTx"/> (they mark their connection as their own, so nothing is counted twice).
/// </summary>
public static class RequestDb
{
    private static readonly AsyncLocal<DbCounter?> CurrentCounter = new();
    private static readonly ConditionalWeakTable<NpgsqlConnection, object> Own = new();
    private static readonly object Mark = new();
    private static readonly Lazy<ActivityListener> Listener = new(() =>
    {
        var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Npgsql",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.None,
        };
        ActivitySource.AddActivityListener(listener);
        return listener;
    });

    /// <summary>The counter of the request this flow belongs to; null outside a request.</summary>
    public static DbCounter? Current => CurrentCounter.Value;

    /// <summary>From here on, in this flow and the ones it starts, the statements of foreign connections go to <paramref name="counter"/>. Returns what was current before (null for none).</summary>
    public static DbCounter? Enter(DbCounter? counter)
    {
        var before = CurrentCounter.Value;
        CurrentCounter.Value = counter;
        return before;
    }

    internal static void MarkOwn(NpgsqlConnection connection) => Own.TryAdd(connection, Mark);

    /// <summary>Puts the hook into the data source being built. The listener is made once for the process.</summary>
    internal static void Install(NpgsqlDataSourceBuilder builder)
    {
        _ = Listener.Value;
        builder.ConfigureTracing(t => t
            .ConfigureCommandFilter(c => { Count(ConnectionOf(() => c.Connection), 1); return true; })
            .ConfigureBatchFilter(b => { Count(ConnectionOf(() => b.Connection), b.BatchCommands.Count); return true; }));
    }

    private static NpgsqlConnection? ConnectionOf(Func<NpgsqlConnection?> get)
    {
        try { return get(); }
        catch (NotSupportedException) { return null; }      // made by a data source: "connection access is not supported"
    }

    private static void Count(NpgsqlConnection? connection, int statements)
    {
        if (CurrentCounter.Value is not { } counter) return;
        if (connection is not null && Own.TryGetValue(connection, out _)) return;
        counter.Add(connection, statements);
    }
}
