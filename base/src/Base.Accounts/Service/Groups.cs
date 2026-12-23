using Base.Core;
using Base.Service;

namespace Base.Accounts;

// The services of the groups (decision 906). A change is the administrator's (area Admin, the permission of the people, and the role itself in the store).

[NoTool("granting rights is the person's own act")]
public sealed class CreatePersonGroup(PersonGroupStore groups) : Service<string, PersonGroup>
{
    public override ServiceInfo Info => new(Op.Write, BasePermissions.People, Area.Admin);

    protected override async ValueTask<Result<PersonGroup>> Run(Call<string> c) => await groups.CreateAsync(c.Tx, c.Caller, c.In, c.Client.Address, c.Ct);
}

public sealed record RenamePersonGroupInput(Guid Group, string Name);

[NoTool("granting rights is the person's own act")]
public sealed class RenamePersonGroup(PersonGroupStore groups) : Service<RenamePersonGroupInput, None>
{
    public override ServiceInfo Info => new(Op.Write, BasePermissions.People, Area.Admin);

    protected override async ValueTask<Result<None>> Run(Call<RenamePersonGroupInput> c)
    {
        var done = await groups.RenameAsync(c.Tx, c.Caller, c.In.Group, c.In.Name, c.Client.Address, c.Ct);
        return done.Ok ? new None() : done.Error!;
    }
}

[NoTool("granting rights is the person's own act")]
public sealed class RemovePersonGroup(PersonGroupStore groups) : Service<Guid, None>
{
    public override ServiceInfo Info => new(Op.Write, BasePermissions.People, Area.Admin) { Danger = Danger.Dangerous };

    protected override async ValueTask<Result<None>> Run(Call<Guid> c)
    {
        var done = await groups.RemoveAsync(c.Tx, c.Caller, c.In, c.Client.Address, c.Ct);
        return done.Ok ? new None() : done.Error!;
    }
}

public sealed record GroupMemberInput(Guid Group, Guid Person);

[NoTool("granting rights is the person's own act")]
public sealed class AddGroupMember(PersonGroupStore groups) : Service<GroupMemberInput, None>
{
    public override ServiceInfo Info => new(Op.Write, BasePermissions.People, Area.Admin) { Danger = Danger.Dangerous };

    protected override async ValueTask<Result<None>> Run(Call<GroupMemberInput> c)
    {
        var done = await groups.AddMemberAsync(c.Tx, c.Caller, c.In.Group, c.In.Person, c.Client.Address, c.Ct);
        return done.Ok ? new None() : done.Error!;
    }
}

[NoTool("granting rights is the person's own act")]
public sealed class RemoveGroupMember(PersonGroupStore groups) : Service<GroupMemberInput, None>
{
    public override ServiceInfo Info => new(Op.Write, BasePermissions.People, Area.Admin) { Danger = Danger.Dangerous };

    protected override async ValueTask<Result<None>> Run(Call<GroupMemberInput> c)
    {
        var done = await groups.RemoveMemberAsync(c.Tx, c.Caller, c.In.Group, c.In.Person, c.Client.Address, c.Ct);
        return done.Ok ? new None() : done.Error!;
    }
}

/// <summary>Whose groups: null means the caller's own. Another person's groups are for the administrator alone.</summary>
public sealed record PersonGroupsQuery(Guid? Person = null);

[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class ReadPersonGroups(PersonGroupStore groups) : Service<PersonGroupsQuery, IReadOnlyList<PersonGroup>>
{
    public override ServiceInfo Info => new(Op.Read, Permissions.Session);

    protected override async ValueTask<Result<IReadOnlyList<PersonGroup>>> Run(Call<PersonGroupsQuery> c)
    {
        var person = c.In.Person ?? c.UserId;
        if (person != c.UserId && c.Caller.Role != Permissions.AdminRole) return Error.Forbidden();
        return (await groups.OfPersonAsync(c.Sql, person, c.Ct)).ToArray();
    }
}

/// <summary>Which people of the own groups: the ones after this name, at most this many.</summary>
public sealed record OwnPeopleQuery(string? After = null, int Limit = PageRequest.DefaultLimit);

/// <summary>The people of the caller's own groups, id and display name only (decision 906).</summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class ListOwnPeople(OwnGroupDirectory directory) : Service<OwnPeopleQuery, Page<OwnPerson>>
{
    public override ServiceInfo Info => new(Op.Read, Permissions.Session);

    protected override async ValueTask<Result<Page<OwnPerson>>> Run(Call<OwnPeopleQuery> c) => await directory.ListAsync(c.Sql, c.UserId, c.In.After, c.In.Limit, c.Ct);
}
