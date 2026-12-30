using Base.Core;
using Base.Data;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Base.Accounts;

/// <summary>One account kept on a browser: the session's id (the only name a form uses), the person, and the token of the cookie that proves it.</summary>
public sealed record KeptAccount(Guid SessionId, Guid UserId, string Name, string[] Roles, string Token);

/// <summary>The outcome of a switch: the new value of the session cookie and the tokens of the kept cookie.</summary>
public sealed record Switched(string Token, IReadOnlyList<string> Kept);

/// <summary>
/// Several accounts on one browser (decision 1156). Each is an ordinary session row; all but the active one are kept aside (<c>sessions.parked</c>), which answers no request (<see cref="SessionStore.Valid"/>). The browser holds their raw tokens in one cookie; the table keeps only hashes.
/// A form names an account by its session id only, and the token of the cookie must resolve to exactly that session, valid now. Every move gives the session a new token, so an old cookie value is dead at once.
/// </summary>
public sealed class KeptSessions(NpgsqlDataSource db, AuditStore audit, IAccountSwitch hook, ILogger<KeptSessions> log)
{
    /// <summary>Accounts kept besides the active one, at most.</summary>
    public const int Max = 4;

    /// <summary>The kept accounts the tokens stand for, in the order of the cookie: unknown, expired, blocked, deleted and doubled ones are left out. One per person: the later one wins.</summary>
    public async Task<IReadOnlyList<KeptAccount>> ReadAsync(IReadOnlyList<string> tokens, CancellationToken ct = default)
    {
        var found = new List<KeptAccount>();
        foreach (var token in tokens.Take(Max + 1))
        {
            if (string.IsNullOrEmpty(token) || token.Length > 100) continue;
            var one = await db.FirstAsync($"select s.id, u.id, u.name, u.roles from sessions s join users u on u.id = s.user_id where s.hash = $1 and s.parked is not null and {SessionStore.Alive}",
                r => new KeptAccount(r.GetGuid(0), r.GetGuid(1), r.GetString(2), r.GetFieldValue<string[]>(3), token), ct, SessionTokens.Hash(token));
            if (one is null) continue;
            found.RemoveAll(k => k.UserId == one.UserId);
            found.Add(one);
        }
        return found;
    }

    /// <summary>
    /// The kept session <paramref name="target"/> becomes the active one; <paramref name="current"/> (null: nobody is signed in) is kept aside. Null when the target is not one of the kept ones, or the current one left already (another tab was faster): then nothing changed and
    /// the caller writes no cookie.
    /// </summary>
    public async Task<Switched?> SwitchAsync((Guid SessionId, Guid UserId, string Name)? current, IReadOnlyList<string> tokens, Guid target, string browser, string ip, CancellationToken ct = default)
    {
        var kept = await ReadAsync(tokens, ct);
        if (kept.FirstOrDefault(k => k.SessionId == target) is not { } to || to.SessionId == current?.SessionId) return null;
        var parkToken = SessionTokens.New();
        var activeToken = SessionTokens.New();
        bool done;
        try
        {
            done = await db.InTransactionAsync(async (conn, tx) =>
            {
                if (current is { } now && !await ParkAsync(conn, tx, now.SessionId, parkToken, browser, ct)) return false;
                var changed = await conn.ExecAsync(tx, $"update sessions s set parked = null, hash = $3, prev_hash = null, prev_until = null, rotated_at = now(), last_seen = now(), form_token = $4 from users u where u.id = s.user_id and s.id = $1 and s.hash = $2 and s.parked is not null and {SessionStore.Alive}", ct,
                    to.SessionId, SessionTokens.Hash(to.Token), SessionTokens.Hash(activeToken), Ids.Token(32));
                if (changed != 1) throw new SwitchLost();          // the target went away in between: the transaction is rolled back, the current one stays
                return true;
            }, ct);
        }
        catch (SwitchLost) { return null; }
        if (!done) return null;

        var rest = kept.Where(k => k.SessionId != to.SessionId && k.UserId != to.UserId && k.UserId != current?.UserId).Select(k => k.Token).ToList();
        await EndDoublesAsync(kept.Where(k => k.SessionId != to.SessionId && (k.UserId == to.UserId || k.UserId == current?.UserId)), ct);
        if (current is { } left)
        {
            rest.Add(parkToken);
            await audit.AddAsync(left.Name, "account.switched", ip, "from", CancellationToken.None);
            await LeaveAsync(new AccountLeft(left.SessionId, left.UserId, browser), ct);
        }
        await audit.AddAsync(to.Name, "account.switched", ip, "to", CancellationToken.None);
        return new Switched(activeToken, rest);
    }

    /// <summary>"Another account": the active session is kept aside, so the sign-in page is free. Null when four are kept already or it left already.</summary>
    public async Task<IReadOnlyList<string>?> AddAsync((Guid SessionId, Guid UserId, string Name) current, IReadOnlyList<string> tokens, string browser, string ip, CancellationToken ct = default)
    {
        var kept = await ReadAsync(tokens, ct);
        var others = kept.Where(k => k.UserId != current.UserId).ToList();
        if (others.Count >= Max) return null;
        var parkToken = SessionTokens.New();
        if (!await db.InTransactionAsync((conn, tx) => ParkAsync(conn, tx, current.SessionId, parkToken, browser, ct), ct)) return null;
        await EndDoublesAsync(kept.Where(k => k.UserId == current.UserId), ct);
        await audit.AddAsync(current.Name, "account.switched", ip, "add", CancellationToken.None);
        await LeaveAsync(new AccountLeft(current.SessionId, current.UserId, browser), ct);
        return [.. others.Select(k => k.Token), parkToken];
    }

    /// <summary>Ends a kept session on the server. Null when the id is none of the kept ones.</summary>
    public async Task<IReadOnlyList<string>?> RemoveAsync(IReadOnlyList<string> tokens, Guid target, string ip, CancellationToken ct = default)
    {
        var kept = await ReadAsync(tokens, ct);
        if (kept.FirstOrDefault(k => k.SessionId == target) is not { } gone) return null;
        await db.ExecAsync("delete from sessions where id = $1 and parked is not null", ct, gone.SessionId);
        await audit.AddAsync(gone.Name, "logout", ip, "removed", CancellationToken.None);
        return [.. kept.Where(k => k.SessionId != gone.SessionId).Select(k => k.Token)];
    }

    /// <summary>Before a sign-out: the session answers nothing from here on, and the hook runs as for a switch. The caller deletes the session afterwards.</summary>
    public async Task SigningOutAsync(Guid sessionId, Guid userId, string browser, CancellationToken ct = default)
    {
        await db.ExecAsync("update sessions set parked = $2 where id = $1", ct, sessionId, browser);
        await LeaveAsync(new AccountLeft(sessionId, userId, browser), ct);
    }

    // the row lock makes two presses at once take turns: the second finds the session kept already and changes nothing
    private static async Task<bool> ParkAsync(NpgsqlConnection conn, NpgsqlTransaction tx, Guid sessionId, string token, string browser, CancellationToken ct) =>
        await conn.ExecAsync(tx, "update sessions set parked = $2, hash = $3, prev_hash = null, prev_until = null, confirmed_at = null, last_seen = now() where id = $1 and parked is null", ct, sessionId, browser, SessionTokens.Hash(token)) == 1;

    private async Task EndDoublesAsync(IEnumerable<KeptAccount> doubles, CancellationToken ct)
    {
        foreach (var d in doubles) await db.ExecAsync("delete from sessions where id = $1 and parked is not null", ct, d.SessionId);
    }

    private async Task LeaveAsync(AccountLeft left, CancellationToken ct)
    {
        // the session is aside already: whatever the hook does not finish, the app's own sweep of ended sessions catches
        try { await hook.LeavingAsync(left, ct); }
        catch (Exception e) when (e is not OperationCanceledException) { log.LogError(e, "What the account that left had given to others could not be ended at once"); }
    }

    private sealed class SwitchLost : Exception;
}
