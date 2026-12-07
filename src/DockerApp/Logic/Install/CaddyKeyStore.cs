using System.Text.RegularExpressions;
using Base.Accounts;
using Base.Core;
using Base.Data;

namespace DockerApp.Install;

/// <summary>
/// The key of Caddy's "Installation" connection (decision 73): sealed with <see cref="SecretBox"/>, bound to its row, kept in <c>connection_keys</c>. Nothing returns the key to a page: a page asks <see cref="IsSetAsync"/>; only the client of Caddy opens it.
/// Plain SQL, a method takes the transaction or read scope of its caller and never opens one (SVC-01).
/// </summary>
public sealed partial class CaddyKeyStore(SecretBox secrets)
{
    public const string Name = "caddy";

    /// <summary>Caddy's keys are <c>cdy_&lt;id&gt;_&lt;secret&gt;</c>; a pasted text of another shape is refused before it is stored.</summary>
    [GeneratedRegex(@"^cdy_[A-Za-z0-9]{1,40}_[A-Za-z0-9_-]{16,100}\z")] private static partial Regex Pattern();

    public static bool IsKey(string? text) => text is not null && Pattern().IsMatch(text);

    public async ValueTask<bool> IsSetAsync(SqlScope sql, CancellationToken ct) =>
        (await sql.QueryAsync("select 1 from connection_keys where name = $1", r => 1, ct, Name)).Count > 0;

    public async ValueTask<bool> IsSetAsync(SqlTx tx, CancellationToken ct) =>
        (await tx.QueryAsync("select 1 from connection_keys where name = $1", r => 1, ct, Name)).Count > 0;

    /// <summary>The key, opened; null when none is set or it cannot be opened (the secret key of the app changed).</summary>
    public async ValueTask<string?> OpenAsync(SqlTx tx, CancellationToken ct)
    {
        var row = (await tx.QueryAsync("select id, sealed from connection_keys where name = $1", r => (r.GetGuid(0), r.GetFieldValue<byte[]>(1)), ct, Name)).FirstOrDefault();
        return row.Item2 is null ? null : secrets.Decrypt(row.Item2, row.Item1);
    }

    public async ValueTask SetAsync(SqlTx tx, string key, CancellationToken ct)
    {
        var id = Ids.New();
        await tx.ExecAsync("insert into connection_keys (name, id, sealed) values ($1, $2, $3) on conflict (name) do update set id = excluded.id, sealed = excluded.sealed, updated_at = now()", ct, Name, id, secrets.Encrypt(key, id));
    }

    public async ValueTask ClearAsync(SqlTx tx, CancellationToken ct) => await tx.ExecAsync("delete from connection_keys where name = $1", ct, Name);
}
