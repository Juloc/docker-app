using Base.Accounts;
using Base.Core;
using Base.Service;

namespace Base.Web.Notifications;

/// <summary>Which notifications to read: the newest of the person (<see cref="Limit"/>, at most 100), those older than <see cref="Before"/>, or the one with <see cref="Id"/>.</summary>
public sealed record NotificationQuery(long? Before = null, long? Id = null, int Limit = 30);

/// <summary>The notifications asked for, the number of unread ones the person has in all, and the id to ask for the next older page with (null: there is no more).</summary>
public sealed record NotificationList(IReadOnlyList<NotificationRow> Items, int Unread, long? Next);

/// <summary>The notifications of the caller (decision 399, SHELL-05), newest first, with the count of the unread ones, in one batch. Only the caller's own, by the statement itself (DATA-03): the person is the caller, never an input. Any signed-in person.</summary>
[NoTool("the notifications are the person's own, shown in the shell")]
public sealed class ReadNotifications : Service<NotificationQuery, NotificationList>
{
    public override ServiceInfo Info => new(Op.Read, Permissions.Session);

    protected override Error? Validate(NotificationQuery i)
    {
        var v = new Validator();
        if (i.Limit is < 1 or > 100) v.Fail("limit", Validator.OutOfRange);
        return v.Error;
    }

    protected override async ValueTask<Result<NotificationList>> Run(Call<NotificationQuery> c)
    {
        var batch = c.Sql.Batch();
        var items = batch.Add(NotificationStore.ListSql, NotificationStore.ReadRow, c.UserId, c.In.Before, c.In.Id, c.In.Limit + 1);
        var unread = batch.Add(NotificationStore.UnreadSql, static r => (int)r.GetInt64(0), c.UserId);
        await batch.RunAsync(c.Ct);
        var more = items.Items.Count > c.In.Limit;
        var shown = more ? [.. items.Items.Take(c.In.Limit)] : items.Items;
        return new NotificationList(shown, unread.Items[0], more ? shown[^1].Id : null);
    }
}

/// <summary>Marks one of the caller's notifications read. Another person's id is "not found", the same answer as for an id that does not exist.</summary>
[NoTool("the notifications are the person's own, shown in the shell")]
public sealed class MarkNotificationRead : Service<long, None>
{
    public override ServiceInfo Info => new(Op.Write, Permissions.Session);

    protected override async ValueTask<Result<None>> Run(Call<long> c) =>
        await NotificationStore.MarkReadAsync(c.Tx, c.UserId, c.In, c.Ct) ? new None() : Error.NotFound();
}

/// <summary>Marks every unread notification of the caller read; the answer is how many changed (0 is no error).</summary>
[NoTool("the notifications are the person's own, shown in the shell")]
public sealed class MarkAllNotificationsRead : Service<None, int>
{
    public override ServiceInfo Info => new(Op.Write, Permissions.Session);

    protected override async ValueTask<Result<int>> Run(Call<None> c) => await NotificationStore.MarkAllReadAsync(c.Tx, c.UserId, c.Ct);
}

/// <summary>Removes one of the caller's notifications. Another person's id is "not found".</summary>
[NoTool("the notifications are the person's own, shown in the shell")]
public sealed class DismissNotification : Service<long, None>
{
    public override ServiceInfo Info => new(Op.Write, Permissions.Session);

    protected override async ValueTask<Result<None>> Run(Call<long> c) =>
        await NotificationStore.DismissAsync(c.Tx, c.UserId, c.In, c.Ct) ? new None() : Error.NotFound();
}

/// <summary>Removes every notification of the caller; the answer is how many went.</summary>
[NoTool("the notifications are the person's own, shown in the shell")]
public sealed class ClearNotifications : Service<None, int>
{
    public override ServiceInfo Info => new(Op.Write, Permissions.Session);

    protected override async ValueTask<Result<int>> Run(Call<None> c) => await NotificationStore.ClearAsync(c.Tx, c.UserId, c.Ct);
}
