using Base.Core;
using Base.Data;
using Base.Service;

namespace Base.Accounts;

/// <summary>
/// The groups of an app (decision 906). Every change is the administrator's alone (the store checks the role itself, so no caller can forget it) and leaves a line in the
/// administrator's security history that names ids only. The statements run in the transaction of the caller, so a change and its line are kept or dropped together.
/// </summary>
public sealed class PersonGroupStore(TimeProvider clock, AuditStore audit)
{
    public const int MaxName = 60;

    /// <summary>
    /// The lock of the memberships, held to the end of the transaction ("BASEGRUP"): whoever changes them takes it alone, a new share takes it shared. So two removals at once cannot each still see the group the other one takes away,
    /// and a share made at that moment cannot be left over.
    /// </summary>
    internal const long MembershipLock = 0x42415345_47525550;

    private static readonly Error NoGroup = Error.NotFound("group.unknown", "No such group.");
    private static readonly Error NoPerson = Error.NotFound("people.unknown", "No such person.");

    public async Task<Result<PersonGroup>> CreateAsync(SqlTx tx, Caller admin, string? name, string? ip, CancellationToken ct = default)
    {
        if (Refused(admin) is { } no) return no;
        var v = new Validator();
        var clean = v.Text("name", name, MaxName);
        if (v.Error is { } wrong) return wrong;
        var id = Ids.New();
        await tx.ExecAsync("insert into person_groups (id, name, created_at, updated_at, created_by, updated_by) values ($1, $2, $3, $3, $4, $4)", ct, id, clean, clock.GetUtcNow(), admin.UserId);
        await AuditAsync(tx, admin, "group.create", ip, $"group={id:N}", ct);
        return new PersonGroup(id, clean);
    }

    public async Task<Result> RenameAsync(SqlTx tx, Caller admin, Guid group, string? name, string? ip, CancellationToken ct = default)
    {
        if (Refused(admin) is { } no) return no;
        var v = new Validator();
        var clean = v.Text("name", name, MaxName);
        if (v.Error is { } wrong) return wrong;
        if (await tx.ExecAsync("update person_groups set name = $2, updated_at = $3, updated_by = $4 where id = $1", ct, group, clean, clock.GetUtcNow(), admin.UserId) == 0) return NoGroup;
        await AuditAsync(tx, admin, "group.rename", ip, $"group={group:N}", ct);
        return Result.Success;
    }

    /// <summary>Removes the group and its memberships, and ends the shares between members who have no other group in common.</summary>
    public async Task<Result> RemoveAsync(SqlTx tx, Caller admin, Guid group, string? ip, CancellationToken ct = default)
    {
        if (Refused(admin) is { } no) return no;
        await LockAsync(tx, ct);
        var members = await tx.QueryAsync("select user_id from person_group_members where group_id = $1", static r => r.GetGuid(0), ct, group);
        if (await tx.ExecAsync("delete from person_groups where id = $1", ct, group) == 0) return NoGroup;
        await PersonShareStore.EndWithoutCommonGroupAsync(tx, [.. members], admin.UserId, clock.GetUtcNow(), ct);
        await AuditAsync(tx, admin, "group.remove", ip, $"group={group:N}", ct);
        return Result.Success;
    }

    /// <summary>Puts a person into a group. A person who is a member already stays one and nothing is written.</summary>
    public async Task<Result> AddMemberAsync(SqlTx tx, Caller admin, Guid group, Guid person, string? ip, CancellationToken ct = default)
    {
        if (Refused(admin) is { } no) return no;
        await LockAsync(tx, ct);
        // for share: a group or a person removed at the same moment waits for this transaction
        if ((await tx.QueryAsync("select 1 from person_groups where id = $1 for share", static r => 1, ct, group)).Count == 0) return NoGroup;
        if ((await tx.QueryAsync("select 1 from users where id = $1 and state <> $2 for share", static r => 1, ct, person, PersonState.Registering)).Count == 0) return NoPerson;
        var added = await tx.ExecAsync("insert into person_group_members (group_id, user_id, created_at, updated_at, created_by, updated_by) values ($1, $2, $3, $3, $4, $4) on conflict do nothing", ct,
            group, person, clock.GetUtcNow(), admin.UserId);
        if (added > 0) await AuditAsync(tx, admin, "group.member.add", ip, $"group={group:N} person={person:N}", ct);
        return Result.Success;
    }

    /// <summary>Takes a person out of a group, and ends the shares with everybody they have no group in common with any more. A person who is no member changes nothing.</summary>
    public async Task<Result> RemoveMemberAsync(SqlTx tx, Caller admin, Guid group, Guid person, string? ip, CancellationToken ct = default)
    {
        if (Refused(admin) is { } no) return no;
        await LockAsync(tx, ct);
        if ((await tx.QueryAsync("select 1 from person_groups where id = $1", static r => 1, ct, group)).Count == 0) return NoGroup;
        if (await tx.ExecAsync("delete from person_group_members where group_id = $1 and user_id = $2", ct, group, person) > 0)
        {
            await PersonShareStore.EndWithoutCommonGroupAsync(tx, [person], admin.UserId, clock.GetUtcNow(), ct);
            await AuditAsync(tx, admin, "group.member.remove", ip, $"group={group:N} person={person:N}", ct);
        }
        return Result.Success;
    }

    /// <summary>The groups one person is a member of, by name. Whom the caller may ask about is the service's matter.</summary>
    public async Task<IReadOnlyList<PersonGroup>> OfPersonAsync(ISqlRead sql, Guid person, CancellationToken ct = default) =>
        await sql.QueryAsync("select g.id, g.name from person_groups g join person_group_members m on m.group_id = g.id where m.user_id = $1 order by lower(g.name), g.id",
            static r => new PersonGroup(r.GetGuid(0), r.GetString(1)), ct, person);

    // a statement of its own: what follows takes its snapshot after the lock is held
    private static ValueTask<int> LockAsync(SqlTx tx, CancellationToken ct) => tx.ExecAsync("select pg_advisory_xact_lock($1)", ct, MembershipLock);

    private static Error? Refused(Caller admin) => admin.Role == Permissions.AdminRole ? null : Error.Forbidden();

    private Task AuditAsync(SqlTx tx, Caller admin, string evt, string? ip, string detail, CancellationToken ct) => audit.AddAsync(tx, admin.Name, evt, ip, detail, ct);
}
