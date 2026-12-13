using Npgsql;

namespace Base.Data;

/// <summary>
/// What a read needs of the database, and nothing more (decision 584): a batch of statements that travel together, and one statement with its rows. <see cref="SqlScope"/> (the reads of a request, no transaction) and <see cref="SqlTx"/> (the writes of
/// a call, inside its transaction) both are one, so a function that only reads takes an <c>ISqlRead</c> and works on the page's read connection and inside a write alike, and an app no longer writes the same read twice. A write is not here:
/// <see cref="SqlTx.ExecAsync"/> stays on the transaction, so a function that takes <c>ISqlRead</c> cannot change a row.
/// </summary>
public interface ISqlRead
{
    /// <summary>Starts a batch: several statements that travel to the server together.</summary>
    SqlBatch Batch();

    /// <summary>One statement, one trip: the rows it returns.</summary>
    ValueTask<List<T>> QueryAsync<T>(string sql, Func<NpgsqlDataReader, T> map, CancellationToken ct, params object?[] args);
}
