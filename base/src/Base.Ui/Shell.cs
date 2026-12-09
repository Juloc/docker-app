using System.Globalization;
using Base.Service;

namespace Base.Ui;

/// <summary>
/// A place of the app's menu (SHELL-01): where it leads, the key of its text, its icon, and the permission a person needs to see it (a place the caller may not open is not shown). <paramref name="Also"/> names
/// more paths that count as this place (the pages of a capsule, a detail page); the address of a place may carry a fragment (<c>/bookings#today</c>), which the match ignores, so the place stays marked on <c>/bookings</c>; the longest matching path decides which place is current. A place with <paramref name="Foot"/> stands in a second group at the bottom of the
/// side list and in the person menu (the settings). A place with <paramref name="MenuOnly"/> stands only in the person menu (the person's account, the installation): it is not a place to work in, so neither the side list nor the pill of the phone shows it.
/// A place with <paramref name="Check"/> is shown only to a person it says yes to, besides the permission (an owner-only page that other administrators hold the permission for): it is asked from memory for each page, so it must be quick and read no database;
/// one that throws hides the place. It only decides what the MENU shows, never who may open the page: the page names its own permission and checks it (SEC-03), and hiding a place is no guard (decision 400).
/// A place with <paramref name="SettingsGroup"/> (the key of the group's name) is a SETTINGS AREA (decision 422): it is not a place to work in, so neither the side list nor the pill shows it, and it stands in the side menu that replaces the places on every page
/// under the settings (the foot place and the areas). <paramref name="SubKey"/> is the line under its name in the list of areas a phone shows.
/// </summary>
public sealed record Place(string Path, string TextKey, string Icon, string Permission, IReadOnlyList<string>? Also = null, bool Foot = false, bool MenuOnly = false, Func<Caller, bool>? Check = null, string? SettingsGroup = null, string? SubKey = null)
{
    /// <summary>Whether this is a settings area (decision 422).</summary>
    public bool IsArea => SettingsGroup is not null;

    /// <summary>Whether the person passes the place's own check (true when it has none); a check that throws says no.</summary>
    public bool Passes(Caller caller)
    {
        if (Check is null) return true;
        try { return Check(caller); }
        catch (Exception e) when (e is not OutOfMemoryException) { return false; }
    }
}

/// <summary>What the shell knows of the app, made once at start: its name, its mark (the app's icon), the places of its menu and its icon pack.</summary>
public sealed class ShellInfo
{
    /// <summary>
    /// The app's badges for the places of the menu on EVERY page (<see cref="IMenuBadges"/>), asked of the app's own memory for each place the person may open; a badge a page gives itself wins. Null: only the pages' own.
    /// </summary>
    public IMenuBadges? Badges { get; init; }

    /// <summary>The look of the app apart from its colour (COLOR-01), written as attributes on <c>&lt;html&gt;</c> of every page.</summary>
    public Look Look { get; init; } = Look.Default;

    public ShellInfo(string appName, Glyph mark, IReadOnlyList<Place> places, bool filledIcons, bool installable = false)
    {
        foreach (var p in places)
        {
            if (!RequestChecks.IsLocalPath(p.Path)) throw new ArgumentException($"The place '{p.Path}' is not a path of this server.", nameof(places));
            IconSprite.Require(p.Icon);
        }
        AppName = appName;
        Mark = mark;
        Places = places;
        FilledIcons = filledIcons;
        Installable = installable;
    }

    public string AppName { get; }
    public Glyph Mark { get; }
    public IReadOnlyList<Place> Places { get; }
    public bool FilledIcons { get; }

    /// <summary>The app can be installed: the pages of a signed-in person link the manifest and register the worker (a small module). The default of an app; one that is not installable says so.</summary>
    public bool Installable { get; }
}

/// <summary>
/// The frame of every page of a signed-in person (SHELL-01), in the markup of <c>shell()</c> of 0.x: on a phone the head and the flat bar at the bottom with every place, on a wide screen the menu on the left.
/// It reads NOTHING of its own: the name, the language, the theme and the role come with the caller statement, and the permission of a place is looked up in memory. The person button is a link to the settings at the area Account (decision 423);
/// light or dark and the language are in the area Appearance. The desk's person menu (<see cref="PersonMenu(ref Html, ShellInfo, RequestScope, Caller, string, string)"/>) keeps its popover.
/// </summary>
internal static class ShellFrame
{
    public const string PreferencesPath = "/preferences";
    private const string MenuId = "person-menu";

    /// <summary>Whether the person may open this place.</summary>
    private static bool Visible(RequestScope scope, Place p)
    {
        if (!scope.Allows(p.Permission)) return false;
        return p.Check is null || (scope.Caller is { } caller && p.Passes(caller));
    }

    /// <summary>A place's address without its fragment: <c>/bookings#today</c> is the place <c>/bookings</c> (the browser never sends a fragment, so a page can only be in the path).</summary>
    internal static string WithoutFragment(string place)
    {
        var hash = place.IndexOf('#');
        return hash < 0 ? place : place[..hash];
    }

    /// <summary>Whether the page at <paramref name="path"/> belongs to the place (or the extra path) <paramref name="place"/>; a fragment of the place is ignored.</summary>
    internal static bool Fits(string path, string place)
    {
        place = WithoutFragment(place);
        return path == place || path.StartsWith(place.TrimEnd('/') + "/", StringComparison.Ordinal) || place == path + "/";
    }

    /// <summary>The place that holds this page: the longest matching path wins (<c>/</c> holds every page that no other place claims). -1 when none.</summary>
    internal static int Current(ShellInfo info, RequestScope scope, string path)
    {
        var best = -1;
        var bestLength = -1;
        for (var i = 0; i < info.Places.Count; i++)
        {
            var p = info.Places[i];
            if (!Visible(scope, p)) continue;
            var length = WithoutFragment(p.Path).Length;
            if (Fits(path, p.Path) && length > bestLength) { best = i; bestLength = length; }
            if (p.Also is null) continue;
            foreach (var also in p.Also)
                if (Fits(path, also) && WithoutFragment(also).Length > bestLength) { best = i; bestLength = WithoutFragment(also).Length; }
        }
        return best;
    }

    private static string FirstPath(ShellInfo info, RequestScope scope)
    {
        for (var i = 0; i < info.Places.Count; i++)
            if (Visible(scope, info.Places[i]) && !info.Places[i].Foot && !info.Places[i].MenuOnly && !info.Places[i].IsArea) return info.Places[i].Path;
        return "/";
    }

    /// <summary>
    /// Whether the page is under the settings (decision 422): its path is one of the foot place (the app's settings), of a settings area or of what counts as one. It does not ask who may open the page (it only decides which menu the frame shows, and the page
    /// checks its own permission, SEC-03). The foot place at <c>/</c> is no root: it would hold every page.
    /// </summary>
    internal static bool InSettings(ShellInfo info, string path)
    {
        foreach (var p in info.Places)
        {
            if (!(p.IsArea || (p.Foot && !p.MenuOnly))) continue;
            if (WithoutFragment(p.Path) != "/" && Fits(path, p.Path)) return true;
            if (p.Also is not null && p.Also.Any(a => WithoutFragment(a) != "/" && Fits(path, a))) return true;
        }
        return false;
    }

    /// <summary>
    /// The side menu of the settings (decisions 422 and 423, UI-RULES B3, B4, B6): the very first line is the ONE way back ("‹ app name", to the app), then the app's own settings (the foot place, no group title), the groups of areas in the order of the places
    /// (System, then Me) with a small title each, the current one marked, and "Sign out" as the last entry (a form, so it works without script).
    /// </summary>
    private static void SettingsNav(ref Html h, ShellInfo info, RequestScope scope, string home, int current)
    {
        h.Open(Tag.Nav); h.Class("nav"u8); h.Class("nav-settings"u8); h.AttrT(Attr.AriaLabel, "shell.settings_nav");
        h.Open(Tag.A); h.Class("nav-item"u8); h.Class("nav-back"u8); h.Set(Attr.Href, home);
        Icon.Write(ref h, Ic.Left);
        h.Open(Tag.Span); h.Text(info.AppName); h.Close(Tag.Span);
        h.Close(Tag.A);
        string? group = null;
        for (var i = 0; i < info.Places.Count; i++)
        {
            var p = info.Places[i];
            if (!Visible(scope, p) || !(p.IsArea || (p.Foot && !p.MenuOnly))) continue;
            if (p.SettingsGroup is not null && p.SettingsGroup != group)
            {
                group = p.SettingsGroup;
                h.Open(Tag.Div); h.Class("nav-label"u8); h.T(group); h.Close(Tag.Div);
            }
            NavItem(ref h, p, i == current, MenuBadge.None);
        }
        SignOut(ref h, "nav-item"u8);
        h.Close(Tag.Nav);
    }

    /// <summary>The last entry of the settings menu and of the phone's list of areas: a form that posts to <c>/sign-out</c> (it works without script).</summary>
    private static void SignOut(ref Html h, ReadOnlySpan<byte> cls)
    {
        Form.Begin(ref h, "/sign-out", "");
        h.Open(Tag.Button); h.Class(cls); h.Class("nav-signout"u8); h.Set(Attr.Type, "submit");
        Icon.Write(ref h, Ic.Logout);
        h.Open(Tag.Span); h.T("shell.sign_out"); h.Close(Tag.Span);
        h.Close(Tag.Button);
        h.Close(Tag.Form);
    }

    /// <summary>Where the person button leads (B5): the area Account when the app has it, else the app's own settings, else <c>/account</c>.</summary>
    private static string PersonHref(ShellInfo info, RequestScope scope)
    {
        foreach (var p in info.Places) if (p.Path == "/account" && Visible(scope, p)) return p.Path;
        foreach (var p in info.Places) if (p.Foot && !p.MenuOnly && Visible(scope, p) && WithoutFragment(p.Path) != "/") return WithoutFragment(p.Path);
        return "/account";
    }

    /// <summary>The settings areas the person may open, for the list of areas a page shows (a phone has no side menu): the places with a group, without the person-menu-only filter.</summary>
    internal static void AreaList(ref Html h, ShellInfo info, RequestScope scope)
    {
        h.Open(Tag.Nav); h.Class("area-list"u8); h.AttrT(Attr.AriaLabel, "shell.settings_nav");
        foreach (var p in info.Places)
        {
            if (!p.IsArea || !Visible(scope, p)) continue;
            h.Open(Tag.A); h.Class("area-item"u8); h.Set(Attr.Href, p.Path);
            h.Open(Tag.Span); h.Class("area-mark"u8); Icon.Write(ref h, p.Icon); h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("area-text"u8);
            h.Open(Tag.B); h.T(p.TextKey); h.Close(Tag.B);
            if (p.SubKey is not null) { h.Open(Tag.Span); h.T(p.SubKey); h.Close(Tag.Span); }
            h.Close(Tag.Span);
            Icon.Write(ref h, Ic.Right);
            h.Close(Tag.A);
        }
        SignOut(ref h, "area-item"u8);
        h.Close(Tag.Nav);
    }

    private static void Initial(ref Html h, string name)
    {
        h.Open(Tag.Span); h.Class("avatar"u8);
        var len = name.Length == 0 ? 0 : StringInfo.GetNextTextElementLength(name);
        h.Text(name.AsSpan(0, len));
        h.Close(Tag.Span);
    }

    private static void Brand(ref Html h, ShellInfo info, string home, ReadOnlySpan<byte> cls)
    {
        h.Open(Tag.A); h.Class(cls); h.Set(Attr.Href, home);
        h.Open(Tag.Span); h.Class("btile"u8); info.Mark.Write(ref h); h.Close(Tag.Span);
        h.Open(Tag.B); h.Text(info.AppName); h.Close(Tag.B);
        h.Close(Tag.A);
    }

    /// <summary>The badge a page gave for a place (the last one given wins), none when it gave none.</summary>
    private static MenuBadge BadgeOf(List<(string Path, MenuBadge Badge)>? badges, Place p, ShellInfo info, Caller caller)
    {
        if (badges is not null)
            for (var i = badges.Count - 1; i >= 0; i--) if (badges[i].Path == p.Path) return badges[i].Badge;
        // none from the page: the app's provider answers from memory (it never waits, so every page can ask; a provider that fails shows no badge and never breaks the page)
        if (info.Badges is { } provider)
        {
            try { return provider.For(p, caller); }
            catch (Exception e) when (e is not OutOfMemoryException) { return MenuBadge.None; }
        }
        return MenuBadge.None;
    }

    private static void NavItem(ref Html h, Place p, bool current, MenuBadge badge)
    {
        h.Open(Tag.A); h.Class("nav-item"u8); h.Set(Attr.Href, p.Path); h.Set(Attr.DataNav, p.Path); if (current) h.Set(Attr.AriaCurrent, "page");
        Icon.Write(ref h, p.Icon);
        h.Open(Tag.Span); h.T(p.TextKey); h.Close(Tag.Span);
        badge.Write(ref h);
        h.Close(Tag.A);
    }

    /// <summary>Everything before the content of the page: the skip link, the side menu, the head, and the opening of <c>main</c>.</summary>
    public static void Begin(ref Html h, ShellInfo info, RequestScope scope, Caller caller, string path, string? back, string? titleKey, string? titleText, List<(string Path, MenuBadge Badge)>? badges = null)
    {
        var current = Current(info, scope, path);
        var home = FirstPath(info, scope);
        // under the settings the side menu shows the areas instead of the places (decision 422), and a phone gets a way back to the app on the first screen
        var settings = InSettings(info, path);
        if (settings) back ??= home;
        h.Open(Tag.Div); h.Class("shell"u8); if (settings) h.Class("settings-mode"u8);
        h.Open(Tag.A); h.Class("skip"u8); h.Set(Attr.Href, "#main"); h.T("shell.skip"); h.Close(Tag.A);

        // the menu on the left (wide); under the settings its first line is the way back to the app and takes the place of the brand
        h.Open(Tag.Aside); h.Class("side"u8);
        if (settings) SettingsNav(ref h, info, scope, home, current);
        else
        {
            Brand(ref h, info, home, "brand"u8);
            var anyFoot = false;
            h.Open(Tag.Nav); h.Class("nav"u8); h.AttrT(Attr.AriaLabel, "shell.nav");
            for (var i = 0; i < info.Places.Count; i++)
            {
                var p = info.Places[i];
                if (!Visible(scope, p) || p.MenuOnly || p.IsArea) continue;
                if (p.Foot) { anyFoot = true; continue; }
                NavItem(ref h, p, i == current, BadgeOf(badges, p, info, caller));
            }
            h.Close(Tag.Nav);
            // the foot holds two things (B7): the settings and the person, who is a link to the area Account (B5); the bell stands in the head
            h.Open(Tag.Nav); h.Class("nav"u8); h.Class("nav-foot"u8); h.AttrT(Attr.AriaLabel, "shell.nav");
            if (anyFoot)
                for (var i = 0; i < info.Places.Count; i++)
                    if (info.Places[i].Foot && !info.Places[i].MenuOnly && Visible(scope, info.Places[i])) NavItem(ref h, info.Places[i], i == current, BadgeOf(badges, info.Places[i], info, caller));
            var account = PersonHref(info, scope);
            h.Open(Tag.A); h.Class("person"u8); h.Set(Attr.Href, account); h.AttrT(Attr.AriaLabel, "shell.account"); if (Fits(path, account)) h.Set(Attr.AriaCurrent, "page");
            Initial(ref h, caller.Name);
            h.Open(Tag.Span); h.Class("person-name"u8); h.Text(caller.Name); h.Close(Tag.Span);
            h.Close(Tag.A);
            h.Close(Tag.Nav);
        }
        h.Close(Tag.Aside);

        // the body: the head (phone), then the page
        h.Open(Tag.Div); h.Class("shell-body"u8);
        h.Open(Tag.Header); h.Class("shell-head"u8); if (back is not null) h.Class("has-back"u8);
        if (back is not null) new LinkButton(back, "common.back", ButtonKind.Quiet) { IconName = Ic.Left, IconOnly = true }.Write(ref h);
        Brand(ref h, info, home, "head-brand"u8);
        h.Open(Tag.Div); h.Class("shell-title"u8); h.Set(Attr.AriaHidden, "true"); if (titleKey is not null) h.T(titleKey); else if (titleText is not null) h.Text(titleText); h.Close(Tag.Div);
        h.Open(Tag.Span); h.Class("grow"u8); h.Close(Tag.Span);
        Bell.Write(ref h, caller.Unread, "head-bell");
        h.Open(Tag.A); h.Class("person-button"u8); h.Set(Attr.Href, PersonHref(info, scope)); h.AttrT(Attr.AriaLabel, "shell.account");
        Initial(ref h, caller.Name);
        h.Close(Tag.A);
        h.Close(Tag.Header);
        h.Open(Tag.Main); h.Class("shell-main"u8); h.Set(Attr.Id, "main"); h.Set(Attr.Tabindex, "-1");
    }

    /// <summary>Everything after the content: the end of <c>main</c>, the bar of the phone with every place, and the person menu.</summary>
    public static void End(ref Html h, ShellInfo info, RequestScope scope, Caller caller, string path, string next, List<(string Path, MenuBadge Badge)>? badges = null, IReadOnlyList<ActionBar>? bars = null)
    {
        var current = Current(info, scope, path);
        h.Close(Tag.Main);
        h.Close(Tag.Div);

        // the pill (phone): ONE floating box with every place, swiped sideways, and at its end the "+" and the "⋯" of the page. On a wide screen the box is only a frame: the places stand in the side list,
        // and what the page wants to do floats at the bottom as the bar of actions. The places are a plain list of links, the "⋯" a popover: nothing in it needs script (PAGE-01).
        h.Use("c/Dock.js");
        h.Open(Tag.Div); h.Class("pill"u8);
        // more places than fit the phone's pill swipe sideways: the row then has a soft edge at its cut (A6, decision 425)
        var tabCount = 0;
        for (var i = 0; i < info.Places.Count; i++) if (Visible(scope, info.Places[i]) && !info.Places[i].MenuOnly && !info.Places[i].IsArea) tabCount++;
        h.Open(Tag.Nav); h.Class("shell-tabs"u8); if (tabCount > 5) h.Class("many"u8); h.AttrT(Attr.AriaLabel, "shell.nav");
        h.Open(Tag.Div); h.Class("tabs-scroll"u8);
        for (var i = 0; i < info.Places.Count; i++)
        {
            var p = info.Places[i];
            if (!Visible(scope, p) || p.MenuOnly || p.IsArea) continue;
            h.Open(Tag.A); h.Class("tab"u8); h.Set(Attr.Href, p.Path); h.Set(Attr.DataNav, p.Path); if (i == current) h.Set(Attr.AriaCurrent, "page");
            h.Open(Tag.Span); h.Class("tab-pill"u8); Icon.Write(ref h, p.Icon); BadgeOf(badges, p, info, caller).Write(ref h); h.Close(Tag.Span);
            h.Open(Tag.Span); h.T(p.TextKey); h.Close(Tag.Span);
            h.Close(Tag.A);
        }
        h.Close(Tag.Div);
        h.Close(Tag.Nav);
        // a bar in pill mode (decision 422) is not folded: it is its own pill below, with every action in it
        var folded = bars?.Where(b => !b.Pill).ToList();
        if (folded is { Count: > 0 }) Actions(ref h, folded);
        h.Close(Tag.Div);
        if (bars is not null) foreach (var bar in bars) if (bar.Pill) bar.Write(ref h);

        NotifyHost.Write(ref h);
        ZoneReporter.Write(ref h, caller);
        h.Close(Tag.Div);
    }

    private const string MoreId = "pill-more";

    /// <summary>
    /// The actions of the page's action bars, at the end of the pill: the first primary link is the "+" (its icon, its label for a screen reader; on a wide screen the button with its label), every other action stands in the
    /// popover of the "⋯" (on a wide screen they stand beside it, in a row).
    /// </summary>
    private static void Actions(ref Html h, IReadOnlyList<ActionBar> bars)
    {
        LinkButton? add = null;
        var rest = new List<IComponent>();
        foreach (var bar in bars)
            foreach (var a in bar.Actions)
                if (add is null && a is LinkButton { Kind: ButtonKind.Primary } link) add = link;
                else rest.Add(a);
        var first = bars[0];
        h.Open(Tag.Div); h.Class("pill-act"u8); h.Set(Attr.Role, "region"); h.AttrT(Attr.AriaLabel, first.TextKey ?? "bar.actions");
        if (first.IconName is not null) Icon.Write(ref h, first.IconName);
        if (first.TextKey is not null) { h.Open(Tag.Span); h.Class("action-bar-text"u8); h.T(first.TextKey); h.Close(Tag.Span); }
        if (add is not null)
        {
            h.Open(Tag.A); h.Class("btn"u8); h.Class("go"u8); h.Class("pill-add"u8); h.Set(Attr.Href, add.Href);
            Icon.Write(ref h, add.IconName ?? Ic.Plus);
            h.Open(Tag.Span); h.T(add.LabelKey); h.Close(Tag.Span);
            h.Close(Tag.A);
        }
        if (rest.Count > 0)
        {
            h.Open(Tag.Button); h.Class("btn"u8); h.Class("outline"u8); h.Class("icon-only"u8); h.Class("pill-more-btn"u8); h.Set(Attr.Type, "button");
            h.Set(Attr.PopoverTarget, MoreId); h.Set(Attr.AriaHasPopup, "menu"); h.AttrT(Attr.AriaLabel, "bar.more"); h.AttrT(Attr.Title, "bar.more");
            Icon.Write(ref h, Ic.More);
            h.Close(Tag.Button);
            h.Open(Tag.Div); h.Class("menu"u8); h.Class("pill-more"u8); h.Set(Attr.Id, MoreId); h.Set(Attr.Popover, "");
            if (first.TextKey is not null) { h.Open(Tag.Div); h.Class("menu-label"u8); h.Class("pill-label"u8); h.T(first.TextKey); h.Close(Tag.Div); }
            foreach (var a in rest) a.Write(ref h);
            h.Close(Tag.Div);
        }
        h.Close(Tag.Div);
    }

    /// <summary>The desktop shell has the same menu (the person's places, light, language, sign out), set by its own class where the menu bar puts it.</summary>
    internal static void PersonMenu(ref Html h, ShellInfo info, RequestScope scope, Caller caller, string next, string extraClass) => PersonMenu(ref h, info, scope, caller, next, Current(info, scope, next.Split('?')[0]), extraClass);

    private static void PersonMenu(ref Html h, ShellInfo info, RequestScope scope, Caller caller, string next, int current, string? extraClass)
    {
        h.Open(Tag.Div); h.Class("menu"u8); if (extraClass is not null) h.Class(extraClass); h.Set(Attr.Id, MenuId); h.Set(Attr.Popover, ""); h.Set(Attr.Role, "menu");
        h.Open(Tag.Div); h.Class("menu-label"u8); h.Text(caller.Name); h.Close(Tag.Div);
        for (var i = 0; i < info.Places.Count; i++)
        {
            var p = info.Places[i];
            if (!(p.Foot || p.MenuOnly) || !Visible(scope, p)) continue;
            h.Open(Tag.A); h.Class("menu-item"u8); h.Set(Attr.Href, p.Path); h.Set(Attr.Role, "menuitem"); if (i == current) h.Set(Attr.AriaCurrent, "page");
            Icon.Write(ref h, p.Icon);
            h.Open(Tag.Span); h.Class("grow"u8); h.T(p.TextKey); h.Close(Tag.Span);
            h.Close(Tag.A);
        }
        Separator(ref h);
        // the appearance has three steps: the device decides (the default), light, dark
        Choice(ref h, next, "scheme", "auto", "settings.scheme_auto", Ic.Monitor, caller.Theme == "auto" || (caller.Theme != "light" && caller.Theme != "dark"));
        Choice(ref h, next, "scheme", "light", "settings.scheme_light", Ic.Sun, caller.Theme == "light");
        Choice(ref h, next, "scheme", "dark", "settings.scheme_dark", Ic.Moon, caller.Theme == "dark");
        Separator(ref h);
        Choice(ref h, next, "lang", "de", "lang.de", Ic.Globe, h.Texts.Language == "de");
        Choice(ref h, next, "lang", "en", "lang.en", Ic.Globe, h.Texts.Language == "en");
        Separator(ref h);
        Form.Begin(ref h, "/sign-out", "");
        h.Open(Tag.Button); h.Class("menu-item"u8); h.Set(Attr.Type, "submit"); h.Set(Attr.Role, "menuitem");
        Icon.Write(ref h, Ic.Logout);
        h.Open(Tag.Span); h.Class("grow"u8); h.T("shell.sign_out"); h.Close(Tag.Span);
        h.Close(Tag.Button);
        h.Close(Tag.Form);
        h.Close(Tag.Div);
    }

    private static void Separator(ref Html h)
    {
        h.Open(Tag.Div); h.Class("menu-sep"u8); h.Set(Attr.Role, "separator"); h.Close(Tag.Div);
    }

    /// <summary>One small form of the menu: it posts the choice and the page it came from, and the answer is that page again, in the new light or language.</summary>
    private static void Choice(ref Html h, string next, string name, string value, string textKey, string icon, bool on)
    {
        Form.Begin(ref h, PreferencesPath, "");
        h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, "next"); h.Set(Attr.Value, next);
        h.Open(Tag.Button); h.Class("menu-item"u8); h.Set(Attr.Type, "submit"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, value);
        h.Set(Attr.Role, "menuitemradio"); h.Set(Attr.AriaChecked, on ? "true" : "false");
        Icon.Write(ref h, icon);
        h.Open(Tag.Span); h.Class("grow"u8); h.T(textKey); h.Close(Tag.Span);
        if (on) Icon.Write(ref h, Ic.Check);
        h.Close(Tag.Button);
        h.Close(Tag.Form);
    }
}
