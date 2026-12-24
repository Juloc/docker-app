using Base.Core;
using DockerApp.Actions;
using DockerApp.Stacks;

namespace DockerApp.Deploy;

/// <summary>
/// The roll-out of the take-over into the store (decision 117): the one job that has taken a stack down itself and brings a saved version up, the new one or, on the way back, the version the hand-installed stack had. A person's job, so a core stack
/// may be rolled out without a guard (the guard needs something that runs; here nothing does) and the plain-update limits of a tool do not apply; the images are not pulled (an image that is on the machine is used as it is, a missing one is fetched by
/// <c>up</c>), so a locally built image of the hand version still comes back. The check of the file with the stack's exceptions still runs.
/// </summary>
public sealed partial class DeployDesk
{
    /// <summary>Brings <paramref name="version"/> up and keeps it as the version that runs when the containers run the images it names. Fixed codes: the check's, <c>deploy_busy</c>, <c>tool_failed</c>, <c>not_running</c>.</summary>
    public async Task<Result<DeployStarted>> UpTakenOverAsync(Actor actor, string? address, string stack, int version, CancellationToken ct, bool wayBack = false)
    {
        // waits up to 30 seconds for this stack's lock (a deploy of the same stack, or three running)
        var until = time.GetUtcNow() + TimeSpan.FromSeconds(30);
        while (Enter(stack) is { } locked)
        {
            if (time.GetUtcNow() >= until) return locked;
            await Task.Delay(TimeSpan.FromMilliseconds(100), time, CancellationToken.None);
        }
        try
        {
            StackRow row;
            StackVersion target;
            await using (var tx = await Base.Data.SqlTx.BeginAsync(db, ct))
            {
                if (await stacks.FindAsync(tx, stack, ct) is not { } found) return Error.NotFound();
                if (await stacks.VersionAsync(tx, found.Id, version, ct) is not { } v) return Error.NotFound();
                (row, target) = (found, v);
            }
            var rendered = await RenderAsync(stack, target, ct, wayBack);
            if (rendered.Error is { } bad) return bad;
            long line = 0;
            await InTxAsync(async tx => line = await history.AddAsync(tx, new HistoryEntry(actor.Kind, actor.Id, actor.Chat, "stack.take_over_up", stack, "version " + target.Version, "started"), CancellationToken.None));
            var paths = files.Write(stack, target.Compose, target.Env);
            var up = await compose.UpAsync(stack, paths.Compose, paths.Env, false, null, ct);
            if (!up.Ok)
            {
                var failure = ComposeFailure(up, target.Env, target.Compose);
                await InTxAsync(async tx => await history.SetResultAsync(tx, line, "failed:" + failure.Code, CancellationToken.None));
                return failure;
            }
            await InTxAsync(async tx => await Keep(tx, row, target, null, new Dictionary<string, string>()));
            var seen = await WaitUntilAsync(stack, rendered.Images!, ct);
            await InTxAsync(async tx => await history.SetResultAsync(tx, line, seen ? "ok" : "failed:not_running", CancellationToken.None));
            _ = machine.RefreshAsync(CancellationToken.None);
            return seen ? new DeployStarted("", stack, target.Version, false, []) : Error.Conflict("not_running", "The containers did not run in time.");
        }
        finally { Leave(stack); }
    }

    /// <summary>Waits until the stack's health row (when it has one) says the app answers, as the guard looks at it: false when it never does in the first-good time. A stack without a health row is fine at once.</summary>
    public async Task<bool> WaitHealthyAsync(string stack, CancellationToken ct)
    {
        if (!Health().TryGetValue(stack, out var health)) return true;
        var running = await RunningAsync(stack, ct);
        if (running.Error is not null || running.Images is null) return false;
        return await WatchAsync(stack, running.Images, health, timing.FirstGood, ct);
    }

    /// <summary>A Compose text as Compose renders it (JSON, <c>--no-env-resolution</c>), for looking at only: the take-over reads the names of a block's volumes from it. Fixed codes: <c>compose_unavailable</c>, <c>compose_unreadable</c>.</summary>
    public async Task<Result<string>> ConfigJsonAsync(string stack, string composeText, string env, CancellationToken ct)
    {
        var folder = files.FolderOf(stack);
        var existed = Directory.Exists(folder);
        try
        {
            using var scratch = files.Scratch(stack, composeText, env);
            var config = await compose.ConfigAsync(stack, scratch.Paths.Compose, ct);
            if (config.Code is "unavailable" or "timeout") return ComposeFailure(config);
            return config.Ok ? config.Output : Error.Conflict("compose_unreadable", "Docker Compose cannot read the file.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return Error.Conflict("compose_unavailable", "Docker Compose cannot be run."); }
        finally
        {
            if (!existed) try { Directory.Delete(folder); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>How far the app reaches a project (<see cref="StackReach"/>), for the take-over's look: kept, in place, or engine only.</summary>
    public string Reach(bool kept, DockerApp.Adopt.FoundProject? project) => ReachOf(kept, project);
}
