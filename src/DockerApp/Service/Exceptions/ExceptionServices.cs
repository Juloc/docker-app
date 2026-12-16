using Base.Core;
using Base.Service;
using DockerApp.Machine;
using DockerApp.Stacks;

namespace DockerApp.Exceptions;

// Slice 3c, exceptions per stack (DECISIONS 71). They are the owner's: a person in the browser grants and removes them, an AI never does (and so never gets a way round the check). Each grant and each removal is a line of the history.

/// <summary>The exceptions of one stack, for its page. Not a tool: what a stack is allowed beyond the rules is for the owner's eyes.</summary>
[NoTool("exceptions to the rules are the owner's to see and change; an AI works inside the rules")]
public sealed class ReadExceptions(ExceptionStore store) : Service<StackName, ExceptionList>
{
    public override ServiceInfo Info => new(Op.Read, "docker.read");

    protected override Error? Validate(StackName input) => StackNames.IsValid(input.Name) ? null : Error.NotFound();

    protected override async ValueTask<Result<ExceptionList>> Run(Call<StackName> c) => new ExceptionList(c.In.Name, await store.OfAsync(c.Sql, c.In.Name, c.Ct));
}

/// <summary>
/// Grants one exception to one stack: the owner has seen the refusal and the sentence that says what the stack may then do, and says yes. Only a person in the browser may (<c>person_only</c>): no AI and no key can widen what a stack may do.
/// The stack need not be taken over yet (the take-over's check is where a refusal is first seen). One line of the history.
/// </summary>
[NoTool("only the owner in the browser widens what a stack may do (DECISIONS 71)")]
public sealed class GrantException(ExceptionStore store, HistoryLog history, AdoptDesk adopt, TimeProvider time) : Service<NewException, StackExceptionRow>
{
    public override ServiceInfo Info => new(Op.Write, "docker.write");

    protected override Error? Validate(NewException input) => input.Check();

    protected override async ValueTask<Result<StackExceptionRow>> Run(Call<NewException> c)
    {
        if (c.Caller.Via != Via.Browser) return Error.Forbidden("person_only", "Only a person can allow an exception.");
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

/// <summary>Takes one exception back: the next check of that stack refuses again what it covered. Only a person in the browser. One line of the history.</summary>
[NoTool("only the owner in the browser changes what a stack may do (DECISIONS 71)")]
public sealed class RemoveException(ExceptionStore store, HistoryLog history, AdoptDesk adopt) : Service<ExceptionId, StackExceptionRow>
{
    public override ServiceInfo Info => new(Op.Write, "docker.write");

    protected override Error? Validate(ExceptionId input) => input.Id == Guid.Empty ? Error.NotFound() : null;

    protected override async ValueTask<Result<StackExceptionRow>> Run(Call<ExceptionId> c)
    {
        if (c.Caller.Via != Via.Browser) return Error.Forbidden("person_only", "Only a person can take an exception back.");
        if (await store.FindAsync(c.Tx, c.In.Id, c.Ct) is not { } row || c.In.Stack is not null && row.Stack != c.In.Stack) return Error.NotFound();
        await store.RemoveAsync(c.Tx, row.Id, c.Ct);
        var actor = Actor.Of(c.Caller);
        await history.AddAsync(c.Tx, new HistoryEntry(actor.Kind, actor.Id, actor.Chat, "stack.exception_remove", row.Stack, row.Grant.WithImage, "ok"), c.Ct);
        adopt.Forget(row.Stack);
        return row;
    }
}
