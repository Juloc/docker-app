using Base.Data;
using Npgsql;

namespace Base.Accounts;

/// <summary>
/// The security history of the accounts (AUTH-10): who, what, when, from where. Short event codes only; never a password, a code or a key.
/// The newest <see cref="Keep"/> entries stay.
/// </summary>
public sealed class AuditStore(NpgsqlDataSource db, TimeProvider time)
{
    public const int Keep = 2000;

    /// <summary>The general trim: the newest <see cref="Keep"/> entries stay. The lines of the tool door are not part of it (they have their own limits per person, see <see cref="AddToolCallAsync"/>): they neither take places from the other history nor are dropped by it.</summary>
    private const string TrimSql = "delete from account_audit where event not in ('tool.call', 'tool.call.refused') and id < coalesce((select min(id) from (select id from account_audit where event not in ('tool.call', 'tool.call.refused') order by id desc limit $1) k), 0)";

    /// <summary>
    /// The events of the calls through the tool door (TOOL-05) and how many lines of each stay PER PERSON (decision 352): <see cref="ToolCallEvent"/> for a call that ran (its result is <c>ok</c>: a read that answered, a write that was done), <see cref="ToolCallRefusedEvent"/> for a call that did
    /// not (refused, unknown, forbidden, not valid, a service's error). Apart, so that calls that did nothing can never push out the lines of what was done and its undo, and per person, so that nobody can push out the lines of another. The lines do not count against <see cref="Keep"/>: an AI that
    /// calls often can never push the sign-ins and the changes of the account out of the history.
    /// </summary>
    public const string ToolCallEvent = "tool.call";
    public const string ToolCallRefusedEvent = "tool.call.refused";
    public const int KeepToolCalls = 500;
    public const int KeepRefusedToolCalls = 200;

    /// <summary>The result code of a call that ran; any other is a call that did not.</summary>
    public const string ToolOk = "ok";

    /// <summary>One line of the history; the person is found by the name inside the statement (decision 382): the line belongs to the person who has the name NOW, and to nobody when no one has it.</summary>
    private const string InsertSql = "insert into account_audit (at, user_name, event, detail, ip, user_id) values ($1, $2, $3, $4, $5, (select id from users where lower(name) = lower($2)))";

    public async Task AddAsync(string userName, string evt, string? ip = null, string? detail = null, CancellationToken ct = default)
    {
        await db.ExecAsync(InsertSql, ct, time.GetUtcNow(), Cut(userName, 40)!, Cut(evt, 40)!, Cut(detail, 400), Cut(ip, 60));
        await db.ExecAsync(TrimSql, ct, Keep);
    }

    /// <summary>The same entry, written inside the transaction of a write service: it commits or rolls back with the rest of the call (a step that is refused leaves no entry that says it happened).</summary>
    public async Task AddAsync(SqlTx tx, string userName, string evt, string? ip = null, string? detail = null, CancellationToken ct = default)
    {
        await tx.ExecAsync(InsertSql, ct, time.GetUtcNow(), Cut(userName, 40)!, Cut(evt, 40)!, Cut(detail, 400), Cut(ip, 60));
        await tx.ExecAsync(TrimSql, ct, Keep);
    }

    /// <summary>The same entry on a connection and in a transaction the caller owns (the exchange of connect: the entry and the key commit or fail together).</summary>
    public async Task AddAsync(NpgsqlConnection conn, NpgsqlTransaction tx, string userName, string evt, string? ip, string? detail, CancellationToken ct)
    {
        await conn.ExecAsync(tx, InsertSql, ct, time.GetUtcNow(), Cut(userName, 40)!, Cut(evt, 40)!, Cut(detail, 400), Cut(ip, 60));
        await conn.ExecAsync(tx, TrimSql, ct, Keep);
    }

    /// <summary>
    /// One line for one call through the tool door (TOOL-05): the person, and in the detail how it came, the client, the tool and the result code (<c>via=token client=Laptop tool=read_items result=ok</c>). Never a value or an answer: the caller passes
    /// short words and nothing else. For a write that RAN (TOOL-03) two more words: <paramref name="mode"/> (<c>approved</c>, <c>chat</c>, <c>freed</c> or <c>do_and_tell</c>, how it came to run) and <paramref name="id"/>, the id of the thing it made or changed (a Guid
    /// the app made, never text a person or a model typed), so the person can find it again and an undo knows what to undo. A call that came with the hub's statement also has <paramref name="cli"/>, the id of the client the hub named (<c>cli=ai</c>, after the client's name), and, in the mode <c>chat</c>, <paramref name="chat"/>, the id of the chat (<c>chat=c-1</c>, after <c>cli</c>; 1 to 64 of letters, digits, <c>-</c> and <c>_</c>, checked by the hub's statement reader), and always a <paramref name="mode"/>: how it came to run, or the mode the statement claimed when it did not run. The newest <see cref="KeepToolCalls"/> lines of calls that ran and the newest <see cref="KeepRefusedToolCalls"/> of calls that did not stay, for each person apart (<see cref="ToolCallEvent"/>, <see cref="ToolCallRefusedEvent"/>).
    /// </summary>
    public async Task AddToolCallAsync(string userName, string via, string client, string tool, string result, string? ip = null, string? mode = null, Guid? id = null, CancellationToken ct = default, string? cli = null, string? chat = null)
    {
        var (sql, args) = ToolCallStatement(userName, via, client, tool, result, ip, mode, id, cli, chat);
        await db.ExecAsync(sql, ct, args);
    }

    /// <summary>The same line, written inside the transaction of the write it tells about (decision 352): the change and its line commit or roll back together, so a change is never made without its line.</summary>
    public async Task<long> AddToolCallAsync(SqlTx tx, string userName, string via, string client, string tool, string result, string? ip, string? mode, Guid? id, string? cli, CancellationToken ct, string? chat = null)
    {
        var (sql, args) = ToolCallStatement(userName, via, client, tool, result, ip, mode, id, cli, chat);
        return (await tx.QueryAsync(sql, static r => r.GetInt64(0), ct, args))[0];          // the number of the line: the changes of the call (migration 015) name it
    }

    private (string Sql, object?[] Args) ToolCallStatement(string userName, string via, string client, string tool, string result, string? ip, string? mode, Guid? id, string? cli, string? chat)
    {
        var evt = result == ToolOk ? ToolCallEvent : ToolCallRefusedEvent;
        // ONE statement, so one trip (the door counts it): the new line, and the trim of the older lines of this person and this kind to one fewer than the limit (the new line is not seen by the trim, which runs on the same snapshot)
        return ("""
            with person as (select id from users where lower(name) = lower($2))
            , added as (insert into account_audit (at, user_name, event, detail, ip, user_id) values ($1, $2, $3, $4, $5, (select id from person)) returning id)
            , trimmed as (delete from account_audit where event = $3 and user_name = $2 and user_id is not distinct from (select id from person) and id < coalesce((select min(id) from (select id from account_audit where event = $3 and user_name = $2 and user_id is not distinct from (select id from person) order by id desc limit $6) k), 0))
            select id from added
            """, [time.GetUtcNow(), Cut(userName, 40)!, evt,
            Cut($"via={via} client={client}{(cli is null ? "" : " cli=" + cli)}{(chat is null ? "" : " chat=" + chat)} tool={tool} result={result}{(mode is null ? "" : " mode=" + mode)}{(id is { } made ? " id=" + made.ToString("D") : "")}", 400), Cut(ip, 60),
            (result == ToolOk ? KeepToolCalls : KeepRefusedToolCalls) - 1]);
    }

    /// <summary>The event that says a person undid a call of an AI from the activity page: its detail is <c>of=&lt;id of the line&gt; tool=&lt;tool&gt;</c>. It is written inside the transaction of the undo, for the history only: the state "undone" is <c>ai_changes.undone_at</c> (decision 383), because the trim of the history may delete this line.</summary>
    public const string ToolUndoEvent = "tool.undo";

    /// <summary>The words <c>key=value</c> of a detail of the tool door, by key (a value has no space; a word without <c>=</c> is skipped).</summary>
    public static Dictionary<string, string> Details(string detail)
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var word in detail.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            if (word.IndexOf('=') is > 0 and var eq) d.TryAdd(word[..eq], word[(eq + 1)..]);
        return d;
    }

    /// <summary>The tool calls of ONE person, newest first (the page "what my AI did"): by the person's id, never another's, and never a deleted namesake's (decision 382). The undo state is not read from here (decision 383).</summary>
    public const string ToolActivitySql = """
        (select id, at, user_name, event, detail, ip from account_audit where user_id = $1 and event = 'tool.call' order by id desc limit $2)
        union all (select id, at, user_name, event, detail, ip from account_audit where user_id = $1 and event = 'tool.call.refused' order by id desc limit $3)
        order by id desc
        """;

    private static string? Cut(string? s, int max) => s is null ? null : s.Length <= max ? s : s[..max];

    public static AuditEntry Read(NpgsqlDataReader r) => new(r.GetInt64(0), r.Time(1), r.GetString(2), r.GetString(3), r.TextOrNull(4), r.TextOrNull(5));

    /// <summary>The newest entries of one person, by their id (decision 382).</summary>
    public async Task<IReadOnlyList<AuditEntry>> ListForUserAsync(Guid userId, int limit, CancellationToken ct = default) =>
        await db.QueryAsync(ListForUserSql, Read, ct, userId, Math.Clamp(limit, 1, 200));

    /// <summary>The statement of <see cref="ListForUserAsync"/>, for the 1.0 services that read a history on the request's read connection.</summary>
    internal const string ListForUserSql = "select id, at, user_name, event, detail, ip from account_audit where user_id = $1 order by id desc limit $2";

    /// <summary>The history of one person by their id, for the page read of an administrator's view of a person: the same statement as the person's own (decision 382).</summary>
    internal const string ListForPersonSql = ListForUserSql;

    public async Task<IReadOnlyList<AuditEntry>> ListAsync(int limit, CancellationToken ct = default) =>
        await db.QueryAsync("select id, at, user_name, event, detail, ip from account_audit order by id desc limit $1", Read, ct, Math.Clamp(limit, 1, 200));
}
