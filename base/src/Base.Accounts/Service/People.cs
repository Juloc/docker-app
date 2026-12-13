using Base.Core;
using Base.Data;
using Base.Service;
using Microsoft.Extensions.Logging;

namespace Base.Accounts;

/// <summary>A person of the list with the end of their open invitation (null when they have none).</summary>
public sealed record PersonListed(PersonRow Person, DateTimeOffset? InviteUntil);

/// <summary>Which people: the ones after this name (a cursor of <see cref="Cursor"/>; null or none of ours starts at the first), at most this many.</summary>
public sealed record PeopleQuery(string? After, int Limit)
{
    public const int DefaultLimit = 50;
}

/// <summary>
/// The people of the app (administration), one page by cursor on the name (LIST-01): the rows after the last one seen, one more than asked so the page knows whether there is a next one, each with the end of the open invitation, all in ONE statement
/// on one trip, however many people there are. Whoever holds <see cref="BasePermissions.People"/> (the role admin always) may ask. An account that has not finished its own setup and has no invitation is not a person yet and is not listed (as in 0.x).
/// </summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class ListPeople(TimeProvider clock) : Service<PeopleQuery, Page<PersonListed>>
{
    public override ServiceInfo Info => new(Op.Read, BasePermissions.People, Area.Admin);

    protected override async ValueTask<Result<Page<PersonListed>>> Run(Call<PeopleQuery> c)
    {
        var limit = Math.Clamp(c.In.Limit, 1, PageRequest.MaxLimit);
        var after = Cursor.TryDecode(c.In.After, 1, out var parts) ? parts[0] : "";
        var rows = await c.Sql.QueryAsync(UserStore.PeoplePageSql, UserStore.ReadListed, c.Ct, clock.GetUtcNow(), after, limit + 1);
        return Page<PersonListed>.From(rows, limit, p => Cursor.Encode(p.Person.Name.ToLowerInvariant()));
    }
}

/// <summary>One person (a page that names a person: "Delete anna?"), as the list shows them; "no such person" when the id is none.</summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class ReadPerson(TimeProvider clock) : Service<Guid, PersonListed>
{
    public override ServiceInfo Info => new(Op.Read, BasePermissions.People, Area.Admin);

    protected override async ValueTask<Result<PersonListed>> Run(Call<Guid> c)
    {
        var rows = await c.Sql.QueryAsync(UserStore.PersonSql, UserStore.ReadListed, c.Ct, clock.GetUtcNow(), c.In);
        return rows.Count == 1 ? rows[0] : Error.NotFound("people.unknown", "No such person.");
    }
}

/// <summary>The roles of the app, for a form that names one (the same list the people service holds).</summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class ReadRoles(AppRoles roles) : Service<None, IReadOnlyList<AppRole>>
{
    public override ServiceInfo Info => new(Op.Read, BasePermissions.People, Area.Admin);

    protected override ValueTask<Result<IReadOnlyList<AppRole>>> Run(Call<None> c) => ValueTask.FromResult<Result<IReadOnlyList<AppRole>>>(roles.All.ToArray());
}

/// <summary>One person and the roles of the app: what the page that changes a role shows.</summary>
public sealed record PersonWithRoles(PersonListed Person, IReadOnlyList<AppRole> Roles);

/// <summary>The page read of "change the role": the person (as the list shows them) and the roles of the app, which are in memory, so it is one call and one statement (design 6, one page read).</summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class ReadPersonWithRoles(TimeProvider clock, AppRoles roles) : Service<Guid, PersonWithRoles>
{
    public override ServiceInfo Info => new(Op.Read, BasePermissions.People, Area.Admin);

    protected override async ValueTask<Result<PersonWithRoles>> Run(Call<Guid> c)
    {
        var rows = await c.Sql.QueryAsync(UserStore.PersonSql, UserStore.ReadListed, c.Ct, clock.GetUtcNow(), c.In);
        return rows.Count == 1 ? new PersonWithRoles(rows[0], roles.All.ToArray()) : Error.NotFound("people.unknown", "No such person.");
    }
}

/// <summary>The name and the role of a new person.</summary>
public sealed record AddPersonInput(string Name, string Role);

/// <summary>
/// Makes a person by invitation (AUTH-11): the answer holds the person and the invitation, whose token is shown to the administrator ONCE. The logic checks the name (1 to 32 of a-z, 0-9, dot, dash, underscore), that the role exists and that
/// the name is free, and writes the history with the name of the administrator (AUTH-10). Execute: the logic owns its statements (a person and an invitation, in order) and hashes nothing; it sits here with the other people services.
/// </summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class AddPerson(PeopleService people) : Service<AddPersonInput, PersonCreated>
{
    public override ServiceInfo Info => new(Op.Execute, BasePermissions.People, Area.Admin) { Danger = Danger.Dangerous };

    protected override Error? Validate(AddPersonInput input)
    {
        var v = new Validator();
        v.Text("name", input.Name, 100);
        v.Text("role", input.Role, 40);
        return v.Error;
    }

    protected override async ValueTask<Result<PersonCreated>> Run(Call<AddPersonInput> c) =>
        await people.CreateAsync(CallerIdentity.Of(c), c.In.Name, c.In.Role, c.Client.Address, c.Ct);
}

/// <summary>A new invitation link for a person who has not finished the setup: the old link stops working at once (one link per person), and the new token is shown once.</summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class InvitePersonAgain(PeopleService people) : Service<Guid, Invitation>
{
    public override ServiceInfo Info => new(Op.Execute, BasePermissions.People, Area.Admin);

    protected override async ValueTask<Result<Invitation>> Run(Call<Guid> c) =>
        await people.ReinviteAsync(CallerIdentity.Of(c), c.In, c.Client.Address, c.Ct);
}

public sealed record SetRoleInput(Guid Person, string Role);

/// <summary>
/// Changes the one role of a person. The last active administrator cannot lose the role (AUTH-12, in the logic and again in the statement), and the role of a person of the hub comes from the hub. The change applies at once: the
/// guard reads the role from the database, so a session that is open sees it on its next request.
/// </summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class SetPersonRole(PeopleService people) : Service<SetRoleInput, None>
{
    public override ServiceInfo Info => new(Op.Execute, BasePermissions.People, Area.Admin) { Danger = Danger.Dangerous };

    protected override Error? Validate(SetRoleInput input)
    {
        var v = new Validator();
        v.Text("role", input.Role, 40);
        return v.Error;
    }

    protected override async ValueTask<Result<None>> Run(Call<SetRoleInput> c)
    {
        var done = await people.SetRoleAsync(CallerIdentity.Of(c), c.In.Person, c.In.Role, c.Client.Address, c.Ct);
        return done.Ok ? new None() : done.Error!;
    }
}

public sealed record BlockInput(Guid Person, bool Blocked);

/// <summary>Blocks or unblocks a person. Blocking ends every session of theirs at once; nobody blocks themselves and the last active administrator cannot be blocked (AUTH-12).</summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class BlockPerson(PeopleService people) : Service<BlockInput, None>
{
    public override ServiceInfo Info => new(Op.Execute, BasePermissions.People, Area.Admin) { Danger = Danger.Dangerous };

    protected override async ValueTask<Result<None>> Run(Call<BlockInput> c)
    {
        var done = await people.SetBlockedAsync(CallerIdentity.Of(c), c.In.Person, c.In.Blocked, c.Client.Address, c.Ct);
        return done.Ok ? new None() : done.Error!;
    }
}

/// <summary>
/// Deletes a person for good: the person, their devices, their settings and invitations go with the row. Nobody deletes themselves and the last active administrator stays (AUTH-12). It is a step with a step-up (1.2, AUTH-15, decision 346): the
/// administrator confirms who they are first (the purpose <c>people.delete</c>), so a session left open cannot be used to remove a person; the page asks "Delete anna?" and the post that meets the missing proof is run again after it (one press).
/// </summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class DeletePerson(PeopleService people, IEnumerable<IPersonDeleting>? hooks = null, ILogger<DeletePerson>? log = null) : Service<DeletePersonInput, None>
{
    public override ServiceInfo Info => new(Op.Execute, BasePermissions.People, Area.Admin) { StepUp = "people.delete" };          // a step-up is Critical (SVC-02)

    protected override async ValueTask<Result<None>> Run(Call<DeletePersonInput> c)
    {
        // what the app's hooks offer is read and the choice checked BEFORE anything is deleted: a key that was not offered is refused (400) and the person stays
        var asked = PersonDeleteHooks.Asked(hooks ?? [], c.In.Person);
        var keys = PersonDeleteHooks.Resolve(asked, c.In.Chosen);
        if (!keys.Ok) return keys.Error!;
        var logger = log ?? (ILogger)Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
        // the app's hooks may veto (decision 588): PeopleService asks them, after the cheap refusals and before the row goes
        var done = await people.DeleteAsync(c.Caller, c.In.Person, c.Client.Address, c.Ct);
        if (!done.Ok) return done.Error!;
        // the delete has committed: each hook is told once with its key (a fault of a hook is logged, the person stays deleted)
        await PersonDeleteHooks.NotifyAsync(asked, keys.Value, c.In.Person, logger, CancellationToken.None);
        return new None();
    }
}

/// <summary>
/// The input of <see cref="DeletePerson"/>: the person, and the key chosen for each hook that asked (<see cref="IPersonDeleting"/>, in the order of their registration; empty or missing means the default). A <see cref="Guid"/> converts to it, so a call with
/// the id alone still works for an app with no hook.
/// </summary>
public sealed record DeletePersonInput(Guid Person, IReadOnlyList<string>? Chosen = null)
{
    public static implicit operator DeletePersonInput(Guid person) => new(person);
}

/// <summary>One person and the newest entries of their security history: what the page of the history shows.</summary>
public sealed record PersonWithHistory(PersonListed Person, IReadOnlyList<AuditEntry> History);

/// <summary>
/// The page read of the security history of one person (the newest 50 entries, AUTH-10) for the administrator: the person (as the list shows them) and their history travel as ONE batch, so the page is one call and two trips; "no such person"
/// when the id is none. The history is found by the id of the person, never by the name (decision 382). Never a secret in it (AUTH-10).
/// </summary>
[NoTool("a service of the accounts is never a tool (TOOL-04)")]
public sealed class ReadPersonWithHistory(TimeProvider clock) : Service<Guid, PersonWithHistory>
{
    public override ServiceInfo Info => new(Op.Read, BasePermissions.People, Area.Admin);

    protected override async ValueTask<Result<PersonWithHistory>> Run(Call<Guid> c)
    {
        var batch = c.Sql.Batch();
        var person = batch.Add(UserStore.PersonSql, UserStore.ReadListed, clock.GetUtcNow(), c.In);
        var history = batch.Add(AuditStore.ListForPersonSql, AuditStore.Read, c.In, 50);
        await batch.RunAsync(c.Ct);
        return person.Items.Count == 1 ? new PersonWithHistory(person.Items[0], history.Items) : Error.NotFound("people.unknown", "No such person.");
    }
}
