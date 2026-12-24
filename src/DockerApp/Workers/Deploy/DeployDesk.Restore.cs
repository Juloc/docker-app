using Base.Core;
using DockerApp.Machine;
using DockerApp.Stacks;

namespace DockerApp.Deploy;

/// <summary>What the restore from a machine backup (decision 203, <c>RestoreDesk</c>) needs of the deploys: the stack's own lock, a look at its containers, and its current files. Nothing here changes a stack.</summary>
public sealed partial class DeployDesk
{
    /// <summary>Takes the deploy lock of a stack for another job that changes it (decision 164: one at a time per stack, three machine-wide) and refuses while a guard watches it. Null: taken, and <see cref="ReleaseHold"/> gives it back.</summary>
    public Error? Hold(string stack) => GuardBusy(stack) ?? Enter(stack);

    public void ReleaseHold(string stack) => Leave(stack);

    /// <summary>
    /// Takes what runs as the stored current version, under the stack's deploy lock (decision 185), before the version is read to build something on it: an edit, an undo, a settings change (decision 213). Nothing while a deploy or a guard works on the stack (<c>busy</c>).
    /// </summary>
    public async Task<DriftResult> TakeRunningAsync(Actor actor, string stack, CancellationToken ct, DriftLook look = DriftLook.Act)
    {
        if (!StackNames.IsValid(stack)) return DriftResult.None;
        if (Hold(stack) is not null) return new DriftResult("busy");
        try { return await drift.CheckAsync(actor, stack, ct, look); }
        finally { ReleaseHold(stack); }
    }

    /// <summary>The containers of a stack as Docker shows them now; <c>Ok</c> is false when Docker cannot be asked.</summary>
    public async Task<(IReadOnlyList<ContainerFacts> Rows, bool Ok)> LookAsync(string stack, CancellationToken ct)
    {
        var running = await RunningAsync(stack, ct);
        return (running.Rows, running.Error is null);
    }

    /// <summary>The stack's row and the files of the version that runs (null when the stack is not kept, or has no version that runs).</summary>
    public async Task<(StackRow? Row, StackVersion? Current)> CurrentAsync(string stack, CancellationToken ct)
    {
        await using var tx = await Base.Data.SqlTx.BeginAsync(db, ct);
        if (await stacks.FindAsync(tx, stack, ct) is not { } row) return (null, null);
        return (row, row.CurrentVersion is { } v ? await stacks.VersionAsync(tx, row.Id, v, ct) : null);
    }

    /// <summary>Whether the containers of a stack are good (running, healthy where they have a check): the look the restore waits for after it starts the stack.</summary>
    public async Task<bool> GoodWithinAsync(string stack, CancellationToken ct)
    {
        var end = time.GetUtcNow() + timing.PlainWait;
        while (true)
        {
            var running = await RunningAsync(stack, ct);
            if (running.Error is null && GuardWatch.IsGood(running.Rows, new Dictionary<string, string>())) return true;
            if (time.GetUtcNow() > end) return false;
            await Task.Delay(timing.PlainEvery, time, ct);
        }
    }

    public StackPaths WriteFiles(string stack, StackVersion version) => files.Write(stack, version.Compose, version.Env);
}
