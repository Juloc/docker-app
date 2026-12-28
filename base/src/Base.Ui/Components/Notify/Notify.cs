using System.Globalization;
using Base.Service;

namespace Base.Ui;

/// <summary>
/// One notification as the shell shows it (decision 399): written by the base's page, the centre of the desk and the toast from the stored row, so this part knows no table. <see cref="Title"/> and <see cref="Body"/> are plain text (written encoded, SEC-05);
/// <see cref="Link"/> is a path of this server or an https address (anything else is not written as a link). <see cref="Level"/> is <c>info</c>, <c>ok</c>, <c>warn</c> or <c>danger</c>; <see cref="App"/> is the name of the app that sent it, the heading of its group.
/// </summary>
public sealed record NoticeEntry(long Id, string App, string Title, string Body, string? Link, string Level, DateTimeOffset At, bool Read, IReadOnlyList<NoticeAction>? Actions = null, string? Picture = null)
{
    /// <summary>The message is about another app (its name is <see cref="App"/>), not of the app whose page this is (decision 1092).</summary>
    public bool Other { get; init; }
}

/// <summary>One button of a notification (decision 949): its words as text, the page of this server it posts to, the accent look or the outline, and an icon.</summary>
public sealed record NoticeAction(string Text, string Path, bool Primary = false, string? Icon = null, string? Confirms = null);

/// <summary>
/// Told by the page pipeline after a page took the post of a notification's button and answered with a redirect or a page (decision 949): <paramref name="id"/> and <paramref name="path"/> are what the request says, so the implementation
/// must check that the notification is the caller's and has a button to that path.
/// </summary>
public interface INoticeAnswers
{
    ValueTask AnsweredAsync(RequestScope scope, Caller caller, long id, string path, CancellationToken ct);
}

/// <summary>The buttons of a notification: each a form of its own that posts to the app's page with the session's token, the notification's id (<see cref="IdField"/>) and the page the person is on (<see cref="BackField"/>). Works without script.</summary>
public static class NoticeButtons
{
    public const string IdField = "_notice", BackField = "_back";

    internal static bool Any(NoticeEntry e) => e.Actions is { Count: > 0 };

    internal static void Write(ref Html h, NoticeEntry e, string? back)
    {
        if (!Any(e)) return;
        var to = RequestChecks.LocalOrNull(back) ?? Bell.Address;
        h.Use("c/NoticeAnswers.css");
        h.Open(Tag.Div); h.Class("notice-answers"u8);
        foreach (var a in e.Actions!)
        {
            if (!RequestChecks.IsLocalPath(a.Path)) continue;        // a token of the form never travels to another server
            new PostButton(a.Path, "") { Text = a.Text, Confirms = a.Confirms, Mini = true, Kind = a.Primary ? ButtonKind.Primary : ButtonKind.Outline, IconName = a.Icon,
                Fields = [(IdField, e.Id.ToString(CultureInfo.InvariantCulture)), (BackField, to)] }.Write(ref h);
        }
        h.Close(Tag.Div);
    }
}

/// <summary>
/// The notifications grouped by app (SHELL-05): per app its name over its entries, newest first; an unread entry has a dot, a danger or a warning is tinted, the title is the link when the entry has one. Each entry has two small forms (mark as read, dismiss) and the
/// list its head (the title with a form for "mark all read", only while something is unread, and one for "clear"; before the list, so the list scrolls under it), all posted to <paramref name="action"/> with the field <c>do</c> and, for an entry, <c>id</c>; <paramref name="next"/> is the page the person comes back to (this server only), none: the answer of the action.
/// Works without script. The centre of the desk, the sheet of the phone and the page of the base write exactly this, so a person sees the same list everywhere.
/// </summary>
public sealed class NoticeList(IReadOnlyList<NoticeEntry> entries, string action, string? next = null) : IComponent
{
    /// <summary>Whether the head with the two forms for the whole list stands above it (the page and the centre say yes; a part that only lists says no).</summary>
    public bool Bulk { get; init; } = true;

    /// <summary>The form of the desk's panel (<c>DeskFrame.NoticeKeys</c>, decision 1048): no head; after the list one bar with "Mark all read", "Clear all" and the way to the page. <see cref="Bulk"/> is not used then.</summary>
    public bool Keys { get; init; }

    private void Hidden(ref Html h, string name, string value)
    {
        h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, value);
    }

    private void Do(ref Html h, string what, string labelKey, string icon, bool iconOnly, long? id = null, ButtonKind kind = ButtonKind.Quiet)
    {
        Form.Begin(ref h, action, "");
        Hidden(ref h, "do", what);
        if (id is { } n) Hidden(ref h, "id", n.ToString(CultureInfo.InvariantCulture));
        if (next is not null && RequestChecks.IsLocalPath(next)) Hidden(ref h, "next", next);
        h.Open(Tag.Button); ButtonLook.Classes(ref h, kind, iconOnly, false); h.Class("sm"u8); h.Set(Attr.Type, "submit");
        ButtonLook.Content(ref h, labelKey, icon, iconOnly);
        ButtonLook.Inside(ref h, labelKey, icon, iconOnly);
        h.Close(Tag.Button);
        h.Close(Tag.Form);
    }

    public void Write(ref Html h)
    {
        if (entries.Count == 0)
        {
            h.Open(Tag.Div); h.Class("notice-list"u8);
            new EmptyState(Ic.Bell, "notif.none", "notif.none_text").Write(ref h);
            h.Close(Tag.Div);
            if (Keys) NoticeKeyBar.Write(ref h, action, next, canRead: false, canClear: false);
            return;
        }
        if (Bulk && !Keys)
        {
            h.Open(Tag.Div); h.Class("notice-bulk"u8);
            h.Open(Tag.H2); h.Class("grid-title"u8); h.T("notif.title"); h.Close(Tag.H2);
            if (entries.Any(e => !e.Read)) Do(ref h, "all", "notif.read_all_short", Ic.Check, false);
            Do(ref h, "clear", "notif.clear", Ic.Trash, false);
            h.Close(Tag.Div);
        }
        h.Open(Tag.Div); h.Class("notice-list"u8);
        // the entries come newest first; a group stands where its newest entry is
        var apps = new List<string>();
        foreach (var e in entries) if (!apps.Contains(e.App)) apps.Add(e.App);
        foreach (var app in apps)
        {
            h.Open(Tag.Section); h.Class("notice-group"u8);
            h.Open(Tag.H3); h.Class("notice-app"u8); h.Text(app); h.Close(Tag.H3);
            h.Open(Tag.Ul); h.Class("notice-items"u8);
            foreach (var e in entries)
            {
                if (e.App != app) continue;
                h.Open(Tag.Li); h.Class("notice-item"u8); if (e.Level is "danger" or "warn" or "ok") h.Class(e.Level); if (!e.Read) h.Class("unread"u8);
                NoticePicture.Write(ref h, e);      // whose message it is; unread shows in the bold title and its key "mark as read"
                h.Open(Tag.Div); h.Class("notice-main"u8);
                var linked = e.Link is { } l && (RequestChecks.IsLocalPath(l) || l.StartsWith("https://", StringComparison.OrdinalIgnoreCase));
                // the app's name again inside the entry: a phone has no group heading, each card says whose it is (hidden on a wide screen)
                h.Open(Tag.Span); h.Class("notice-from"u8); h.Text(e.App); h.Close(Tag.Span);
                if (linked) { h.Open(Tag.A); h.Class("notice-title"u8); h.Set(Attr.Href, e.Link!); if (!RequestChecks.IsLocalPath(e.Link!)) h.NewTab(); }
                else { h.Open(Tag.B); h.Class("notice-title"u8); }
                if (!e.Read) { h.Open(Tag.Span); h.Class("sr-only"u8); h.T("notif.unread"); h.Text(": "); h.Close(Tag.Span); }
                h.Text(e.Title);
                h.Close(linked ? Tag.A : Tag.B);
                Moment(ref h, e.At);
                if (e.Body.Length > 0) { h.Open(Tag.Span); h.Class("notice-body"u8); h.Text(e.Body); h.Close(Tag.Span); }
                NoticeButtons.Write(ref h, e, next);
                h.Close(Tag.Div);
                h.Open(Tag.Div); h.Class("notice-acts"u8);
                if (!e.Read) Do(ref h, "read", "notif.mark_read", Ic.Check, true, e.Id);
                Do(ref h, "dismiss", "notif.dismiss", Ic.X, true, e.Id);
                h.Close(Tag.Div);
                h.Close(Tag.Li);
            }
            h.Close(Tag.Ul);
            h.Close(Tag.Section);
        }
        h.Close(Tag.Div);
        if (Keys) NoticeKeyBar.Write(ref h, action, next, canRead: entries.Any(e => !e.Read), canClear: true);
    }

    /// <summary>The time of day of today's entries, the short date of the others.</summary>
    internal static void Moment(ref Html h, DateTimeOffset at)
    {
        h.Open(Tag.Span); h.Class("notice-time"u8);
        if (Format.DayNumber(at, h.Context.Zone) == Format.DayNumber(h.Context.Now, h.Context.Zone)) h.Clock(at); else h.ShortDate(at);
        h.Close(Tag.Span);
    }
}

/// <summary>The icon of the app a notification is from (decision 1092), at the left of its card and of its toast: decoration, the name stands beside it. Only a path of this server is written.</summary>
internal static class NoticePicture
{
    public static bool Write(ref Html h, NoticeEntry e)
    {
        if (e.Picture is not { } at || !RequestChecks.IsLocalPath(at)) return false;
        h.Open(Tag.Img); h.Class("notice-pic"u8); h.Set(Attr.Src, at); h.Set(Attr.Alt, ""); h.Set(Attr.Width, "40"); h.Set(Attr.Height, "40");
        return true;
    }
}

/// <summary>The three keys under the list of the desk's panel (decision 1048): one plate, three equal shares, a sign over its word. The two that post keep their places when there is nothing to do, only off.</summary>
internal static class NoticeKeyBar
{
    public static void Write(ref Html h, string action, string? next, bool canRead, bool canClear)
    {
        h.Use("c/NoticeKeys.css"); h.Use("c/StackKey.css");
        h.Open(Tag.Div); h.Class("notice-keys"u8);
        Post(ref h, action, next, "all", "notif.read_all_short", Ic.CheckAll, canRead, false);
        Post(ref h, action, next, "clear", "notif.clear", Ic.Trash, canClear, true);
        h.Open(Tag.A); Look(ref h, false); h.Set(Attr.Href, Bell.Address);
        ButtonLook.Inside(ref h, "notif.open", Ic.Bell, false);
        h.Close(Tag.A);
        h.Close(Tag.Div);
    }

    private static void Look(ref Html h, bool danger)
    {
        h.Class("btn"u8); h.Class("quiet"u8); h.Class("stack-key"u8); if (danger) h.Class("danger-ink"u8);
    }

    private static void Post(ref Html h, string action, string? next, string what, string labelKey, string icon, bool on, bool danger)
    {
        Form.Begin(ref h, action, "");
        h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, "do"); h.Set(Attr.Value, what);
        if (next is not null && RequestChecks.IsLocalPath(next)) { h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, "next"); h.Set(Attr.Value, next); }
        h.Open(Tag.Button); Look(ref h, danger); h.Set(Attr.Type, "submit"); if (!on) h.Flag(Attr.Disabled);
        ButtonLook.Inside(ref h, labelKey, icon, false);
        h.Close(Tag.Button);
        h.Close(Tag.Form);
    }
}

/// <summary>
/// The toast of a notification that arrives while a page is open (SHELL-05): the same line as every toast, the title and the body as text, a link "Open" when the entry has one. The base's part writes it; <c>b-notify</c> asks for it when the live
/// channel says a notification came and puts it in the page's region, where the stylesheet fades it away.
/// </summary>
public sealed class NoticeToast(NoticeEntry entry) : IComponent
{
    /// <summary>The page the person is on: where an answer with a button brings them back (a path of this server; none: the notifications page).</summary>
    public string? Next { get; init; }

    public void Write(ref Html h)
    {
        var linked = entry.Link is { } l && (RequestChecks.IsLocalPath(l) || l.StartsWith("https://", StringComparison.OrdinalIgnoreCase));
        var danger = entry.Level == "danger";
        h.Use("c/Toast.css");
        h.Open(Tag.Div); h.Class("toast"u8); h.Class("hint"u8); if (entry.Level is "ok" or "danger") h.Class(entry.Level); if (linked) h.Class("has-action"u8); if (NoticeButtons.Any(entry)) h.Class("has-answers"u8); h.Set(Attr.Role, danger ? "alert" : "status");
        if (!NoticePicture.Write(ref h, entry)) Toast.Sign(ref h, entry.Level is "ok" or "danger" ? Toast.IconOf(entry.Level) : Ic.Bell, !danger);
        h.Open(Tag.Span); h.Class("toast-text"u8);
        if (entry.Picture is not null) { h.Open(Tag.Span); h.Class("toast-sub"u8); h.Text(entry.App); h.Close(Tag.Span); }
        h.Open(Tag.B); h.Text(entry.Title); h.Close(Tag.B);
        if (entry.Body.Length > 0) { h.Open(Tag.Span); h.Class("toast-sub"u8); h.Text(entry.Body); h.Close(Tag.Span); }
        h.Close(Tag.Span);
        if (linked)
        {
            h.Open(Tag.A); h.Class("btn"u8); h.Class("toast-action"u8); h.Set(Attr.Href, entry.Link!); if (!RequestChecks.IsLocalPath(entry.Link!)) h.NewTab(); h.T("notif.toast_open"); h.Close(Tag.A);
        }
        NoticeButtons.Write(ref h, entry, Next);
        if (danger) Toast.CloseKey(ref h);
        h.Close(Tag.Div);
    }
}

/// <summary>
/// The bell of the shell, in the head of the page on a wide screen and on a phone (SHELL-05, UI-RULES B7): a link to the notifications page with the number of unread ones as a small badge (99 or more shows <c>99+</c>), written on every page from the caller (<see cref="Caller.Unread"/>, counted in the
/// statement that found the session, so it costs no trip). <c>b-notify</c> (see <see cref="NotifyHost"/>) keeps the number current over the live channel; without script it is as the page was written.
/// </summary>
public static class Bell
{
    public const string Address = "/notifications";

    private static readonly Attr DataBell = Attr.Data("bell");

    /// <summary>The bell of the phone's head: an icon with the badge on its corner.</summary>
    public static void Write(ref Html h, int unread, string extraClass)
    {
        h.Open(Tag.A); h.Class("bell"u8); h.Class(extraClass); h.Set(Attr.Href, Address); h.AttrT(Attr.AriaLabel, "notif.bell"); h.AttrT(Attr.Title, "notif.bell");
        Icon.WriteSmall(ref h, Ic.Bell);
        Count(ref h, unread);
        h.Close(Tag.A);
    }

    /// <summary>The badge alone (also what the desk's bell writes): nothing at 0.</summary>
    public static void Count(ref Html h, int unread, ReadOnlySpan<byte> cls = default)
    {
        if (unread <= 0) return;
        h.Open(Tag.Span); h.Class(cls.IsEmpty ? "bell-count"u8 : cls); h.Set(DataBell, "count");
        if (unread > 99) h.Text("99+"); else h.Number(unread);
        h.Open(Tag.Span); h.Class("sr-only"u8); h.Text(" "); h.T("notif.unread"); h.Close(Tag.Span);
        h.Close(Tag.Span);
    }
}

/// <summary>
/// The one element of the notifications (<c>&lt;b-notify&gt;</c>, Notify.js), written on every page of a signed-in person after the shell: it follows the live channel of the person (ONE connection per address, shared with the page's own streams), on a
/// <c>notify</c> event it asks the base's part for the toast of the new notification and shows it in its own region, keeps the numbers of the bells current, and fills the centre of the desk from the part when it opens. Everything it shows is
/// markup the server wrote, put in by the one fragment function (SEC-05). The centre is the element with <c>data-src</c> (<see cref="DeskPanel"/>). Without script the page is as the server wrote it and the count is current at the next page.
/// </summary>
public static class NotifyHost
{
    public const string Stream = "/api/live/notifications", ToastAt = "/notifications/toast", PanelAt = "/notifications/panel", ProfileAt = "/notifications/profile", TrayAt = "/notifications/tray", ActivitiesAt = "/activities/tray", ActivitiesPageAt = "/activities";

    /// <summary>The part that answers with the badges of the caller's menu (decision 1040), asked for after the live event <c>menu</c>.</summary>
    public const string MenuAt = "/notifications/menu";

    public static void Write(ref Html h) => Write(ref h, null);

    /// <summary>The same, naming the places whose badge the page gave itself (<c>PageBody.Badge</c>): the script leaves those as the page wrote them (decision 1040).</summary>
    internal static void Write(ref Html h, List<(string Path, MenuBadge Badge)>? own)
    {
        h.Use("c/Notify.js"); h.Use("c/Toast.css");
        h.Open(Tag.BNotify); h.Class("toasts"u8); h.Set(Attr.Role, "region"); h.Set(Attr.AriaLive, "polite"); h.AttrT(Attr.AriaLabel, "toast.region");
        h.Set(Attr.UrlOf("data-stream"), Stream); h.Set(Attr.UrlOf("data-toast"), ToastAt); h.Set(Attr.UrlOf("data-profile"), ProfileAt); h.Set(Attr.UrlOf("data-tray"), TrayAt);
        h.Set(Attr.UrlOf("data-menu"), MenuAt);
        if (own is { Count: > 0 }) h.Set(Attr.Data("own-badges"), string.Join(' ', own.Select(b => b.Path).Distinct()));
        h.Close(Tag.BNotify);
    }
}

/// <summary>
/// What the bell of the desk and the sheet of the phone open (<c>d-notices</c>, SHELL-05): the page's own list when the host gives one, else the base's, which the server writes as a short line and the way to the page and the script fills, when the panel opens
/// and when a notification arrives, from the part <see cref="NotifyHost.PanelAt"/>: the same list the page shows, grouped by app.
/// </summary>
public static class DeskPanel
{
    /// <summary>The panel part asked for the form with the keys under the list (<see cref="NoticeList.Keys"/>).</summary>
    public const string KeysQuery = "keys";

    public static void Write(ref Html h, int unread, bool keys = false)
    {
        h.Use("c/DeskFrame.css");
        h.Open(Tag.Div); h.Class("notice-panel"u8); h.Set(Attr.UrlOf("data-src"), keys ? NotifyHost.PanelAt + "?" + KeysQuery + "=1" : NotifyHost.PanelAt);
        // the sign while the list is fetched (K11): the script shows it when the panel opens and takes it away when the list is there
        h.Open(Tag.Div); h.Class("notice-loading"u8); h.Set(Attr.Role, "status"); h.Flag(Attr.Hidden);
        h.Open(Tag.Span); h.Class("sr-only"u8); h.T("notif.loading"); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("skeleton"u8); h.Class("title"u8); h.Set(Attr.AriaHidden, "true"); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("skeleton"u8); h.Set(Attr.AriaHidden, "true"); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("skeleton"u8); h.Class("short"u8); h.Set(Attr.AriaHidden, "true"); h.Close(Tag.Span);
        h.Close(Tag.Div);
        if (unread > 0)
        {
            h.Open(Tag.P); h.Class("notice-summary"u8); h.T("notif.summary", ("count", unread)); h.Close(Tag.P);
        }
        else new EmptyState(Ic.Bell, "notif.none", "notif.none_text").Write(ref h);
        // the line the server wrote knows the unread ones only: the keys follow what it shows (the list that replaces it knows more)
        if (keys) NoticeKeyBar.Write(ref h, Bell.Address, null, unread > 0, unread > 0);
        h.Close(Tag.Div);
        if (keys) return;
        h.Open(Tag.A); h.Class("search-open"u8); h.Set(Attr.Href, Bell.Address); h.T("notif.open"); h.Close(Tag.A);
    }
}
