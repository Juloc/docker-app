using Base.Data;
using Npgsql;

namespace Base.Accounts;

/// <summary>
/// What an app registers to end what only it knows of a person whose access ends (share links, open connections, keys of its own tables): the access ended in the hub, or the person is blocked or deleted in the app.
/// Register it as a singleton: <c>services.AddSingleton&lt;IAccessEnding, MyHook&gt;()</c>; any number may be registered, called in the order of registration.
/// <para>
/// It runs INSIDE the transaction that ends the access, after base has ended its own sessions, keys and links and before the person's row is changed or deleted: write through <paramref name="tx"/> (an app with a data layer of its own takes <see cref="SqlTx.Borrowed"/>),
/// and never commit. A throw undoes the whole ending. It must be able to run again for the same person.
/// </para>
/// </summary>
public interface IAccessEnding
{
    Task EndAsync(SqlTx tx, Guid person, CancellationToken ct);
}

/// <summary>What an ending took: the sessions and keys, and the names of the connected apps whose key the person had allowed.</summary>
public sealed record AccessEnded(int Sessions, int Keys, IReadOnlyList<string> Apps);

/// <summary>
/// The one place that ends a person's access, in one transaction: every session and remembered device, every key of every scope, the keys of the apps they connected and the codes still waiting for one, waiting sign-ins and joins, their share links,
/// the invitations they made, their push devices, and what the app's <see cref="IAccessEnding"/> hooks know. Live streams of the person end with their session or key (at the next heartbeat).
/// </summary>
public sealed class AccessEnding(NpgsqlDataSource db, ConnectOptions connect, IEnumerable<IAccessEnding> hooks)
{
    /// <summary>For a block or a delete in the app: the ending and <paramref name="change"/> of the person's row commit together.</summary>
    internal Task<AccessEnded> RunAsync(Guid person, Func<SqlTx, ValueTask> change, CancellationToken ct) =>
        db.InTransactionAsync(async (conn, tx) =>
        {
            var sql = SqlTx.Over(conn, tx);
            var ended = await EndAsync(sql, person, ct);
            await change(sql);
            return ended;
        }, ct);

    internal async Task<AccessEnded> EndAsync(SqlTx tx, Guid person, CancellationToken ct)
    {
        // The order of the locks: first the rows that wait (a press or an exchange of this moment holds one), then the person's row. Whatever makes a session or a key reads that row with a share lock: it either happened before and is ended here,
        // or waits for this transaction and then sees the change.
        await tx.ExecAsync("delete from hub_joins where user_id = $1 or sub = (select hub_sub from users where id = $1)", ct, person);
        await tx.ExecAsync("delete from connect_codes where user_id = $1", ct, person);
        await tx.ExecAsync("select 1 from users where id = $1 for update", ct, person);
        var sessions = await tx.ExecAsync("delete from sessions where user_id = $1", ct, person);
        var keys = await tx.ExecAsync("update access_tokens set revoked_at = now() where user_id = $1 and revoked_at is null", ct, person);
        await tx.ExecAsync("delete from remembered_devices where user_id = $1", ct, person);
        await tx.ExecAsync("delete from sign_in_steps where user_id = $1", ct, person);
        await tx.ExecAsync("delete from outside_flows where user_id = $1", ct, person);
        await tx.ExecAsync("delete from push_subscriptions where user_id = $1", ct, person);
        await tx.ExecAsync("update file_links set revoked_at = now() where user_id = $1 and revoked_at is null", ct, person);
        await tx.ExecAsync("delete from invites where used_at is null and created_by = (select name from users where id = $1)", ct, person);
        var apps = await ConnectStore.RevokeGrantedByAsync(tx, connect, person, ct);
        foreach (var hook in hooks) await hook.EndAsync(tx, person, ct);
        return new AccessEnded(sessions, keys, apps);
    }
}
