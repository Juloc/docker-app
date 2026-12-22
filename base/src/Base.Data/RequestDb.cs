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
    private static readonly AsyncLocal<ReadsOnlyWatch?> CurrentWatch = new();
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

    /// <summary>
    /// From here on, in this flow and the ones it starts, a statement that looks like a write (<see cref="ReadsOnlyWatch.LooksLikeWrite"/>) on a connection of the base's data sources is stopped before it is sent (<see cref="ReadsOnlyWriteException"/>) and noted on the
    /// returned watch: the service marked <c>ReadsOnly</c> must not write. <c>RequestScope</c> answers <c>reads_only_wrote</c>, also when the service swallowed the exception. Not seen: a write inside a database function, the driver's COPY calls, and a data source the app made itself.
    /// </summary>
    public static ReadsOnlyWatch EnterReadsOnly()
    {
        var watch = new ReadsOnlyWatch();
        CurrentWatch.Value = watch;
        return watch;
    }

    /// <summary>
    /// The one place a <c>ReadsOnly</c> service may write: its own history line (the Files app notes a failed listing). Wrap exactly that insert in <c>using (RequestDb.Audit()) { ... }</c>; statements inside are let through. Outside a ReadsOnly service it does nothing.
    /// </summary>
    public static IDisposable Audit()
    {
        if (CurrentWatch.Value is not { } watch) return NoAudit.Instance;
        Interlocked.Increment(ref watch.AuditDepth);
        return new AuditScope(watch);
    }

    private sealed class NoAudit : IDisposable { public static readonly NoAudit Instance = new(); public void Dispose() { } }

    private sealed class AuditScope(ReadsOnlyWatch watch) : IDisposable
    {
        private int _done;
        public void Dispose() { if (Interlocked.Exchange(ref _done, 1) == 0) Interlocked.Decrement(ref watch.AuditDepth); }
    }

    private static void Watch(string? sql)
    {
        if (CurrentWatch.Value is not { } watch || Volatile.Read(ref watch.AuditDepth) != 0 || sql is null || !ReadsOnlyWatch.LooksLikeWrite(sql)) return;
        Interlocked.Increment(ref watch.Writes);
        throw new ReadsOnlyWriteException();          // the driver asks the filter before it sends anything: the statement never reaches the server (ReadsOnlyWriteTests)
    }

    internal static void MarkOwn(NpgsqlConnection connection) => Own.TryAdd(connection, Mark);

    /// <summary>Puts the hook into the data source being built. The listener is made once for the process.</summary>
    internal static void Install(NpgsqlDataSourceBuilder builder)
    {
        _ = Listener.Value;
        builder.ConfigureTracing(t => t
            .ConfigureCommandFilter(c => { Watch(c.CommandText); Count(ConnectionOf(() => c.Connection), 1); return true; })
            .ConfigureBatchFilter(b => { foreach (var one in b.BatchCommands) Watch(one.CommandText); Count(ConnectionOf(() => b.Connection), b.BatchCommands.Count); return true; }));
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

/// <summary>A service marked <c>ReadsOnly</c> wanted to run a statement that looks like a write: it was not sent (<see cref="RequestDb.EnterReadsOnly"/>). The message never holds the statement.</summary>
public sealed class ReadsOnlyWriteException() : InvalidOperationException("A service that only reads (ReadsOnly) wanted to run a statement that looks like a write; it was not sent.");

/// <summary>
/// What a <c>ReadsOnly</c> service wanted to do that looked like a write (see <see cref="RequestDb.EnterReadsOnly"/>): the number of such statements, outside <see cref="RequestDb.Audit"/>.
/// The look is the words of the statement with literals, quoted names and comments taken out: insert, update, delete, merge, truncate, create, alter, drop, grant, revoke, copy, vacuum, reindex, cluster, refresh, notify anywhere, and call, do, lock, comment,
/// import, reassign, security as the first word. So <c>select ... for update</c> counts. A write that hides in a function (<c>select do_it()</c>) is not seen.
/// </summary>
public sealed class ReadsOnlyWatch
{
    internal int Writes;
    internal int AuditDepth;

    /// <summary>How many statements looked like a write.</summary>
    public int WriteCount => Volatile.Read(ref Writes);

    private static readonly HashSet<string> Anywhere = new(["insert", "update", "delete", "merge", "truncate", "create", "alter", "drop", "grant", "revoke", "copy", "vacuum", "reindex", "cluster", "refresh", "notify"], StringComparer.Ordinal);
    private static readonly HashSet<string> First = new(["call", "do", "lock", "comment", "import", "reassign", "security"], StringComparer.Ordinal);

    /// <summary>Whether the text of a statement looks like one that changes data, a structure or a setting of the server (see the class).</summary>
    public static bool LooksLikeWrite(string sql)
    {
        var first = true;
        var i = 0;
        while (i < sql.Length)
        {
            var c = sql[i];
            if (c == '-' && i + 1 < sql.Length && sql[i + 1] == '-') { while (i < sql.Length && sql[i] != '\n') i++; continue; }
            if (c == '/' && i + 1 < sql.Length && sql[i + 1] == '*') { var end = sql.IndexOf("*/", i + 2, StringComparison.Ordinal); i = end < 0 ? sql.Length : end + 2; continue; }
            if (c == '\'' || c == '"') { i++; while (i < sql.Length) { if (sql[i] == c) { if (i + 1 < sql.Length && sql[i + 1] == c) { i += 2; continue; } break; } i++; } i++; continue; }
            if (c == '$' && SkipDollar(sql, ref i)) continue;
            if (char.IsAsciiLetter(c) || c == '_')
            {
                var start = i;
                while (i < sql.Length && (char.IsAsciiLetterOrDigit(sql[i]) || sql[i] == '_')) i++;
                var word = sql[start..i].ToLowerInvariant();
                if (Anywhere.Contains(word) || (first && First.Contains(word))) return true;
                first = false;
                continue;
            }
            if (char.IsAsciiDigit(c)) { while (i < sql.Length && (char.IsAsciiLetterOrDigit(sql[i]) || sql[i] == '_')) i++; first = false; continue; }
            i++;
        }
        return false;
    }

    /// <summary>A dollar-quoted text (<c>$$ ... $$</c> or <c>$tag$ ... $tag$</c>) is skipped whole; a parameter (<c>$1</c>) is not one.</summary>
    private static bool SkipDollar(string sql, ref int i)
    {
        var j = i + 1;
        while (j < sql.Length && (char.IsAsciiLetterOrDigit(sql[j]) || sql[j] == '_')) j++;
        if (j >= sql.Length || sql[j] != '$' || (j > i + 1 && char.IsAsciiDigit(sql[i + 1]))) return false;
        var tag = sql[i..(j + 1)];
        var end = sql.IndexOf(tag, j + 1, StringComparison.Ordinal);
        i = end < 0 ? sql.Length : end + tag.Length;
        return true;
    }
}
