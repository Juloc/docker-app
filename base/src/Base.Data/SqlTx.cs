using System.Diagnostics;
using Npgsql;

namespace Base.Data;

/// <summary>
/// The writes of one service call: its own connection from the write source and one transaction (one call, one transaction). The framework opens it,
/// commits it when the result is a success and rolls it back otherwise; a service only uses it. Everything is counted as for reads: a trip is one
/// send to the server (each statement or batch, <c>COMMIT</c> or <c>ROLLBACK</c>), a statement is one the service or the framework issued.
/// <c>BEGIN</c> is not a trip of its own: the driver (Npgsql 10) writes it into the same send as the first command of the transaction, and so it does the reset of a
/// pooled connection (<c>DISCARD ALL</c>); both were seen on the wire (docs/DECISIONS.md, 1.0 step 3).
/// </summary>
public sealed class SqlTx : IBatchSender, IAsyncDisposable
{
    private readonly NpgsqlConnection _conn;
    private NpgsqlTransaction? _tx;
    private long _ticks;

    private SqlTx(NpgsqlConnection conn, NpgsqlTransaction tx)
    {
        _conn = conn;
        _tx = tx;
    }

    public int Trips { get; private set; }
    public int Statements { get; private set; }
    public TimeSpan DbTime => Stopwatch.GetElapsedTime(0, _ticks);

    /// <summary>Takes a connection of the write source and begins the transaction (no trip: the driver sends <c>BEGIN</c> with the first command).</summary>
    public static async ValueTask<SqlTx> BeginAsync(NpgsqlDataSource write, CancellationToken ct)
    {
        var start = Stopwatch.GetTimestamp();
        var conn = await write.OpenConnectionAsync(ct);
        RequestDb.MarkOwn(conn);
        try
        {
            var tx = await conn.BeginTransactionAsync(ct);
            return new SqlTx(conn, tx) { _ticks = Stopwatch.GetTimestamp() - start };
        }
        catch
        {
            await conn.DisposeAsync();
            throw;
        }
    }

    /// <summary>Several statements in one trip, inside the transaction.</summary>
    public SqlBatch Batch() => new(this);

    /// <summary>One statement, one trip: the rows it returns.</summary>
    public async ValueTask<List<T>> QueryAsync<T>(string sql, Func<NpgsqlDataReader, T> map, CancellationToken ct, params object?[] args)
    {
        var batch = Batch();
        var rows = batch.Add(sql, map, args);
        await batch.RunAsync(ct);
        return rows.Items;
    }

    /// <summary>One statement, one trip: the number of rows it changed.</summary>
    public async ValueTask<int> ExecAsync(string sql, CancellationToken ct, params object?[] args)
    {
        var start = Stopwatch.GetTimestamp();
        try
        {
            Trips++;
            Statements++;
            await using var cmd = _conn.Cmd(_tx, sql, args);
            return await cmd.ExecuteNonQueryAsync(ct);
        }
        finally { _ticks += Stopwatch.GetTimestamp() - start; }
    }

    async ValueTask IBatchSender.SendAsync(NpgsqlBatch batch, List<SqlBatch.Part> parts, CancellationToken ct)
    {
        var start = Stopwatch.GetTimestamp();
        try
        {
            batch.Connection = _conn;
            batch.Transaction = _tx;
            Trips++;
            Statements += parts.Count;
            await SqlBatch.ExecuteAsync(batch, parts, ct);
        }
        finally { _ticks += Stopwatch.GetTimestamp() - start; }
    }

    /// <summary>Ends the transaction with its changes (one trip). Called by the framework.</summary>
    public async ValueTask CommitAsync(CancellationToken ct)
    {
        var start = Stopwatch.GetTimestamp();
        try
        {
            Trips++;
            var tx = _tx ?? throw new InvalidOperationException("The transaction has ended.");
            _tx = null;
            await using (tx) await tx.CommitAsync(ct);
        }
        finally { _ticks += Stopwatch.GetTimestamp() - start; }
    }

    /// <summary>Ends the transaction without its changes (one trip). Called by the framework.</summary>
    public async ValueTask RollbackAsync()
    {
        if (_tx is not { } tx) return;
        var start = Stopwatch.GetTimestamp();
        try
        {
            Trips++;
            _tx = null;
            await using (tx) await tx.RollbackAsync(CancellationToken.None);
        }
        finally { _ticks += Stopwatch.GetTimestamp() - start; }
    }

    public async ValueTask DisposeAsync()
    {
        // a transaction that is still open here (an exception on the way) is undone by the disposal; it is not counted as a trip of the service
        if (_tx is { } tx) await tx.DisposeAsync();
        await _conn.DisposeAsync();
    }
}
