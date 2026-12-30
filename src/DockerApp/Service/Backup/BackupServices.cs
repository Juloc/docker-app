using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Web;
using DockerApp.Stacks;

namespace DockerApp.Backup;

/// <summary>A target of the machine backup as a page or a tool shows it: its name and kind, whether it is on, the free room (null: not known) and a fixed code when it could not be looked at. Never a path or a credential.</summary>
public sealed record TargetView(string Name, string Kind, bool Enabled, long? FreeBytes, string? Error, string Source = "own", string? LastCode = null, string? HostKey = null, string? SeenKey = null);

/// <summary>One set in the list, its head only: what it holds and what it left out is read set by set (read_backup_set). <c>Skipped</c> is how many things the set does not hold.</summary>
public sealed record SetHead(string Set, string Kind, DateTimeOffset StartedAt, DateTimeOffset? FinishedAt, string State, string? Step, string? Error, long SizeBytes, int Files, int TargetsOk, int TargetsBad, int Skipped);

/// <summary>
/// What the page and the tool read of the machine backup (decision 188): the next daily run, the last test restore, the targets with free room, then the newest sets. No key, no path, no file name of a target. The tool's answer stays short: the sets come last
/// and as heads; <see cref="Last"/>, the newest run whole, is for the page and in no answer.
/// </summary>
public sealed record BackupView(DateTimeOffset Next, string At, bool Busy, bool RecoveryMade, long? Job, TestRow? LastTest, bool TestBusy, IReadOnlyList<TargetView> Targets, bool NasConnected, IReadOnlyList<SetHead> Sets)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public RunRow? Last { get; init; }
}

/// <summary>The next daily run of the machine backup, the last test restore, the targets with their free room, then the newest sets (daily and manual) with size, files, how they ended and how many things they left out. What a set holds and left out: read_backup_set. Read only; no key is ever in the answer.</summary>
[Tool(Main = true)]
public sealed class ReadMachineBackup(BackupStore store, BackupClock clock, BackupDesk desk, BackupTestDesk tests, BackupKeys keys, VolumeCopies copies, INasLinks nasLinks) : Service<None, BackupView>
{
    public const int Shown = 10;

    // Docker's folder is looked at (free room) but nothing is changed, so it is a read: as an Execute it asked for approval on every call
    public override ServiceInfo Info => new(Op.Read, "docker.read") { GoesOut = false, ForeignText = true };

    protected override async ValueTask<Result<BackupView>> Run(Call<None> c)
    {
        await store.EnsureDefaultTargetAsync(copies.Dir, c.Ct);
        var targets = new List<TargetView>();
        foreach (var row in await store.TargetsAsync(false, c.Ct))
        {
            long? free = null; string? error = null;
            if (row.IsNas) { targets.Add(new TargetView(row.Name, row.Kind, row.Enabled, row.LastFree, null, row.Source, row.LastCode, row.HostKey, row.LastCode == "host_key_changed" ? row.SeenHostKey : null)); continue; }   // the NAS sleeps: a look at the page never wakes it
            try
            {
                await using var target = MachineTargets.Open(row, await keys.TargetPasswordAsync(row, c.Ct));
                await target.OpenAsync(c.Ct);
                free = await target.FreeBytesAsync(c.Ct);
            }
            catch (Base.Web.Backup.BackupTargetException e) { error = e.Code; }
            targets.Add(new TargetView(row.Name, row.Kind, row.Enabled, free, error));
        }
        var sets = await store.RunsAsync(Shown, c.Ct);
        var heads = sets.Select(s => new SetHead(s.SetName, s.Kind, s.StartedAt, s.FinishedAt, s.State, s.Step, s.Error, s.SizeBytes, s.Files, s.TargetsOk, s.TargetsBad, s.Skipped?.Count ?? 0)).ToList();
        return new BackupView(clock.Next, clock.At.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture), desk.Busy, await keys.HasRecoveryAsync(c.Ct), sets.FirstOrDefault(s => s.State == "running")?.JobRun,
            (await store.TestsAsync(1, c.Ct)).FirstOrDefault(), tests.Busy, targets, await nasLinks.ExistsAsync(c.Ct), heads) { Last = sets.FirstOrDefault() };
    }
}

public sealed record BackupStarted(string Set, long? Job);

/// <summary>
/// Makes one backup of the whole machine now: every database (the shared server too), every volume, the secret keys and the stored stacks, encrypted, onto every target, and removes the sets that are over their 30 days. It only makes a backup: it changes nothing on the machine.
/// Answers at once; watch it with read_machine_backup. One at a time (backup_busy). A sleeping NAS is woken in its own hours (03:00 to 05:00), or at any time when a person pressed the button or approved this call; else the run fails at once with a nas_ code.
/// </summary>
[Tool(Main = true)]
public sealed class RunMachineBackup(BackupDesk desk, HubPeople hub) : Service<None, BackupStarted>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = false, Danger = Danger.Routine };

    protected override async ValueTask<Result<BackupStarted>> Run(Call<None> c)
    {
        var person = await NasConfirm.PressAsync(c.Caller, hub, c.Ct);
        if (!desk.TryStart(BackupRules.KindManual, Actor.Of(c.Caller), out _, confirmedBy: person)) return Error.Conflict("backup_busy", "A backup, a restore or a test restore is running already.");
        try { await desk.Written.WaitAsync(TimeSpan.FromSeconds(10), c.Ct); }          // the page that is read next shows this run and follows it
        catch (TimeoutException) { }
        return new BackupStarted(desk.LastSet ?? "", null);
    }
}

/// <summary>
/// Who confirms a setup lease: only a person in the browser (a click on the page). They are named by the hub id the hub gave them, or, for a person who signs in locally (no hub id), by <c>local:</c> and their id in this app, so a local person's
/// click is a person's click too (the NAS app keeps the name only for its history). A tool call or an AI confirms nothing (null).
/// </summary>
public static class NasConfirm
{
    public static async Task<string?> PersonAsync(Caller caller, HubPeople hub, CancellationToken ct) =>
        caller.Via == Via.Browser ? await hub.SubOfAsync(caller.UserId, ct) ?? LocalName(caller.UserId) : null;

    public static string LocalName(Guid userId) => "local:" + userId.ToString("N");

    /// <summary>A tool call that the person approved at the door is that person's press; any other call confirms nothing (null).</summary>
    public static async Task<string?> ApprovedAsync(Caller caller, HubPeople hub, CancellationToken ct) =>
        caller.Approved ? await hub.SubOfAsync(caller.UserId, ct) ?? LocalName(caller.UserId) : null;

    /// <summary>Whose press this is, for a service that is both the page's button and a tool: the person in the browser, or the person who approved the tool call; else null.</summary>
    public static async Task<string?> PressAsync(Caller caller, HubPeople hub, CancellationToken ct) =>
        await PersonAsync(caller, hub, ct) ?? await ApprovedAsync(caller, hub, ct);
}

/// <summary>
/// Makes the NAS the backup target (decision 188, addendum 3): needs the connection to the NAS app (rights nas.backup, nas.wake, nas.status, made on the connect page). It wakes the NAS with a lease, asks the NAS app's door for the SFTP target, keeps the row and the sealed password,
/// pins the host key it got and releases the lease. Called again it renews the password and the pin of the row that is there. Can take up to ten minutes while the NAS wakes; the NAS app allows a wake by a tool only in its own hours (03:00 to 05:00); a person's click on the page is confirmed by the person and works by day too (daily cap and a least time between wakes still apply: nas_too_soon, nas_daily_cap). Answers only whether the row was there; never a host, a path or a password.
/// A refusal is a fixed code starting with nas_ (for example nas_quiet_hours, nas_paused, nas_not_connected). A NAS whose host key changed is refused as host_key_changed: only a person accepts a new key, on the page.
/// </summary>
[Tool(Main = true)]
public sealed class AddNasBackupTarget(NasTargets nas, HubPeople hub) : Service<None, NasTargetAdded>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = true, Danger = Danger.Routine };

    protected override async ValueTask<Result<NasTargetAdded>> Run(Call<None> c)
    {
        try { return await nas.AddAsync(false, c.Ct, await NasConfirm.PersonAsync(c.Caller, hub, c.Ct)); }
        catch (Base.Web.Backup.BackupTargetException e) { return Error.Conflict(e.Code, "The NAS could not be made the backup target (" + e.Code + ")."); }
    }
}

/// <summary>The button "Accept the new key" of the page: the NAS app names another host key than the pinned one (a run or the tool refused it as host_key_changed); a person says it is right. Re-pins the key the door names now and makes a new password. Never a tool.</summary>
[NoTool("accepting a new host key is a person's decision on the page; a tool never pins a changed key")]
public sealed class AcceptNasHostKey(NasTargets nas, HubPeople hub) : Service<None, NasTargetAdded>
{
    public override ServiceInfo Info => new(Op.Execute, BasePermissions.Settings);

    protected override async ValueTask<Result<NasTargetAdded>> Run(Call<None> c)
    {
        try { return await nas.AddAsync(true, c.Ct, await NasConfirm.PersonAsync(c.Caller, hub, c.Ct)); }
        catch (Base.Web.Backup.BackupTargetException e) { return Error.Conflict(e.Code, "The NAS could not be set up (" + e.Code + ")."); }
    }
}

/// <summary>The button "Test a restore now" of the page: one test, and the stored result is what the page then shows. Not a tool: it starts containers on the machine.</summary>
[NoTool("a test restore starts throw-away containers; it is a person's button on the backup page")]
public sealed class RunBackupTestByPerson(BackupTestDesk tests, HubPeople hub, IHostApplicationLifetime lifetime, ILogger<RunBackupTestByPerson> log) : Service<None, TestRow>
{
    public override ServiceInfo Info => new(Op.Execute, BasePermissions.Settings);

    // the test puts a whole backup back: the click does not wait for it, the list of the tests shows how it ended
    protected override async ValueTask<Result<TestRow>> Run(Call<None> c)
    {
        var person = await NasConfirm.PersonAsync(c.Caller, hub, c.Ct);
        var outcome = await Behind.Soon(tests.TryRunAsync(person, lifetime.ApplicationStopping), new TestOutcome(new TestRow(Guid.Empty, DateTimeOffset.UtcNow, "", null, "behind", ""), null), log);
        return BackupTestAnswer.Of(outcome);
    }
}

/// <summary>Puts the newest backup back in throw-away containers and checks it (decision 202); the answer is the test's row (stack, state, what it checked). A test at a time and never beside a backup or a restore (<c>backup_busy</c>, <c>restore_busy</c>). A set that sits only on the NAS
/// needs the NAS app to wake it: in its own hours (03:00 to 05:00), or at any time when the person approved this call; else it is refused with a nas_ code (for example nas_quiet_hours) and nothing is stored. Nothing of the live data is touched.</summary>
[Tool]
public sealed class RunBackupTest(BackupTestDesk tests, HubPeople hub) : Service<None, TestRow>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write") { GoesOut = false };

    protected override async ValueTask<Result<TestRow>> Run(Call<None> c) =>
        BackupTestAnswer.Of(await tests.TryRunAsync(await NasConfirm.ApprovedAsync(c.Caller, hub, c.Ct), c.Ct));
}

/// <summary>What the button and the tool answer to a try of the test restore.</summary>
internal static class BackupTestAnswer
{
    public static Result<TestRow> Of(TestOutcome outcome) => outcome.Row is { } row ? row : outcome.Refused switch
    {
        "test_busy" => Error.Conflict("backup_busy", "A test restore is running already."),
        "backup_busy" => Error.Conflict("backup_busy", "A backup is running."),
        "restore_busy" => Error.Conflict("restore_busy", "A restore is running."),
        var code => Error.Conflict(code!, "The NAS could not be woken (" + code + "); nothing was tested."),
    };
}

/// <summary>The recovery key of the page: made on a click, shown once, gone when the owner says "I saved it". Never a tool: it is the one secret that opens every backup.</summary>
[NoTool("it makes and shows the recovery key that opens every backup; a person's click only")]
public sealed class MakeRecoveryKey(BackupKeys keys) : Service<None, None>
{
    public override ServiceInfo Info => new(Op.Execute, BasePermissions.Settings) { Secret = true };

    protected override async ValueTask<Result<None>> Run(Call<None> c) =>
        await keys.MakeRecoveryAsync(c.Ct) ? new None() : Error.Conflict("backup_key", "The key of the backup cannot be opened.");
}

/// <summary>The recovery key as long as it has not been acknowledged (the page shows it once); null when there is none to show.</summary>
public sealed record PendingKey(string? Text);

[NoTool("it hands out the recovery key (once)")]
public sealed class ReadRecoveryKey(BackupKeys keys) : Service<None, PendingKey>
{
    public override ServiceInfo Info => new(Op.Execute, BasePermissions.Settings) { Secret = true };

    protected override async ValueTask<Result<PendingKey>> Run(Call<None> c) => new PendingKey(await keys.PendingRecoveryAsync(c.Ct));
}

[NoTool("a person's click: 'I saved it'")]
public sealed class AcknowledgeRecoveryKey(BackupKeys keys) : Service<None, None>
{
    public override ServiceInfo Info => new(Op.Execute, BasePermissions.Settings);

    protected override async ValueTask<Result<None>> Run(Call<None> c)
    {
        await keys.AcknowledgeAsync(c.Ct);
        return new None();
    }
}
