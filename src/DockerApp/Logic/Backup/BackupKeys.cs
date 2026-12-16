using System.Security.Cryptography;
using Base.Accounts;
using Base.Core;
using Base.Data;
using Base.Web.Backup;
using Npgsql;

namespace DockerApp.Backup;

/// <summary>
/// The keys of the machine backup (decision 188). The 32-byte backup key is made once and kept SEALED with <see cref="SecretBox"/> in <c>connection_keys</c>; it encrypts every file (<see cref="EncryptedStream"/>). The owner's recovery key is made on a click: it wraps the backup
/// key (<see cref="RecoveryKey.Wrap"/>, the app's own <see cref="BackupRules.WrapFormat"/>) and the WRAPPED key goes into every set as <c>key.wrapped</c>. The recovery key itself is kept (sealed) only until the owner has said "I saved it": the page shows it once. A new recovery key
/// wraps the same backup key again; the sets made before keep the wrap they got. Nothing here ever returns the backup key to a page or a tool.
/// </summary>
public sealed class BackupKeys(SecretBox secrets, NpgsqlDataSource db, TimeProvider time)
{
    public const string KeyName = "machine-backup", WrappedName = "machine-backup-wrapped", PendingName = "machine-backup-recovery", MadeKey = "recovery_made_at", ShownKey = "recovery_shown";

    private async Task<byte[]?> OpenAsync(string name, CancellationToken ct)
    {
        var row = (await db.QueryAsync("select id, sealed from connection_keys where name = $1", r => (r.GetGuid(0), r.GetFieldValue<byte[]>(1)), ct, name)).FirstOrDefault();
        return row.Item2 is null ? null : secrets.Decrypt(row.Item2, row.Item1) is { } text ? Convert.FromBase64String(text) : null;
    }

    private async Task SetAsync(string name, byte[] value, CancellationToken ct)
    {
        var id = Ids.New();
        await db.ExecAsync("insert into connection_keys (name, id, sealed) values ($1, $2, $3) on conflict (name) do update set id = excluded.id, sealed = excluded.sealed, updated_at = now()", ct, name, id, secrets.Encrypt(Convert.ToBase64String(value), id));
    }

    /// <summary>The name of the sealed password of an sftp target in <c>connection_keys</c> (migration 022 allows exactly this form).</summary>
    public static string TargetKeyName(Guid target) => "backup-target:" + target.ToString("D");

    /// <summary>Seals the password of an sftp target (never kept in <c>backup_targets</c>).</summary>
    public async Task SetTargetPasswordAsync(Guid target, string password, CancellationToken ct)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(password);
        try { await SetAsync(TargetKeyName(target), bytes, ct); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    /// <summary>Removes a sealed password (a password that was sealed for a row that could not be written).</summary>
    public async Task DeleteTargetPasswordAsync(Guid target, CancellationToken ct) =>
        await db.ExecAsync("delete from connection_keys where name = $1", ct, TargetKeyName(target));

    /// <summary>The password of an sftp row, unsealed; null for a folder row, a missing one, or one that cannot be opened (the secret key changed).</summary>
    public async Task<string?> TargetPasswordAsync(TargetRow row, CancellationToken ct)
    {
        if (row.Kind != "sftp" || await OpenAsync(TargetKeyName(row.Id), ct) is not { } bytes) return null;
        try { return System.Text.Encoding.UTF8.GetString(bytes); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    /// <summary>The backup key; made now when there is none (a lost race is settled by the database: the first one stays). Null when the stored one cannot be opened (the secret key of the app changed): the backup then fails and says so.</summary>
    public async Task<byte[]?> BackupKeyAsync(CancellationToken ct)
    {
        if (await OpenAsync(KeyName, ct) is { } have) return have;
        var id = Ids.New();
        var made = RandomNumberGenerator.GetBytes(32);
        await db.ExecAsync("insert into connection_keys (name, id, sealed) values ($1, $2, $3) on conflict (name) do nothing", ct, KeyName, id, secrets.Encrypt(Convert.ToBase64String(made), id));
        CryptographicOperations.ZeroMemory(made);
        return await OpenAsync(KeyName, ct);
    }

    /// <summary>Makes a recovery key, wraps the backup key with it, keeps the wrapped key and the recovery key (until it is acknowledged). False when there is no backup key to wrap.</summary>
    public async Task<bool> MakeRecoveryAsync(CancellationToken ct)
    {
        var key = await BackupKeyAsync(ct);
        if (key is null) return false;
        var recovery = RecoveryKey.New();
        try
        {
            // the key to show is written FIRST, the wrapped key second: a stop between them leaves the old wrap in the sets (still valid), never a wrap whose recovery key was not kept
            await SetAsync(PendingName, System.Text.Encoding.ASCII.GetBytes(RecoveryKey.Format(recovery)), ct);
            await db.ExecAsync("delete from backup_state where key = $1", ct, ShownKey);
            await SetAsync(WrappedName, RecoveryKey.ToFile(RecoveryKey.Wrap(key, recovery, BackupRules.WrapFormat), BackupRules.WrapFormat), ct);
            await db.ExecAsync("insert into backup_state (key, value) values ($1, $2) on conflict (key) do update set value = excluded.value", ct, MadeKey, time.GetUtcNow().ToString("o", System.Globalization.CultureInfo.InvariantCulture));
            return true;
        }
        finally { CryptographicOperations.ZeroMemory(key); CryptographicOperations.ZeroMemory(recovery); }
    }

    /// <summary>The recovery key as it is shown, while it has not been acknowledged; null otherwise (it is never shown again). Handing it out counts as "shown": only then can "I saved it" remove it.</summary>
    public async Task<string?> PendingRecoveryAsync(CancellationToken ct)
    {
        if (await OpenAsync(PendingName, ct) is not { } bytes) return null;
        await db.ExecAsync("insert into backup_state (key, value) values ($1, '1') on conflict (key) do update set value = '1'", ct, ShownKey);
        return System.Text.Encoding.ASCII.GetString(bytes);
    }

    /// <summary>"I saved it": a recovery key that the page showed at least once is removed from the machine for good; one that was never shown stays (a click without a sight is no saving). False when nothing was removed.</summary>
    public async Task<bool> AcknowledgeAsync(CancellationToken ct)
    {
        if (await db.ScalarAsync<long>("select count(*) from backup_state where key = $1", ct, ShownKey) == 0) return false;
        await db.ExecAsync("delete from connection_keys where name = $1", ct, PendingName);
        await db.ExecAsync("delete from backup_state where key = $1", ct, ShownKey);
        return true;
    }

    /// <summary>A recovery key has been made (shown or not).</summary>
    public async Task<bool> HasRecoveryAsync(CancellationToken ct) => await OpenAsync(WrappedName, ct) is not null;

    /// <summary>The content of <c>key.wrapped</c> (the header line and the wrapped key as Base64): worthless without the recovery key. Null until a recovery key exists.</summary>
    public Task<byte[]?> WrappedFileAsync(CancellationToken ct) => OpenAsync(WrappedName, ct);
}
