using Base.Core;
using Base.Data;
using Base.Service;
using DockerApp.Install;
using DockerApp.Stacks;
using Npgsql;

namespace DockerApp.Deploy;

// Decision 205 (the owner's rule of 22 Dec: a tool that overwrites but keeps the state before and has a one-button way back is Routine with an Undo). The tools restore_stack_version, rollback_stack, down_stack and uninstall_app write a note of what they changed
// (table stack_changes) and answer with its id; the undo works from that id alone, and is refused (changed_since) when the stack is not how the tool left it.

internal static class StackChanges
{
    /// <summary>The version that runs now, null when the stack is not kept or has none (then no undo is offered).</summary>
    public static async Task<int?> RunningAsync(NpgsqlDataSource db, StackStore stacks, string stack, CancellationToken ct)
    {
        await using var tx = await SqlTx.BeginAsync(db, ct);
        return (await stacks.FindAsync(tx, stack, ct))?.CurrentVersion;
    }

    public static async Task<Guid> NoteAsync(NpgsqlDataSource db, ChangeStore changes, string kind, string stack, int? from, int? to, string? address, CancellationToken ct)
    {
        await using var tx = await SqlTx.BeginAsync(db, ct);
        var id = await changes.AddAsync(tx, kind, stack, from, to, address, ct);
        await tx.CommitAsync(ct);
        return id;
    }
}

/// <summary>
/// Puts a stack back how it was before a tool changed it (decision 205): the id is the one that restore_stack_version, rollback_stack, down_stack or uninstall_app answered. A version is put back as a NEW version (the one that ran before; history is never deleted), a stack that was
/// taken down is started again with the version that runs, an app that was taken away is installed again from the catalog with its address (its data stayed). Refused <c>changed_since</c> when the stack no longer is how the tool left it, so it never undoes something else.
/// Run by the person from the page "what my AI did". Answers the job to ask about.
/// </summary>
[Tool]
public sealed class UndoStackChange(DeployDesk desk, InstallDesk installs, StackStore stacks, ChangeStore changes, NpgsqlDataSource db) : Service<Guid, UndoDone>
{
    public override ServiceInfo Info => new(Op.Execute, "docker.write");

    protected override async ValueTask<Result<UndoDone>> Run(Call<Guid> c)
    {
        StackChange? change;
        int? running;
        await using (var tx = await SqlTx.BeginAsync(db, c.Ct))
        {
            change = await changes.FindAsync(tx, c.In, c.Ct);
            running = change is null ? null : (await stacks.FindAsync(tx, change.Stack, c.Ct))?.CurrentVersion;
        }
        if (change is null) return Error.NotFound();
        var actor = Actor.Of(c.Caller);
        var byPerson = c.Caller.Via == Via.Browser;
        switch (change.Kind)
        {
            case "version":
                if (change.FromVersion is not { } back || running != change.ToVersion) return Changed;
                var saved = await desk.RestoreAsync(actor, c.Client.Address, change.Stack, back, byPerson, c.Ct);
                return saved.Ok ? new UndoDone(change.Stack, "version", saved.Value!.Version, saved.Value.Deploy?.Job) : saved.Error!;
            case "down":
                if (running is null) return Changed;
                var up = await desk.UpdateAsync(actor, c.Client.Address, change.Stack, null, byPerson, c.Ct, noPoint: true);
                return up.Ok ? new UndoDone(change.Stack, "down", up.Value!.Version, up.Value.Job) : up.Error!;
            case "uninstall":
                if (running is not null) return Changed;
                var (id, error) = await installs.StartAsync(actor, c.Client.Address, new InstallRequest(change.Stack, change.Address, null, null, false, AutoAddress: true), fromBrowser: false, c.Ct, byPerson: true);
                return id is not null ? new UndoDone(change.Stack, "uninstall", null, id) : error!;
            default:
                return Error.NotFound();
        }
    }

    private static Error Changed => Error.Conflict("changed_since", "The stack is not how that change left it, so it is not put back.");
}
