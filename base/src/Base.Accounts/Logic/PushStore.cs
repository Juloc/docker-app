using Base.Data;
using Npgsql;

namespace Base.Accounts;

/// <summary>
/// The store of the phone push (decision 403, migration <c>021</c>): the VAPID pair of the app and the subscriptions of the devices. Every statement that reads or deletes a subscription names the person (DATA-03): a subscription of
/// another person is neither to be seen nor to be removed, and answers like one that does not exist. The private half of the VAPID pair is sealed with the secret key, bound to a fixed id so it cannot be put in another place (AUTH-06).
/// </summary>
public sealed class PushStore(NpgsqlDataSource db, SecretBox box)
{
    public const int MaxPerPerson = 10;
    public const int LabelMax = 60;

    /// <summary>The associated data of the sealed private key: the value does not open anywhere else.</summary>
    private static readonly Guid VapidAad = new("6a756c6f-7300-4000-8000-707573680001");

    // ---- the key pair of the app ----

    /// <summary>The pair of the app; made at the first call. The private part never leaves the server. If two calls race, the pair that was stored first is the one both get.</summary>
    public async Task<(byte[] Private, byte[] Public)> VapidAsync(CancellationToken ct = default)
    {
        if (await ReadVapidAsync(ct) is { } have) return have;
        var (priv, pub) = WebPush.NewVapidKey();
        await db.ExecAsync("insert into push_vapid (public_key, private_sealed) values ($1, $2) on conflict (id) do nothing", ct, pub, box.Encrypt(Convert.ToBase64String(priv), VapidAad));
        return await ReadVapidAsync(ct) ?? throw new InvalidOperationException("The VAPID key pair could not be read after it was stored (another secret key?).");
    }

    private async Task<(byte[], byte[])?> ReadVapidAsync(CancellationToken ct)
    {
        var rows = await db.QueryAsync("select public_key, private_sealed from push_vapid", r => (Pub: r.GetFieldValue<byte[]>(0), Sealed: r.GetFieldValue<byte[]>(1)), ct);
        if (rows.Count == 0) return null;
        var plain = box.Decrypt(rows[0].Sealed, VapidAad);
        return plain is null ? null : (Convert.FromBase64String(plain), rows[0].Pub);
    }

    // ---- the devices of a person ----

    /// <summary>The list of a person for the account page, as one statement the page's batch runs on the request's connection.</summary>
    public const string ListSql = "select id, label, created_at, last_ok from push_subscriptions where user_id = $1 order by created_at, id";

    /// <summary>One device of a person (the page that removes it); nothing when it does not exist or belongs to another person (the same answer for both).</summary>
    public const string OneSql = "select id, label, created_at, last_ok from push_subscriptions where user_id = $1 and id = $2";

    public static PushDevice ReadDevice(NpgsqlDataReader r) => new(r.GetGuid(0), r.GetString(1), r.Time(2), r.IsDBNull(3) ? null : r.Time(3));

    // the auth secret of a device is sealed, bound to the row's id (decision 449): it opens for no other row
    private byte[] SealAuth(Guid id, byte[] auth) => box.Encrypt(Convert.ToBase64String(auth), id);

    private byte[]? OpenAuth(Guid id, byte[] sealedAuth) => box.Decrypt(sealedAuth, id) is { } plain ? Convert.FromBase64String(plain) : null;

    /// <summary>The subscriptions of a person, for the sender. A row whose secret does not open (another secret key) is left out, as a device that cannot be reached; a row from before decision 449 is read as it is.</summary>
    public async Task<IReadOnlyList<PushSubscription>> SubscriptionsAsync(Guid userId, CancellationToken ct = default)
    {
        var rows = await db.QueryAsync("select id, user_id, endpoint, p256dh, auth, auth_sealed from push_subscriptions where user_id = $1 order by created_at, id",
            r => (Id: r.GetGuid(0), User: r.GetGuid(1), Endpoint: r.GetString(2), P256dh: r.GetFieldValue<byte[]>(3), Plain: r.IsDBNull(4) ? null : r.GetFieldValue<byte[]>(4), Sealed: r.IsDBNull(5) ? null : r.GetFieldValue<byte[]>(5)), ct, userId);
        var list = new List<PushSubscription>(rows.Count);
        foreach (var row in rows)
            if ((row.Sealed is { } s ? OpenAuth(row.Id, s) : row.Plain) is { } auth) list.Add(new PushSubscription(row.Id, row.User, row.Endpoint, row.P256dh, auth));
        return list;
    }

    /// <summary>Seals the secrets stored before decision 449 (at the start of the app, once per row); returns how many rows it sealed. Each row is sealed with its own statement, so a row that is gone meanwhile changes nothing.</summary>
    public async Task<int> SealOldAsync(CancellationToken ct = default)
    {
        var old = await db.QueryAsync("select id, auth from push_subscriptions where auth is not null", r => (Id: r.GetGuid(0), Auth: r.GetFieldValue<byte[]>(1)), ct);
        var n = 0;
        foreach (var (id, auth) in old)
            n += await db.ExecAsync("update push_subscriptions set auth_sealed = $2, auth = null where id = $1 and auth is not null", ct, id, SealAuth(id, auth));
        return n;
    }

    /// <summary>
    /// Stores the subscription of a device. The same endpoint of the same person only updates its keys and label; an endpoint that belongs to ANOTHER person is refused (<see cref="PushSubscribeResult.Taken"/>), and so is an
    /// eleventh device. The person's row is locked first, so two subscriptions at the same moment do not both count nine.
    /// </summary>
    public async Task<(PushSubscribeResult Result, Guid Id)> SubscribeAsync(Guid userId, string endpoint, byte[] p256dh, byte[] auth, string label, CancellationToken ct = default)
    {
        await using var conn = await db.OpenConnectionAsync(ct);
        await using var tx = await conn.BeginTransactionAsync(ct);
        await using (var lck = conn.Cmd(tx, "select 1 from users where id = $1 for update", userId)) if (await lck.ExecuteScalarAsync(ct) is null) return (PushSubscribeResult.TooMany, Guid.Empty);
        Guid? owner = null, existing = null;
        await using (var one = conn.Cmd(tx, "select id, user_id from push_subscriptions where endpoint = $1", endpoint))
        await using (var r = await one.ExecuteReaderAsync(ct))
            if (await r.ReadAsync(ct)) { existing = r.GetGuid(0); owner = r.GetGuid(1); }
        if (existing is { } id)
        {
            if (owner != userId) return (PushSubscribeResult.Taken, Guid.Empty);
            await conn.ExecAsync(tx, "update push_subscriptions set p256dh = $3, auth = null, auth_sealed = $4, label = $5 where id = $1 and user_id = $2", ct, id, userId, p256dh, SealAuth(id, auth), label);
            await tx.CommitAsync(ct);
            return (PushSubscribeResult.Updated, id);
        }
        await using (var count = conn.Cmd(tx, "select count(*) from push_subscriptions where user_id = $1", userId))
            if ((long)(await count.ExecuteScalarAsync(ct))! >= MaxPerPerson) return (PushSubscribeResult.TooMany, Guid.Empty);
        var created = Guid.NewGuid();
        await conn.ExecAsync(tx, "insert into push_subscriptions (id, user_id, endpoint, p256dh, auth_sealed, label) values ($1, $2, $3, $4, $5, $6)", ct, created, userId, endpoint, p256dh, SealAuth(created, auth), label);
        await tx.CommitAsync(ct);
        return (PushSubscribeResult.Created, created);
    }

    /// <summary>Removes a device of the person; its label (for the history), or null when there is none or it belongs to another person.</summary>
    public async Task<string?> RemoveAsync(Guid userId, Guid id, CancellationToken ct = default) =>
        await db.ScalarAsync<string>("delete from push_subscriptions where id = $1 and user_id = $2 returning label", ct, id, userId);

    /// <summary>Removes the device of the person that has this endpoint (the script switches push off on this device); its label, or null when there is none of theirs.</summary>
    public async Task<string?> RemoveEndpointAsync(Guid userId, string endpoint, CancellationToken ct = default) =>
        await db.ScalarAsync<string>("delete from push_subscriptions where endpoint = $2 and user_id = $1 returning label", ct, userId, endpoint);

    /// <summary>A dead subscription (the push service said 404 or 410) goes. Not an act of a person: the sender found it by the id it read for that person.</summary>
    public async Task RemoveDeadAsync(Guid userId, Guid id, CancellationToken ct = default) =>
        await db.ExecAsync("delete from push_subscriptions where id = $1 and user_id = $2", ct, id, userId);

    public async Task MarkOkAsync(Guid userId, Guid id, DateTimeOffset now, CancellationToken ct = default) =>
        await db.ExecAsync("update push_subscriptions set last_ok = $3 where id = $1 and user_id = $2", ct, id, userId, now);
}
