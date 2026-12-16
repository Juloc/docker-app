using Base.Core;
using Base.Web.Backup;

namespace DockerApp.Backup;

/// <summary>A NAS target opened for a run: the SFTP target and the lease the NAS is held awake under (the run deletes the lease at its end).</summary>
public sealed record NasOpened(IMachineTarget Target, NasSession Lease);

/// <summary>A nas target that could not be made ready: every use of it throws its fixed code. It lets the run list the target as failed and go on with the others.</summary>
public sealed class UnavailableTarget(string name, string code) : IMachineTarget
{
    public string Name => name;
    private BackupTargetException Fault() => NasDoor.Fail(code);
    public Task OpenAsync(CancellationToken ct) => throw Fault();
    public Task<IReadOnlyList<string>> ListSetsAsync(CancellationToken ct) => throw Fault();
    public Task<IBackupTarget> SetAsync(string set, bool create, CancellationToken ct) => throw Fault();
    public Task DeleteSetAsync(string set, CancellationToken ct) => throw Fault();
    public Task<long?> FreeBytesAsync(CancellationToken ct) => throw Fault();
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

/// <summary>What <see cref="NasTargets.AddAsync"/> did: whether the row was there already (its password and pin were renewed) and nothing else. Never a host, a path or a password.</summary>
public sealed record NasTargetAdded(string Name, bool Updated);

/// <summary>
/// The NAS as a backup target (decision 188, addendum 3). <see cref="AddAsync"/> takes a lease, waits until the NAS is awake, asks the door for the SFTP target, writes the row and the sealed password and pins the host key it got; it is the ONLY place that pins a key.
/// <see cref="OpenAsync"/> is what a run does before it writes to a nas row: lease and wait, read the door's host key and compare it with the pinned one (a different one is <c>host_key_changed</c>, never pinned again by itself), open the SFTP target; when the sign-in is refused
/// (<c>sftp_auth</c>) the door makes one new password, it is sealed, and the sign-in is tried once more; a second refusal fails the target. The lease is deleted on every failure here.
/// </summary>
public sealed class NasTargets(NasDoor door, INasLinks links, BackupKeys keys, BackupStore store)
{
    public const string BackupScope = "nas.backup", WakeScope = "nas.wake", StatusScope = "nas.status";

    /// <summary>The rights the connect to the NAS app must hold; the connect asks for exactly these under the app name <c>docker</c>.</summary>
    public static readonly string[] Scopes = [BackupScope, WakeScope, StatusScope];

    /// <summary>Makes the target of a row (a test replaces it, to refuse a sign-in without a server).</summary>
    public Func<TargetRow, string?, IMachineTarget> Make { get; set; } = MachineTargets.Open;

    /// <summary>The same key whatever RSA signature name is in front of it.</summary>
    internal static bool SameKey(string? a, string? b) =>
        SftpPin.IsWellFormed(a) && SftpPin.IsWellFormed(b) && Normal(a!) == Normal(b!);

    private static string Normal(string pin) { var space = pin.IndexOf(' '); return SftpPin.Algorithm(pin[..space]) + pin[space..]; }

    public async Task<NasTargetAdded> AddAsync(CancellationToken ct)
    {
        var link = await links.FindAsync(ct) ?? throw NasDoor.Fail("nas_not_connected");
        if (!Scopes.All(s => link.Scopes.Contains(s, StringComparer.Ordinal))) throw NasDoor.Fail("nas_scope_missing");
        await using var lease = await door.WakeAsync(ct);
        var made = await door.MakeTargetAsync(ct);
        var there = await store.NasTargetIdAsync(ct);
        var id = there ?? Ids.New();
        // the password exists only in this answer: from here on nothing is cancelled, so it is never lost between the door and the seal
        await keys.SetTargetPasswordAsync(id, made.Password!, CancellationToken.None);
        await store.UpsertNasTargetAsync(id, made.Host, made.Port, made.User, made.Path, made.HostKey, CancellationToken.None);
        return new NasTargetAdded("NAS", there is not null);
    }

    private async Task<IMachineTarget> TryOpenAsync(TargetRow row, string? password, CancellationToken ct)
    {
        var target = Make(row, password);
        try { await target.OpenAsync(ct); return target; }
        catch { await target.DisposeAsync(); throw; }
    }

    public async Task<NasOpened> OpenAsync(TargetRow row, CancellationToken ct)
    {
        var lease = await door.WakeAsync(ct);
        try
        {
            var told = await door.ReadTargetAsync(ct);
            if (!SameKey(row.HostKey, told.HostKey)) throw NasDoor.Fail("host_key_changed");
            try { return new NasOpened(await TryOpenAsync(row, await keys.TargetPasswordAsync(row, ct), ct), lease); }
            catch (BackupTargetException e) when (e.Code == "sftp_auth") { }
            var made = await door.MakeTargetAsync(ct);                       // once: a new password
            if (!SameKey(row.HostKey, made.HostKey)) throw NasDoor.Fail("host_key_changed");
            await keys.SetTargetPasswordAsync(row.Id, made.Password!, CancellationToken.None);
            return new NasOpened(await TryOpenAsync(row, made.Password, ct), lease);   // a second refusal ends here
        }
        catch
        {
            await lease.DisposeAsync();
            throw;
        }
    }
}
