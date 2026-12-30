using System.Globalization;
using System.Net;
using System.Text;
using Base.Service;

namespace Base.Ui;

/// <summary>What the profile shows: what runs for the person, what ended and has not been seen, and how many notifications are unread.</summary>
internal sealed record ProfileState(IReadOnlyList<ActivityView> Running, IReadOnlyList<ActivityResult> Unseen, int Unread)
{
    private static readonly IReadOnlyList<ActivityView> NoRun = [];
    private static readonly IReadOnlyList<ActivityResult> NoResult = [];

    public static ProfileState Of(ShellInfo info, Caller caller, int? unread = null) =>
        new(info.Activity is { } list ? list.For(caller.UserId) : NoRun, info.Activity is { } l ? l.Unseen(caller.UserId) : NoResult, unread ?? caller.Unread);

    private bool Failed => Unseen.Any(r => r.Failed);

    /// <summary>The ONE sign at the avatar: a failure, else the ring of what runs, else a finished job, else none. The number of notifications is not a sign: it is on the bell (decision 877).</summary>
    public string Sign => Failed ? "err" : Running.Count > 0 ? "run" : Unseen.Count > 0 ? "done" : "";
}

/// <summary>
/// The profile (decision 877, replaces 868): the bell is its own key with the number of new notifications and opens their page; the picture (the row of a computer, the key in the phone's top bar) opens ONE popover, written once by
/// the frame: who the person is, what runs, "All actions", the account, light or dark, and the sign-out. It opens by the <c>popover</c> attribute, so every entry is reachable without script (PAGE-01). The picture carries ONE sign: the ring
/// while something runs, otherwise a small round mark (tick, "!"). <c>b-notify</c> asks <see cref="StateAt"/> when the live channel says something changed and swaps the sign, the line, the number and what runs in place.
/// </summary>
internal static class Profile
{
    /// <summary>The part that answers with the sign, the line, the number and what runs (fetched by Notify.js; <c>?open=1</c> when the person is on a page that shows the results, where a result is seen at once).</summary>
    public const string StateAt = NotifyHost.ProfileAt;

    public const string PopoverId = "prof-pop", ActivitiesAt = NotifyHost.ActivitiesPageAt, AccountAt = "/account";

    private static string Raw(ref Html h, string key, int? n = null) => WebUtility.HtmlDecode(Encoding.UTF8.GetString(n is { } c ? h.Texts.GetPlural(key, c) : h.Texts.Get(key)));

    private static string Fill(string text, params (string Name, string Value)[] values)
    {
        foreach (var (name, value) in values) text = text.Replace("{" + name + "}", value, StringComparison.Ordinal);
        return text;
    }

    private static string Num(int n) => n.ToString(CultureInfo.InvariantCulture);

    /// <summary>The line under the name, as plain text, with its tone ("", "ok" or "err"): the result of a job (red before green), what runs, or the number of new notifications.</summary>
    public static string Line(ref Html h, ProfileState s, out string tone)
    {
        tone = "";
        var failed = s.Unseen.Where(r => r.Failed).ToList();
        if (failed.Count > 0)
        {
            tone = "err";
            return failed.Count == 1 ? Fill(Raw(ref h, "profile.failed"), ("label", failed[0].Label)) : Fill(Raw(ref h, "profile.failed_many"), ("n", Num(failed.Count)));
        }
        if (s.Running.Count > 1)
        {
            var mean = ActivityList.Combined(s.Running);
            return mean is { } f ? Fill(Raw(ref h, "profile.run_many_pct"), ("n", Num(s.Running.Count)), ("pct", Num((int)Math.Round(f * 100, MidpointRounding.AwayFromZero)))) : Fill(Raw(ref h, "profile.run_many"), ("n", Num(s.Running.Count)));
        }
        if (s.Running.Count == 1)
        {
            var a = s.Running[0];
            if (a.Done is { } done && a.Total is { } total) return Fill(Raw(ref h, "profile.run_items"), ("label", a.Label), ("done", Num(done)), ("total", Num(total)));
            if (a.Percent is { } p) return Fill(Raw(ref h, "profile.run_pct"), ("label", a.Label), ("pct", Num(p)));
            return Fill(Raw(ref h, "profile.run"), ("label", a.Label));
        }
        if (s.Unseen.Count > 0)
        {
            tone = "ok";
            return s.Unseen.Count == 1 ? Fill(Raw(ref h, "profile.done"), ("label", s.Unseen[0].Label)) : Fill(Raw(ref h, "profile.done_many"), ("n", Num(s.Unseen.Count)));
        }
        return s.Unread <= 0 ? Raw(ref h, "profile.none") : Fill(Raw(ref h, "profile.new", s.Unread), ("n", Num(s.Unread)));
    }

    /// <summary>The sign inside the avatar: the ring, or the small round mark with its icon.</summary>
    public static void Sign(ref Html h, ProfileState s)
    {
        var kind = s.Sign;
        if (kind == "") return;
        if (kind == "run") { ActivityRing.Write(ref h, s.Running); return; }
        h.Use("c/ActivityRing.css");
        h.Open(Tag.Span); h.Class("av-sign"u8); h.Class(kind);
        Icon.WriteSmall(ref h, kind == "err" ? Ic.Bang : Ic.Check, "sg");
        h.Close(Tag.Span);
    }

    /// <summary>The picture: the first letter of the name, with the sign when a state is given (the popover's picture has none).</summary>
    private static void Avatar(ref Html h, string name, ProfileState? s)
    {
        h.Open(Tag.Span); h.Class("avatar"u8); if (s is not null) { h.Class("act-host"u8); h.Set(Attr.Data("sign-host"), ""); } h.Set(Attr.AriaHidden, "true");
        h.Open(Tag.Span); h.Class("av-l"u8);
        var len = name.Length == 0 ? 0 : StringInfo.GetNextTextElementLength(name);
        h.Text(name.AsSpan(0, len));
        h.Close(Tag.Span);
        if (s is not null) Sign(ref h, s);
        h.Close(Tag.Span);
    }

    private static void Opens(ref Html h)
    {
        h.Set(Attr.Type, "button"); h.Set(Attr.PopoverTarget, PopoverId); h.Set(Attr.AriaHasPopup, "dialog");
    }

    /// <summary>The name of the bell: with the number of new notifications when there are some.</summary>
    private static string BellName(ref Html h, int unread) => unread <= 0 ? Raw(ref h, "notif.bell") : Fill(Raw(ref h, "profile.bell_new", unread), ("n", Num(unread)));

    /// <summary>The bell, its own key: an icon with the base's number badge, a link to the notifications page.</summary>
    private static void BellKey(ref Html h, int unread, ReadOnlySpan<byte> cls, bool current)
    {
        h.Use("c/Profile.css");
        h.Open(Tag.A); h.Class("btn"u8); h.Class("ghost"u8); h.Class("icon-only"u8); h.Class(cls); h.Set(Attr.Href, Bell.Address); h.Set(Attr.Data("profile"), "bell"); if (current) h.Set(Attr.AriaCurrent, "page");
        h.Set(Attr.AriaLabel, BellName(ref h, unread)); h.AttrT(Attr.Title, "notif.bell");
        Icon.Write(ref h, Ic.Bell);
        if (unread > 0) Count(ref h, unread);
        h.Close(Tag.A);
    }

    /// <summary>The row at the foot of the side list (a computer): the key that opens the popover (picture, name, line) and the bell at its end. <paramref name="current"/>: the page of the notifications is open.</summary>
    public static void Row(ref Html h, string name, ProfileState s, bool current)
    {
        h.Use("c/Profile.css");
        h.Open(Tag.Div); h.Class("nav-item"u8); h.Class("person-row"u8); h.Set(Attr.Data("profile"), "row");
        h.Open(Tag.Button); h.Class("pr-open"u8); Opens(ref h); h.Set(Attr.AriaLabel, Raw(ref h, "profile.open") + ": " + Line(ref h, s, out _));
        Avatar(ref h, name, s);
        h.Open(Tag.Span); h.Class("pr-text"u8);
        h.Open(Tag.Span); h.Class("pr-name"u8); h.Text(name); h.Close(Tag.Span);
        WriteLine(ref h, s);
        h.Close(Tag.Span);
        h.Close(Tag.Button);
        BellKey(ref h, s.Unread, "pr-bell-btn"u8, current);
        h.Close(Tag.Div);
    }

    /// <summary>The top bar's picture, which opens the popover and carries the number of new notifications (decision 1091: a phone's bar has no bell; the popover leads to them). <paramref name="bell"/>: the top bar frame's bell of a wide screen.</summary>
    public static void PhoneKeys(ref Html h, string name, ProfileState s, MenuBadge? alert = null, bool bell = false, bool current = false)
    {
        h.Use("c/Profile.css");
        if (bell) BellKey(ref h, s.Unread, "mb-bell"u8, current);
        h.Open(Tag.Button); h.Class("btn"u8); h.Class("icon-only"u8); h.Class("mb-av"u8); Opens(ref h); h.Set(Attr.Data("profile"), "avatar");
        h.Set(Attr.AriaLabel, Raw(ref h, "profile.open") + ": " + Line(ref h, s, out _)); h.AttrT(Attr.Title, "profile.open");
        Avatar(ref h, name, s);
        if (s.Unread > 0) Count(ref h, s.Unread);
        alert?.Write(ref h);      // what hangs on the administration or the settings, which are lines of this menu on a phone (decision 1028)
        h.Close(Tag.Button);
    }

    private static void Count(ref Html h, int unread)
    {
        h.Open(Tag.Span); h.Class("nav-badge"u8); h.Class("count"u8); h.Class("bell-count"u8); h.Set(Attr.Data("bell"), "count"); if (unread > 99) h.Text("99+"); else h.Number(unread); h.Close(Tag.Span);
    }

    private static void WriteLine(ref Html h, ProfileState s)
    {
        var line = Line(ref h, s, out var tone);
        h.Open(Tag.Span); h.Class("pr-line"u8); if (tone != "") h.Class(tone); h.Text(line); h.Close(Tag.Span);
    }

    private static void Entry(ref Html h, string href, string icon, string textKey, bool chev = false, string? cls = null, MenuBadge? badge = null, string? alarm = null)
    {
        h.Open(Tag.A); h.Class("menu-item"u8); if (cls is not null) h.Class(cls); h.Set(Attr.Href, href); if (alarm is not null) h.Set(Attr.Data("alarm"), alarm);
        Icon.WriteSmall(ref h, icon);
        h.Open(Tag.Span); h.Class("grow"u8); h.T(textKey); h.Close(Tag.Span);
        badge?.Write(ref h);
        if (chev) Icon.WriteSmall(ref h, Ic.Right, "chev");
        h.Close(Tag.A);
    }

    // the line of the popover that leads to the notifications, with their number; a phone only
    private static void Bells(ref Html h, int unread)
    {
        h.Open(Tag.A); h.Class("menu-item"u8); h.Class("phone-only"u8); h.Set(Attr.Href, Bell.Address); h.Set(Attr.Data("profile"), "bell"); h.Set(Attr.AriaLabel, BellName(ref h, unread));
        Icon.WriteSmall(ref h, Ic.Bell);
        h.Open(Tag.Span); h.Class("grow"u8); h.T("notif.bell"); h.Close(Tag.Span);
        if (unread > 0) Count(ref h, unread);
        h.Close(Tag.A);
    }

    /// <summary>What runs now, as a set-in field with the bar of a job (the one bar, Meter.css). Several jobs: how many and their mean. Nothing runs: an empty holder, so the live swap has its place.</summary>
    private static void Running(ref Html h, ProfileState s)
    {
        h.Open(Tag.Div); h.Class("pop-act-slot"u8); h.Set(Attr.Data("pop-act"), "");
        if (s.Running.Count > 0)
        {
            var one = s.Running.Count == 1 ? s.Running[0] : null;
            var percent = one is not null ? one.Percent : ActivityList.Combined(s.Running) is { } f ? (int)Math.Round(f * 100, MidpointRounding.AwayFromZero) : null;
            var label = one?.Label ?? Fill(Raw(ref h, "profile.run_many"), ("n", Num(s.Running.Count)));
            h.Open(Tag.Section); h.Class("pop-act"u8); h.AttrT(Attr.AriaLabel, "profile.group_running");
            h.Open(Tag.Div); h.Class("pa-head"u8);
            h.Open(Tag.Span); h.Class("rn"u8); h.Text(label); h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("rm"u8);
            if (one is { Done: { } done, Total: { } total }) h.T("profile.of", ("done", Num(done)), ("total", Num(total)));
            else if (percent is { } p) h.T("profile.pct", ("pct", Num(p)));
            h.Close(Tag.Span);
            h.Close(Tag.Div);
            NoticeTray.Bar(ref h, percent);
            h.Close(Tag.Section);
        }
        h.Close(Tag.Div);
    }

    /// <summary>The popover of the profile, written once on every page of the shell. <paramref name="role"/> is the person's role in words (empty: none), <paramref name="next"/> the page light and dark come back to without script.</summary>
    /// <param name="phone">Lines that stand here on a phone only, because the top bar frame's phone bar has no gears (decision 1091); null: none.</param>
    public static void Popover(ref Html h, string name, string role, string theme, ProfileState s, string next, IReadOnlyList<(string Href, string Icon, string TextKey)>? phone = null, MenuItem[]? page = null, IReadOnlyList<(string Href, string Icon, string TextKey, MenuBadge Badge)>? bar = null)
    {
        h.Use("c/Profile.css");
        h.Open(Tag.Div); h.Class("menu"u8); h.Class("prof-pop"u8); h.Set(Attr.Id, PopoverId); h.Set(Attr.Popover, "auto"); h.Set(Attr.Role, "dialog"); h.AttrT(Attr.AriaLabel, "profile.dialog");
        h.Open(Tag.A); h.Class("menu-item"u8); h.Class("pop-me"u8); h.Set(Attr.Href, AccountAt);      // the head line is the one way to the account: it says so to a screen reader
        h.Set(Attr.AriaLabel, string.Join(", ", new[] { name, role, Raw(ref h, "profile.account") }.Where(w => w.Length > 0)));
        Avatar(ref h, name, null);
        h.Open(Tag.Span); h.Class("pr-text"u8);
        h.Open(Tag.Span); h.Class("pr-name"u8); h.Text(name); h.Close(Tag.Span);
        if (role.Length > 0) { h.Open(Tag.Span); h.Class("pr-line"u8); h.Text(role); h.Close(Tag.Span); }
        h.Close(Tag.Span);
        Icon.WriteSmall(ref h, Ic.Right, "chev");
        h.Close(Tag.A);
        Running(ref h, s);
        Entry(ref h, ActivitiesAt, Ic.Activity, "profile.all", chev: true);
        Bells(ref h, s.Unread);      // a phone has no bell in its bar (decision 1091)
        foreach (var (href, icon, key) in phone ?? []) Entry(ref h, href, icon, key, cls: "phone-only");
        if (page is { Length: > 0 })
        {
            h.Open(Tag.Div); h.Class("phone-only"u8);
            h.Open(Tag.Div); h.Class("menu-sep"u8); h.Close(Tag.Div);
            Menu.Lines(ref h, page);
            h.Close(Tag.Div);
        }
        h.Open(Tag.Div); h.Class("menu-sep"u8); h.Close(Tag.Div);
        foreach (var (href, icon, key, badge) in bar ?? []) Entry(ref h, href, icon, key, cls: "phone-only", badge: badge, alarm: key == "shell.admin" ? "admin" : "settings");
        Theme(ref h, theme, next);
        h.Open(Tag.Div); h.Class("menu-sep"u8); h.Close(Tag.Div);
        AccountKey.Write(ref h, "menu-item"u8, "grow"u8);
        Form.Begin(ref h, "/sign-out", "");
        h.Open(Tag.Button); h.Class("menu-item"u8); h.Class("danger"u8); h.Set(Attr.Type, "submit");
        Icon.WriteSmall(ref h, Ic.Logout);
        h.Open(Tag.Span); h.Class("grow"u8); h.T("shell.sign_out"); h.Close(Tag.Span);
        h.Close(Tag.Button);
        h.Close(Tag.Form);
        h.Close(Tag.Div);
    }

    private static readonly (string Value, string TextKey, string Icon)[] Schemes = [("light", "settings.scheme_light", Ic.Sun), ("dark", "settings.scheme_dark", Ic.Moon), ("auto", "settings.scheme_auto", Ic.Monitor)];

    /// <summary>Light or dark as one line with a small icon switch: a form of three radios that saves at each change (AutoSave.js); without script a small save key stands beside them.</summary>
    private static void Theme(ref Html h, string theme, string next)
    {
        h.Open(Tag.Form); h.Class("pop-theme"u8); h.Set(Attr.Method, "post"); h.Set(Attr.Action, ShellFrame.PreferencesPath); AutoSave.Mark(ref h, "");
        if (h.FormToken is { } token) { h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, RequestChecks.TokenField); h.Set(Attr.Value, token); }
        h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, "next"); h.Set(Attr.Value, next);
        Icon.WriteSmall(ref h, Ic.Moon);
        h.Open(Tag.Span); h.Class("grow"u8); h.T("settings.appearance"); h.Close(Tag.Span);
        h.Open(Tag.Div); h.Class("mini"u8); h.Class("sm"u8); h.Set(Attr.Role, "radiogroup"); h.AttrT(Attr.AriaLabel, "settings.appearance");
        h.Open(Tag.Span); h.Class("thumb"u8); h.Set(Attr.AriaHidden, "true"); h.Close(Tag.Span);
        var chosen = theme is "light" or "dark" ? theme : "auto";
        foreach (var (value, textKey, icon) in Schemes)
        {
            h.Open(Tag.Label); h.AttrT(Attr.Title, textKey);
            h.Open(Tag.Input); h.Set(Attr.Type, "radio"); h.Set(Attr.NameOf, "scheme"); h.Set(Attr.Value, value); h.AttrT(Attr.AriaLabel, textKey); if (value == chosen) h.Flag(Attr.Checked);
            h.Open(Tag.Span); Icon.WriteSmall(ref h, icon); h.Close(Tag.Span);
            h.Close(Tag.Label);
        }
        h.Close(Tag.Div);
        AutoSave.Tail(ref h, small: true);
        h.Close(Tag.Form);
    }

    /// <summary>The answer of <see cref="StateAt"/>: the sign, the line, the bell's name and number and what runs, each in an element of its own for the script to swap in.</summary>
    public static void State(ref Html h, ProfileState s)
    {
        h.Open(Tag.Div); h.Set(Attr.Data("profile-state"), "");
        h.Open(Tag.Span); h.Set(Attr.Data("for"), "sign"); Sign(ref h, s); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Set(Attr.Data("for"), "line"); WriteLine(ref h, s); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Set(Attr.Data("for"), "bell"); h.Set(Attr.Data("label"), BellName(ref h, s.Unread)); h.Set(Attr.Data("count"), s.Unread > 99 ? "99+" : Num(s.Unread)); h.Close(Tag.Span);
        h.Open(Tag.Div); h.Set(Attr.Data("for"), "act"); Running(ref h, s); h.Close(Tag.Div);
        h.Open(Tag.Span); h.Set(Attr.Data("for"), "label"); h.Set(Attr.Data("label"), Raw(ref h, "profile.open") + ": " + Line(ref h, s, out _)); h.Close(Tag.Span);
        h.Close(Tag.Div);
    }
}

/// <summary>The answer of <see cref="Profile.StateAt"/> as a component (the part of the base writes it): the sign, the line and the count of one person, from what the app runs and the number of unread notifications.</summary>
public sealed class ProfileSnapshot(ShellInfo info, Caller caller, int unread) : IComponent
{
    public void Write(ref Html h) => Profile.State(ref h, ProfileState.Of(info, caller, unread));
}

/// <summary>
/// The shell's profile part as one of its two shapes from a given state, for the catalogue and for tests (the shell writes it from the caller and what the app runs): the row of a computer (<c>Phone</c> false) or the picture of a phone's top bar.
/// <paramref name="running"/> are the jobs running now, <paramref name="unseen"/> the results not seen yet, <paramref name="unread"/> the new notifications.
/// </summary>
public sealed class ShellProfile(string name, IReadOnlyList<ActivityView> running, IReadOnlyList<ActivityResult> unseen, int unread) : IComponent
{
    /// <summary>The picture of the phone's top bar instead of the row of a computer.</summary>
    public bool Phone { get; init; }

    /// <summary>The page of the notifications is open: the row is marked as the current page.</summary>
    public bool Current { get; init; }

    public void Write(ref Html h)
    {
        var state = new ProfileState(running, unseen, unread);
        if (Phone) Profile.PhoneKeys(ref h, name, state); else Profile.Row(ref h, name, state, Current);
    }
}
