using Base.Core;
using Base.Data;

namespace Base.Accounts;

/// <summary>
/// One named thing shared by its owner with one person of an own group, read-only or read-and-write (decision 907). A thing is a kind (the app's word, such as <c>list</c>) and an item (its id as text).
/// <para>
/// The base knows no table behind a kind, so the app does two things: before <see cref="ShareAsync"/> it makes sure the thing is the caller's, and at every check it names the owner it read from its OWN row,
/// never one from the request. Then a receiver cannot pass a share on: what they share is a thing of their own name and matches nothing of the owner.
/// </para>
/// The <c>person</c>, <c>owner</c> and <c>me</c> that stand for the signed-in caller are the caller's id, never an input of theirs (DATA-03).
/// </summary>
public sealed class PersonShareStore(TimeProvider clock)
{
    public const int MaxKind = 40, MaxItem = 200;

    // the same answer for a person who does not exist, one outside the own groups, a blocked one and the caller themselves: a share tells nothing about who is there
    private static readonly Error NoPerson = Error.NotFound("people.unknown", "No such person.");

    /// <summary>
    /// Shares the thing, or changes what the person may do with it. A change is written to the log; a share that is already so writes nothing.
    /// An owner may always lower a share that is there to reading, also while the other person is blocked; a new share and writing ask for the own group and two active people.
    /// </summary>
    public async Task<Result> ShareAsync(SqlTx tx, Guid owner, Guid person, string? kind, string? item, bool mayWrite, CancellationToken ct = default)
    {
        if (Check(kind, item) is { } wrong) return wrong;
        if (!mayWrite && await LowerAsync(tx, owner, person, kind!, item!, ct)) return Result.Success;
        // a change of the memberships that runs now is waited for, so the statement below sees what it left (PersonGroupStore)
        await tx.ExecAsync("select pg_advisory_xact_lock_shared($1)", ct, PersonGroupStore.MembershipLock);
        // one statement: the rule of the own group, the share and its line are kept together or not at all
        var found = await tx.QueryAsync("""
            with ok as (select 1 where exists (select 1 from person_peers p where p.person_id = $1 and p.peer_id = $2)),
            made as (
              insert into person_shares as s (owner_id, person_id, kind, item, may_write, created_at, updated_at, created_by, updated_by)
              select $1, $2, $3, $4, $5, $6, $6, $1, $1 from ok
              on conflict (owner_id, kind, item, person_id) do update set may_write = excluded.may_write, updated_at = excluded.updated_at, updated_by = excluded.updated_by
              where s.may_write <> excluded.may_write
              returning may_write),
            logged as (
              insert into person_share_log (owner_id, person_id, kind, item, action, may_write, created_at, updated_at, created_by, updated_by)
              select $1, $2, $3, $4, 'on', may_write, $6, $6, $1, $1 from made)
            select 1 from ok
            """, static r => 1, ct, owner, person, kind, item, mayWrite, clock.GetUtcNow());
        if (found.Count == 0) return NoPerson;
        return Result.Success;
    }

    /// <summary>Lowers a share that is there to reading; false when there is none. It asks nothing about the other person, so it tells nothing about them.</summary>
    private async Task<bool> LowerAsync(SqlTx tx, Guid owner, Guid person, string kind, string item, CancellationToken ct) =>
        (await tx.QueryAsync("""
            with lowered as (
              update person_shares set may_write = false, updated_at = $5, updated_by = $1
              where owner_id = $1 and person_id = $2 and kind = $3 and item = $4 and may_write
              returning may_write),
            logged as (
              insert into person_share_log (owner_id, person_id, kind, item, action, may_write, created_at, updated_at, created_by, updated_by)
              select $1, $2, $3, $4, 'on', may_write, $5, $5, $1, $1 from lowered)
            select 1 from person_shares where owner_id = $1 and person_id = $2 and kind = $3 and item = $4
            """, static r => 1, ct, owner, person, kind, item, clock.GetUtcNow())).Count > 0;

    /// <summary>Takes one share back; true when there was one. Works whether or not the two still have a group in common.</summary>
    public async Task<bool> UnshareAsync(SqlTx tx, Guid owner, Guid person, string? kind, string? item, CancellationToken ct = default) =>
        Check(kind, item) is null && await OffAsync(tx, "owner_id = $1 and person_id = $3 and kind = $4 and item = $5", owner, clock.GetUtcNow(), ct, person, kind, item) > 0;

    /// <summary>Takes back everything the owner shares with this person; the number of shares that ended.</summary>
    public async Task<int> UnshareAllAsync(SqlTx tx, Guid owner, Guid person, CancellationToken ct = default) =>
        await OffAsync(tx, "owner_id = $1 and person_id = $3", owner, clock.GetUtcNow(), ct, person);

    /// <summary>
    /// Takes back every share of one thing, whoever has it: for an app that deletes the thing, in the same transaction, so that the same item never gives anybody anything again. The number of shares that ended.
    /// </summary>
    public async Task<int> UnshareThingAsync(SqlTx tx, Guid owner, string? kind, string? item, CancellationToken ct = default) =>
        Check(kind, item) is null ? await OffAsync(tx, "owner_id = $1 and kind = $3 and item = $4", owner, clock.GetUtcNow(), ct, kind, item) : 0;

    /// <summary>
    /// Ends the shares, in both directions, between these people and whoever they have no group in common with any more (decision 907). Memberships alone count, not the state: a blocked person keeps their groups and so their shares.
    /// For <see cref="PersonGroupStore"/> after it took memberships away, under its lock.
    /// </summary>
    internal static Task<int> EndWithoutCommonGroupAsync(SqlTx tx, Guid[] people, Guid by, DateTimeOffset now, CancellationToken ct) =>
        OffAsync(tx, """
            (s.owner_id = any($3) or s.person_id = any($3))
            and not exists (select 1 from person_group_members a join person_group_members b on b.group_id = a.group_id where a.user_id = s.owner_id and b.user_id = s.person_id)
            """, by, now, ct, people);

    // $1 who takes it back, $2 when; the condition names its own values from $3 on
    private static async Task<int> OffAsync(SqlTx tx, string where, Guid by, DateTimeOffset now, CancellationToken ct, params object?[] args) =>
        (int)(await tx.QueryAsync($"""
            with gone as (delete from person_shares s where {where} returning s.owner_id, s.person_id, s.kind, s.item, s.may_write),
            logged as (
              insert into person_share_log (owner_id, person_id, kind, item, action, may_write, created_at, updated_at, created_by, updated_by)
              select owner_id, person_id, kind, item, 'off', may_write, $2, $2, $1, $1 from gone)
            select count(*) from gone
            """, static r => r.GetInt64(0), ct, [by, now, .. args]))[0];

    /// <summary>What the owner shares, by kind, item and person; narrowed to a kind, or a kind and an item. One bounded page by cursor.</summary>
    public async Task<Page<MyShare>> ListMineAsync(ISqlRead sql, Guid owner, string? kind, string? item, string? after, int limit, CancellationToken ct = default)
    {
        limit = Math.Clamp(limit, 1, PageRequest.MaxLimit);
        var (k, i, p) = After(after);
        var rows = await sql.QueryAsync("""
            select s.person_id, case when exists (select 1 from person_peers x where x.person_id = s.owner_id and x.peer_id = s.person_id) then u.name end,
                   s.kind, s.item, s.may_write, s.created_at
            from person_shares s join users u on u.id = s.person_id
            where s.owner_id = $1 and ($2 = '' or s.kind = $2) and ($3 = '' or s.item = $3) and (s.kind, s.item, s.person_id) > ($4, $5, $6)
            order by s.kind, s.item, s.person_id limit $7
            """, static r => new MyShare(r.GetGuid(0), r.TextOrNull(1), r.GetString(2), r.GetString(3), r.GetBoolean(4), r.Time(5)), ct, owner, kind ?? "", item ?? "", k, i, p, limit + 1);
        return Page<MyShare>.From(rows, limit, s => Cursor.Encode(s.Kind, s.Item, s.Person.ToString("N")));
    }

    /// <summary>What others share with this person and holds now, by kind, owner and item; narrowed to a kind. One bounded page by cursor.</summary>
    public async Task<Page<SharedWithMe>> ListWithMeAsync(ISqlRead sql, Guid me, string? kind, string? after, int limit, CancellationToken ct = default)
    {
        limit = Math.Clamp(limit, 1, PageRequest.MaxLimit);
        var (k, i, o) = After(after);
        var rows = await sql.QueryAsync("""
            select s.owner_id, u.name, s.kind, s.item, s.may_write, s.created_at
            from person_shares s join users u on u.id = s.owner_id
            where s.person_id = $1 and exists (select 1 from person_peers x where x.person_id = s.person_id and x.peer_id = s.owner_id)
              and ($2 = '' or s.kind = $2) and (s.kind, s.owner_id, s.item) > ($3, $4, $5)
            order by s.kind, s.owner_id, s.item limit $6
            """, static r => new SharedWithMe(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetBoolean(4), r.Time(5)), ct, me, kind ?? "", k, o, i, limit + 1);
        return Page<SharedWithMe>.From(rows, limit, s => Cursor.Encode(s.Kind, s.Item, s.Owner.ToString("N")));
    }

    /// <summary>Whether <paramref name="me"/> may read this thing of <paramref name="owner"/>: their own, or one shared with them that holds now.</summary>
    public async Task<bool> MayReadAsync(ISqlRead sql, Guid me, Guid owner, string kind, string item, CancellationToken ct = default) =>
        me == owner || await ShareOfAsync(sql, me, owner, kind, item, ct) is not null;

    /// <summary>Whether <paramref name="me"/> may change this thing of <paramref name="owner"/>: their own, or one shared with them for writing that holds now.</summary>
    public async Task<bool> MayWriteAsync(ISqlRead sql, Guid me, Guid owner, string kind, string item, CancellationToken ct = default) =>
        me == owner || await ShareOfAsync(sql, me, owner, kind, item, ct) == true;

    /// <summary>What a share that holds allows (true: writing), null when there is none.</summary>
    private static async Task<bool?> ShareOfAsync(ISqlRead sql, Guid me, Guid owner, string kind, string item, CancellationToken ct)
    {
        var rows = await sql.QueryAsync("select may_write from person_shared_with($1, $2) where owner_id = $3 and item = $4", static r => r.GetBoolean(0), ct, me, kind, owner, item);
        return rows.Count == 0 ? null : rows[0];
    }

    /// <summary>The sort key of the last row seen (kind, item, the other person); a cursor that is none of ours starts at the first.</summary>
    private static (string Kind, string Item, Guid Other) After(string? cursor) =>
        Cursor.TryDecode(cursor, 3, out var parts) && Guid.TryParseExact(parts[2], "N", out var id) ? (parts[0], parts[1], id) : ("", "", Guid.Empty);

    /// <summary>The kind is a short key (a-z, 0-9, dot, dash, underscore, a letter first); the item is the app's id, taken as it is: no control characters and no blanks around it.</summary>
    internal static Error? Check(string? kind, string? item)
    {
        var v = new Validator();
        if (string.IsNullOrEmpty(kind)) v.Fail("kind", Validator.Required);
        else if (kind.Length > MaxKind) v.Fail("kind", Validator.TooLong);
        else if (!char.IsAsciiLetterLower(kind[0]) || !kind.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c is '.' or '-' or '_')) v.Fail("kind", Validator.NotValid);
        if (string.IsNullOrWhiteSpace(item)) v.Fail("item", Validator.Required);
        else if (item.Length > MaxItem) v.Fail("item", Validator.TooLong);
        else if (item != item.Trim() || item.Any(char.IsControl)) v.Fail("item", Validator.NotValid);
        return v.Error;
    }
}
