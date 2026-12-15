using Base.Core;
using DockerApp.Actions;
using DockerApp.Stacks;

namespace DockerApp.Deploy;

/// <summary>The restart of a kept stack with the version that runs now (decision 163, the store's connect): the containers are made again from the saved file, nothing is pulled and no version is saved, so the app reads what a person or the store put into its data folder.</summary>
public sealed partial class DeployDesk
{
    /// <summary>
    /// Makes the containers of a kept stack again (<c>up -d --force-recreate</c>) from its current version and waits until they run. Volumes and settings stay, no image is fetched. Fixed codes: <c>protected</c> and the other refusals of <see cref="Refuse"/>,
    /// <c>not_found</c>, <c>no_baseline</c>, <c>deploy_busy</c>, the check's, <c>tool_failed</c>, <c>not_running</c>.
    /// </summary>
    public async Task<Result<StackDone>> RestartCurrentAsync(Actor actor, string? address, string stack, CancellationToken ct)
    {
        if (Refuse(stack) is { } refused) return refused;
        if (Enter(stack) is { } locked) return locked;                                  // the stack's own lock and the three-at-once limit (decision 164)
        try
        {
            if (GuardWatches(stack)) return Error.Conflict("deploy_busy", "A guard is watching a deploy.");
            StackVersion target;
            await using (var tx = await Base.Data.SqlTx.BeginAsync(db, ct))
            {
                if (await stacks.FindAsync(tx, stack, ct) is not { } row) return Error.NotFound();
                if (row.CurrentVersion is not { } current || await stacks.VersionAsync(tx, row.Id, current, ct) is not { } v) return Error.Conflict("no_baseline", "This stack has no version that runs yet.");
                target = v;
            }
            var rendered = await RenderAsync(stack, target, ct);
            if (rendered.Error is { } bad) return bad;
            if (!await NoteAsync(actor.Id, address, StartEvent, "restart_stack " + stack)) return Error.Conflict("deploy_audit", "The note of this deploy could not be written, so it did not start.");
            long line = 0;
            await InTxAsync(async tx => line = await history.AddAsync(tx, new HistoryEntry(actor.Kind, actor.Id, actor.Chat, "stack.restart", stack, "version " + target.Version, "started"), CancellationToken.None));
            var paths = files.Write(stack, target.Compose, target.Env);
            var up = await compose.UpAsync(stack, paths.Compose, paths.Env, true, null, ct);
            if (!up.Ok)
            {
                await InTxAsync(async tx => await history.SetResultAsync(tx, line, "failed:tool_failed", CancellationToken.None));
                await NoteAsync(actor.Id, address, FailedEvent, Detail(stack, null, target.Version, null, "tool_failed"));
                return ComposeFailure(up);
            }
            var seen = await WaitUntilAsync(stack, rendered.Images!, ct);
            await InTxAsync(async tx => await history.SetResultAsync(tx, line, seen ? "ok" : "failed:not_running", CancellationToken.None));
            await NoteAsync(actor.Id, address, seen ? OkEvent : FailedEvent, Detail(stack, null, target.Version, null, seen ? null : "not_running"));
            _ = machine.RefreshAsync(CancellationToken.None);
            return seen ? new StackDone(stack, "restart", StackReach.Kept, 1) : Error.Conflict("not_running", "The containers did not run in time.");
        }
        finally { Leave(stack); }
    }
}
