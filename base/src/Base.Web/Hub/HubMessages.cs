using Base.Accounts;
using Base.Data;
using Microsoft.Extensions.Logging;

namespace Base.Web;

/// <summary>What the status of the messages says: whether this app holds the right to send them (a connection to the hub that carries the scope <c>notify</c> with the key that connect stored), how many wait, and the last problem (a fixed word, never a text) while the newest message did not get through.</summary>
public sealed record HubMessagesState(bool Connected, int Waiting, string? LastCode);

/// <summary>
/// What an app's code calls to tell people something through the hub (CONTRACT-04, decision 404, contract stage 3 "Push"): <c>await messages.QueueAsync(tx, new HubMessage("event.crash", "Web is down", "Stopped at 03:12", HubAudience.OfRole("admin"), "/stacks/web"), ct)</c>
/// INSIDE the write that causes the message. The message is stored in the caller's transaction (the table <c>hub_messages</c>), so it exists exactly when that write does; <see cref="HubMessageFlusher"/> sends it later with the app key to
/// <c>POST {hub}/api/apps/notify</c>, only while this app is connected to the hub with the scope <c>notify</c>, and backs off when the hub is away or says "slow down". A wrong message (<see cref="HubMessage.Problem"/>) is an
/// <see cref="ArgumentException"/> at the call and stores nothing. The app says it sends messages with <see cref="BaseAppOptions.SendsHubMessages"/>; without it a call is an <see cref="InvalidOperationException"/>.
/// At most <see cref="MaxWaiting"/> messages wait (the oldest are dropped when a newer one makes it too many), and none waits longer than <see cref="MaxAge"/>; a drop is a log line with the number, never a text.
/// </summary>
public sealed class HubMessages(BaseAppOptions options, TimeProvider clock, ILogger<HubMessages> log)
{
    public const int MaxWaiting = 500;

    /// <summary>How long a message may wait to be sent: a crash that nobody could tell anyone about for a day is not news any more.</summary>
    public static readonly TimeSpan MaxAge = TimeSpan.FromHours(24);

    /// <summary>How long a message that was sent or dropped stays in the table (for the status and for finding out what happened).</summary>
    public static readonly TimeSpan KeepSent = TimeSpan.FromDays(7);

    /// <summary>
    /// Puts the message in the outbox, in the caller's transaction. True: queued. False: the same message (the same <see cref="HubMessage.Dedupe"/> key for the same audience) still waits, so this one adds nothing (the hub would drop it anyway);
    /// a message without a key is always queued. The caller commits or rolls back, and the message follows.
    /// </summary>
    public async ValueTask<bool> QueueAsync(SqlTx tx, HubMessage message, CancellationToken ct = default)
    {
        if (!options.SendsHubMessages) throw new InvalidOperationException("The app has not said that it sends messages through the hub (BaseAppOptions.SendsHubMessages).");
        ArgumentNullException.ThrowIfNull(message);
        if (message.Problem() is { } problem) throw new ArgumentException(problem, nameof(message));
        var now = clock.GetUtcNow();
        var queued = (await tx.QueryAsync(HubMessageStore.InsertSql, static r => r.GetInt64(0), ct, message.Kind, message.Title.Trim(), message.Body.Trim(), message.Href, message.Audience.Person, message.Audience.Role, message.Dedupe, now)).Count == 1;
        if (!queued) return false;
        var dropped = await tx.ExecAsync(HubMessageStore.CapSql, ct, now, MaxWaiting);
        if (dropped > 0) log.LogWarning("HubMessages: {Count} waiting messages were dropped, the outbox holds at most {Max}", dropped, MaxWaiting);
        return true;
    }

    /// <summary>Whether this connection to the hub lets the app send messages: the row of the connection carries <c>notify</c> and the hub's key in the settings is the one this connect stored (a key pasted by hand since was not granted the right).</summary>
    internal static bool Holds(ConnectionRow? row, HubConnection hub) =>
        row is not null && hub.Complete && row.Scopes.Contains(ConnectScope.NotifyKey, StringComparer.Ordinal) && AskRules.HoldsHubKey(row, hub, row.Origin);
}

/// <summary>The statements of the outbox, in one place; every one is a plain statement with its values as parameters (DATA-01).</summary>
internal static class HubMessageStore
{
    // the values are typed in the select list: a parameter that is null has no type of its own there
    public const string InsertSql = """
        insert into hub_messages (kind, title, body, href, audience_person, audience_role, dedupe, created_at, next_at, updated_at)
        select $1::text, $2::text, $3::text, $4::text, $5::text, $6::text, $7::text, $8::timestamptz, $8::timestamptz, $8::timestamptz
        where $7::text is null or not exists (select 1 from hub_messages where state = 'waiting' and dedupe = $7::text and audience_person is not distinct from $5::text and audience_role is not distinct from $6::text)
        returning id
        """;

    // everything beyond the newest MaxWaiting waiting messages: the offset names the first one that is too many
    public const string CapSql = """
        update hub_messages set state = 'dropped', last_code = 'queue_full', updated_at = $1
        where state = 'waiting' and id <= (select id from hub_messages where state = 'waiting' order by id desc offset $2 limit 1)
        """;

    public const string ExpireSql = "update hub_messages set state = 'dropped', last_code = 'expired', updated_at = $1 where state = 'waiting' and created_at <= $2";

    public const string DueSql = """
        select id, kind, title, body, href, audience_person, audience_role, dedupe, attempts from hub_messages
        where state = 'waiting' and next_at <= $1 order by id limit $2
        """;

    public const string DoneSql = "update hub_messages set state = 'done', last_code = null, result = $2::jsonb, updated_at = $3 where id = $1 and state = 'waiting'";

    public const string DropSql = "update hub_messages set state = 'dropped', last_code = $2, updated_at = $3 where id = $1 and state = 'waiting'";

    public const string RetrySql = "update hub_messages set attempts = attempts + 1, last_code = $2, next_at = $3, updated_at = $4 where id = $1 and state = 'waiting'";

    // the hub is away or slow for the whole app: nothing else is tried before the time that was named
    public const string PauseSql = "update hub_messages set next_at = $1 where state = 'waiting' and next_at < $1";

    public const string PurgeSql = "delete from hub_messages where state <> 'waiting' and updated_at < $1";

    public const string UnlinkSql = "update hub_messages set state = 'dropped', last_code = 'unlinked', updated_at = $1 where state = 'waiting'";

    public const string WaitingSql = "select count(*) from hub_messages where state = 'waiting'";

    public const string NewestSql = "select state, last_code from hub_messages order by updated_at desc, id desc limit 1";

    /// <summary>One waiting message as the sender reads it.</summary>
    public sealed record Row(long Id, HubMessage Message, int Attempts);

    public static Row ReadRow(Npgsql.NpgsqlDataReader r) =>
        new(r.GetInt64(0), new HubMessage(r.GetString(1), r.GetString(2), r.GetString(3), new HubAudience(r.TextOrNull(5), r.TextOrNull(6)), r.TextOrNull(4), r.TextOrNull(7)), r.GetInt32(8));
}

/// <summary>
/// The status of the messages, read in the trip of a page that already reads the settings (the connections page, <see cref="ReadConnections"/>) or alone (<see cref="ReadHubMessages"/>): it adds its statements to a batch and
/// makes the state from the rows after the batch ran. The instance's settings come with it because the hub's key is among them.
/// </summary>
internal sealed class HubMessageProbe
{
    private readonly SqlBatch.Rows<(string Key, string Json)> _instance;
    private readonly SqlBatch.Rows<ConnectionRow>? _hub;
    private readonly SqlBatch.Rows<int>? _waiting;
    private readonly SqlBatch.Rows<(string State, string? Code)>? _newest;

    public HubMessageProbe(SqlBatch batch, bool messages)
    {
        _instance = batch.Add(Base.Web.Settings.SettingsStore.InstanceSql, static r => (r.GetString(0), r.GetString(1)));
        if (!messages) return;
        _hub = batch.Add(AppConnectionStore.HubSql, AppConnectionStore.Read);
        _waiting = batch.Add(HubMessageStore.WaitingSql, static r => (int)r.GetInt64(0));
        _newest = batch.Add(HubMessageStore.NewestSql, static r => (r.GetString(0), r.TextOrNull(1)));
    }

    public Dictionary<string, string> Instance => _instance.Items.ToDictionary(r => r.Key, r => r.Json);

    /// <summary>The state, or null when the probe was made without the messages.</summary>
    public HubMessagesState? State(HubKeyStore keys)
    {
        if (_hub is null) return null;
        var newest = _newest!.Items.Count > 0 ? _newest.Items[0] : default;
        return new HubMessagesState(HubMessages.Holds(_hub.Items.FirstOrDefault(), keys.From(Instance)), _waiting!.Items[0], newest.State is { } s && s != "done" ? newest.Code : null);
    }
}
