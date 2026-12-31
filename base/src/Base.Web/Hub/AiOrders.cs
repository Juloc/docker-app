using Base.Accounts;
using Base.Core;
using Base.Data;
using Base.Web.Settings;
using Npgsql;

namespace Base.Web;

/// <summary>Where an order stands: it takes calls (<see cref="Running"/>), the app finished it, the person stopped it, or its seven days are over.</summary>
public enum AiOrderState { Running, Done, Stopped, Expired }

/// <summary>An order as the app's page shows it: how many calls it may make, how many were used, its state and, while the AI's budget is used up or it is away, when it goes on.</summary>
public sealed record AiOrder(Guid Id, string Purpose, int Calls, int Used, AiOrderState State, DateTimeOffset? ResumeAt, DateTimeOffset ExpiresAt);

/// <summary>
/// Large AI jobs (AI-01): a person starts an ORDER of many calls on purpose; its calls count against the order, not against the daily limit of the person or the cap for everybody (the AI's own budgets still count every call).
/// The app starts it in the write that queues its jobs (<see cref="StartAsync"/>), a job makes the calls with <see cref="HubAi.InOrder"/>, the app ends it with <see cref="FinishAsync"/>, the person with <see cref="StopAsync"/>.
/// Off until an administrator allows a largest order (<see cref="HubAi.OrderCallsKey"/>, 0 by default); back at 0, or for a person who is not active, the next call stops the order. One running order per person, seven days at most, no content in the table.
/// </summary>
public sealed class AiOrders(NpgsqlDataSource db, HubKeyStore keys, TimeProvider clock)
{
    /// <summary>How long an order takes calls, and how long it stays in the table after that.</summary>
    public static readonly TimeSpan Life = TimeSpan.FromDays(7), Keep = TimeSpan.FromDays(30);

    /// <summary>
    /// Starts an order of <paramref name="calls"/> calls inside the caller's transaction, so the app queues its jobs in the same one. Errors: <c>ai_off</c> (the person's switch or no hub), <c>ai_orders_off</c> (the setting is 0),
    /// <c>ai_order_too_large</c> (the field <c>max</c> is the largest), <c>ai_order_running</c> (the person has one already). An order whose time is over counts as finished.
    /// </summary>
    public async ValueTask<Result<Guid>> StartAsync(SqlTx tx, Guid userId, string purpose, int calls, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(tx);
        if (!HubAi.IsPurposeKey(purpose)) throw new ArgumentException("The purpose is a short key: a-z, digits, dot, dash, underscore, at most 40 characters.", nameof(purpose));
        ArgumentOutOfRangeException.ThrowIfLessThan(calls, 1);
        var person = (await tx.QueryAsync(SettingsStore.PersonSql, static r => (Key: r.GetString(0), Value: r.GetString(1)), ct, userId)).ToDictionary(x => x.Key, x => x.Value);
        var instance = (await tx.QueryAsync(SettingsStore.InstanceSql, static r => (Key: r.GetString(0), Value: r.GetString(1)), ct)).ToDictionary(x => x.Key, x => x.Value);
        if (!(person.TryGetValue(HubAi.EnabledKey, out var on) && on == "true") || !keys.AiFrom(instance).Complete) return AiCodes.OffError();
        var largest = instance.TryGetValue(HubAi.OrderCallsKey, out var v) && int.TryParse(v, out var n) && n is >= 0 and <= HubAi.MaxOrderCalls ? n : 0;
        if (largest == 0) return AiCodes.OrdersOffError();
        if (calls > largest) return AiCodes.OrderTooLargeError(largest);
        var now = clock.GetUtcNow();
        await tx.ExecAsync(AiOrderStore.ExpireSql, ct, userId, now);
        var made = await tx.QueryAsync(AiOrderStore.StartSql, static r => r.GetGuid(0), ct, Ids.New(), userId, purpose, calls, now, now + Life);
        return made.Count == 1 ? made[0] : AiCodes.OrderRunningError();
    }

    /// <summary>The order of this person as the app's page shows it; null when there is none or it is another person's. Works on a page's read connection and inside a write.</summary>
    public async ValueTask<AiOrder?> ReadAsync(ISqlRead read, Guid orderId, Guid userId, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(read);
        var now = clock.GetUtcNow();
        var rows = await read.QueryAsync(AiOrderStore.ReadSql, static r => (Purpose: r.GetString(0), Calls: r.GetInt32(1), Used: r.GetInt32(2), State: r.GetString(3),
            ResumeAt: r.IsDBNull(4) ? (DateTimeOffset?)null : r.Time(4), ExpiresAt: r.Time(5)), ct, orderId, userId);
        if (rows.Count == 0) return null;
        var row = rows[0];
        var state = row.State switch { "done" => AiOrderState.Done, "stopped" => AiOrderState.Stopped, _ => row.ExpiresAt <= now ? AiOrderState.Expired : AiOrderState.Running };
        return new AiOrder(orderId, row.Purpose, row.Calls, row.Used, state, state == AiOrderState.Running && row.ResumeAt > now ? row.ResumeAt : null, row.ExpiresAt);
    }

    /// <summary>The person stops their running order: no further call of it goes to the hub. False when there was none of theirs to stop.</summary>
    public async Task<bool> StopAsync(Guid orderId, Guid userId, CancellationToken ct = default) =>
        await db.ExecAsync(AiOrderStore.StopSql, ct, orderId, userId) == 1;

    /// <summary>The app has all it wanted: the order is done and the person can start the next. False when it did not run.</summary>
    public async Task<bool> FinishAsync(Guid orderId, CancellationToken ct = default) =>
        await db.ExecAsync(AiOrderStore.FinishSql, ct, orderId) == 1;
}

/// <summary>The statements of the orders, in one place (DATA-01).</summary>
internal static class AiOrderStore
{
    // an order of this person whose time is over no longer counts as running, so a new one can start
    public const string ExpireSql = "update ai_orders set state = 'done' where user_id = $1 and state = 'running' and expires_at <= $2";

    // the partial unique index lets one running order per person through; a second start at the same moment waits for the first and gets no row
    public const string StartSql = """
        insert into ai_orders (id, user_id, purpose, calls, created_at, expires_at) values ($1, $2, $3, $4, $5, $6)
        on conflict (user_id) where state = 'running' do nothing
        returning id
        """;

    public const string ReadSql = "select purpose, calls, used, state, resume_at, expires_at from ai_orders where id = $1 and user_id = $2";

    // the order, and whether it may still call: its person is active and an admin still allows large jobs (the setting above 0; how large it is does not touch a running order)
    public static readonly string FindSql = $$"""
        select o.user_id, o.state, o.resume_at, o.expires_at,
          {{PersonAccess.Holds("u")}} and coalesce((select (s.value #>> '{}')::int from instance_settings s where s.key = 'ai.order_calls'), 0) > 0
        from ai_orders o join users u on u.id = o.user_id where o.id = $1
        """;

    // checks and counts in one statement: two calls at once can never both pass the last one
    public const string TakeSql = """
        update ai_orders set used = used + 1
        where id = $1 and state = 'running' and expires_at > $2 and used < calls and (resume_at is null or resume_at <= $2)
        returning used
        """;

    public const string PostponeSql = "update ai_orders set used = used - 1, resume_at = $2 where id = $1 and used > 0";

    public const string StopSql = "update ai_orders set state = 'stopped' where id = $1 and user_id = $2 and state = 'running'";

    public const string ForbidSql = "update ai_orders set state = 'stopped' where id = $1 and state = 'running'";

    public const string FinishSql = "update ai_orders set state = 'done' where id = $1 and state = 'running'";

    public const string PurgeSql = "delete from ai_orders where expires_at < $1";
}
