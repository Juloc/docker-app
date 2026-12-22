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

    /// <summary>
    /// The foot place is not written as an entry of the settings menu (decision 439, from the To-Do app): for an app whose settings page only leads to its areas, where "Settings" would stand twice.
    /// Its pages still count as the settings, and the person menu and the gear still lead to it.
    /// </summary>
    public bool NotInSettingsMenu { get; init; }

    /// <summary>
    /// Opt-in for the phone's bar: when at least one visible place of the app sets it, the bar shows ONLY the places that set it plus a last key "More" that opens the whole menu (every place with its group headings, the foot and the account) as a sheet.
    /// When no place sets it the bar is as it always was (every place, swiped sideways). The side list of a wide screen is not changed.
    /// </summary>
    public bool PhoneBar { get; init; }

    /// <summary>The key of a small heading above this place in the side list (and above the following places until another group starts), for example "Mine"; none for a plain list. The phone's pill ignores it.</summary>
    public string? NavGroup { get; init; }

    /// <summary>
    /// The address of the settings area this one stands under (decision 488): the area is listed on that page, not in the list of the settings, and its way back leads there. "Connections" holds the pages of linking to the hub, of the apps that may use this one and of outside accounts.
    /// </summary>
    public string? Parent { get; init; }

    /// <summary>
    /// The key of a small tag after the place's name in the settings menu and the phone's list of areas (decision 441, the Files app's approved mockup): "Admin" (<c>shell.tag_admin</c>) on an area only
    /// administrators see. Words, no colour. Null: none.
    /// </summary>
    public string? TagKey { get; init; }

    /// <summary>Whether the person passes the place's own check (true when it has none); a check that throws says no.</summary>
    public bool Passes(Caller caller)
    {
        if (Check is null) return true;
        try { return Check(caller); }
        catch (Exception e) when (e is not OutOfMemoryException) { return false; }
    }
}

/// <summary>The frame of an app's pages (decision 438). <see cref="Menu"/>: the places in the side menu (wide) and the pill (phone), SHELL-01. <see cref="TopBar"/>: no menu of places; one bar at the top on every width with the app, the page's slot (<see cref="PageBody.TopBarSlot"/>), the bell, a gear to the settings (the foot place, for whom may see it) and the person. Under the settings both keep the menu of the areas.</summary>
public enum AppFrame { Menu, TopBar }

/// <summary>What the shell knows of the app, made once at start: its name, its mark (the app's icon), the places of its menu and its icon pack.</summary>
public sealed class ShellInfo
{
    /// <summary>
    /// The app lays its settings out as <see cref="SettingsLayout"/> (UI-12): every page under the settings, the app's and the base's, shows the list of areas beside the page (a phone: the page with a way back, the settings page the list), and
    /// the side menu is not swapped; it stays the app's own with the settings place marked. False (the default): the menu swaps to the areas, as before.
    /// </summary>
    public bool SettingsBeside { get; init; }

    /// <summary>The page's actions stand in a floating dock at the bottom of a wide screen, which also becomes the selection bar (see <c>BaseAppOptions.ActionsDock</c>). Only in the menu frame.</summary>
    public bool ActionsDock { get; init; } = true;

    internal bool DocksActions => ActionsDock && Frame == AppFrame.Menu;

    /// <summary>
    /// The app's badges for the places of the menu on EVERY page (<see cref="IMenuBadges"/>), asked of the app's own memory for each place the person may open; a badge a page gives itself wins. Null: only the pages' own.
    /// </summary>
    public IMenuBadges? Badges { get; init; }

    /// <summary>What the app is doing now (<see cref="ActivityList"/>, decision 775): while it is not empty for the person the person button carries a ring and the person menu lists it. Null: no ring ever.</summary>
    public ActivityList? Activity { get; init; }

    /// <summary>The app opted in to show sub-items in the dock of the hub's desk (<c>BaseAppOptions.Dock</c>, decision 475): its pages, when the hub may frame them, name the desk's origin in a meta element and load <c>dock.js</c>.</summary>
    public bool Dock { get; init; }

    /// <summary>The app serves designed icons (<c>BaseAppOptions.AppIcon</c>): its pages also link <c>/favicon.svg</c>, <c>/favicon-32.png</c> and <c>/favicon.ico</c>.</summary>
    public bool DesignedIcons { get; init; }

    /// <summary>The page of the app's AI (<c>BaseAppOptions.AiPage</c>): when set, the wide top bar of the menu frame shows the spark that leads there, in the accent colour. Null (default): no spark, the app has no AI on.</summary>
    public string? AiPath { get; init; }

    /// <summary>The frame of the pages (decision 438): the menu of places, or the top bar without one.</summary>
    public AppFrame Frame { get; init; } = AppFrame.Menu;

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

    /// <summary>The app serves its own <c>/icon.svg</c> from its wwwroot (its logo, the one the installed app shows): the brand tile of the side list and of the phone's top bar shows that image instead of the glyph. false: the glyph, as always.</summary>
    public bool OwnLogo { get; init; }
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

    /// <summary>
    /// The place that holds this page: the longest matching path wins (<c>/</c> holds every page that no other place claims). -1 when none. A page may name its place (<see cref="PageBody.Place"/>, decision 570): when that equals the path of a place
    /// this person may see, that place holds the page; anything else (a hidden place, an unknown path) is ignored and never throws.
    /// </summary>
    internal static int Current(ShellInfo info, RequestScope scope, string path, string? named = null)
    {
        if (!string.IsNullOrEmpty(named))
        {
            var wanted = WithoutFragment(named);
            for (var i = 0; i < info.Places.Count; i++)
                if (WithoutFragment(info.Places[i].Path) == wanted && Visible(scope, info.Places[i])) return i;
        }
        var best = -1;
        var bestLength = -1;
        // a page under the settings is held by the settings place (decision 488): the app's menu stays and marks where the person is
        if (path != "/" && InSettings(info, path))
            for (var i = 0; i < info.Places.Count; i++)
                if (info.Places[i].Foot && !info.Places[i].MenuOnly && WithoutFragment(info.Places[i].Path) != "/" && Visible(scope, info.Places[i])) return i;
        // a page of the base that is no place (the notifications, the account, the settings pages) is held by no place at "/" (A03, decision 478): a wrong mark is worse than none
        var baseOnly = path != "/" && (InSettings(info, path) || IsBasePage(path));
        for (var i = 0; i < info.Places.Count; i++)
        {
            var p = info.Places[i];
            if (!Visible(scope, p)) continue;
            var length = WithoutFragment(p.Path).Length;
            if (!(baseOnly && length <= 1) && Fits(path, p.Path) && length > bestLength) { best = i; bestLength = length; }
            if (p.Also is null) continue;
            foreach (var also in p.Also)
                if (!(baseOnly && WithoutFragment(also).Length <= 1) && Fits(path, also) && WithoutFragment(also).Length > bestLength) { best = i; bestLength = WithoutFragment(also).Length; }
        }
        return best;
    }

    /// <summary>The pages the base itself serves that are no place of an app: the bell's list, the account, the person's own settings pages.</summary>
    private static bool IsBasePage(string path) => Fits(path, Bell.Address) || Fits(path, "/account") || Fits(path, PreferencesPath);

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
    /// The way back of a page under the settings (decision 488, UI-12): every page under them leads back to the settings, a page of an area that stands under another (Connections) to that one; the settings page itself has none. Null when the page is not under the settings.
    /// </summary>
    internal static string? SettingsBack(ShellInfo info, string path)
    {
        if (!InSettings(info, path)) return null;
        string? foot = null;
        foreach (var p in info.Places) if (p.Foot && !p.MenuOnly && WithoutFragment(p.Path) != "/") { foot = WithoutFragment(p.Path); break; }
        if (foot is null || WithoutFragment(path) == foot) return null;
        var best = -1;
        Place? area = null;
        foreach (var p in info.Places)
        {
            if (!p.IsArea) continue;
            if (Fits(path, p.Path) && WithoutFragment(p.Path).Length > best) { area = p; best = WithoutFragment(p.Path).Length; }
            if (p.Also is not null) foreach (var a in p.Also) if (Fits(path, a) && WithoutFragment(a).Length > best) { area = p; best = WithoutFragment(a).Length; }
        }
        return area?.Parent ?? foot;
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
    internal static void AreaList(ref Html h, ShellInfo info, RequestScope scope, string? parent = null, Place? here = null)
    {
        h.Open(Tag.Nav); h.Class("area-list"u8); h.AttrT(Attr.AriaLabel, "shell.settings_nav");
        string? group = null;
        foreach (var p in info.Places)
        {
            if (!p.IsArea || p.Parent != parent || !Visible(scope, p)) continue;
            // the group's title over its areas, as the side menu has it (decision 440)
            if (parent is null && p.SettingsGroup != group) { group = p.SettingsGroup; h.Open(Tag.Div); h.Class("nav-label"u8); h.T(group!); h.Close(Tag.Div); }
            h.Open(Tag.A); h.Class("area-item"u8); h.Set(Attr.Href, p.Path); if (here is not null && ReferenceEquals(p, here)) h.Set(Attr.AriaCurrent, "page");
            h.Open(Tag.Span); h.Class("area-mark"u8); Icon.Write(ref h, p.Icon); h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("area-text"u8);
            h.Open(Tag.B); h.T(p.TextKey); if (p.TagKey is not null) { h.Gap(); h.Open(Tag.Span); h.Class("badge"u8); h.Class("nav-tag"u8); h.T(p.TagKey); h.Close(Tag.Span); } h.Close(Tag.B);
            if (p.SubKey is not null) { h.Open(Tag.Span); h.T(p.SubKey); h.Close(Tag.Span); }
            h.Close(Tag.Span);
            Icon.Write(ref h, Ic.Right);
            h.Close(Tag.A);
        }
        if (parent is null) SignOut(ref h, "area-item"u8);
        h.Close(Tag.Nav);
    }

    /// <summary>The first area of the settings list that the person may open (what the list shows on top), or null.</summary>
    private static string? FirstArea(ShellInfo info, RequestScope scope)
    {
        foreach (var p in info.Places) if (p.IsArea && p.Parent is null && Visible(scope, p)) return p.Path;
        return null;
    }

    /// <summary>
    /// The settings laid out as <see cref="SettingsLayout"/> says (<see cref="ShellInfo.SettingsBeside"/>): the list of areas, the one holding the page marked, and when there is a <paramref name="section"/> the column with the way back
    /// (<see cref="SettingsBack"/>) and the section. Without a section the list is all there is.
    /// </summary>
    internal static void SettingsBeside(ref Html h, ShellInfo info, RequestScope scope, string path, IComponent? section)
    {
        h.Open(Tag.Div); h.Class("settings-layout"u8); if (section is not null) h.Class("has-section"u8);
        // the settings page itself on a wide screen shows its first area (decision 830): the server writes where, SettingsLayout.js decides by the width
        if (info.SettingsBeside && section is null && SettingsBack(info, path) is null && FirstArea(info, scope) is { } first && WithoutFragment(first) != WithoutFragment(path))
        { h.Set(Attr.Data("first"), first); h.Use("c/SettingsLayout.js"); }
        var here = SettingsHere(info, scope, path);
        AreaList(ref h, info, scope, null, here is { IsArea: true } ? here : null);
        if (section is not null)
        {
            h.Open(Tag.Div); h.Class("settings-section"u8);
            h.Open(Tag.Div); h.Class("settings-back"u8);
            new LinkButton(SettingsBack(info, path) ?? "/", "common.back", ButtonKind.Quiet) { IconName = Ic.Left }.Write(ref h);
            h.Close(Tag.Div);
            section.Write(ref h);
            h.Close(Tag.Div);
        }
        h.Close(Tag.Div);
    }

    private static void Initial(ref Html h, string name, IReadOnlyList<ActivityView>? running = null)
    {
        h.Open(Tag.Span); h.Class("avatar"u8);
        var len = name.Length == 0 ? 0 : StringInfo.GetNextTextElementLength(name);
        h.Text(name.AsSpan(0, len));
        if (running is { Count: > 0 }) ActivityRing.Write(ref h, running);       // the ring of a running app (decision 775); nothing is written when nothing runs
        h.Close(Tag.Span);
    }

    /// <summary>The name of a person button: "Account", and with something running "Account: Update Calendar, 40 %" (also as its tooltip).</summary>
    private static void AccountName(ref Html h, IReadOnlyList<ActivityView> running, string key = "shell.account")
    {
        if (running.Count == 0) { h.AttrT(Attr.AriaLabel, key); return; }
        var name = ActivityRing.Name(ref h, key, running);
        h.Set(Attr.AriaLabel, name); h.Set(Attr.Title, name); h.Set(Attr.Data("idle-name"), ActivityRing.Plain(ref h, key));
    }

    private static void Brand(ref Html h, ShellInfo info, string home, ReadOnlySpan<byte> cls)
    {
        h.Open(Tag.A); h.Class(cls); h.Set(Attr.Href, home);
        h.Open(Tag.Span); h.Class("btile"u8);
        if (info.OwnLogo || info.DesignedIcons) { h.Open(Tag.Img); h.Set(Attr.Src, "/icon.svg"); h.Set(Attr.Alt, ""); }      // the app brings its own /icon.svg (its wwwroot or its designed set): the tile shows that image, from this origin (img-src 'self')
        else info.Mark.Write(ref h);
        h.Close(Tag.Span);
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

    /// <summary>
    /// The side menu under the settings on a wide screen (decision 745, as decision 422 drew it): "‹ app name" back to the first place of work, the app's settings page (the foot place, unless it says
    /// <see cref="Place.NotInSettingsMenu"/>), then the areas the person may open in the order of the places, a small title where the group changes. The current entry is the area that holds the page
    /// (an area under another, like the pages under Connections, marks that one), else the settings page. It only decides what the menu shows; every page checks its own permission (SEC-03).
    /// </summary>
    internal static void SettingsNav(ref Html h, ShellInfo info, RequestScope scope, Caller caller, string path, string home, List<(string Path, MenuBadge Badge)>? badges = null)
    {
        var here = SettingsHere(info, scope, path);
        h.Open(Tag.Nav); h.Class("nav"u8); h.Class("nav-settings"u8); h.AttrT(Attr.AriaLabel, "shell.settings_nav");
        h.Open(Tag.A); h.Class("nav-item"u8); h.Class("nav-back"u8); h.Set(Attr.Href, home);
        Icon.Write(ref h, Ic.Left);
        h.Open(Tag.Span); h.Text(info.AppName); h.Close(Tag.Span);
        h.Close(Tag.A);
        foreach (var p in info.Places)
            if (p.Foot && !p.MenuOnly && !p.NotInSettingsMenu && WithoutFragment(p.Path) != "/" && Visible(scope, p)) NavItem(ref h, p, ReferenceEquals(p, here), BadgeOf(badges, p, info, caller));
        string? group = null;
        foreach (var p in info.Places)
        {
            if (!p.IsArea || p.Parent is not null || !Visible(scope, p)) continue;
            if (p.SettingsGroup != group) { group = p.SettingsGroup; h.Open(Tag.Div); h.Class("nav-label"u8); h.T(group!); h.Close(Tag.Div); }
            NavItem(ref h, p, ReferenceEquals(p, here), BadgeOf(badges, p, info, caller));
        }
        h.Close(Tag.Nav);
    }

    /// <summary>The entry of the settings menu that holds the page: the area with the longest fitting path (its parent area when it stands under one), else the settings page.</summary>
    private static Place? SettingsHere(ShellInfo info, RequestScope scope, string path)
    {
        Place? area = null;
        var best = -1;
        foreach (var p in info.Places)
        {
            if (!p.IsArea || !Visible(scope, p)) continue;
            if (Fits(path, p.Path) && WithoutFragment(p.Path).Length > best) { area = p; best = WithoutFragment(p.Path).Length; }
            if (p.Also is not null) foreach (var a in p.Also) if (Fits(path, a) && WithoutFragment(a).Length > best) { area = p; best = WithoutFragment(a).Length; }
        }
        if (area?.Parent is { } parent) area = info.Places.FirstOrDefault(p => p.IsArea && WithoutFragment(p.Path) == WithoutFragment(parent)) ?? area;
        return area ?? info.Places.FirstOrDefault(p => p.Foot && !p.MenuOnly && WithoutFragment(p.Path) != "/" && Fits(path, p.Path));
    }

    private static void NavItem(ref Html h, Place p, bool current, MenuBadge badge)
    {
        h.Open(Tag.A); h.Class("nav-item"u8); h.Set(Attr.Href, p.Path); h.Set(Attr.DataNav, p.Path); if (current) h.Set(Attr.AriaCurrent, "page");
        Icon.Write(ref h, p.Icon);
        h.Open(Tag.Span); h.T(p.TextKey); h.Close(Tag.Span);
        if (p.TagKey is not null) { h.Gap(); h.Open(Tag.Span); h.Class("badge"u8); h.Class("nav-tag"u8); h.T(p.TagKey); h.Close(Tag.Span); }
        badge.Write(ref h);
        h.Close(Tag.A);
    }

    /// <summary>Everything before the content of the page: the skip link, the side menu, the head, and the opening of <c>main</c>.</summary>
    public static void Begin(ref Html h, ShellInfo info, RequestScope scope, Caller caller, string path, string? back, string? titleKey, string? titleText, List<(string Path, MenuBadge Badge)>? badges = null, IComponent? slot = null, MenuItem[]? headMenu = null, bool inDesk = false, string? place = null, IReadOnlyList<ActionBar>? bars = null, Toolbar? toolbar = null, bool headSlot = false)
    {
        var current = Current(info, scope, path, place);
        var home = FirstPath(info, scope);
        // the settings (UI-12): every page under them leads back to the settings page; a wide screen's side menu swaps to the areas (decision 745)
        var settings = InSettings(info, path);
        // an app that lays the settings beside their areas (ShellInfo.SettingsBeside) keeps its own side menu and the section writes the way back
        var swap = settings && !info.SettingsBeside;
        if (!(settings && info.SettingsBeside)) back ??= SettingsBack(info, path);
        var top = info.Frame == AppFrame.TopBar;
        h.Open(Tag.Div); h.Class("shell"u8); if (top) h.Class("topbar"u8); if (inDesk) h.Class("in-desk"u8);
        h.Open(Tag.A); h.Class("skip"u8); h.Set(Attr.Href, "#main"); h.T("shell.skip"); h.Close(Tag.A);
        // the top bar (decision 438) stands above everything on every width
        var acts = inDesk ? null : PageActions.Of(bars);
        if (top) TopBar(ref h, info, scope, caller, path, back, titleKey, titleText, home, settings, slot, headMenu, acts, toolbar, headSlot);

        // the menu on the left (wide), the same under the settings. An app with the top bar has no menu of places
        // a page in a window of the desk (decision 507) has no places to go to: the taskbar and the start menu are the ways
        if (!top && !inDesk) h.Open(Tag.Aside); if (!top && !inDesk) h.Class("side"u8);
        if (!top && !inDesk)
        {
            // the side list (look 3D, Part 12, the Jularr draft): at the top the app (logo and name) only; in the middle the places; at the foot the app's admin place if it gives one, the settings and the person (avatar, name and the count of the notifications; opens the person menu upward); a phone does not show the side list
            Brand(ref h, info, home, "brand"u8);
            var anyFoot = false;
            // under the settings the menu swaps on a wide screen (decision 745, the owner, 14 Dec): the way back to the app, the settings page, then the areas by group; a phone has no side menu and keeps the list of areas on the settings page
            if (swap) SettingsNav(ref h, info, scope, caller, path, home, badges);
            else
            {
                h.Open(Tag.Nav); h.Class("nav"u8); h.AttrT(Attr.AriaLabel, "shell.nav");
                string? navGroup = null;
                for (var i = 0; i < info.Places.Count; i++)
                {
                    var p = info.Places[i];
                    if (!Visible(scope, p) || p.MenuOnly || p.IsArea) continue;
                    if (p.Foot) { anyFoot = true; continue; }
                    if (p.NavGroup is not null && p.NavGroup != navGroup) { h.Open(Tag.Div); h.Class("nav-label"u8); h.T(p.NavGroup); h.Close(Tag.Div); }
                    navGroup = p.NavGroup;
                    NavItem(ref h, p, i == current, BadgeOf(badges, p, info, caller));
                }
                h.Close(Tag.Nav);
            }
            // the foot holds the settings; the person (with the bell's count) stands in the top bar and opens the person menu (look 3D, Part 12)
            h.Open(Tag.Nav); h.Class("nav"u8); h.Class("nav-foot"u8); h.AttrT(Attr.AriaLabel, "shell.nav");
            if (anyFoot && !swap)          // under the settings the settings page is the first line of the swapped menu
                for (var i = 0; i < info.Places.Count; i++)
                    if (info.Places[i].Foot && !info.Places[i].MenuOnly && Visible(scope, info.Places[i])) NavItem(ref h, info.Places[i], i == current, BadgeOf(badges, info.Places[i], info, caller));
            PersonButton(ref h, caller, ActivityRing.Of(info, caller), "side-person"u8, withName: true);
            h.Close(Tag.Nav);
        }
        if (!top && !inDesk) h.Close(Tag.Aside);

        // the body: the head (phone), then the page
        h.Open(Tag.Div); h.Class("shell-body"u8);
        if (!top) Head(ref h, info, scope, caller, path, back, titleKey, titleText, home, slot, headMenu, acts, toolbar, headSlot);
        h.Open(Tag.Main); h.Class("shell-main"u8); h.Set(Attr.Id, "main"); h.Set(Attr.Tabindex, "-1");
    }

    /// <summary>
    /// The top bar of the menu frame (look 3D, Part 12): the way back or the brand, the title, the page's search (an icon on a phone, a set-in field "In app" on a wide screen, drawn where the page has a search), the filters and
    /// the page's icon actions, the spark when the app has AI on (wide), the "⋮" with the page's other actions (phone) and the person: the avatar opens the person menu, which holds the notifications, and carries their count.
    /// </summary>
    private static void Head(ref Html h, ShellInfo info, RequestScope scope, Caller caller, string path, string? back, string? titleKey, string? titleText, string home, IComponent? slot, MenuItem[]? headMenu = null, PageActions? acts = null, Toolbar? toolbar = null, bool headSlot = false)
    {
        h.Open(Tag.Header); h.Class("shell-head"u8); if (back is not null) h.Class("has-back"u8);
        if (back is not null) new LinkButton(back, "common.back", ButtonKind.Quiet) { IconName = Ic.Left, IconOnly = true }.Write(ref h);
        Brand(ref h, info, home, "head-brand"u8);
        if (titleKey is not null || titleText is not null) { h.Open(Tag.Div); h.Class("shell-title"u8); h.Set(Attr.AriaHidden, "true"); if (titleKey is not null) h.T(titleKey); else h.Text(titleText!); h.Close(Tag.Div); }     // a page with no head (WithoutHead) gives no title: none is written, so it is not shown twice
        h.Open(Tag.Span); h.Class("grow"u8); h.Close(Tag.Span);
        if (slot is not null) { h.Open(Tag.Div); h.Class("top-slot"u8); slot.Write(ref h); h.Close(Tag.Div); }
        SearchLink(ref h);
        FilterLinks(ref h, toolbar);
        acts?.WriteButtons(ref h, PageMoreHead, "top-acts");
        HeadMore(ref h, info, scope, caller, headMenu, acts, full: false, headSlot: headSlot);
        var running = ActivityRing.Of(info, caller);
        PersonButton(ref h, caller, running);
        acts?.WriteSelection(ref h, SelMoreHead);
        FootMenu(ref h, info, scope, caller, path, Fits(path, PersonHref(info, scope)), running);
        h.Close(Tag.Header);
    }

    /// <summary>The avatar of the person with the count of the notifications on it; it opens the person menu (written once, in the head). A phone shows the one in the head, a wide screen the row at the foot of the side list (avatar, name, count).</summary>
    private static void PersonButton(ref Html h, Caller caller, IReadOnlyList<ActivityView> running, ReadOnlySpan<byte> cls = default, bool withName = false)
    {
        h.Open(Tag.Button); h.Class("person-button"u8); if (!cls.IsEmpty) h.Class(cls); h.Set(Attr.Type, "button"); h.Set(Attr.PopoverTarget, FootMenuId); h.Set(Attr.AriaHasPopup, "menu"); AccountName(ref h, running);
        Initial(ref h, caller.Name, running);
        if (withName) { h.Open(Tag.Span); h.Class("side-person-name"u8); h.Text(caller.Name); h.Close(Tag.Span); }
        Bell.Count(ref h, caller.Unread);
        h.Close(Tag.Button);
    }

    /// <summary>The page's search as an icon in the top bar (a phone, decision 748): written on every page, drawn only where the page has a search (<c>.list-bar-search</c>, the stylesheet asks with :has); it opens the field (:target, no script).</summary>
    private static void SearchLink(ref Html h)
    {
        h.Open(Tag.A); h.Class("btn"u8); h.Class("ghost"u8); h.Class("icon-only"u8); h.Class("top-search"u8); h.Set(Attr.Href, "#list-bar-search"); h.AttrT(Attr.AriaLabel, "common.search"); h.AttrT(Attr.Title, "common.search");
        Icon.Write(ref h, Ic.Search);
        h.Close(Tag.A);
    }

    /// <summary>The filters of the page's toolbar as icons in the top bar (a phone, decision of 14 Dec: ONE band at most between the bar and the content). A dot tells that values are chosen. Drawn only below 900 px; the toolbar keeps its buttons on a wide screen.</summary>
    private static void FilterLinks(ref Html h, Toolbar? toolbar)
    {
        if (toolbar is null) return;
        foreach (var f in toolbar.Filters)
        {
            h.Open(Tag.A); h.Class("btn"u8); h.Class("ghost"u8); h.Class("icon-only"u8); h.Class("top-filter"u8); h.Set(Attr.Href, f.Href); h.AttrT(Attr.AriaLabel, f.TextKey); h.AttrT(Attr.Title, f.TextKey);
            Icon.Write(ref h, f.IconName ?? Ic.List);
            if (f.Count > 0) { h.Open(Tag.Span); h.Class("head-dot"u8); h.Class("on-filter"u8); h.Open(Tag.Span); h.Class("sr-only"u8); h.Number(f.Count); h.Close(Tag.Span); h.Close(Tag.Span); }
            h.Close(Tag.A);
        }
    }

    private const string HeadMoreId = "head-more";
    /// <summary>The ids of the popovers of the page's actions: the "⋮" in the head or top bar, the one in the page's own head (a computer), the one of the selection bar.</summary>
    internal const string PageMoreHead = "page-more-head", PageMorePage = "page-more-page", SelMoreHead = "sel-more-head";

    /// <summary>
    /// The calm phone bar (decision of 2026-12-11): below 900 px the head keeps the way back, ONE title, the page's slot and this "⋮"; the bell, the gear and the person stand in its popover (it opens without script).
    /// A small dot on the button tells that something is unread. A wide screen hides button and menu: it keeps its own bell, gear and person.
    /// </summary>
    private static void HeadMore(ref Html h, ShellInfo info, RequestScope scope, Caller caller, MenuItem[]? pageItems = null, PageActions? acts = null, bool full = true, bool headSlot = false)
    {
        // the menu frame's bar (look 3D): the person has its own button and menu, so the "⋮" holds only the page's actions and is drawn only when there are some
        if (!full && acts is not { HasRest: true } && pageItems is null && info.AiPath is null && !headSlot) return;
        var running = ActivityRing.Of(info, caller);
        h.Open(Tag.Button); h.Class("btn"u8); h.Class("ghost"u8); h.Class("icon-only"u8); h.Class("head-more"u8); h.Set(Attr.Type, "button");
        h.Set(Attr.PopoverTarget, HeadMoreId); h.Set(Attr.AriaHasPopup, "menu");
        if (!full || running.Count == 0) { h.AttrT(Attr.AriaLabel, "shell.head_more"); h.AttrT(Attr.Title, "shell.head_more"); } else AccountName(ref h, running, "shell.head_more");
        Icon.Write(ref h, Ic.More);
        if (full && running.Count > 0) ActivityRing.Write(ref h, running);       // a phone's person stands in this menu: the ring is on its button (decision 775)
        if (full && caller.Unread > 0) { h.Open(Tag.Span); h.Class("head-dot"u8); h.Open(Tag.Span); h.Class("sr-only"u8); h.T("notif.unread"); h.Close(Tag.Span); h.Close(Tag.Span); }
        h.Close(Tag.Button);
        h.Open(Tag.Div); h.Class("menu"u8); h.Class("head-more-menu"u8); h.Set(Attr.Id, HeadMoreId); h.Set(Attr.Popover, ""); h.Set(Attr.Role, "menu");
        if (full) ActivityRing.Lines(ref h, running);
        // the page's other actions come first (a phone: the top bar's "⋮"), then its own lines (decision 523), then a line, then the bell, the settings and the account
        if (acts is { HasRest: true }) { acts.WriteRest(ref h); if (full) { h.Open(Tag.Div); h.Class("menu-sep"u8); h.Set(Attr.Role, "separator"); h.Close(Tag.Div); } }
        if (pageItems is not null) { Menu.Lines(ref h, pageItems); if (full) { h.Open(Tag.Div); h.Class("menu-sep"u8); h.Set(Attr.Role, "separator"); h.Close(Tag.Div); } }
        if (headSlot) Menu.ScriptGroup(ref h);      // the page's script fills its own lines here (HeadLines.js)
        if (!full)
        {
            // the AI of the app is a line of this menu, not a button of the bar (owner, 18 Dec)
            if (info.AiPath is { } ai)
            {
                h.Open(Tag.A); h.Class("menu-item"u8); h.Class("top-ai"u8); h.Set(Attr.Href, ai); h.Set(Attr.Role, "menuitem");
                Icon.Write(ref h, Ic.Spark);
                h.Open(Tag.Span); h.Class("grow"u8); h.T("shell.ask_ai"); h.Close(Tag.Span);
                h.Close(Tag.A);
            }
            h.Close(Tag.Div); return;
        }
        h.Open(Tag.A); h.Class("menu-item"u8); h.Set(Attr.Href, Bell.Address); h.Set(Attr.Role, "menuitem");
        Icon.Write(ref h, Ic.Bell);
        h.Open(Tag.Span); h.Class("grow"u8); h.T("notif.bell"); h.Close(Tag.Span);
        Bell.Count(ref h, caller.Unread);
        h.Close(Tag.A);
        foreach (var p in info.Places)
        {
            if (!p.Foot || p.MenuOnly || p.IsArea || !Visible(scope, p)) continue;
            h.Open(Tag.A); h.Class("menu-item"u8); h.Set(Attr.Href, p.Path); h.Set(Attr.Role, "menuitem");
            Icon.Write(ref h, p.Icon);
            h.Open(Tag.Span); h.Class("grow"u8); h.T(p.TextKey); h.Close(Tag.Span);
            h.Close(Tag.A);
            break;
        }
        h.Open(Tag.A); h.Class("menu-item"u8); h.Set(Attr.Href, PersonHref(info, scope)); h.Set(Attr.Role, "menuitem");
        Initial(ref h, caller.Name, running);
        h.Open(Tag.Span); h.Class("grow"u8); h.Text(caller.Name); h.Open(Tag.Span); h.Class("sr-only"u8); h.Text(" ("); h.T("shell.account"); h.Text(")"); h.Close(Tag.Span); h.Close(Tag.Span);
        h.Close(Tag.A);
        // a phone has no person menu: "Sign out" is the last line here (a form, so it works without script; decision 477)
        Form.Begin(ref h, "/sign-out", "");
        h.Open(Tag.Button); h.Class("menu-item"u8); h.Set(Attr.Type, "submit"); h.Set(Attr.Role, "menuitem");
        Icon.Write(ref h, Ic.Logout);
        h.Open(Tag.Span); h.Class("grow"u8); h.T("shell.sign_out"); h.Close(Tag.Span);
        h.Close(Tag.Button);
        h.Close(Tag.Form);
        h.Close(Tag.Div);
    }

    /// <summary>
    /// The top bar of an app with <see cref="AppFrame.TopBar"/> (decision 438), on every width: the way back (a phone, under the settings or on a deep page), the app's name, the page's title (a phone with a way back),
    /// the page's slot, then the bell, a gear to the settings (the foot place, shown to whom may see it) and the person (a link to the account, decision 423).
    /// </summary>
    private static void Gear(ref Html h, string href, Place foot, bool settings, ReadOnlySpan<byte> only)
    {
        h.Open(Tag.A); h.Class("btn"u8); h.Class("ghost"u8); h.Class("icon-only"u8); h.Class("top-gear"u8); if (!only.IsEmpty) h.Class(only);
        h.Set(Attr.Href, href); h.AttrT(Attr.AriaLabel, foot.TextKey); h.AttrT(Attr.Title, foot.TextKey);
        if (settings) h.Set(Attr.AriaCurrent, "page");
        Icon.Write(ref h, foot.Icon);
        h.Close(Tag.A);
    }

    private static void TopBar(ref Html h, ShellInfo info, RequestScope scope, Caller caller, string path, string? back, string? titleKey, string? titleText, string home, bool settings, IComponent? slot, MenuItem[]? headMenu = null, PageActions? acts = null, Toolbar? toolbar = null, bool headSlot = false)
    {
        h.Open(Tag.Header); h.Class("shell-head"u8); h.Class("top-bar"u8); if (back is not null) h.Class("has-back"u8);
        if (back is not null) new LinkButton(back, "common.back", ButtonKind.Quiet) { IconName = Ic.Left, IconOnly = true }.Write(ref h);
        Brand(ref h, info, home, "head-brand"u8);
        if (titleKey is not null || titleText is not null) { h.Open(Tag.Div); h.Class("shell-title"u8); h.Set(Attr.AriaHidden, "true"); if (titleKey is not null) h.T(titleKey); else h.Text(titleText!); h.Close(Tag.Div); }     // a page with no head (WithoutHead) gives no title: none is written, so it is not shown twice
        h.Open(Tag.Div); h.Class("top-slot"u8); if (!settings) slot?.Write(ref h); h.Close(Tag.Div);
        SearchLink(ref h);
        FilterLinks(ref h, toolbar);
        acts?.WriteButtons(ref h, PageMoreHead, "top-acts");
        Bell.Write(ref h, caller.Unread, "head-bell");
        for (var i = 0; i < info.Places.Count; i++)
        {
            var p = info.Places[i];
            if (!p.Foot || p.MenuOnly || p.IsArea || !Visible(scope, p)) continue;
            // a phone's gear opens the list of areas (the foot place); a wide screen's opens the first area at once, its menu holds the rest (decision 440)
            Place? first = null;
            foreach (var a in info.Places) if (a.IsArea && Visible(scope, a)) { first = a; break; }
            Gear(ref h, p.Path, p, settings, first is null ? null : "phone-only"u8);
            if (first is not null) Gear(ref h, first.Path, p, settings, "wide-only"u8);
            break;
        }
        var account = PersonHref(info, scope);
        var running = ActivityRing.Of(info, caller);
        h.Open(Tag.A); h.Class("person-button"u8); h.Set(Attr.Href, account); AccountName(ref h, running); if (Fits(path, account)) h.Set(Attr.AriaCurrent, "page");
        Initial(ref h, caller.Name, running);
        h.Close(Tag.A);
        HeadMore(ref h, info, scope, caller, headMenu, acts, headSlot: headSlot);
        acts?.WriteSelection(ref h, SelMoreHead);
        h.Close(Tag.Header);
    }

    /// <summary>Everything after the content: the end of <c>main</c>, the bar of the phone with every place, and the person menu.</summary>
    public static void End(ref Html h, ShellInfo info, RequestScope scope, Caller caller, string path, string next, List<(string Path, MenuBadge Badge)>? badges = null, IReadOnlyList<ActionBar>? bars = null, bool inDesk = false, string? place = null)
    {
        var current = Current(info, scope, path, place);
        h.Close(Tag.Main);
        h.Close(Tag.Div);

        // the pill (phone): ONE floating box with the places, swiped sideways, and nothing else: the page's actions stand in the top bar (decision of 2026-12-14, PageActions). On a wide screen the box is only a frame:
        // the places stand in the side list. The places are a plain list of links: nothing in it needs script (PAGE-01).
        if (info.Frame == AppFrame.TopBar || inDesk)
        {
            // the top bar (decision 438) holds the page's actions itself; a window of the desk (decision 507) has no bar of the page's: its bars are written in place, floating as an action bar does
            if (inDesk && bars is not null) foreach (var bar in bars) bar.Write(ref h);
            NotifyHost.Write(ref h);
            ZoneReporter.Write(ref h, caller);
            h.Close(Tag.Div);
            return;
        }
        h.Use("c/Dock.js");
        h.Open(Tag.Div); h.Class("pill"u8);
        // every place is a slot and the row swipes sideways (decision 477 undone by 806: no "More"); more than five places get a soft edge at the cut (A6, decision 425); the dock script scrolls the current one into view
        var tabs = new List<int>();
        for (var i = 0; i < info.Places.Count; i++) if (Visible(scope, info.Places[i]) && !info.Places[i].MenuOnly && !info.Places[i].IsArea && !info.Places[i].Foot) tabs.Add(i);   // the settings (the foot place) are in the ⋮ menu of a phone, never a slot (decision 470)
        var more = tabs.Exists(i => info.Places[i].PhoneBar);       // the app named its phone bar (Place.PhoneBar): those places and "More", which opens the whole menu
        if (more) tabs.RemoveAll(i => !info.Places[i].PhoneBar);
        h.Open(Tag.Nav); h.Class("shell-tabs"u8); if (tabs.Count > 5) h.Class("many"u8); h.AttrT(Attr.AriaLabel, "shell.nav");
        h.Open(Tag.Div); h.Class("tabs-scroll"u8);
        foreach (var i in tabs)
        {
            var p = info.Places[i];
            h.Open(Tag.A); h.Class("tab"u8); h.Set(Attr.Href, p.Path); h.Set(Attr.DataNav, p.Path); if (i == current) h.Set(Attr.AriaCurrent, "page");
            h.Open(Tag.Span); h.Class("tab-pill"u8); Icon.Write(ref h, p.Icon); BadgeOf(badges, p, info, caller).Write(ref h); h.Close(Tag.Span);
            h.Open(Tag.Span); h.T(p.TextKey); h.Close(Tag.Span);
            h.Close(Tag.A);
        }
        if (more)
        {
            h.Open(Tag.A); h.Class("tab"u8); h.Class("tab-more"u8); h.Set(Attr.Href, BottomSheet.Opener(MoreSheet));
            h.Open(Tag.Span); h.Class("tab-pill"u8); Icon.Write(ref h, Ic.Menu); h.Close(Tag.Span);
            h.Open(Tag.Span); h.T("shell.more"); h.Close(Tag.Span);
            h.Close(Tag.A);
        }
        h.Close(Tag.Div);
        h.Close(Tag.Nav);
        h.Close(Tag.Div);
        if (more) new BottomSheet(MoreSheet, "shell.head_more", new MoreMenu(info, scope, caller, current, badges)).Write(ref h);
        // a computer keeps the selection bar floating at the bottom while rows are chosen (the list may have scrolled the head away); a phone has it in the top bar
        // with ActionsDock the same bar is the dock: the page's actions, turning into the selection bar while rows are chosen
        var dock = PageActions.Of(bars);
        if (info.DocksActions && dock is not null) dock.WriteDock(ref h, PageMorePage);
        else dock?.SelectionBar?.WriteSelectionOnly(ref h);

        NotifyHost.Write(ref h);
        ZoneReporter.Write(ref h, caller);
        h.Close(Tag.Div);
    }

    private const string MoreSheet = "shell-more";

    /// <summary>The sheet of the phone bar's "More" (<see cref="Place.PhoneBar"/>): the whole menu as the side list has it (the places with their group headings, the foot places) and the account.</summary>
    private sealed class MoreMenu(ShellInfo info, RequestScope scope, Caller caller, int current, List<(string Path, MenuBadge Badge)>? badges) : IComponent
    {
        public void Write(ref Html h)
        {
            h.Open(Tag.Nav); h.Class("nav"u8); h.Class("more-nav"u8); h.AttrT(Attr.AriaLabel, "shell.nav");
            string? group = null;
            for (var pass = 0; pass < 2; pass++)
                for (var i = 0; i < info.Places.Count; i++)
                {
                    var p = info.Places[i];
                    if (!Visible(scope, p) || p.MenuOnly || p.IsArea || p.Foot != (pass == 1)) continue;
                    if (pass == 0 && p.NavGroup is not null && p.NavGroup != group) { h.Open(Tag.Div); h.Class("nav-label"u8); h.T(p.NavGroup); h.Close(Tag.Div); }
                    if (pass == 0) group = p.NavGroup;
                    NavItem(ref h, p, i == current, BadgeOf(badges, p, info, caller));
                }
            h.Open(Tag.A); h.Class("nav-item"u8); h.Set(Attr.Href, PersonHref(info, scope));
            Initial(ref h, caller.Name);
            h.Open(Tag.Span); h.Text(caller.Name); h.Close(Tag.Span);
            h.Close(Tag.A);
            h.Close(Tag.Nav);
        }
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
        foreach (var language in h.Texts.Offered) Choice(ref h, next, "lang", language, "lang." + language, Ic.Globe, h.Texts.Language == language);
        Separator(ref h);
        Form.Begin(ref h, "/sign-out", "");
        h.Open(Tag.Button); h.Class("menu-item"u8); h.Set(Attr.Type, "submit"); h.Set(Attr.Role, "menuitem");
        Icon.Write(ref h, Ic.Logout);
        h.Open(Tag.Span); h.Class("grow"u8); h.T("shell.sign_out"); h.Close(Tag.Span);
        h.Close(Tag.Button);
        h.Close(Tag.Form);
        h.Close(Tag.Div);
    }

    private const string FootMenuId = "foot-menu";

    /// <summary>The small menu of the person at the foot of the side menu (UI-14, decision 487): the account, the look (light, dark, or the device's) and sign out. The look is posted to the preferences with the page it came from, which answers that page again.</summary>
    private static void FootMenu(ref Html h, ShellInfo info, RequestScope scope, Caller caller, string path, bool onAccount, IReadOnlyList<ActivityView> running)
    {
        h.Open(Tag.Div); h.Class("menu"u8); h.Class("foot-menu"u8); h.Set(Attr.Id, FootMenuId); h.Set(Attr.Popover, ""); h.Set(Attr.Role, "menu");
        ActivityRing.Lines(ref h, running);
        h.Open(Tag.Div); h.Class("menu-label"u8); h.Text(caller.Name); h.Close(Tag.Div);
        // the notifications live here, with their count (look 3D, Part 12: no bell in the bar)
        h.Open(Tag.A); h.Class("menu-item"u8); h.Class("notif-line"u8); h.Set(Attr.Href, Bell.Address); h.Set(Attr.Role, "menuitem");
        Icon.Write(ref h, Ic.Bell);
        h.Open(Tag.Span); h.Class("grow"u8); h.T("notif.bell"); h.Close(Tag.Span);
        Bell.Count(ref h, caller.Unread);
        h.Close(Tag.A);
        // a phone has no settings in the side list: the first place of the foot is here, and a wide screen has it in the side list
        foreach (var p in info.Places)
        {
            if (!p.Foot || p.MenuOnly || p.IsArea || !Visible(scope, p)) continue;
            h.Open(Tag.A); h.Class("menu-item"u8); h.Class("phone-only"u8); h.Set(Attr.Href, p.Path); h.Set(Attr.Role, "menuitem");
            Icon.Write(ref h, p.Icon);
            h.Open(Tag.Span); h.Class("grow"u8); h.T(p.TextKey); h.Close(Tag.Span);
            h.Close(Tag.A);
            break;
        }
        h.Open(Tag.A); h.Class("menu-item"u8); h.Set(Attr.Href, PersonHref(info, scope)); h.Set(Attr.Role, "menuitem"); if (onAccount) h.Set(Attr.AriaCurrent, "page");
        Icon.Write(ref h, Ic.Shield);
        h.Open(Tag.Span); h.Class("grow"u8); h.T("shell.account"); h.Close(Tag.Span);
        h.Close(Tag.A);
        Separator(ref h);
        h.Open(Tag.Div); h.Class("menu-label"u8); h.T("shell.look"); h.Close(Tag.Div);
        var next = path.Length > 0 ? path : "/";
        Choice(ref h, next, "scheme", "auto", "settings.scheme_auto", Ic.Monitor, caller.Theme == "auto" || (caller.Theme != "light" && caller.Theme != "dark"));
        Choice(ref h, next, "scheme", "light", "settings.scheme_light", Ic.Sun, caller.Theme == "light");
        Choice(ref h, next, "scheme", "dark", "settings.scheme_dark", Ic.Moon, caller.Theme == "dark");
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
