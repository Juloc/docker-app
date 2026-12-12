using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;

namespace Base.Web.Notifications;

/// <summary>The stored rows as the shell shows them: the name of the app that sent one is its heading (this app's own name; another app's id until a hub names it).</summary>
internal static class NoticeEntries
{
    public static IReadOnlyList<NoticeEntry> Of(IReadOnlyList<NotificationRow> rows, BaseAppOptions options, AppId app) =>
        [.. rows.Select(r => new NoticeEntry(r.Id, r.App == app.Value ? options.Name : r.App, r.Title, r.Body, r.Link, r.Level, r.At, r.Read))];
}

/// <summary>
/// The notifications of the person as a page (decision 399, SHELL-05): grouped by app, newest first, the way of the bell without script. A form per entry marks it read or dismisses it, one marks all read, one clears the list; all post to this address with the
/// field <c>do</c> (<c>read</c>, <c>dismiss</c>, <c>all</c>, <c>clear</c>) and come back here. Any signed-in person; every app has it.
/// </summary>
[Page(Bell.Address, Permissions.Session, MaxBody = 4096)]
internal sealed class NotificationsPage(ReadNotifications read, MarkNotificationRead mark, MarkAllNotificationsRead markAll, DismissNotification dismiss, ClearNotifications clear, BaseAppOptions options, AppId app) : Page
{
    private const int PageSize = 50;
    private NotificationList _list = new([], 0, null);

    public override async ValueTask Load(PageContext c)
    {
        var before = long.TryParse(c.Query("before"), out var b) && b > 0 ? b : (long?)null;
        var result = await c.Run(read, new NotificationQuery(before, null, PageSize));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _list = result.Value;
    }

    public override async ValueTask<PageResult> Post(PageContext c, FormData form)
    {
        var id = long.TryParse(form.Get("id"), out var n) ? n : 0;
        Error? failed = form.Get("do") switch
        {
            "read" => (await c.Run(mark, id)).Error,
            "dismiss" => (await c.Run(dismiss, id)).Error,
            "all" => (await c.Run(markAll, default)).Error,
            "clear" => (await c.Run(clear, default)).Error,
            _ => Invalid(),
        };
        return failed is null ? PageResult.Redirect(RequestChecks.LocalOrNull(form.Get("next")) ?? Bell.Address) : PageResult.From(failed);
    }

    private static Error Invalid()
    {
        var v = new Validator();
        v.Fail("do", Validator.NotValid);
        return v.Error!;
    }

    public override void Define(PageBody page)
    {
        page.Title("notif.title").Layout("narrow stack");
        page.Add(new NoticeList(NoticeEntries.Of(_list.Items, options, app), Bell.Address));
        if (_list.Next is { } next) page.Add(new LinkButton(Bell.Address + "?before=" + next, "notif.older", ButtonKind.Tonal));
    }
}

/// <summary>The list alone, as the centre of the desk and the sheet of the phone fetch it when they open and when a notification arrives (a part, PERF-01); <c>?next=</c> is the page the forms come back to (a path of this server). Opened by its address, a small page.</summary>
[Part(NotifyHost.PanelAt, Permissions.Session)]
internal sealed class NotificationsPanelPart(ReadNotifications read, BaseAppOptions options, AppId app) : Part
{
    private NotificationList _list = new([], 0, null);
    private string? _next;

    public override string? TitleKey => "notif.title";

    public override async ValueTask Load(PageContext c)
    {
        _next = RequestChecks.LocalOrNull(c.Query("next"));
        var result = await c.Run(read, new NotificationQuery(null, null, 30));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _list = result.Value;
    }

    public override IComponent Define() => new NoticeList(NoticeEntries.Of(_list.Items, options, app), Bell.Address, _next);
}

/// <summary>The toast of one of the person's own notifications (<c>?id=</c>), which <c>b-notify</c> fetches when the live channel names a new one; another person's id is "not found".</summary>
[Part(NotifyHost.ToastAt, Permissions.Session)]
internal sealed class NotificationToastPart(ReadNotifications read, BaseAppOptions options, AppId app) : Part
{
    private NoticeEntry? _entry;

    // opened by its address it is a small page that needs its heading too (PAGE-01, decision 462)
    public override string? TitleKey => "notif.title";

    public override async ValueTask Load(PageContext c)
    {
        if (!long.TryParse(c.Query("id"), out var id) || id <= 0) { c.Fail(Base.Core.Error.NotFound()); return; }
        var result = await c.Run(read, new NotificationQuery(null, id, 1));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        if (result.Value.Items.Count == 0) { c.Fail(Base.Core.Error.NotFound()); return; }
        _entry = NoticeEntries.Of(result.Value.Items, options, app)[0];
    }

    public override IComponent Define() => new NoticeToast(_entry!);
}
