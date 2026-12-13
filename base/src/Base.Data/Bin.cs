using System.Text.RegularExpressions;
using Npgsql;

namespace Base.Data;

/// <summary>
/// The bin of the family (decision 484, pattern P4): a step that can be undone (moving to the bin) needs no question; a toast says what happened with Undo, and the row stays for 30 days. A table that has a bin has the two columns
/// <c>user_id</c> (whose it is; another owner column, such as a household's key, is named with the overloads of decision 585) and <c>deleted_at timestamptz</c> (null: live), and every read of it says <c>deleted_at is null</c>:
/// <code>alter table my_items add column deleted_at timestamptz; create index my_items_bin on my_items (deleted_at) where deleted_at is not null;</code>
/// <see cref="DeleteAsync"/> moves a row of the person to the bin, <see cref="RestoreAsync"/> takes it back (only the person's own, only within <see cref="Keep"/>), and <see cref="PurgeAsync"/> removes what is older than that; the app's
/// housekeeping runs it (<c>services.AddBinPurge("my_items")</c>). The table name is written by the app, never by a person; it is checked all the same, because it stands in the text of the statement.
/// </summary>
public static partial class Bin
{
    /// <summary>How long a deleted row is kept.</summary>
    public static readonly TimeSpan Keep = TimeSpan.FromDays(30);

    [GeneratedRegex("^[a-z][a-z0-9_]{0,62}$")]
    private static partial Regex Name();

    private static string Table(string table) => Name().IsMatch(table) ? table : throw new ArgumentException("A table name is lower-case letters, digits and underscores.", nameof(table));

    private static string Column(string column) => Name().IsMatch(column) ? column : throw new ArgumentException("A column name is lower-case letters, digits and underscores.", nameof(column));

    /// <summary>The column a table of the person's own rows names its owner in.</summary>
    public const string PersonColumn = "user_id";

    /// <summary>Moves a live row of the person to the bin. False: no such live row of theirs.</summary>
    public static ValueTask<bool> DeleteAsync(SqlTx tx, string table, Guid id, Guid person, DateTimeOffset now, CancellationToken ct) =>
        DeleteAsync(tx, table, id, PersonColumn, [person], now, ct);

    /// <summary>
    /// Moves a live row to the bin when its owner key, the column <paramref name="ownerColumn"/> (say <c>household_id</c> or <c>owner_key</c>), is one of <paramref name="owners"/> (decision 585): a table whose rows belong to a household, a team or
    /// another key, not to the one person. The app passes the keys the caller may act for (the households they belong to); the statement names them itself, so a row of another owner is never touched, and an empty list touches nothing. False: no such live row.
    /// </summary>
    public static async ValueTask<bool> DeleteAsync(SqlTx tx, string table, Guid id, string ownerColumn, IReadOnlyCollection<Guid> owners, DateTimeOffset now, CancellationToken ct)
    {
        var sql = $"update {Table(table)} set deleted_at = $3 where id = $1 and {Column(ownerColumn)} = any($2) and deleted_at is null";       // the names are checked first, also when there are no owners
        return owners.Count > 0 && await tx.ExecAsync(sql, ct, id, owners.ToArray(), now) == 1;
    }

    /// <summary>Takes a row of the person out of the bin, when it went in less than <see cref="Keep"/> ago. False: no such row of theirs, it is live already, or it is too old.</summary>
    public static ValueTask<bool> RestoreAsync(SqlTx tx, string table, Guid id, Guid person, DateTimeOffset now, CancellationToken ct) =>
        RestoreAsync(tx, table, id, PersonColumn, [person], now, ct);

    /// <summary>The same for a row of an owner key (see <see cref="DeleteAsync(SqlTx, string, Guid, string, IReadOnlyCollection{Guid}, DateTimeOffset, CancellationToken)"/>): only a row of one of <paramref name="owners"/>, only within <see cref="Keep"/>.</summary>
    public static async ValueTask<bool> RestoreAsync(SqlTx tx, string table, Guid id, string ownerColumn, IReadOnlyCollection<Guid> owners, DateTimeOffset now, CancellationToken ct)
    {
        var sql = $"update {Table(table)} set deleted_at = null where id = $1 and {Column(ownerColumn)} = any($2) and deleted_at is not null and deleted_at > $3";       // the names are checked first, also when there are no owners
        return owners.Count > 0 && await tx.ExecAsync(sql, ct, id, owners.ToArray(), now - Keep) == 1;
    }

    /// <summary>Removes the rows that went into the bin more than <see cref="Keep"/> ago. Returns how many.</summary>
    public static Task<int> PurgeAsync(NpgsqlDataSource db, string table, DateTimeOffset now, CancellationToken ct) =>
        db.ExecAsync($"delete from {Table(table)} where deleted_at is not null and deleted_at <= $1", ct, now - Keep);
}
