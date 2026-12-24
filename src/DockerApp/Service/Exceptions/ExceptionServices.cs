using Base.Core;
using Base.Service;
using DockerApp.Machine;
using DockerApp.Stacks;

namespace DockerApp.Exceptions;

// Slice 3c, exceptions per stack (DECISIONS 71, changed by 202): granting widens what a stack may do, so the tool is Dangerous and the person approves each call at the door; removing narrows, so it is Routine. Each grant and each removal is a line of the history.

/// <summary>The exceptions of one stack, for its page. A tool, too: reading is harmless (granting stays the owner's, DECISIONS 71).</summary>
[Tool]
public sealed class ReadExceptions(ExceptionStore store) : Service<StackName, ExceptionList>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read") { GoesOut = false, ForeignText = true };

    protected override Error? Validate(StackName input) => StackNames.IsValid(input.Name) ? null : Error.NotFound();

    protected override async ValueTask<Result<ExceptionList>> Run(Call<StackName> c) => new ExceptionList(c.In.Name, await store.OfAsync(c.Sql, c.In.Name, c.Ct));
}

/// <summary>
/// Grants one exception to one stack: what the stack may then do beyond the rules (a port, a folder, a device, the Docker socket). It widens rights, so it is Dangerous (decision 202, the owner's answer of 22 Dec): the door asks the person once, with this very
/// call, and a row never frees it; the tool has no confirm input of its own. The stack need not be taken over yet (the take-over's check is where a refusal is first seen). One line of the history.
/// </summary>
[Tool]
public sealed class GrantException(ExceptionStore store, HistoryLog history, AdoptDesk adopt, TimeProvider time) : Service<NewException, StackExceptionRow>
{
    public override ServiceInfo Info => new(Op.Write, "docker.write") { GoesOut = false, Danger = Danger.Dangerous };      // widens what a stack may do: the person approves at the door

    protected override Error? Validate(NewException input) => input.Check();

    protected override async ValueTask<Result<StackExceptionRow>> Run(Call<NewException> c)
    {
        var grant = c.In.Grant();
        var id = Ids.New();
        var at = time.GetUtcNow();
        if (!await store.AddAsync(c.Tx, id, c.In.Stack, grant, c.Caller.Name, at, c.In.Note.Trim(), c.Ct)) return Error.Conflict("exception_exists", "This exception is already allowed.");
        var actor = Actor.Of(c.Caller);
        await history.AddAsync(c.Tx, new HistoryEntry(actor.Kind, actor.Id, actor.Chat, "stack.exception_grant", c.In.Stack, grant.WithImage, "ok"), c.Ct);
        adopt.Forget(c.In.Stack);
        return new StackExceptionRow(id, c.In.Stack, grant, c.Caller.Name, at, c.In.Note.Trim());
    }
}

/// <summary>Takes one exception back: the next check of that stack refuses again what it covered. It narrows what a stack may do, so it is Routine (decision 202). One line of the history.</summary>
[Tool]
public sealed class RemoveException(ExceptionStore store, HistoryLog history, AdoptDesk adopt) : Service<ExceptionId, StackExceptionRow>
{
    public override ServiceInfo Info => new(Op.Write, "docker.write") { GoesOut = false };

    protected override Error? Validate(ExceptionId input) => input.Id == Guid.Empty ? Error.NotFound() : null;

    protected override async ValueTask<Result<StackExceptionRow>> Run(Call<ExceptionId> c)
    {
        if (await store.FindAsync(c.Tx, c.In.Id, c.Ct) is not { } row || c.In.Stack is not null && row.Stack != c.In.Stack) return Error.NotFound();
        await store.RemoveAsync(c.Tx, row.Id, c.Ct);
        var actor = Actor.Of(c.Caller);
        await history.AddAsync(c.Tx, new HistoryEntry(actor.Kind, actor.Id, actor.Chat, "stack.exception_remove", row.Stack, row.Grant.WithImage, "ok"), c.Ct);
        adopt.Forget(row.Stack);
        return row;
    }
}
