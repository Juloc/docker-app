using Base.Accounts;
using Base.Core;
using Base.Service;
using Base.Ui;

namespace Base.Web.Notifications;

/// <summary>The stored rows as the shell shows them: the name of the app that sent one is its heading (this app's own name; another app's id until a hub names it).</summary>
internal static class NoticeEntries
{
    public static IReadOnlyList<NoticeEntry> Of(IReadOnlyList<NotificationRow> rows, string appName, AppId app) =>
        [.. rows.Select(r => new NoticeEntry(r.Id, r.FromName ?? (r.App == app.Value ? appName : r.App), Title(r), r.Body, r.Link, r.Level, r.At, r.Read,
            // only this app's own rows ever have a button: a button posts HERE (decision 949)
            r.App == app.Value && r.Actions is { } actions ? [.. actions.Select(a => new NoticeAction(a.Text, a.Path, a.Kind == "primary", a.Icon, a.Confirms))] : null, Picture(r)) { Other = r.FromName is not null })];

    // the name stands over the title already, so it is not said twice
    private static string Title(NotificationRow r) =>
        r.FromName is { } from && r.Title.Length > from.Length + 2 && r.Title.StartsWith(from + ": ", StringComparison.Ordinal) ? r.Title[(from.Length + 2)..] : r.Title;

    // the icon door of the desk for a message about another app (only an id of its strict form ever becomes an address), else this app's own icon
    private static string Picture(NotificationRow r) => r.IconApp is { } id && Desk.DeskPaths.IsIconId(id) ? "/desk/icons/" + id + ".png" : "/icon-192.png";
}

/// <summary>
/// The notifications of the person as a page (decision 399, SHELL-05): grouped by app, newest first, the way of the bell without script. A form per entry marks it read or dismisses it, one marks all read, one clears the list; all post to this address with the
/// field <c>do</c> (<c>read</c>, <c>dismiss</c>, <c>all</c>, <c>clear</c>) and come back here. Any signed-in person; every app has it.
/// </summary>
[Page(Bell.Address, Permissions.Session, MaxBody = 4096)]
internal sealed class NotificationsPage(ReadNotifications read, MarkNotificationRead mark, MarkAllNotificationsRead markAll, DismissNotification dismiss, ClearNotifications clear, BaseAppOptions options, AppId app, ShellInfo info, Base.Web.LiveHub live) : Page
{
    private string _app = "";
    private const int PageSize = 50;
    private const string ReadAllForm = "read-all";
    private NotificationList _list = new([], 0, null);

    public override async ValueTask Load(PageContext c)
    {
        _app = options.NameOnPage(c);
        var before = long.TryParse(c.Query("before"), out var b) && b > 0 ? b : (long?)null;
        var result = await c.Run(read, new NotificationQuery(before, null, PageSize));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _list = result.Value;
        if (c.Caller is { } who && info.Activity is { } activity)
        {
            _running = activity.For(who.UserId);
            _ended = activity.ResultsFor(who.UserId);        // what the row showed until now ...
            if (!c.FromOutside) activity.Opened(who.UserId);                      // ... is seen from here on: the row is quiet again, the next opening drops it
        }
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
        // the person's other open pages follow (the list of this page in a window, the bells): the event carries the unread number only (decision 1055)
        if (failed is null && c.Caller is { } who && await c.Run(read, new NotificationQuery(null, null, 1)) is { Ok: true } now)
            live.Publish(Notifier.Topic(who.UserId), Notifier.EventName, Notifier.Changed(now.Value.Unread));
        return failed is null ? PageResult.Redirect(RequestChecks.LocalOrNull(form.Get("next")) ?? Bell.Address) : PageResult.From(failed);
    }

    private static Error Invalid()
    {
        var v = new Validator();
        v.Fail("do", Validator.NotValid);
        return v.Error!;
    }

    private IReadOnlyList<ActivityView> _running = [];
    private IReadOnlyList<ActivityResult> _ended = [];

    public override void Define(PageBody page)
    {
        page.Title("notif.title").Back("/");        // a phone: the way back from the profile, as the draft has it (a computer shows none, NoticeTray.css)
        var entries = NoticeEntries.Of(_list.Items, _app, app);
        // "Mark all read" is the page's one key: in the dock (a computer) or an icon in the top bar (a phone), a form of the page that it names; never a button in the content
        page.Add(new ActionBar(null, null, new Button("notif.read_all_short", ButtonKind.Quiet) { IconName = Ic.CheckAll, FormId = ReadAllForm, Disabled = _list.Unread == 0 }) { FirstIsHeadKey = true });
        page.Add(new Form(Bell.Address, new HiddenField("do", "all")) { Id = ReadAllForm, Layout = "" });
        page.Add(new NoticeTray(_running, _ended, entries));
        if (_list.Next is { } next) page.Add(new LinkButton(Bell.Address + "?before=" + next, "notif.older", ButtonKind.Tonal));
    }
}

/// <summary>The list alone, the newest 100 (the most the service gives; older ones are on the page), as the centre of the desk and the sheet of the phone fetch it when they open and when a notification arrives (a part, PERF-01); <c>?next=</c> is the page the forms come back to (a path of this server). Opened by its address, a small page.</summary>
[Part(NotifyHost.PanelAt, Permissions.Session)]
internal sealed class NotificationsPanelPart(ReadNotifications read, BaseAppOptions options, AppId app) : Part
{
    private string _app = "";
    private NotificationList _list = new([], 0, null);
    private string? _next;
    private bool _keys;

    public override string? TitleKey => "notif.title";

    public override async ValueTask Load(PageContext c)
    {
        _app = options.NameOnPage(c);
        _keys = c.Query(DeskPanel.KeysQuery) == "1";
        _next = RequestChecks.LocalOrNull(c.Query("next"));
        var result = await c.Run(read, new NotificationQuery(null, null, 100));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _list = result.Value;
    }

    public override IComponent Define() => new NoticeList(NoticeEntries.Of(_list.Items, _app, app), Bell.Address, _next) { Keys = _keys };
}

/// <summary>The toast of one of the person's own notifications (<c>?id=</c>), which <c>b-notify</c> fetches when the live channel names a new one; another person's id is "not found".</summary>
[Part(NotifyHost.ToastAt, Permissions.Session)]
internal sealed class NotificationToastPart(ReadNotifications read, BaseAppOptions options, AppId app) : Part
{
    private NoticeEntry? _entry;
    private string? _next;

    // opened by its address it is a small page that needs its heading too (PAGE-01, decision 462)
    public override string? TitleKey => "notif.title";

    public override async ValueTask Load(PageContext c)
    {
        _next = RequestChecks.LocalOrNull(c.Query("next"));
        if (!long.TryParse(c.Query("id"), out var id) || id <= 0) { c.Fail(Base.Core.Error.NotFound()); return; }
        var result = await c.Run(read, new NotificationQuery(null, id, 1));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        if (result.Value.Items.Count == 0) { c.Fail(Base.Core.Error.NotFound()); return; }
        _entry = NoticeEntries.Of(result.Value.Items, options.NameOnPage(c), app)[0];
    }

    public override IComponent Define() => new NoticeToast(_entry!) { Next = _next };
}

/// <summary>
/// The state of the profile for the open pages (the sign at the avatar, the line under the name, the count): <c>b-notify</c> asks for it when the live channel says that something changed. Only the caller's own (the activity list and the
/// notifications are asked for the caller, never for an id from the query). <c>?open=1</c> is sent by a page that shows the notifications: a result that arrives while the person looks at it is seen at once.
/// </summary>
[Part(NotifyHost.ProfileAt, Permissions.Session)]
internal sealed class ProfileStatePart(ReadNotifications read, ShellInfo info) : Part
{
    private int _unread;
    private Caller? _caller;

    public override string? TitleKey => "notif.title";

    public override async ValueTask Load(PageContext c)
    {
        _caller = c.Caller;
        if (_caller is null) { c.Fail(Base.Core.Error.NotFound()); return; }
        if (c.Query("open") == "1" && !c.FromOutside) info.Activity?.Opened(_caller.UserId, keepShown: true);
        var result = await c.Run(read, new NotificationQuery(null, null, 1));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _unread = result.Value.Unread;
    }

    public override IComponent Define() => new ProfileSnapshot(info, _caller!, _unread);
}

/// <summary>The tray alone (what runs, what ended, the notifications by day) for the open page: <c>b-notify</c> asks for it when the live channel says something changed and swaps it in. The caller's own only; being asked from the open page, a result is seen at once.</summary>
[Part(NotifyHost.TrayAt, Permissions.Session)]
internal sealed class NotificationsTrayPart(ReadNotifications read, BaseAppOptions options, AppId app, ShellInfo info) : Part
{
    private string _app = "";
    private NotificationList _list = new([], 0, null);
    private IReadOnlyList<ActivityView> _running = [];
    private IReadOnlyList<ActivityResult> _ended = [];

    public override string? TitleKey => "notif.title";

    public override async ValueTask Load(PageContext c)
    {
        _app = options.NameOnPage(c);
        if (c.Caller is not { } who) { c.Fail(Base.Core.Error.NotFound()); return; }
        var result = await c.Run(read, new NotificationQuery(null, null, 50));
        if (!result.Ok) { c.Fail(result.Error!); return; }
        _list = result.Value;
        if (info.Activity is { } activity)
        {
            activity.Opened(who.UserId, keepShown: true);
            _running = activity.For(who.UserId);
            _ended = activity.ResultsFor(who.UserId);
        }
    }

    public override IComponent Define() => new NoticeTray(_running, _ended, NoticeEntries.Of(_list.Items, _app, app));
}

/// <summary>
/// Every running and finished action of the person (decision 877), where "All actions" of the profile popover leads: what <see cref="ActivityList"/> holds now (in memory, nothing is stored; a restart starts empty). Only the caller's own and
/// those for everyone: the list is asked for the caller, never for an id of the request. Opening it marks the ended ones seen, so the sign at the picture goes.
/// </summary>
[Page(NotifyHost.ActivitiesPageAt, Permissions.Session)]
internal sealed class ActivitiesPage(ShellInfo info) : Page
{
    private IReadOnlyList<ActivityView> _running = [];
    private IReadOnlyList<ActivityResult> _ended = [];

    public override ValueTask Load(PageContext c)
    {
        if (c.Caller is { } who && info.Activity is { } activity)
        {
            _running = activity.For(who.UserId);
            _ended = activity.ResultsFor(who.UserId);
            if (!c.FromOutside) activity.Opened(who.UserId);
        }
        return ValueTask.CompletedTask;
    }

    public override void Define(PageBody page)
    {
        page.Title("profile.all").Back("/");
        page.Add(new NoticeTray(_running, _ended, []) { Source = NotifyHost.ActivitiesAt });
    }
}

/// <summary>The tray of <see cref="ActivitiesPage"/> alone, which <c>b-notify</c> swaps in when the live channel says something changed. The caller's own only; asked from the open page, a result is seen at once.</summary>
[Part(NotifyHost.ActivitiesAt, Permissions.Session)]
internal sealed class ActivitiesTrayPart(ShellInfo info) : Part
{
    private IReadOnlyList<ActivityView> _running = [];
    private IReadOnlyList<ActivityResult> _ended = [];

    public override string? TitleKey => "profile.all";

    public override ValueTask Load(PageContext c)
    {
        if (c.Caller is not { } who) { c.Fail(Base.Core.Error.NotFound()); return ValueTask.CompletedTask; }
        if (info.Activity is { } activity)
        {
            activity.Opened(who.UserId, keepShown: true);
            _running = activity.For(who.UserId);
            _ended = activity.ResultsFor(who.UserId);
        }
        return ValueTask.CompletedTask;
    }

    public override IComponent Define() => new NoticeTray(_running, _ended, []) { Source = NotifyHost.ActivitiesAt };
}
