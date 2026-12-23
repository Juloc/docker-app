using Base.Core;
using Base.Service;

namespace Base.Accounts;

// The services of the shares (decision 907), every one for the signed-in person's own side: the owner and "me" are the caller, never an input (DATA-03).
// None is a tool (TOOL-04 for the accounts); giving a right is the person's own act in any case.

/// <summary>A thing of the caller and the person who gets it. The app makes sure the thing is the caller's before it calls (<see cref="PersonShareStore"/>).</summary>
public sealed record ShareThingInput(Guid Person, string Kind, string Item, bool MayWrite = false);

[NoTool("granting rights is the person's own act")]
public sealed class ShareThing(PersonShareStore shares) : Service<ShareThingInput, None>
{
    public override ServiceInfo Info => new(Op.Write, Permissions.Session) { Danger = Danger.Dangerous };

    protected override Error? Validate(ShareThingInput input) => PersonShareStore.Check(input.Kind, input.Item);

    protected override async ValueTask<Result<None>> Run(Call<ShareThingInput> c)
    {
        var done = await shares.ShareAsync(c.Tx, c.UserId, c.In.Person, c.In.Kind, c.In.Item, c.In.MayWrite, c.Ct);
        return done.Ok ? new None() : done.Error!;
    }
}

public sealed record UnshareThingInput(Guid Person, string Kind, string Item);

/// <summary>Takes one share back. Nothing shared is nothing to do.</summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class UnshareThing(PersonShareStore shares) : Service<UnshareThingInput, None>
{
    public override ServiceInfo Info => new(Op.Write, Permissions.Session);

    protected override Error? Validate(UnshareThingInput input) => PersonShareStore.Check(input.Kind, input.Item);

    protected override async ValueTask<Result<None>> Run(Call<UnshareThingInput> c)
    {
        await shares.UnshareAsync(c.Tx, c.UserId, c.In.Person, c.In.Kind, c.In.Item, c.Ct);
        return new None();
    }
}

/// <summary>Takes back everything the caller shares with one person; the number of shares that ended.</summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class UnshareAllWith(PersonShareStore shares) : Service<Guid, int>
{
    public override ServiceInfo Info => new(Op.Write, Permissions.Session);

    protected override async ValueTask<Result<int>> Run(Call<Guid> c) => await shares.UnshareAllAsync(c.Tx, c.UserId, c.In, c.Ct);
}

public sealed record SharedThingInput(string Kind, string Item);

/// <summary>Takes back every share of one thing of the caller; the number of shares that ended. For an app that deletes the thing (<see cref="PersonShareStore.UnshareThingAsync"/>).</summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class UnshareThingForAll(PersonShareStore shares) : Service<SharedThingInput, int>
{
    public override ServiceInfo Info => new(Op.Write, Permissions.Session);

    protected override Error? Validate(SharedThingInput input) => PersonShareStore.Check(input.Kind, input.Item);

    protected override async ValueTask<Result<int>> Run(Call<SharedThingInput> c) => await shares.UnshareThingAsync(c.Tx, c.UserId, c.In.Kind, c.In.Item, c.Ct);
}

public sealed record MySharesQuery(string? Kind = null, string? Item = null, string? After = null, int Limit = PageRequest.DefaultLimit);

[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class ListMyShares(PersonShareStore shares) : Service<MySharesQuery, Page<MyShare>>
{
    public override ServiceInfo Info => new(Op.Read, Permissions.Session);

    protected override async ValueTask<Result<Page<MyShare>>> Run(Call<MySharesQuery> c) => await shares.ListMineAsync(c.Sql, c.UserId, c.In.Kind, c.In.Item, c.In.After, c.In.Limit, c.Ct);
}

public sealed record SharedWithMeQuery(string? Kind = null, string? After = null, int Limit = PageRequest.DefaultLimit);

[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class ListSharedWithMe(PersonShareStore shares) : Service<SharedWithMeQuery, Page<SharedWithMe>>
{
    public override ServiceInfo Info => new(Op.Read, Permissions.Session);

    protected override async ValueTask<Result<Page<SharedWithMe>>> Run(Call<SharedWithMeQuery> c) => await shares.ListWithMeAsync(c.Sql, c.UserId, c.In.Kind, c.In.After, c.In.Limit, c.Ct);
}
