using Base.Core;
using DockerApp.Actions;
using DockerApp.Stacks;

namespace DockerApp.Deploy;

/// <summary>The restart of a stack's running containers in place (decision 174, the store's connect): nothing is deployed, no file is read or written, no image is fetched and no version is saved, so the app reads what a person or the store put into its data folder.</summary>
public sealed partial class DeployDesk
{
    /// <summary>
    /// Restarts the containers of a stack that runs (Docker's own restart of the project, the same the stack page's button does) and waits until every one runs again and those with a health check are healthy. Never <c>compose up</c>, never a stored or catalog file:
    /// the containers keep the image and settings they have. Fixed codes: <c>protected</c> and the other refusals of <see cref="Refuse"/>, <c>deploy_busy</c>, <c>deploy_audit</c>, <c>tool_failed</c>, <c>not_running</c>.
    /// </summary>
    public async Task<Result<StackDone>> RestartInPlaceAsync(Actor actor, string? address, string stack, CancellationToken ct)
    {
        if (Refuse(stack) is { } refused) return refused;
        if (Enter(stack) is { } locked) return locked;                                  // the stack's own lock and the three-at-once limit (decision 164)
        try
        {
            if (GuardWatches(stack)) return Error.Conflict("deploy_busy", "A guard is watching a deploy.");
            if (!await NoteAsync(actor.Id, address, StartEvent, "restart_stack " + stack)) return Error.Conflict("deploy_audit", "The note of this restart could not be written, so it did not start.");
            long line = 0;
            await InTxAsync(async tx => line = await history.AddAsync(tx, new HistoryEntry(actor.Kind, actor.Id, actor.Chat, "stack.restart", stack, "in place", "started"), CancellationToken.None));
            var before = await RunningAsync(stack, ct);
            var mustRun = before.Rows.Where(r => r.State == "running").Select(r => r.Name).ToHashSet();       // a one-shot that ended with 0 is fine, but what ran must run again
            var act = await docker.ActAsync("project", "restart", stack, _ => { }, ct);
            if (!act.Ok)
            {
                await InTxAsync(async tx => await history.SetResultAsync(tx, line, "failed:tool_failed", CancellationToken.None));
                await NoteAsync(actor.Id, address, FailedEvent, Detail(stack, null, null, null, "tool_failed"));
                return Error.Conflict("tool_failed", "Docker could not restart the containers (" + act.Code + ").");
            }
            var seen = await WaitRunningAgainAsync(stack, mustRun, ct);
            await InTxAsync(async tx => await history.SetResultAsync(tx, line, seen ? "ok" : "failed:not_running", CancellationToken.None));
            await NoteAsync(actor.Id, address, seen ? OkEvent : FailedEvent, Detail(stack, null, null, null, seen ? null : "not_running"));
            _ = machine.RefreshAsync(CancellationToken.None);
            return seen ? new StackDone(stack, "restart", StackReach.Kept, 1) : Error.Conflict("not_running", "The containers did not run in time.");
        }
        finally { Leave(stack); }
    }

    /// <summary>Waits (as long as a plain update does) until the containers that ran before run again and the others are fine, those with a health check healthy.</summary>
    private async Task<bool> WaitRunningAgainAsync(string stack, IReadOnlySet<string> mustRun, CancellationToken ct)
    {
        var end = time.GetUtcNow() + timing.PlainWait;
        while (true)
        {
            var now = await RunningAsync(stack, ct);
            if (now.Error is null && GuardWatch.IsGood(now.Rows, new Dictionary<string, string>()) && mustRun.All(n => now.Rows.Any(r => r.Name == n && r.State == "running"))) return true;
            if (time.GetUtcNow() > end) return false;
            await Task.Delay(timing.PlainEvery, time, ct);
        }
    }
}
