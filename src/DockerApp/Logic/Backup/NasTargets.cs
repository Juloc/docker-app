using Base.Core;
using Base.Web.Backup;

namespace DockerApp.Backup;

/// <summary>A NAS target opened for a run: the SFTP target and the lease the NAS is held awake under (the run deletes the lease at its end).</summary>
public sealed record NasOpened(IMachineTarget Target, NasSession Lease);

/// <summary>
/// A target that is open to read a set from (a restore, the test restore): one of the machine's own, or the NAS with the lease it is held awake under. Disposing it closes the target and releases the lease, unless the lease is someone else's
/// (a backup run holds it for the test inside the run): that one is left to its owner.
/// </summary>
public sealed class ReadTarget(IMachineTarget target, NasSession? lease, bool ownsLease) : IAsyncDisposable
{
    public IMachineTarget Target => target;

    /// <summary>The NAS's lease, or null for a target of the machine's own. <see cref="NasSession.Lost"/> says it has ended under the job.</summary>
    public NasSession? Lease => lease;

    public async ValueTask DisposeAsync()
    {
        try { await target.DisposeAsync(); }
        finally { if (ownsLease && lease is not null) await lease.DisposeAsync(); }
    }
}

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

    private readonly SemaphoreSlim _one = new(1, 1);

    /// <summary>
    /// Sets the NAS up. A tool (<paramref name="acceptNewKey"/> false) never pins a CHANGED key: when the row is there, the door is only READ first; the same key refreshes host, port, user and folder and keeps the password (a password is asked for only when none is sealed);
    /// another key is refused as <c>host_key_changed</c> and the key seen is kept for the page. <paramref name="confirmedBy"/> names the person whose click on the page this is (the setup lease, which the NAS app grants by day); null for a tool. A person's click on the page (<paramref name="acceptNewKey"/> true) re-pins the key the door names now and rotates the password. One at a time: a second call is <c>busy</c>.
    /// </summary>
    public async Task<NasTargetAdded> AddAsync(bool acceptNewKey, CancellationToken ct, string? confirmedBy = null)
    {
        var link = await links.FindAsync(ct) ?? throw NasDoor.Fail("nas_not_connected");
        if (!Scopes.All(s => link.Scopes.Contains(s, StringComparer.Ordinal))) throw NasDoor.Fail("nas_scope_missing");
        if (!await _one.WaitAsync(0, CancellationToken.None)) throw NasDoor.Fail("busy");
        try { return await AddHeldAsync(acceptNewKey, confirmedBy, ct); }
        finally { _one.Release(); }
    }

    private async Task<NasTargetAdded> AddHeldAsync(bool acceptNewKey, string? confirmedBy, CancellationToken ct)
    {
        var row = await store.NasTargetAsync(ct);
        await using var lease = await door.WakeAsync(ct, confirmedBy, NasUse.Setup);
        if (row is not null && !acceptNewKey)
        {
            NasBackupTarget? told = null;
            try { told = await door.ReadTargetAsync(ct); }
            catch (BackupTargetException e) when (e.Code == "nas_backup_not_found") { }       // the NAS app lost it: a new one is asked for below, and its key must be the pinned one
            if (told is not null)
            {
                if (!SameKey(row.HostKey, told.HostKey)) { await store.SetSeenKeyAsync(row.Id, told.HostKey, CancellationToken.None); throw NasDoor.Fail("host_key_changed"); }
                if (await keys.TargetPasswordAsync(row, ct) is not null)
                {
                    await store.UpsertNasTargetAsync(row.Id, told.Host, told.Port, told.User, told.Path, row.HostKey!, CancellationToken.None);   // the pinned key stays as it is
                    return new NasTargetAdded("NAS", true);
                }
            }
        }
        var made = await door.MakeTargetAsync(ct);
        if (row is not null && !acceptNewKey && !SameKey(row.HostKey, made.HostKey)) { await store.SetSeenKeyAsync(row.Id, made.HostKey, CancellationToken.None); throw NasDoor.Fail("host_key_changed"); }
        var id = row?.Id ?? Ids.New();
        // the password exists only in this answer: from here on nothing is cancelled, so it is never lost between the door and the seal
        await keys.SetTargetPasswordAsync(id, made.Password!, CancellationToken.None);
        try { await store.UpsertNasTargetAsync(id, made.Host, made.Port, made.User, made.Path, made.HostKey, CancellationToken.None); }
        catch when (row is null) { await keys.DeleteTargetPasswordAsync(id, CancellationToken.None); throw; }   // no row, so no secret that belongs to nothing
        return new NasTargetAdded("NAS", row is not null);
    }

    /// <summary>Removes the NAS row and its sealed password (the sets on the NAS stay). True when there was a row.</summary>
    public async Task<bool> RemoveAsync(CancellationToken ct)
    {
        if (!await _one.WaitAsync(0, CancellationToken.None)) throw NasDoor.Fail("busy");       // not while the target is being set up
        try
        {
            if (await store.DeleteNasTargetAsync(ct) is not { } id) return false;
            await keys.DeleteTargetPasswordAsync(id, CancellationToken.None);
            return true;
        }
        finally { _one.Release(); }
    }

    private async Task<IMachineTarget> TryOpenAsync(TargetRow row, string? password, CancellationToken ct)
    {
        var target = Make(row, password);
        try { await target.OpenAsync(ct); return target; }
        catch { await target.DisposeAsync(); throw; }
    }

    /// <summary>Opens the NAS for a run, or for a restore a person asked for (<paramref name="confirmedBy"/> names that person: the NAS app wakes by day for a person's click, and by night for a run).</summary>
    public async Task<NasOpened> OpenAsync(TargetRow row, CancellationToken ct, string? confirmedBy = null, NasUse? use = null)
    {
        var lease = await door.WakeAsync(ct, confirmedBy, use);
        try { return new NasOpened(await ConnectAsync(row, ct), lease); }
        catch
        {
            await lease.DisposeAsync();
            throw;
        }
    }

    /// <summary>The target of a NAS that is awake under a lease: its host key is compared with the pinned one, and a refused sign-in gets ONE new password.</summary>
    private async Task<IMachineTarget> ConnectAsync(TargetRow row, CancellationToken ct)
    {
        var told = await door.ReadTargetAsync(ct);
        if (!SameKey(row.HostKey, told.HostKey)) { await store.SetSeenKeyAsync(row.Id, told.HostKey, CancellationToken.None); throw NasDoor.Fail("host_key_changed"); }
        try { return await TryOpenAsync(row, await keys.TargetPasswordAsync(row, ct), ct); }
        catch (BackupTargetException e) when (e.Code == "sftp_auth") { }
        var made = await door.MakeTargetAsync(ct);                       // once: a new password
        if (!SameKey(row.HostKey, made.HostKey)) { await store.SetSeenKeyAsync(row.Id, made.HostKey, CancellationToken.None); throw NasDoor.Fail("host_key_changed"); }
        await keys.SetTargetPasswordAsync(row.Id, made.Password!, CancellationToken.None);
        return await TryOpenAsync(row, made.Password, ct);              // a second refusal ends here
    }

    /// <summary>
    /// Opens a target to read a set from (a restore, the test restore): an own target as it is, the NAS with a lease (woken as <see cref="OpenAsync"/> does, <paramref name="confirmedBy"/> names the person whose click this is). <paramref name="held"/> is a lease that
    /// is held already (a backup run's): the NAS is then not asked to wake again and the lease is not released with the target.
    /// </summary>
    public async Task<ReadTarget> OpenReadAsync(TargetRow row, CancellationToken ct, string? confirmedBy = null, NasSession? held = null, NasUse? use = null)
    {
        if (row.IsNas)
        {
            if (held is not null) return new ReadTarget(await ConnectAsync(row, ct), held, false);
            var opened = await OpenAsync(row, ct, confirmedBy, use);
            return new ReadTarget(opened.Target, opened.Lease, true);
        }
        var target = MachineTargets.Open(row, await keys.TargetPasswordAsync(row, ct));
        try { await target.OpenAsync(ct); }
        catch { await target.DisposeAsync(); throw; }
        return new ReadTarget(target, null, false);
    }
}
