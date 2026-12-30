using System.Diagnostics;
using Npgsql;

namespace Base.Data;

/// <summary>
/// The reads of one request. It owns at most one read connection, opened with the first statement and not before (a page answered from memory
/// takes none), and gives it back when the request ends. Everything is counted: <see cref="Trips"/> (one send to the server),
/// <see cref="Statements"/> and <see cref="DbTime"/>, so a page that asks too often is seen by number, not by feeling.
/// There is no explicit <c>BEGIN</c> and <c>COMMIT</c>: a batch is one implicit transaction, and an explicit one would add a trip to every page.
/// </summary>
public sealed class SqlScope(NpgsqlDataSource read) : ISqlRead, IBatchSender, IAsyncDisposable
{
    private NpgsqlConnection? _conn;
    private long _ticks;

    public int Trips { get; private set; }

    /// <summary>How many times this request took the read connection (more than once only after <see cref="ReleaseAsync"/>).</summary>
    public int Opened { get; private set; }
    public int Statements { get; private set; }

    /// <summary>True while the request holds its read connection (after a statement, until <see cref="ReleaseAsync"/>): what a stream must not do while it waits.</summary>
    public bool Holds => _conn is not null;
    public TimeSpan DbTime => Stopwatch.GetElapsedTime(0, _ticks);

    /// <summary>Starts a batch: several statements that travel to the server together.</summary>
    public SqlBatch Batch() => new(this);

    /// <summary>One statement, one trip. For a page with several reads use <see cref="Batch"/>.</summary>
    public async ValueTask<List<T>> QueryAsync<T>(string sql, Func<NpgsqlDataReader, T> map, CancellationToken ct, params object?[] args)
    {
        var batch = Batch();
        var rows = batch.Add(sql, map, args);
        await batch.RunAsync(ct);
        return rows.Items;
    }

    ValueTask IBatchSender.SendAsync(NpgsqlBatch batch, List<SqlBatch.Part> parts, CancellationToken ct) => SendCoreAsync(batch, parts, ct);

    private async ValueTask SendCoreAsync(NpgsqlBatch batch, List<SqlBatch.Part> parts, CancellationToken ct)
    {
        var start = Stopwatch.GetTimestamp();
        try
        {
            if (_conn is null)
            {
                _conn = await read.OpenConnectionAsync(ct);
                RequestDb.MarkOwn(_conn);
                Opened++;
            }
            batch.Connection = _conn;
            Trips++;
            Statements += parts.Count;
            await SqlBatch.ExecuteAsync(batch, parts, ct);
        }
        catch
        {
            HalfPrepared.Forget(_conn);
            throw;
        }
        finally { _ticks += Stopwatch.GetTimestamp() - start; }
    }

    /// <summary>
    /// Gives the read connection back to the pool now (a request that goes on to wait: a live stream, a call to another server, design 1.0 risk 10). A later statement opens one again. The counters stay.
    /// </summary>
    public async ValueTask ReleaseAsync()
    {
        if (_conn is not { } c) return;
        _conn = null;
        await c.DisposeAsync();
    }

    public ValueTask DisposeAsync() => ReleaseAsync();
}

/// <summary>What sends a batch: the read scope of a request, or a write transaction. Each counts its own trips.</summary>
internal interface IBatchSender
{
    ValueTask SendAsync(NpgsqlBatch batch, List<SqlBatch.Part> parts, CancellationToken ct);
}

/// <summary>
/// Statements for one trip. Parameters are positional ($1, $2, ...) and never glued into the text (DATA-01). Each statement has a row mapper that reads
/// by position; the rows are there after <see cref="RunAsync"/>, in the order the statements were added.
/// </summary>
public sealed class SqlBatch
{
    private readonly IBatchSender _scope;
    private readonly NpgsqlBatch _batch = new();
    private readonly List<Part> _parts = [];
    private bool _sent;

    internal SqlBatch(IBatchSender scope) => _scope = scope;

    public Rows<T> Add<T>(string sql, Func<NpgsqlDataReader, T> map, params object?[] args)
    {
        if (_sent) throw new InvalidOperationException("The batch was already sent.");
        var cmd = new NpgsqlBatchCommand(sql);
        foreach (var a in args) cmd.Parameters.Add(new NpgsqlParameter { Value = a ?? DBNull.Value });
        _batch.BatchCommands.Add(cmd);
        var rows = new Rows<T>(map);
        _parts.Add(rows);
        return rows;
    }

    public async ValueTask RunAsync(CancellationToken ct)
    {
        if (_sent) throw new InvalidOperationException("The batch was already sent.");
        _sent = true;
        if (_parts.Count == 0) return;
        await _scope.SendAsync(_batch, _parts, ct);
    }

    /// <summary>Sends the batch and reads the result set of every part, in order. Shared by the read scope and the write transaction.</summary>
    internal static async ValueTask ExecuteAsync(NpgsqlBatch batch, List<Part> parts, CancellationToken ct)
    {
        await using var r = await batch.ExecuteReaderAsync(ct);
        for (var i = 0; i < parts.Count; i++)
        {
            if (i > 0 && !await r.NextResultAsync(ct)) throw new InvalidOperationException("The server sent fewer result sets than statements.");
            await parts[i].ReadAsync(r, ct);
        }
    }

    public abstract class Part
    {
        internal abstract ValueTask ReadAsync(NpgsqlDataReader r, CancellationToken ct);
    }

    /// <summary>The rows of one statement of a batch.</summary>
    public sealed class Rows<T>(Func<NpgsqlDataReader, T> map) : Part
    {
        public List<T> Items { get; } = [];

        internal override async ValueTask ReadAsync(NpgsqlDataReader r, CancellationToken ct)
        {
            while (await r.ReadAsync(ct)) Items.Add(map(r));
        }
    }
}
