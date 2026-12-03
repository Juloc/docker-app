using Base.Data;

namespace Base.Accounts;

/// <summary>
/// The statements of the hub that a WRITE through the tool door has used (migration <c>012</c>, SEC-07, TOOL-03, decision 352): the <c>jti</c>, kept until the statement can no longer pass. It is written inside the transaction of the write, so the use and the
/// change commit together or not at all, and it survives a restart, which the memory of <c>StatementReplays</c> does not.
/// </summary>
public static class UsedStatementStore
{
    /// <summary>
    /// Marks the statement as used inside the caller's transaction, after deleting the rows that ran out (ONE statement, so one trip). False when it was used before: a second transaction with the same <c>jti</c> waits for the first and then finds the row.
    /// </summary>
    public static async ValueTask<bool> TryUseAsync(SqlTx tx, string jti, DateTimeOffset expires, DateTimeOffset now, CancellationToken ct) =>
        await tx.ExecAsync("""
            with trimmed as (delete from used_statements where expires_at < $3)
            insert into used_statements (jti, expires_at) values ($1, $2) on conflict (jti) do nothing
            """, ct, jti, expires, now) == 1;
}
