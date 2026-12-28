using System.Globalization;
using Base.Accounts;
using Base.Data;
using Base.Service;
using Base.Web;
using Microsoft.Extensions.Logging;

namespace Base.Web.Notifications;

/// <summary>A notification was stored for a person: the row as it is, and the number of unread ones the person has now. What a <see cref="INotificationSink"/> is told.</summary>
/// <param name="HeldUntil">Set while the person's quiet hours hold the push back (decision 783): the end of the window. A sink that reaches the person's phone or mail waits (the summary of the window's end tells them); the bell has the row already.</param>
public sealed record NotificationSent(Guid Person, NotificationRow Row, int Unread, DateTimeOffset? HeldUntil = null)
{
    /// <summary>The draft's <see cref="NotificationDraft.IconApp"/>.</summary>
    public string? IconApp { get; init; }
}

/// <summary>
/// The seam for what happens beside the bell when a notification is stored (decision 399): the host registers one with <c>services.AddSingleton&lt;INotificationSink, MySink&gt;()</c> and <see cref="Notifier"/> tells it after the commit, in the order of
/// registration. The phone's push (slice 12) is such a sink; the base ships none. A sink must be quick and may fail: its failure is logged and never reaches the sender or the other sinks.
/// </summary>
public interface INotificationSink
{
    ValueTask SentAsync(NotificationSent sent, CancellationToken ct);
}

/// <summary>
/// What an app's code calls to tell a person something (decision 399, SHELL-05, GUIDE "Sending a notification"): <see cref="SendAsync"/> checks the draft (<see cref="NotificationRules"/>; a wrong call is an <see cref="ArgumentException"/> at the line
/// that made it, nothing odd is ever stored), stores it for the person in a short transaction of its own with the cap and the replacement of a keyed one, then tells the live channel of that person (the bell and the toast of every page they have open)
/// and every <see cref="INotificationSink"/> (told with <see cref="NotificationSent.HeldUntil"/> while the person's quiet hours hold the push back, decision 783). It is a logic class, not a door: nothing outside the server's own code can call it, so a person can never be sent a notification by another person's request. Call it AFTER the write it tells about has committed
/// (a page's service has returned, a worker's job is done), never inside that write's transaction. In this process only, like the live channel.
/// </summary>
public sealed class Notifier(DataSources data, AppId app, LiveHub live, IEnumerable<INotificationSink> sinks, TimeProvider time, ILogger<Notifier> log, QuietHoursReader quiet)
{
    /// <summary>The topic of a person's notifications on the live channel; the stream <c>/api/live/notifications</c> of the base is subscribed to it.</summary>
    public static string Topic(Guid person) => "notify:" + person.ToString("N");

    /// <summary>The event the channel carries for a new notification: its data is <c>{"id":n,"unread":m}</c>, never a text of the notification (the toast is asked of the base's part).</summary>
    public const string EventName = "notify";

    /// <summary>
    /// What the notification of this kind and key asked is settled, here or elsewhere (decision 949): it stays in the list, read and without its buttons; the person's open pages take the new number. Call it after the write it follows, like
    /// <see cref="SendAsync"/>. No such notification is no error.
    /// </summary>
    public async Task ResolveAsync(Guid person, string kind, string key, CancellationToken ct)
    {
        int unread;
        await using (var tx = await SqlTx.BeginAsync(data.Write, ct))
        {
            if (await NotificationStore.ResolveAsync(tx, person, app.Value, kind, key, ct) == 0) return;
            unread = (await tx.QueryAsync(NotificationStore.UnreadSql, static r => (int)r.GetInt64(0), ct, person))[0];
            await tx.CommitAsync(ct);
        }
        live.Publish(Topic(person), EventName, Changed(unread));
    }

    /// <summary>The event of a change that is no new notification: id 0 makes no toast.</summary>
    internal static string Changed(int unread) => "{\"id\":0,\"unread\":" + unread.ToString(CultureInfo.InvariantCulture) + "}";

    /// <summary>Stores a notification for a person and tells the channel and the sinks; the id of the new row.</summary>
    public async Task<long> SendAsync(Guid person, NotificationDraft draft, CancellationToken ct)
    {
        if (NotificationRules.Problem(draft) is { } problem) throw new ArgumentException(problem, nameof(draft));
        long id;
        int unread;
        DateTimeOffset? heldUntil;
        await using (var tx = await SqlTx.BeginAsync(data.Write, ct))
        {
            // quiet hours (decision 783): inside the person's window a notice that is not urgent is stored and shown in the bell at once, its push waits for the window's end;
            // the settings are read on the connection of this very write, so the call costs no trip of its own
            DateTimeOffset? held = null;
            if (!QuietHours.Urgent(draft.Kind))
            {
                var who = await quiet.ForAsync(tx, person, ct);
                held = QuietHours.WindowEnd(who.Settings, time.GetUtcNow(), who.Zone);
            }
            heldUntil = held;
            (id, unread) = await NotificationStore.AddAsync(tx, person, app.Value, draft, ct, held, ownActions: true);
            await tx.CommitAsync(ct);
        }
        live.Publish(Topic(person), EventName, "{\"id\":" + id.ToString(CultureInfo.InvariantCulture) + ",\"unread\":" + unread.ToString(CultureInfo.InvariantCulture) + "}");
        var sent = new NotificationSent(person, new NotificationRow(id, app.Value, draft.Kind, draft.Title.Trim(), draft.Body, draft.Link, draft.Level, time.GetUtcNow(), false, draft.Actions is { Count: > 0 } ? draft.Actions : null, draft.IconApp, draft.FromName), unread, heldUntil) { IconApp = draft.IconApp };
        foreach (var sink in sinks)
        {
            try { await sink.SentAsync(sent, ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception e) { log.LogWarning(e, "A notification sink failed for notification {Id}", id); }
        }
        return id;
    }
}
