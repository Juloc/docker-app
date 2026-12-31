using System.Globalization;
using System.Net;
using System.Text;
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
    /// The area belongs to the ADMINISTRATION, not to the settings (decision 859): it stands in the side menu that "Administration" opens, never under "Settings". True for an area with <see cref="Admin"/>, for one in the group
    /// <see cref="AdminGroup"/> (the base's own: installation, people, connections) and for one marked with the tag <c>shell.tag_admin</c> (decision 441).
    /// </summary>
    public bool IsAdminArea => IsArea && (Admin || SettingsGroup == AdminGroup || TagKey == "shell.tag_admin");

    /// <summary>The key of the settings group that is the administration's (its title reads "Administration"): an area in it is an administration area without more.</summary>
    public const string AdminGroup = "settings.group.system";

    /// <summary>The area stands last in its group, after the base's own: for one that is rarely needed (ending an access). False: the app's own areas come first, as always.</summary>
    public bool AreaLast { get; init; }

    /// <summary>Marks an area as one of the administration (decision 859) when it stands in a group of the app's own: a person who may open none of them sees no "Administration" entry.</summary>
    public bool Admin { get; init; }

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

    /// <summary>The key of a small heading above this place in the side list (and above the following places until another group starts), for example "Mine"; none for a plain list. The phone's pill ignores it.
    /// An area of the administration may name one too: then the administration's side menu and its list on a phone have these headings.</summary>
    public string? NavGroup { get; init; }

    /// <summary>
    /// The path of the place that is the HEAD of the foldable group this place stands in (decision 876), or null for a place of its own. A head is a place that others name here; it is the group's name and icon in the side menu
    /// (it opens its group, and without script it leads to the group's first place), its places stand under it without icons (<see cref="ShowIcon"/> writes them). One level only: the head has no <see cref="Under"/> itself. A phone's bottom bar
    /// shows the head and no sub-place; the sub-places are in the menu of the "⋮". Null for every place of an app that has no groups: nothing changes.
    /// </summary>
    public string? Under { get; init; }

    /// <summary>
    /// Opt-in: this place shows its <see cref="Icon"/> also where it stands under a head (<see cref="Under"/>), whose places are words only otherwise; on the head itself it means every place of its group. For groups whose places are told apart by a sign
    /// (one per medium: film, series, music), each with an icon of its own.
    /// </summary>
    public bool ShowIcon { get; init; }

    /// <summary>
    /// Opt-in for the head of a group (decision 1018): a click on the closed head always leads to a page instead of only folding the group open, and it keeps the place of the group the person is in: from <c>/discover/films</c> the head
    /// <c>/library</c> leads to <c>/library/films</c> when it has that place, else to its first place. For groups with the same places under each (one list per medium). False: the head opens and closes, as decision 876 says.
    /// </summary>
    public bool KeepsPlace { get; init; }

    /// <summary>
    /// The places under this head have their OWN side list (decision 956): while the person is on one of them, the side menu of a wide page and the side of a desktop window show that list (icon, name, line, the current one raised) with "Back", as the settings do,
    /// instead of the app's places; in the app's menu the head is a plain place (no foldable group), on a phone its places stand in the "⋮". A place under it may have the head's own address (the first page of the list). Set it on the head only.
    /// </summary>
    public bool SideList { get; init; }

    /// <summary>For the head of a side list: the page of this part's own administration. While the person is on one of its places, the menu's "Administration" (the side's foot, the phone's bar) leads there instead of the general one, so no list carries a second entry of that name.</summary>
    public string? AdminHref { get; init; }

    /// <summary>The name in the phone's bar when the one of the side list is too long for it (<c>"All inboxes"</c> there, <c>"Inbox"</c> here); null: the same name.</summary>
    public string? BarKey { get; init; }

    /// <summary>
    /// A quiet round key at the right of the heading this place starts (<see cref="NavGroup"/>) in the side list, for example "add or change an account" beside "Accounts" (decision 991): a path of this app and the key of its name.
    /// It is a link like the entries, so the page behind it checks who may open it. Null (the default): the heading stands alone. A phone has no side list: give its page the same way.
    /// </summary>
    public (string Path, string TextKey, string Icon)? GroupKey { get; init; }

    /// <summary>
    /// The person's own entries stand here (decision 946, <see cref="IPersonMenu"/>): on a wide screen the side menu shows the person's groups in place of this entry; a phone's bar shows this place, and its page lists the groups
    /// (<see cref="PersonMenuList"/>). A person without a group sees the place as an ordinary entry. One place of an app at most; it is no head and stands under none.
    /// </summary>
    public bool PersonMenu { get; init; }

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
    /// <summary>The page's actions stand in a floating dock at the bottom of a wide screen, which also becomes the selection bar (see <c>BaseAppOptions.ActionsDock</c>). Only in the menu frame.</summary>
    public bool ActionsDock { get; init; } = true;

    /// <summary>On a phone the top bar of <see cref="AppFrame.TopBar"/> holds only the app's name, the page's slot and the person; the bell, the settings and the administration are lines of the person's menu there (<c>BaseAppOptions.CalmPhoneBar</c>, decision 982).</summary>
    public bool CalmPhoneBar { get; init; }

    internal bool Calm => CalmPhoneBar && Frame == AppFrame.TopBar;

    internal bool DocksActions => ActionsDock && Frame == AppFrame.Menu;

    /// <summary>
    /// The app's badges for the places of the menu on EVERY page (<see cref="IMenuBadges"/>), asked of the app's own memory for each place the person may open; a badge a page gives itself wins. Null: only the pages' own.
    /// </summary>
    public IMenuBadges? Badges { get; init; }

    /// <summary>The person's own entries of the menu (<see cref="IPersonMenu"/>, decision 946), asked of the app's own memory on every page. Null: the app has none.</summary>
    public IPersonMenu? PersonMenu { get; init; }

    /// <summary>A role's name in a language, for the profile popover (decision 877); null (tests): no line under the name there.</summary>
    public Func<string, string, string>? RoleName { get; init; }

    /// <summary>What the app is doing now (<see cref="ActivityList"/>, decision 775): while it is not empty for the person the person button carries a ring and the person menu lists it. Null: no ring ever.</summary>
    public ActivityList? Activity { get; init; }

    /// <summary>The app keeps several accounts signed in on a browser (<c>BaseAppOptions.SeveralAccounts</c>, decision 1156): the person's menu has "Switch account".</summary>
    public bool SeveralAccounts { get; init; }

    /// <summary>The app opted in to show sub-items in the dock of the hub's desk (<c>BaseAppOptions.Dock</c>, decision 475): its pages, when the hub may frame them, name the desk's origin in a meta element and load <c>dock.js</c>.</summary>
    public bool Dock { get; init; }

    /// <summary>The app's bar at the bottom of the frame (<c>BaseAppOptions.FrameBar</c>), made for each page; null: nothing is written and no file of it is linked.</summary>
    public Func<IComponent>? FrameBar { get; init; }

    /// <summary>The page gets smaller when the keyboard of a phone opens (<c>BaseAppOptions.KeyboardResizes</c>).</summary>
    public bool KeyboardResizes { get; init; }

    /// <summary>The page behaves like an installed app on a phone (<c>BaseAppOptions.AppTouch</c>).</summary>
    public bool AppTouch { get; init; }

    /// <summary>The icons and the bar colours the head of every page names (decision 1173); null (tests): none.</summary>
    public HeadIcons? HeadIcons { get; init; }

    /// <summary>The page of the app's AI (<c>BaseAppOptions.AiPage</c>): when set, the wide top bar of the menu frame shows the spark that leads there, in the accent colour. Null (default): no spark, the app has no AI on.</summary>
    public string? AiPath { get; init; }

    /// <summary>The frame of the pages (decision 438): the menu of places, or the top bar without one.</summary>
    public AppFrame Frame { get; init; } = AppFrame.Menu;

    /// <summary>The look of the app apart from its colour (COLOR-01), written as attributes on <c>&lt;html&gt;</c> of every page.</summary>
    public Look Look { get; init; } = Look.Default;

    public ShellInfo(string appName, Glyph mark, IReadOnlyList<Place> places, bool filledIcons, bool installable = false)
    {
        NavGroups.Check(places);
        if (places.Count(p => p.PersonMenu) > 1 || places.Any(p => p.PersonMenu && (p.Under is not null || p.Foot || p.MenuOnly || p.IsArea || NavGroups.IsHead(places, p))))
            throw new ArgumentException("One place at most holds the person's own entries (Place.PersonMenu), and it is an ordinary place: no head of a group, under none, not at the foot.", nameof(places));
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

    /// <summary>The app's name per language (<c>BaseAppOptions.LocalName</c>, decision 994); null (default): <see cref="AppName"/> in every language.</summary>
    public Func<string, string>? LocalName { get; init; }

    /// <summary>The name in the language of the page.</summary>
    public string NameFor(string language) => LocalName?.Invoke(language) ?? AppName;
    public Glyph Mark { get; }

    public IReadOnlyList<Place> Places { get; }
    public bool FilledIcons { get; }

    /// <summary>
    /// Whether the person may open at least one top-level area of the administration (decision 859): the same question the frame asks for the entry "Administration"; a page of the administration list asks it too (<paramref name="allows"/> is the permission check of the request).
    /// </summary>
    public bool HasAdminArea(Func<string, bool> allows, Caller? caller)
    {
        foreach (var p in Places)
            if (p.IsAdminArea && p.Parent is null && allows(p.Permission) && (p.Check is null || (caller is not null && p.Passes(caller)))) return true;
        return false;
    }

    /// <summary>The app can be installed: the pages of a signed-in person link the manifest and register the worker (a small module). The default of an app; one that is not installable says so.</summary>
    public bool Installable { get; }
}

/// <summary>
/// The frame of every page of a signed-in person (SHELL-01), in the markup of <c>shell()</c> of 0.x: on a phone the head and the flat bar at the bottom with every place, on a wide screen the menu on the left.
/// It reads NOTHING of its own: the name, the language, the theme and the role come with the caller statement, and the permission of a place is looked up in memory. The picture of the person opens the profile popover (decision 877,
/// <see cref="Profile"/>). The desk's person menu (<see cref="PersonMenu(ref Html, ShellInfo, RequestScope, Caller, string, string)"/>) keeps its popover.
/// </summary>
internal static class ShellFrame
{
    public const string PreferencesPath = "/preferences";
    private const string MenuId = "person-menu";

    /// <summary>Whether the person may open this place.</summary>
    private static bool Visible(RequestScope scope, Place p) => Visible(scope.Allows, scope.Caller, p);

    private static bool Visible(Func<string, bool> allows, Caller? caller, Place p)
    {
        if (!allows(p.Permission)) return false;
        return p.Check is null || (caller is not null && p.Passes(caller));
    }

    /// <summary>The key of a head's badge: the links that show it (the tab of the phone, a group that keeps its place) lead to one of the places under it, which has its own.</summary>
    private static string HeadKey(Place head) => "head:" + head.Path;

    /// <summary>
    /// The badge of every place of the menu this caller may open, asked and written as the frame does it (<see cref="MenuBadgeSnapshot"/>, decision 1040): one element per place with its key, empty when there is no badge, so the script
    /// takes an old one away. A place the caller may not open is not written and the app is not asked for it.
    /// </summary>
    internal static void Badges(ref Html h, ShellInfo info, Func<string, bool> allows, Caller caller)
    {
        h.Open(Tag.Div); h.Set(Attr.Data("menu-counts"), "");
        foreach (var p in info.Places)
        {
            if (!Visible(allows, caller, p) || (p.MenuOnly && !p.IsArea) || (p.IsArea && p.Parent is not null)) continue;
            var head = NavGroups.IsHead(info.Places, p);
            if (head && !NavGroups.Under(info.Places, p).Any(s => Visible(allows, caller, s) && !s.MenuOnly && !s.IsArea && !s.Foot)) continue;
            h.Open(Tag.Span); h.Set(Attr.Data("place"), head ? HeadKey(p) : p.Path);      // a link says so inside it (data-badge-of) when it is not where it leads
            BadgeOf(null, p, info, caller).Write(ref h);
            h.Close(Tag.Span);
        }
        // the sums a phone shows on the lines of the profile's menu and on the picture that opens it (decision 1028); data-of names the places of a sum, so a page's own badge keeps it
        foreach (var (name, admin, settings) in new[] { ("admin", true, false), ("settings", false, true), ("both", true, true) })
        {
            var sum = Both(admin ? Alarm(info, allows, caller, null, administration: true) : MenuBadge.None, settings ? Alarm(info, allows, caller, null, administration: false) : MenuBadge.None);
            h.Open(Tag.Span); h.Set(Attr.Data("alarm"), name);
            h.Set(Attr.Data("of"), string.Join(' ', info.Places.Where(p => (admin && OfAlarm(p, true) || settings && OfAlarm(p, false)) && Visible(allows, caller, p)).Select(p => p.Path)));
            sum.Write(ref h);
            h.Close(Tag.Span);
        }
        h.Close(Tag.Div);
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
            // a page that names one of the person's own entries (decision 946) is held by the place those stand for, never by the one its address would give as well
            for (var i = 0; i < info.Places.Count; i++)
                if (info.Places[i] is { PersonMenu: true } own && Visible(scope, own) && (Fits(wanted, own.Path) || own.Also is { } also && also.Any(a => Fits(wanted, a)))) return i;
        }
        var best = -1;
        var bestLength = -1;
        // a page under the settings is held by the settings place (decision 488): the app's menu stays and marks where the person is
        if (path != "/" && InSettings(info, path) && !InAdmin(info, path))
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
    private static bool IsBasePage(string path) => Fits(path, Bell.Address) || Fits(path, Profile.ActivitiesAt) || Fits(path, Profile.AccountAt) || Fits(path, PreferencesPath);

    private static string FirstPath(ShellInfo info, RequestScope scope)
    {
        for (var i = 0; i < info.Places.Count; i++)
            if (Visible(scope, info.Places[i]) && !info.Places[i].Foot && !info.Places[i].MenuOnly && !info.Places[i].IsArea) return info.Places[i].Path;
        return "/";
    }

    /// <summary>The address of the list page of the administration (decision 859): the phone's list of the administration areas, as the app's foot place is the list of the settings.</summary>
    internal const string AdministrationPath = "/administration";

    /// <summary>The settings area (or administration area) that holds the path: the one with the longest fitting path, its own or one of <see cref="Place.Also"/>. It asks no permission; null when no area holds the page.</summary>
    private static Place? AreaAt(ShellInfo info, string path)
    {
        Place? area = null;
        var best = -1;
        foreach (var p in info.Places)
        {
            if (!p.IsArea) continue;
            if (Fits(path, p.Path) && WithoutFragment(p.Path).Length > best) { area = p; best = WithoutFragment(p.Path).Length; }
            if (p.Also is not null) foreach (var a in p.Also) if (Fits(path, a) && WithoutFragment(a).Length > best) { area = p; best = WithoutFragment(a).Length; }
        }
        return area;
    }

    /// <summary>
    /// Whether the page is under the settings or the administration (decisions 422 and 859): its path is one of the foot place (the app's settings), of an area, of what counts as one, or the list of the administration. It does not ask who may open the page
    /// (it only decides which menu the frame shows, and the page checks its own permission, SEC-03). The foot place at <c>/</c> is no root: it would hold every page.
    /// </summary>
    internal static bool InSettings(ShellInfo info, string path)
    {
        if (Fits(path, AdministrationPath)) return true;
        foreach (var p in info.Places)
        {
            if (!(p.IsArea || (p.Foot && !p.MenuOnly))) continue;
            if (WithoutFragment(p.Path) != "/" && Fits(path, p.Path)) return true;
            if (p.Also is not null && p.Also.Any(a => WithoutFragment(a) != "/" && Fits(path, a))) return true;
        }
        return false;
    }

    /// <summary>Whether the page is under the administration (decision 859): its list, or an area of the administration (the longest fitting area decides, so <c>/settings/installation</c> is not held by the settings place at <c>/settings</c>).</summary>
    internal static bool InAdmin(ShellInfo info, string path) => Fits(path, AdministrationPath) || AreaAt(info, path) is { IsAdminArea: true };

    /// <summary>Whether the person may open at least one top-level administration area: only then "Administration" stands at the foot of the side menu and in the person menu.</summary>
    internal static bool HasAdmin(ShellInfo info, RequestScope scope)
    {
        foreach (var p in info.Places) if (p.IsAdminArea && p.Parent is null && Visible(scope, p)) return true;
        return false;
    }

    /// <summary>
    /// The way back of a page under the settings (decisions 488 and 859, UI-12): every page under them leads back to the list, a page of an area that stands under another (Connections) to that one; the list itself has none. Under the administration the list is
    /// <see cref="AdministrationPath"/>. Null when the page is not under the settings.
    /// </summary>
    internal static string? SettingsBack(ShellInfo info, string path)
    {
        if (!InSettings(info, path)) return null;
        var admin = InAdmin(info, path);
        string? list = null;
        if (admin) list = AdministrationPath;
        else foreach (var p in info.Places) if (p.Foot && !p.MenuOnly && WithoutFragment(p.Path) != "/") { list = WithoutFragment(p.Path); break; }
        if (list is null || WithoutFragment(path) == list) return null;
        return AreaAt(info, path)?.Parent ?? list;
    }

    /// <summary>Whether the page is itself an entry of the side menu (a place, an area of the settings or of the administration, or one of their lists), not a page below one: nothing lies above it, so it shows no way back (decision 1172).</summary>
    internal static bool IsMenuPage(ShellInfo info, RequestScope scope, string path)
    {
        static string Bare(string at) { var i = at.AsSpan().IndexOfAny('?', '#'); var p = i < 0 ? at : at[..i]; return p.Length > 1 ? p.TrimEnd('/') : p; }
        var here = Bare(path);
        if (here == AdministrationPath) return true;
        foreach (var p in info.Places) if ((!p.MenuOnly || p.IsArea) && p.Parent is null && Visible(scope, p) && Bare(p.Path) == here) return true;          // an area under another one is no entry of its own
        return false;
    }

    /// <summary>The settings of the app: its first foot place (the list of the settings areas), else where the person button leads.</summary>
    internal static string SettingsHref(ShellInfo info, RequestScope scope)
    {
        foreach (var p in info.Places) if (p.Foot && !p.MenuOnly && Visible(scope, p) && WithoutFragment(p.Path) != "/" && WithoutFragment(p.Path) != "/account") return WithoutFragment(p.Path);
        return PersonHref(info, scope);
    }

    /// <summary>Where the person button leads (B5): the area Account when the app has it, else the app's own settings, else <c>/account</c>.</summary>
    internal static string PersonHref(ShellInfo info, RequestScope scope)
    {
        foreach (var p in info.Places) if (p.Path == "/account" && Visible(scope, p)) return p.Path;
        foreach (var p in info.Places) if (p.Foot && !p.MenuOnly && Visible(scope, p) && WithoutFragment(p.Path) != "/") return WithoutFragment(p.Path);
        return "/account";
    }

    /// <summary>
    /// The list of areas of one side, for the phone (it has no side menu) and for a wide screen without script: the settings areas (<paramref name="admin"/> false) or the administration areas the person may open, each with icon, name, its line and an arrow.
    /// On the list of the top level a wide screen goes to the first area (decision 859, as 830 did): the server writes it as <c>data-first</c> and <c>SettingsLayout.js</c> decides by the width. A <paramref name="parent"/> lists the sub areas of that area.
    /// Until it is there the list is not drawn (SettingsLayout.css), so nothing flashes. A page of the guided setup (<paramref name="stay"/>) keeps the list, with the step above it, at every width.
    /// </summary>
    internal static void AreaList(ref Html h, ShellInfo info, RequestScope scope, string? parent = null, Place? here = null, bool admin = false, bool inDesk = false, bool stay = false)
    {
        h.Open(Tag.Nav); h.Class("area-list"u8); h.AttrT(Attr.AriaLabel, admin ? "shell.admin_nav" : "shell.settings_nav");
        if (parent is null && !stay && info.Frame == AppFrame.Menu && FirstArea(info, scope, admin) is { } first) { h.Set(Attr.Data("first"), first); h.Use("c/SettingsLayout.js"); }
        string? group = null;
        var open = false;
        foreach (var p in info.Places)
        {
            if (!p.IsArea || p.Parent != parent || !Visible(scope, p) || (parent is null && p.IsAdminArea != admin)) continue;
            // the group's big title over its areas (decision 877: a set-in tray with raised entries); the administration has titles only when its places name a NavGroup, a list of sub areas has none
            var title = parent is null ? AreaHeading(p, admin) : null;
            if (!open || title != group)
            {
                if (open) h.Close(Tag.Section);
                h.Open(Tag.Section); h.Class("set-grp"u8); if (title is not null) h.AttrT(Attr.AriaLabel, title);
                if (title is not null) { h.Open(Tag.H3); h.Class("grp-title"u8); h.T(title); h.Close(Tag.H3); }
                open = true;
                group = title;
            }
            AreaLine(ref h, p, here is not null && ReferenceEquals(p, here), !admin);
        }
        if (open) h.Close(Tag.Section);
        // a narrow window of the desk and the phone's shell have no other way to the administration (decision 928): its areas stand under the person's own, as in the side list of a wide window
        if (inDesk && parent is null && !admin && HasAdmin(info, scope))
        {
            h.Open(Tag.Section); h.Class("set-grp"u8); h.AttrT(Attr.AriaLabel, "shell.admin");
            h.Open(Tag.H3); h.Class("grp-title"u8); h.T("shell.admin"); h.Close(Tag.H3);
            foreach (var p in info.Places)
                if (p.IsArea && p.Parent is null && p.IsAdminArea && Visible(scope, p)) AreaLine(ref h, p, false, false);
            h.Close(Tag.Section);
        }
        h.Close(Tag.Nav);
    }

    /// <summary>The heading an area stands under: its settings group, or in the administration the <see cref="Place.NavGroup"/> it names (none: no heading, as before).</summary>
    private static string? AreaHeading(Place p, bool admin) => admin ? p.NavGroup : p.SettingsGroup;

    /// <summary>One area in the list: icon, name (with its tag), the line under it and an arrow.</summary>
    private static void AreaLine(ref Html h, Place p, bool current, bool tag)
    {
        h.Open(Tag.A); h.Class("area-item"u8); h.Set(Attr.Href, p.Path); if (current) h.Set(Attr.AriaCurrent, "page");
        h.Open(Tag.Span); h.Class("dot"u8); Icon.WriteSmall(ref h, p.Icon); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("area-text"u8);
        h.Open(Tag.B); h.T(p.TextKey); if (p.TagKey is not null && tag) { h.Gap(); h.Open(Tag.Span); h.Class("badge"u8); h.Class("nav-tag"u8); h.T(p.TagKey); h.Close(Tag.Span); } h.Close(Tag.B);
        if (p.SubKey is not null) { h.Open(Tag.Span); h.T(p.SubKey); h.Close(Tag.Span); }
        h.Close(Tag.Span);
        Icon.Write(ref h, Ic.Right);
        h.Close(Tag.A);
    }

    /// <summary>The first top-level area of the settings (or of the administration) that the person may open, in the order of the list, or null: where a wide screen goes from the list (decision 859).</summary>
    private static string? FirstArea(ShellInfo info, RequestScope scope, bool admin)
    {
        foreach (var p in info.Places) if (p.IsArea && p.Parent is null && p.IsAdminArea == admin && Visible(scope, p)) return p.Path;
        return null;
    }

    private static void Brand(ref Html h, ShellInfo info, string home, ReadOnlySpan<byte> cls)
    {
        h.Open(Tag.A); h.Class(cls); h.Set(Attr.Href, home);
        h.Open(Tag.Span); h.Class("btile"u8);
        info.Mark.Write(ref h);
        h.Close(Tag.Span);
        h.Open(Tag.B); h.Text(info.NameFor(h.Texts.Language)); h.Close(Tag.B);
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

    /// <summary>The head with its own side list (decision 956) that holds the path: one of its places (or its own address) fits it, the longest match wins; null on every other page and for a list the person may open nothing of.</summary>
    internal static Place? SideHead(ShellInfo info, RequestScope scope, string path)
    {
        Place? found = null;
        var best = -1;
        foreach (var head in info.Places)
        {
            if (!head.SideList || !Visible(scope, head)) continue;
            foreach (var p in GroupPlaces(info, scope, head))
                if (Longest(path, p) is var length && length > best) { found = head; best = length; }
        }
        return found;
    }

    /// <summary>The length of the place's path (its own or one of <see cref="Place.Also"/>) that fits the page, -1 for none.</summary>
    private static int Longest(string path, Place p)
    {
        var best = Fits(path, p.Path) ? WithoutFragment(p.Path).Length : -1;
        if (p.Also is not null) foreach (var also in p.Also) if (Fits(path, also) && WithoutFragment(also).Length > best) best = WithoutFragment(also).Length;
        return best;
    }

    /// <summary>The place of a side list that holds the page: the one the page names (<see cref="PageBody.Place"/>), else the longest fitting one.</summary>
    private static Place? SideHere(List<Place> places, string path, string? named)
    {
        if (!string.IsNullOrEmpty(named))
            foreach (var p in places) if (WithoutFragment(p.Path) == WithoutFragment(named)) return p;
        Place? here = null;
        var best = -1;
        foreach (var p in places) if (Longest(path, p) is var length && length > best) { here = p; best = length; }
        return here;
    }

    /// <summary>The entries of a side list (decision 956), in the order of the places.</summary>
    private static void SideItems(ref Html h, ShellInfo info, RequestScope scope, Caller caller, Place head, string path, string? named, List<(string Path, MenuBadge Badge)>? badges)
    {
        var places = GroupPlaces(info, scope, head);
        var here = head.AdminHref is { } admin && Fits(path, admin) ? null : SideHere(places, path, named);
        foreach (var p in places) AreaItem(ref h, p, ReferenceEquals(p, here), BadgeOf(badges, p, info, caller));
    }

    // the row that leaves a swapped menu names what it closes (decision 1061), so that the arrow before the heading is the one "Back"
    private static void BackNav(ref Html h, string from, string nameKey)
    {
        h.Open(Tag.Nav); h.Class("nav"u8); h.Class("nav-top"u8); h.AttrT(Attr.AriaLabel, "shell.back_nav");
        h.Open(Tag.A); h.Class("nav-item"u8); h.Class("nav-back"u8); h.Set(Attr.Href, from);
        Icon.WriteSmall(ref h, Ic.X);
        h.Open(Tag.Span); h.T("shell.close_place", "name", h.Texts.TryGet(nameKey, out var name) ? System.Text.Encoding.UTF8.GetString(name) : nameKey); h.Close(Tag.Span);
        h.Close(Tag.A);
        h.Close(Tag.Nav);
    }

    /// <summary>
    /// The side menu under the settings or the administration on a wide screen (decision 859, the owner, 21 Dec: "the menu swaps, with the description texts"): "‹ Back" first, to the place the person came from (<paramref name="from"/>), then the areas of this side the person
    /// may open in the order of the places, a small title where the group changes; each entry has its icon, its name, one line under the name and an arrow, and the one that holds the page is the white raised key. The foot (the entries "Administration" and "Settings"
    /// and the person) stands outside this list, so the areas scroll between the top and the foot. It only decides what the menu shows; every page checks its own permission (SEC-03).
    /// </summary>
    internal static void SettingsNav(ref Html h, ShellInfo info, RequestScope scope, Caller caller, string path, string from, List<(string Path, MenuBadge Badge)>? badges = null)
    {
        var admin = InAdmin(info, path);
        var here = SettingsHere(info, scope, path);
        BackNav(ref h, from, admin ? "shell.admin" : "settings.title");
        h.Open(Tag.Nav); h.Class("nav"u8); h.Class("nav-settings"u8); h.AttrT(Attr.AriaLabel, admin ? "shell.admin_nav" : "shell.settings_nav");
        Areas(ref h, info, scope, caller, here, admin, badges);
        h.Close(Tag.Nav);
    }

    private static void Areas(ref Html h, ShellInfo info, RequestScope scope, Caller caller, Place? here, bool admin, List<(string Path, MenuBadge Badge)>? badges)
    {
        string? group = null;
        foreach (var p in info.Places)
        {
            if (!p.IsArea || p.Parent is not null || p.IsAdminArea != admin || !Visible(scope, p)) continue;
            if (AreaHeading(p, admin) is var title && title != group) { group = title; if (title is not null) { h.Open(Tag.Div); h.Class("nav-label"u8); h.T(title); h.Close(Tag.Div); } }
            AreaItem(ref h, p, ReferenceEquals(p, here), BadgeOf(badges, p, info, caller));
        }
    }

    /// <summary>
    /// The settings in a window of the desk (decision 928): one settings app, a side list with a search on top, the person's areas and under them those of the administration (only what the person may open), the open area on the right. No "Back" and no
    /// foot: the window's own buttons and the start menu are the ways out. A narrow window and a phone keep the list, an area and the way back (<c>SettingsWindow.css</c> decides by the width of the window).
    /// </summary>
    private static void SettingsWindowNav(ref Html h, ShellInfo info, RequestScope scope, Caller caller, string path, List<(string Path, MenuBadge Badge)>? badges)
    {
        h.Use("c/SettingsWindow.css"); h.Use("c/SettingsWindow.js");
        var here = SettingsHere(info, scope, path);
        h.Open(Tag.Aside); h.Class("win-side"u8);
        h.Open(Tag.BSetFind);
        h.Open(Tag.Div); h.Class("search"u8); Icon.Write(ref h, Ic.Search);
        h.Open(Tag.Input); h.Class("input"u8); h.Set(Attr.Type, "search"); h.AttrT(Attr.Placeholder, "shell.settings_find"); h.AttrT(Attr.AriaLabel, "shell.settings_find"); h.Set(Attr.Autocomplete, "off");
        h.Close(Tag.Div);
        h.Open(Tag.Nav); h.Class("nav"u8); h.Class("nav-settings"u8); h.AttrT(Attr.AriaLabel, "shell.settings_nav");
        Areas(ref h, info, scope, caller, here, false, badges);
        if (HasAdmin(info, scope)) { h.Open(Tag.Div); h.Class("nav-label"u8); h.T("shell.admin"); h.Close(Tag.Div); Areas(ref h, info, scope, caller, here, true, badges); }
        h.Close(Tag.Nav);
        h.Close(Tag.BSetFind);
        h.Close(Tag.Aside);
    }

    /// <summary>The side of a desktop window for a place with its own side list (decision 956): the same aside as the settings', without their search; the page's own way back stays.</summary>
    private static void PlaceWindowNav(ref Html h, ShellInfo info, RequestScope scope, Caller caller, Place head, string path, string? named, List<(string Path, MenuBadge Badge)>? badges)
    {
        h.Use("c/SettingsWindow.css");
        h.Open(Tag.Aside); h.Class("win-side"u8); h.Class("places"u8);
        h.Open(Tag.Nav); h.Class("nav"u8); h.Class("nav-settings"u8); h.AttrT(Attr.AriaLabel, head.TextKey);
        SideItems(ref h, info, scope, caller, head, path, named, badges);
        h.Close(Tag.Nav);
        // a window has no foot: the part's administration stands under its list
        if (head.AdminHref is { } own && HasAdmin(info, scope)) { h.Open(Tag.Nav); h.Class("nav"u8); h.AttrT(Attr.AriaLabel, "shell.nav"); AdminItem(ref h, Fits(path, own), own); h.Close(Tag.Nav); }
        h.Close(Tag.Aside);
    }

    /// <summary>The area that holds the page: the one with the longest fitting path (its parent area when it stands under one) the person may open, or null (the list itself).</summary>
    private static Place? SettingsHere(ShellInfo info, RequestScope scope, string path)
    {
        var area = AreaAt(info, path);
        if (area?.Parent is { } parent) area = info.Places.FirstOrDefault(p => p.IsArea && WithoutFragment(p.Path) == WithoutFragment(parent)) ?? area;
        return area is not null && Visible(scope, area) ? area : null;
    }

    /// <summary>One area in the swapped side menu: icon, name, the line under it (<see cref="Place.SubKey"/>, one line) and an arrow.</summary>
    private static void AreaItem(ref Html h, Place p, bool current, MenuBadge badge)
    {
        h.Open(Tag.A); h.Class("nav-item"u8); h.Class("nav-area"u8); h.Set(Attr.Href, p.Path); h.Set(Attr.DataNav, p.Path); if (current) h.Set(Attr.AriaCurrent, "page");
        Icon.WriteSmall(ref h, p.Icon);
        h.Open(Tag.Span); h.Class("nav-area-text"u8);
        h.Open(Tag.Span); h.Class("nav-area-name"u8); h.T(p.TextKey); h.Close(Tag.Span);
        if (p.SubKey is not null) { h.Open(Tag.Span); h.Class("nav-area-sub"u8); h.T(p.SubKey); h.Close(Tag.Span); }
        h.Close(Tag.Span);
        badge.Write(ref h);
        Icon.WriteSmall(ref h, Ic.Right);
        h.Close(Tag.A);
    }

    /// <summary>Where "Back" of the swapped menu leads (decision 859): the place the person came from (the cookie of the last place of work, checked against the places the person may open), else the first place of the app.</summary>
    private static string BackTarget(ShellInfo info, RequestScope scope, string? from, string home)
    {
        if (from is not null)
            foreach (var p in info.Places)
                if (!p.Foot && !p.MenuOnly && !p.IsArea && Visible(scope, p) && WithoutFragment(p.Path) == from) return p.Path;
        return home;
    }

    /// <summary>The place of work the person is on, to remember it as the place to go back to from the settings (decision 859): the address of the place that holds the page, or null on a page that is none (the settings, the notifications, the account).</summary>
    internal static string? PlaceToRemember(ShellInfo info, RequestScope scope, string path, string? place = null)
    {
        if (InSettings(info, path) || SideHead(info, scope, path) is not null) return null;          // a side list's "Back" leads out of it, so its pages are no place to go back to
        var i = Current(info, scope, path, place);
        if (i < 0) return null;
        var p = info.Places[i];
        return p.Foot || p.MenuOnly || p.IsArea ? null : WithoutFragment(p.Path);
    }

    /// <summary>The entry "Administration" at the foot of the side menu (decision 859): it leads to the list of the administration, which a wide screen leaves for its first area.</summary>
    private static void AdminItem(ref Html h, bool current, string href = AdministrationPath)
    {
        h.Open(Tag.A); h.Class("nav-item"u8); h.Class("nav-admin"u8); h.Set(Attr.Href, href); h.Set(Attr.DataNav, href); if (current) h.Set(Attr.AriaCurrent, "page");
        Icon.WriteSmall(ref h, Ic.ShieldUser);
        h.Open(Tag.Span); h.T("shell.admin"); h.Close(Tag.Span);
        h.Close(Tag.A);
    }

    /// <summary>The places of a group the person may open (decision 876), in the order of the list.</summary>
    private static List<Place> GroupPlaces(ShellInfo info, RequestScope scope, Place head) =>
        NavGroups.Under(info.Places, head).Where(p => Visible(scope, p) && !p.MenuOnly && !p.IsArea && !p.Foot).ToList();

    private static void NavItem(ref Html h, Place p, bool current, MenuBadge badge, string? badgeOf = null)
    {
        h.Open(Tag.A); h.Class("nav-item"u8); h.Set(Attr.Href, p.Path); h.Set(Attr.DataNav, p.Path); if (current) h.Set(Attr.AriaCurrent, "page");
        Icon.WriteSmall(ref h, p.Icon);
        h.Open(Tag.Span); if (badgeOf is not null) h.Set(DataBadgeOf, badgeOf); h.T(p.TextKey); h.Close(Tag.Span);
        if (p.TagKey is not null) { h.Gap(); h.Open(Tag.Span); h.Class("badge"u8); h.Class("nav-tag"u8); h.T(p.TagKey); h.Close(Tag.Span); }
        badge.Write(ref h);
        h.Close(Tag.A);
    }

    /// <summary>
    /// What stands later in the document than the parts it moves (the dock, the selection bar, a side panel, the page's search and title rules) is named on the frame's first element, from the first byte: a browser that paints
    /// before it has read the whole page shows the same as after it. A stylesheet asks for these classes, never with <c>:has()</c> for what comes later (the :has() rules that stay are for what a script adds).
    /// </summary>
    private static void Marks(ref Html h, ShellInfo info, PageActions? bars, PageMarks marks)
    {
        if (bars is not null)
        {
            if (info.DocksActions) { h.Class("docked"u8); if (bars.HasActions && !bars.Under) h.Class("docked-acts"u8); if (bars.Under) h.Class("dock-under"u8); }
            if (bars.HasBulk) h.Class("docked-bulk"u8);
        }
        if ((marks & PageMarks.Panel) != 0) h.Class("with-panel"u8);
        if ((marks & PageMarks.Search) != 0) h.Class("with-search"u8);
        if ((marks & PageMarks.SplitTitle) != 0) h.Class("with-split-title"u8);
        if ((marks & PageMarks.SplitLine) != 0) h.Class("with-split-line"u8);
        if ((marks & PageMarks.KeepsTitle) != 0) h.Class("keeps-title"u8);
        if ((marks & PageMarks.Tray) != 0) h.Class("with-tray"u8);
        if ((marks & PageMarks.HeadTabs) != 0) h.Class("head-tabs"u8);
        if ((marks & PageMarks.MenuPage) != 0) h.Class("menu-page"u8);
    }

    /// <summary>Everything before the content of the page: the skip link, the side menu, the head, and the opening of <c>main</c>.</summary>
    public static void Begin(ref Html h, ShellInfo info, RequestScope scope, Caller caller, string path, string? back, string? titleKey, string? titleText, List<(string Path, MenuBadge Badge)>? badges = null, IComponent? slot = null, MenuItem[]? headMenu = null, bool inDesk = false, string? place = null, IReadOnlyList<ActionBar>? bars = null, Toolbar? toolbar = null, string? from = null, bool headSlot = false, bool hubFramed = false, bool titleOnPhoneOnly = false, bool searchInPage = false, bool fitTitle = false, IComponent? sideSlot = null, PageMarks marks = PageMarks.None, bool ownHeading = false, IComponent? arrow = null)
    {
        var current = Current(info, scope, path, place);
        var home = FirstPath(info, scope);
        // the settings and the administration (UI-12, decision 859): every page under them leads back to its list; a wide screen's side menu swaps to the areas
        var settings = InSettings(info, path);
        var inAdmin = settings && InAdmin(info, path);
        var swap = settings;
        // a place with its own side list (decision 956): on its pages the menu shows that list, as under the settings
        var side = settings ? null : SideHead(info, scope, path);
        back ??= SettingsBack(info, path);
        var top = info.Frame == AppFrame.TopBar;
        h.Open(Tag.Div); h.Class("shell"u8); if (top) h.Class("topbar"u8); if (inDesk) h.Class("in-desk"u8); if (hubFramed) h.Class("hub-framed"u8);
        Marks(ref h, info, PageActions.Of(bars), marks);
        h.Open(Tag.A); h.Class("skip"u8); h.Set(Attr.Href, "#main"); h.T("shell.skip"); h.Close(Tag.A);
        // the top bar (decision 438) stands above everything on every width
        var acts = inDesk ? null : PageActions.Of(bars);
        if (top) TopBar(ref h, info, scope, caller, path, back, titleKey, titleText, home, settings, slot, headMenu, acts, toolbar, headSlot, titleOnPhoneOnly, searchInPage, fitTitle, marks);

        // the menu on the left (wide), the same under the settings. An app with the top bar has no menu of places
        // a page in a window of the desk (decision 507) has no places to go to: the taskbar and the start menu are the ways
        if (!top && !inDesk) h.Open(Tag.Aside); if (!top && !inDesk) h.Class("side"u8);
        if (!top && !inDesk)
        {
            // the side list (look 3D, Part 12, the Jularr draft): at the top the app (logo and name) only; in the middle the places; at the foot the app's admin place if it gives one, the settings and the person (avatar, name and the count of the notifications; opens the person menu upward); a phone does not show the side list
            Brand(ref h, info, home, "brand"u8);
            // under the settings and the administration the menu swaps on a wide screen (decisions 745 and 859): "Back" first, then the areas by group; a phone has no side menu and keeps the list of areas on the list page
            if (swap) SettingsNav(ref h, info, scope, caller, path, BackTarget(info, scope, from, home), badges);
            else if (side is not null)
            {
                BackNav(ref h, BackTarget(info, scope, from, home), side.TextKey);
                h.Open(Tag.Nav); h.Class("nav"u8); h.Class("nav-settings"u8); h.AttrT(Attr.AriaLabel, side.TextKey);
                SideItems(ref h, info, scope, caller, side, path, place, badges);
                h.Close(Tag.Nav);
            }
            else
            {
                if (sideSlot is not null) SideSlot.Open(ref h);      // the page's part and the places are one scroll area (decision 910)
                h.Open(Tag.Nav); h.Class("nav"u8); h.AttrT(Attr.AriaLabel, "shell.nav");
                string? navGroup = null;
                for (var i = 0; i < info.Places.Count; i++)
                {
                    var p = info.Places[i];
                    if (!Visible(scope, p) || p.MenuOnly || p.IsArea || p.Foot || p.Under is not null) continue;      // a place under a head is written with its group (decision 876)
                    var subs = NavGroups.IsHead(info.Places, p) ? GroupPlaces(info, scope, p) : null;
                    if (subs is { Count: 0 }) continue;       // a head with no place the person may open is not shown
                    if (p.NavGroup is not null && p.NavGroup != navGroup)
                    {
                        h.Open(Tag.Div); h.Class("nav-label"u8); if (p.GroupKey is not null) h.Class("with-key"u8); h.T(p.NavGroup);
                        if (p.GroupKey is { } key) new LinkButton(key.Path, key.TextKey, ButtonKind.Quiet) { IconOnly = true, IconName = key.Icon, Mini = true }.Write(ref h);
                        h.Close(Tag.Div);
                    }
                    navGroup = p.NavGroup;
                    // the person's own groups stand in place of this entry (decision 946); without any the entry itself
                    if (p.PersonMenu && PersonMenus.Of(info, caller) is { Count: > 0 } folds) { new PersonMenuNav(folds, PersonMenus.Current(folds, place) is null ? path : place).Write(ref h); continue; }
                    if (subs is not null && !p.SideList) { new NavGroupView(p, subs, current >= 0 ? info.Places[current] : null, "ng-" + i.ToString(CultureInfo.InvariantCulture), sp => BadgeOf(badges, sp, info, caller)).Write(ref h); continue; }
                    NavItem(ref h, p, i == current, BadgeOf(badges, p, info, caller));
                }
                h.Close(Tag.Nav);
                if (sideSlot is not null) SideSlot.Close(ref h, sideSlot);
            }
            // the foot (decision 859), in the swapped state too: "Administration" (only for a person who may open an area of it) and the app's settings, the open one marked, above the person row (avatar, name and the count of the notifications; look 3D, Part 12)
            h.Open(Tag.Nav); h.Class("nav"u8); h.Class("nav-foot"u8); h.AttrT(Attr.AriaLabel, "shell.nav");
            if (HasAdmin(info, scope))
            {
                if (side?.AdminHref is { } own) AdminItem(ref h, Fits(path, own), own);
                else AdminItem(ref h, inAdmin);
            }
            for (var i = 0; i < info.Places.Count; i++)
                if (info.Places[i].Foot && !info.Places[i].MenuOnly && Visible(scope, info.Places[i])) NavItem(ref h, info.Places[i], i == current && !inAdmin, BadgeOf(badges, info.Places[i], info, caller));
            Profile.Row(ref h, caller.Name, ProfileState.Of(info, caller), Fits(path, Bell.Address));
            h.Close(Tag.Nav);
        }
        if (!top && !inDesk) h.Close(Tag.Aside);
        if (!top && inDesk && swap) SettingsWindowNav(ref h, info, scope, caller, path, badges);
        if (!top && inDesk && side is not null) PlaceWindowNav(ref h, info, scope, caller, side, path, place, badges);

        // the body: the head (phone), then the page
        h.Open(Tag.Div); h.Class("shell-body"u8);
        if (!top) Head(ref h, info, scope, caller, path, back, titleKey, titleText, home, slot, headMenu, acts, toolbar, place, headSlot, titleOnPhoneOnly, searchInPage, fitTitle, ownHeading, Both(Alarm(info, scope.Allows, caller, badges, administration: true), Alarm(info, scope.Allows, caller, badges, administration: false)), arrow, marks, inDesk);
        h.Open(Tag.Main); h.Class("shell-main"u8); h.Set(Attr.Id, "main"); h.Set(Attr.Tabindex, "-1");
    }

    /// <summary>
    /// The top bar of the menu frame (look 3D, Part 12): the way back or the brand, the title, the page's search (an icon on a phone, a set-in field "In app" on a wide screen, drawn where the page has a search), the filters and
    /// the page's icon actions, the spark when the app has AI on (wide), the "⋮" with the page's other actions (phone) and the person: the avatar opens the person menu, which holds the notifications, and carries their count.
    /// </summary>
    private static void Head(ref Html h, ShellInfo info, RequestScope scope, Caller caller, string path, string? back, string? titleKey, string? titleText, string home, IComponent? slot, MenuItem[]? headMenu = null, PageActions? acts = null, Toolbar? toolbar = null, string? place = null, bool headSlot = false, bool titleOnPhoneOnly = false, bool searchInPage = false, bool fitTitle = false, bool ownHeading = false, MenuBadge? alert = null, IComponent? arrow = null, PageMarks marks = PageMarks.None, bool inDesk = false)
    {
        List<(Place Head, List<Place> Places)>? groups = null;
        // the places of the groups are lines of the "⋮", unless the app's bottom bar has "More" (Place.PhoneBar), which holds the whole menu
        if (NavGroups.Any(info.Places) && !info.Places.Any(p => p.PhoneBar))
            foreach (var p in info.Places)
                if (p.Under is null && !p.MenuOnly && !p.IsArea && !p.Foot && Visible(scope, p) && NavGroups.IsHead(info.Places, p) && (!p.SideList || ReferenceEquals(SideHead(info, scope, path), p)) && GroupPlaces(info, scope, p) is { Count: > 0 } g) (groups ??= []).Add((p, g));
        var keys = inDesk ? null : PhoneKeys.Plan(ref h, info, acts, toolbar, pageLines: headMenu is not null || headSlot || groups is not null || info.AiPath is not null,
            fixedPlaces: (back is not null ? 1 : 0) + (!searchInPage && (marks & PageMarks.Search) != 0 ? 1 : 0) + 1);
        h.Use("c/TopBar.css");
        h.Open(Tag.Header); h.Class("shell-head"u8); if (ownHeading) h.Class("own-heading"u8); if (back is not null) h.Class("has-back"u8);
        if (keys is not null) h.Class(TitleRoom(ref h, titleKey, titleText, slot is not null, marks));
        if (back is not null) new LinkButton(back, "common.back", ButtonKind.Quiet) { IconName = Ic.Left, IconOnly = true, Back = true }.Write(ref h);
        Brand(ref h, info, home, "head-brand"u8);
        arrow?.Write(ref h);      // the arrow of a computer (decision 1061), first in the row by the stylesheet
        if (titleKey is not null || titleText is not null) BarTitle(ref h, titleKey, titleText, titleOnPhoneOnly, fitTitle);     // a page with no head (WithoutHead) gives no title: none is written, so it is not shown twice
        h.Open(Tag.Span); h.Class("grow"u8); h.Close(Tag.Span);
        if (slot is not null) { h.Open(Tag.Div); h.Class("top-slot"u8); slot.Write(ref h); h.Close(Tag.Div); }
        if (!searchInPage) SearchLink(ref h);
        keys?.Write(ref h);
        acts?.WriteButtons(ref h, PageMoreHead, "top-acts", round: true);
        HeadMore(ref h, info, headMenu, acts, groups, groups is null ? -1 : Current(info, scope, path, place), toolbar, headSlot, keys);
        Profile.PhoneKeys(ref h, caller.Name, ProfileState.Of(info, caller), alert);
        acts?.WriteSelection(ref h, SelMoreHead);
        h.Close(Tag.Header);
    }

    /// <summary>The page's search as an icon in the top bar (a phone, decision 748): written on every page, drawn only where the page has a search (<c>.list-bar-search</c>, the stylesheet asks with :has); it opens the field (:target, no script).</summary>
    private static void SearchLink(ref Html h)
    {
        h.Open(Tag.A); h.Class("btn"u8); h.Class("ghost"u8); h.Class("icon-only"u8); h.Class("top-search"u8); h.Set(Attr.Href, "#list-bar-search"); h.AttrT(Attr.AriaLabel, "common.search"); h.AttrT(Attr.Title, "common.search");
        Icon.Write(ref h, Ic.Search);
        h.Close(Tag.A);
    }

    /// <summary>The page's name in the bar, cut where the room ends; its length says only how much room the keys leave it (decision 1101). With <paramref name="fit"/> it is written one step smaller (<see cref="PageBody.FitBarTitle"/>).</summary>
    private static void BarTitle(ref Html h, string? titleKey, string? titleText, bool phoneOnly, bool fit)
    {
        h.Open(Tag.Div); h.Class("shell-title"u8); if (phoneOnly) h.Class("bar-only"u8);
        if (fit) h.Class("fit-name"u8);
        h.Set(Attr.AriaHidden, "true");
        if (titleKey is not null) h.T(titleKey); else h.Text(titleText!);
        h.Close(Tag.Div);
    }

    /// <summary>How much room the bar keeps for the page's name, by its length (decision 1101): up to 9 characters, up to 14, else (also a page's own part in the bar, or the app's name) 40 % of the bar.</summary>
    private static string TitleRoom(ref Html h, string? titleKey, string? titleText, bool slot, PageMarks marks)
    {
        if (slot) return "kt-c";
        if (titleKey is null && titleText is null) return "kt-c";
        if ((marks & PageMarks.KeepsTitle) != 0) return "kt-a";      // the page has its name itself; the bar has none
        var length = titleKey is not null ? h.Plain(titleKey).Length : titleText!.Length;
        return length <= 9 ? "kt-a" : length <= 14 ? "kt-b" : "kt-c";
    }

    /// <summary>
    /// The icon keys of a phone's bar (decision 1101): the toolbar's filters, then the page's other actions. Every key and its line in the "⋮" say their place in the bar (<c>at-N</c>, the fixed keys counted in; <c>end</c> on the last one
    /// when nothing else is in the "⋮"); <c>TopKeys.css</c> shows as many as the bar's width holds, so no script measures.
    /// </summary>
    private sealed class PhoneKeys
    {
        private const int Places = 16;       // the last place TopKeys.css knows; what would stand after it stays in the "⋮"
        private ToolbarFilter[] _filters = [];
        private PageActions? _acts;
        private List<IComponent> _actions = [];
        private int _first, _count;
        private bool _fixedLines;

        public Dictionary<IComponent, string> Lines { get; } = new(ReferenceEqualityComparer.Instance);
        public string? Dots { get; private set; }
        public string? Badge { get; private set; }
        public string? Label { get; private set; }

        public static PhoneKeys? Plan(ref Html h, ShellInfo info, PageActions? acts, Toolbar? toolbar, bool pageLines, int fixedPlaces)
        {
            var filters = toolbar?.Filters ?? [];
            var actions = acts?.PhoneCandidates() ?? [];
            fixedPlaces += acts?.PhoneSlots(ref h) ?? 0;
            var count = Math.Clamp(filters.Length + actions.Count, 0, Math.Max(0, Places - fixedPlaces));
            if (count == 0) return null;
            var taken = Math.Max(0, count - filters.Length);
            var fixedActions = acts?.HasFixedLines(taken) == true;
            var keys = new PhoneKeys { _filters = filters, _acts = acts, _actions = actions, _first = fixedPlaces + 1, _count = count, _fixedLines = pageLines || filters.Length > count || fixedActions };
            if (!keys._fixedLines) keys.Dots = keys.At(count - 1);
            for (var i = 0; i < taken; i++) keys.Lines[actions[i]] = "top-line " + keys.At(filters.Length + i);
            if (taken > 0 && !fixedActions) keys.Label = keys.Lines[actions[taken - 1]];
            if (filters.Length > 0 && filters.Length <= count) keys.Badge = keys.At(filters.Length - 1);
            return keys;
        }

        private string At(int index) => "at-" + (_first + index).ToString(CultureInfo.InvariantCulture) + (!_fixedLines && index == _count - 1 ? " end" : "");

        public string? Filter(int index) => index < _count ? "top-line " + At(index) : null;

        public void Write(ref Html h)
        {
            h.Use("c/TopKeys.css");
            h.Open(Tag.Div); h.Class("top-keys"u8); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, "bar.actions");
            for (var i = 0; i < _count; i++)
            {
                if (i < _filters.Length) FilterKey(ref h, _filters[i], "top-key " + At(i));
                else _acts!.WritePhoneKey(ref h, _actions[i - _filters.Length], "top-key " + At(i));
            }
            h.Close(Tag.Div);
        }

        // the number of chosen values stands on the key, and in its name for a screen reader
        private static void FilterKey(ref Html h, ToolbarFilter f, string cls)
        {
            h.Open(Tag.A); h.Class("btn"u8); h.Class("ghost"u8); h.Class("icon-only"u8); h.Class(cls); h.Set(Attr.Href, f.Href);
            var name = h.Plain(f.TextKey) + (f.Count > 0 ? " (" + f.Count.ToString(CultureInfo.InvariantCulture) + ")" : "");
            h.Set(Attr.AriaLabel, name); h.Set(Attr.Title, name);
            Icon.Write(ref h, f.IconName ?? Ic.List);
            if (f.Count > 0) { h.Open(Tag.Span); h.Class("head-dot"u8); h.Class("on-filter"u8); h.Set(Attr.AriaHidden, "true"); h.Number(f.Count); h.Close(Tag.Span); }
            h.Close(Tag.A);
        }
    }

    private const string HeadMoreId = "head-more";
    /// <summary>The ids of the popovers of the page's actions: the "⋮" in the head or top bar, the one in the page's own head (a computer), the one of the selection bar.</summary>
    internal const string PageMoreHead = "page-more-head", PageMorePage = "page-more-page", SelMoreHead = "sel-more-head";

    /// <summary>
    /// The "⋮" of the bar: every action of the page but the main one, the filters and lines of the page's toolbar (and the app's AI), drawn only when there are some. The person is not here: the profile is ONE link (the avatar, <see cref="Profile"/>), the settings and the administration are places
    /// of the bottom bar and the side list, and the sign-out and the look are in the settings (owner, 21 Dec).
    /// </summary>
    private static void HeadMore(ref Html h, ShellInfo info, MenuItem[]? pageItems, PageActions? acts, List<(Place Head, List<Place> Places)>? groups, int current, Toolbar? toolbar, bool headSlot = false, PhoneKeys? keys = null)
    {
        var actions = headSlot || acts is { HasRest: true } || toolbar is { Filters.Length: > 0 } || groups is not null || info.AiPath is not null;      // a script's lines of its own (headSlot): the dots stand
        if (!actions && pageItems is null) return;
        h.Open(Tag.Button); h.Class("btn"u8); h.Class("ghost"u8); h.Class("icon-only"u8); h.Class("head-more"u8);
        // a calm phone bar has the page's own lines in the person's menu: the dots go when they would hold nothing else
        if (info.Calm && !actions) h.Class("page-lines"u8);
        if (keys?.Dots is { } dots) h.Class(dots);      // not drawn where every line of it is a key
        h.Set(Attr.Type, "button");
        h.Set(Attr.PopoverTarget, HeadMoreId); h.Set(Attr.AriaHasPopup, "menu");
        h.AttrT(Attr.AriaLabel, "shell.head_more"); h.AttrT(Attr.Title, "shell.head_more");
        Icon.Write(ref h, Ic.More);
        if (toolbar is not null && toolbar.Filters.Sum(static f => f.Count) is var chosen and > 0) { h.Open(Tag.Span); h.Class("head-dot"u8); h.Class("on-filter"u8); if (keys?.Badge is { } badge) h.Class(badge); h.Number(chosen); h.Close(Tag.Span); }     // how many filter values are chosen, never a dot
        h.Close(Tag.Button);
        h.Open(Tag.Div); h.Class("menu"u8); h.Class("head-more-menu"u8); h.Set(Attr.Id, HeadMoreId); h.Set(Attr.Popover, ""); h.Set(Attr.Role, "menu");
        // the page's actions first, in the order of the pill, then the toolbar's filters and the page's own lines (decision 523)
        acts?.WriteRest(ref h, keys?.Lines, keys?.Label);
        if (toolbar is not null) for (var i = 0; i < toolbar.Filters.Length; i++) { var f = toolbar.Filters[i]; FilterLine(ref h, f.Href, f.IconName ?? Ic.List, f.TextKey, f.Count, keys?.Filter(i)); }
        if (pageItems is not null) Menu.Lines(ref h, pageItems);
        if (headSlot) Menu.ScriptGroup(ref h);      // the page's script fills its own lines here (HeadLines.js)
        // the places of the groups (decision 876): the bottom bar has the head only, so here stand the places as a plain list under the head's name
        if (groups is not null)
            foreach (var (head, places) in groups)
            {
                h.Open(Tag.Div); h.Class("menu-label"u8); h.T(head.TextKey); h.Close(Tag.Div);
                foreach (var p in places)
                {
                    h.Open(Tag.A); h.Class("menu-item"u8); h.Set(Attr.Href, p.Path); h.Set(Attr.Role, "menuitem"); if (current >= 0 && ReferenceEquals(info.Places[current], p)) h.Set(Attr.AriaCurrent, "page");
                    if (head.ShowIcon || p.ShowIcon) Icon.Write(ref h, p.Icon);
                    h.Open(Tag.Span); h.Class("grow"u8); h.T(p.TextKey); h.Close(Tag.Span);
                    h.Close(Tag.A);
                }
            }
        // the AI of the app is a line of this menu, not a button of the bar (owner, 18 Dec)
        if (info.AiPath is { } ai)
        {
            h.Open(Tag.A); h.Class("menu-item"u8); h.Class("top-ai"u8); h.Set(Attr.Href, ai); h.Set(Attr.Role, "menuitem");
            Icon.WriteSmall(ref h, Ic.Spark);
            h.Open(Tag.Span); h.Class("grow"u8); h.T("shell.ask_ai"); h.Close(Tag.Span);
            h.Close(Tag.A);
        }
        acts?.WriteDelete(ref h);      // last of all (decision 1015)
        h.Close(Tag.Div);
    }

    /// <summary>A filter of the page's toolbar as a line of the "⋮" (a phone); the number says how many of its values are chosen.</summary>
    private static void FilterLine(ref Html h, string href, string icon, string textKey, int count, string? cls = null)
    {
        h.Open(Tag.A); h.Class("menu-item"u8); if (cls is not null) h.Class(cls); h.Set(Attr.Href, href); h.Set(Attr.Role, "menuitem");
        Icon.WriteSmall(ref h, icon);
        h.Open(Tag.Span); h.Class("grow"u8); h.T(textKey); h.Close(Tag.Span);
        if (count > 0) { h.Open(Tag.Span); h.Class("nav-badge"u8); h.Class("count"u8); h.Number(count); h.Close(Tag.Span); }
        h.Close(Tag.A);
    }

    /// <summary>
    /// The top bar of an app with <see cref="AppFrame.TopBar"/> (decision 438), on every width: the way back (a phone, under the settings or on a deep page), the app's name, the page's title (a phone with a way back),
    /// the page's slot, then the page's actions, the bell and a gear to the settings on a wide screen (a phone has them in the person's menu, decision 1091) and the person.
    /// </summary>
    private static void Gear(ref Html h, string href, Place foot, bool settings)
    {
        h.Open(Tag.A); h.Class("btn"u8); h.Class("ghost"u8); h.Class("icon-only"u8); h.Class("top-gear"u8);
        h.Set(Attr.Href, href); h.AttrT(Attr.AriaLabel, foot.TextKey); h.AttrT(Attr.Title, foot.TextKey);
        if (settings) h.Set(Attr.AriaCurrent, "page");
        Icon.WriteSmall(ref h, foot.Icon);
        h.Close(Tag.A);
    }

    private static void TopBar(ref Html h, ShellInfo info, RequestScope scope, Caller caller, string path, string? back, string? titleKey, string? titleText, string home, bool settings, IComponent? slot, MenuItem[]? headMenu = null, PageActions? acts = null, Toolbar? toolbar = null, bool headSlot = false, bool titleOnPhoneOnly = false, bool searchInPage = false, bool fitTitle = false, PageMarks marks = PageMarks.None)
    {
        // the calm bar of a phone keeps the app's name, the page's slot and the person (decision 982): no keys of its own there
        var keys = info.Calm ? null : PhoneKeys.Plan(ref h, info, acts, toolbar, pageLines: headMenu is not null || headSlot || info.AiPath is not null,
            fixedPlaces: (back is not null ? 1 : 0) + (!searchInPage && (marks & PageMarks.Search) != 0 ? 1 : 0) + 1);
        h.Use("c/TopBar.css");
        h.Open(Tag.Header); h.Class("shell-head"u8); h.Class("top-bar"u8); if (info.Calm) h.Class("calm-phone"u8); if (back is not null) h.Class("has-back"u8);
        if (keys is not null) h.Class(TitleRoom(ref h, titleKey, titleText, !settings && slot is not null, marks));
        if (back is not null) new LinkButton(back, "common.back", ButtonKind.Quiet) { IconName = Ic.Left, IconOnly = true, Back = true }.Write(ref h);
        Brand(ref h, info, home, "head-brand"u8);
        if (titleKey is not null || titleText is not null) BarTitle(ref h, titleKey, titleText, titleOnPhoneOnly, fitTitle);     // a page with no head (WithoutHead) gives no title: none is written, so it is not shown twice
        h.Open(Tag.Div); h.Class("top-slot"u8); if (!settings) slot?.Write(ref h); h.Close(Tag.Div);
        if (!searchInPage) SearchLink(ref h);
        keys?.Write(ref h);
        acts?.WriteButtons(ref h, PageMoreHead, "top-acts");
        for (var i = 0; i < info.Places.Count; i++)
        {
            var p = info.Places[i];
            if (!p.Foot || p.MenuOnly || p.IsArea || !Visible(scope, p)) continue;
            // a wide screen's gear opens the first area at once, its menu holds the rest (decision 440); a phone has the settings in the person's menu
            var first = info.Places.FirstOrDefault(a => a.IsArea && Visible(scope, a));
            Gear(ref h, first?.Path ?? p.Path, p, settings);
            break;
        }
        // the administration is a place of its own for whoever may open an area of it (the side list and the bottom bar have it; this frame has neither)
        if (HasAdmin(info, scope)) AdminGear(ref h, Fits(path, AdministrationPath));
        HeadMore(ref h, info, headMenu, acts, null, -1, toolbar, headSlot, keys);
        Profile.PhoneKeys(ref h, caller.Name, ProfileState.Of(info, caller), bell: true, current: Fits(path, Bell.Address));
        acts?.WriteSelection(ref h, SelMoreHead);
        h.Close(Tag.Header);
    }

    /// <summary>Everything after the content: the end of <c>main</c>, the bar of the phone with every place, and the person menu.</summary>
    public static void End(ref Html h, ShellInfo info, RequestScope scope, Caller caller, string path, string next, List<(string Path, MenuBadge Badge)>? badges = null, IReadOnlyList<ActionBar>? bars = null, bool inDesk = false, string? place = null, IComponent? frameBar = null, MenuItem[]? headMenu = null)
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
            WriteFrameBar(ref h, frameBar);
            if (!inDesk) PopoverOf(ref h, info, caller, next, info.Frame == AppFrame.TopBar ? PhoneLines(info, scope) : null, info.Calm ? headMenu : null);
            NotifyHost.Write(ref h, badges);
            ZoneReporter.Write(ref h, caller);
            h.Close(Tag.Div);
            return;
        }
        h.Use("c/Dock.js"); h.Use("c/Dock.css");
        // every place is a slot and the row swipes sideways (decision 477 undone by 806: no "More"); the soft edge at a cut is the row's own (CSS, only where more follows); the dock script scrolls the current one into view
        var tabs = new List<int>();
        for (var i = 0; i < info.Places.Count; i++) if (Visible(scope, info.Places[i]) && !info.Places[i].MenuOnly && !info.Places[i].IsArea && !info.Places[i].Foot) tabs.Add(i);   // the places of work; on a phone the administration and the settings stand in the profile's menu (decision 1028)
        var more = tabs.Exists(i => info.Places[i].PhoneBar);       // the app named its phone bar (Place.PhoneBar): those places and "More", which opens the whole menu
        if (more) tabs.RemoveAll(i => !info.Places[i].PhoneBar);
        h.Open(Tag.Div); h.Class("pill"u8); if (tabs.Count == 0 && !more) h.Class("no-tabs"u8);      // an app without places: no empty plate at the foot of a phone (Dock.css)
        WriteFrameBar(ref h, frameBar);       // on a phone one plate with the places, on a wide screen a plate of its own (FrameBar.css)
        h.Open(Tag.Nav); h.Class("shell-tabs"u8); h.AttrT(Attr.AriaLabel, "shell.nav");
        h.Open(Tag.Div); h.Class("tabs-scroll"u8);
        foreach (var i in tabs)
        {
            var p = info.Places[i];
            // groups (decision 876): the bar has the head only, leading to its first place and marked while one of its places is open; the places are in the menu of the "⋮"
            var href = p.Path;
            var held = i == current;
            if (p.Under is not null) continue;
            if (NavGroups.IsHead(info.Places, p))
            {
                var subs = GroupPlaces(info, scope, p);
                if (subs.Count == 0) continue;
                href = NavGroups.Lead(p, subs, current >= 0 ? info.Places[current] : null).Path;
                held = i == current || current >= 0 && info.Places[current].Under == p.Path;
            }
            h.Open(Tag.A); h.Class("tab"u8); h.Set(Attr.Href, href); h.Set(Attr.DataNav, href); if (held) h.Set(Attr.AriaCurrent, "page");
            h.Open(Tag.Span); h.Class("tab-pill"u8); if (NavGroups.IsHead(info.Places, p)) h.Set(DataBadgeOf, HeadKey(p)); Icon.Write(ref h, p.Icon); BadgeOf(badges, p, info, caller).Write(ref h); h.Close(Tag.Span);
            h.Open(Tag.Span); h.T(p.BarKey ?? p.TextKey); h.Close(Tag.Span);
            h.Close(Tag.A);
        }
        if (more)
        {
            h.Open(Tag.A); h.Class("tab"u8); h.Class("tab-more"u8); h.Set(Attr.Href, BottomSheet.Opener(MoreSheet)); if (current >= 0 && !tabs.Contains(current) && !tabs.Exists(i => info.Places[current].Under == info.Places[i].Path)) h.Set(Attr.AriaCurrent, "page");     // the open place is behind it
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
        if (info.DocksActions && dock is not null) { if (!dock.Under || inDesk) dock.WriteDock(ref h, PageMorePage); }
        else dock?.SelectionBar?.WriteSelectionOnly(ref h);

        PopoverOf(ref h, info, caller, next, bar: MenuLines(info, scope, caller, path, badges));
        NotifyHost.Write(ref h, badges);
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
            for (var i = 0; i < info.Places.Count; i++)
                {
                    var p = info.Places[i];
                    if (!Visible(scope, p) || p.MenuOnly || p.IsArea || p.Foot) continue;       // the foot and the administration are lines of the profile's menu (decision 1028)
                    if (p.NavGroup is not null && p.NavGroup != group) { h.Open(Tag.Div); h.Class("nav-label"u8); h.T(p.NavGroup); h.Close(Tag.Div); }
                    group = p.NavGroup;
                    // a place under a head is written under the head's name (decision 876)
                    if (p.Under is not null) continue;
                    if (NavGroups.IsHead(info.Places, p))
                    {
                        var subs = GroupPlaces(info, scope, p);
                        if (subs.Count == 0) continue;
                        // groups with the same places under each (one per medium): one line per group, which keeps the place; the place itself is chosen on the page
                        if (p.KeepsPlace)
                        {
                            var now = current >= 0 ? info.Places[current] : null;
                            NavItem(ref h, p with { Path = NavGroups.Lead(p, subs, now).Path }, now is not null && (ReferenceEquals(now, p) || now.Under == p.Path), BadgeOf(badges, p, info, caller), HeadKey(p));
                            continue;
                        }
                        h.Open(Tag.Div); h.Class("nav-label"u8); h.T(p.TextKey); h.Close(Tag.Div);
                        foreach (var sp in subs) NavItem(ref h, sp, current >= 0 && ReferenceEquals(info.Places[current], sp), BadgeOf(badges, sp, info, caller));
                        continue;
                    }
                    NavItem(ref h, p, i == current, BadgeOf(badges, p, info, caller));
                }
            h.Open(Tag.A); h.Class("nav-item"u8); h.Set(Attr.Href, Profile.AccountAt);
            Icon.WriteSmall(ref h, Ic.Shield);
            h.Open(Tag.Span); h.Text(caller.Name); h.Close(Tag.Span);
            h.Close(Tag.A);
            h.Close(Tag.Nav);
        }
    }

    private static readonly Attr DataKeep = Attr.Data("keep"), DataBadgeOf = Attr.Data("badge-of");

    /// <summary>The app's bar, hidden until its own script shows it: the one element a soft page change keeps alive (data-keep), with the scripts that measure it and change the page.</summary>
    private static void WriteFrameBar(ref Html h, IComponent? bar)
    {
        if (bar is null) return;
        h.Use("c/FrameBar.css"); h.Use("c/FrameBar.js"); h.Use("c/SoftNav.js");
        h.Open(Tag.Div); h.Class("frame-bar"u8); h.Set(DataKeep, "frame"); h.Set(Attr.Hidden, "");
        h.Open(Tag.BFrameBar); bar.Write(ref h); h.Close(Tag.BFrameBar);
        h.Open(Tag.BSoftNav); h.Set(Attr.Hidden, ""); h.Close(Tag.BSoftNav);
        h.Close(Tag.Div);
    }

    /// <summary>What a calm phone bar leaves to the person's menu: the foot place (the settings) and the administration, each only for whom it is there.</summary>
    private static List<(string Href, string Icon, string TextKey)> PhoneLines(ShellInfo info, RequestScope scope)
    {
        var lines = new List<(string, string, string)>(2);
        foreach (var p in info.Places) if (p.Foot && !p.MenuOnly && !p.IsArea && Visible(scope, p)) { lines.Add((p.Path, p.Icon, p.TextKey)); break; }
        if (HasAdmin(info, scope)) lines.Add((AdministrationPath, "shield", "shell.admin"));
        return lines;
    }

    /// <summary>On a phone the administration and the settings are no places of the bottom bar (decision 1028): they are lines of the profile's menu, each only for whom it is there, with the red number that hangs on it.</summary>
    private static List<(string Href, string Icon, string TextKey, MenuBadge Badge)> MenuLines(ShellInfo info, RequestScope scope, Caller caller, string path, List<(string Path, MenuBadge Badge)>? badges)
    {
        var lines = new List<(string, string, string, MenuBadge)>(2);
        if (HasAdmin(info, scope)) lines.Add((SideHead(info, scope, path)?.AdminHref ?? AdministrationPath, Ic.ShieldUser, "shell.admin", Alarm(info, scope.Allows, caller, badges, administration: true)));
        foreach (var p in info.Places)
            if (p.Foot && !p.MenuOnly && !p.IsArea && Visible(scope, p)) { lines.Add((p.Path, p.Icon, p.TextKey, Alarm(info, scope.Allows, caller, badges, administration: false))); break; }
        return lines;
    }

    // what hangs on the administration (its areas) or on the settings (the foot place and their areas) as ONE red number or "!": quiet and other tones are good to know and stay out
    private static MenuBadge Alarm(ShellInfo info, Func<string, bool> allows, Caller caller, List<(string Path, MenuBadge Badge)>? badges, bool administration)
    {
        var sum = 0;
        var mark = false;
        foreach (var p in info.Places)
        {
            if (!OfAlarm(p, administration) || !Visible(allows, caller, p)) continue;
            var badge = BadgeOf(badges, p, info, caller);
            if (badge.Tone != MenuBadgeTone.Alert) continue;
            mark |= badge.IsMark;
            sum += badge.Count;
        }
        return sum > 0 ? MenuBadge.Of(sum) : mark ? MenuBadge.Mark : MenuBadge.None;
    }

    /// <summary>Whether what hangs on this place is part of the one sum of the administration or of the settings.</summary>
    private static bool OfAlarm(Place p, bool administration) => administration ? p.IsArea && p.IsAdminArea : p.IsArea && !p.IsAdminArea || p.Foot && !p.MenuOnly && !p.IsArea;

    private static MenuBadge Both(MenuBadge a, MenuBadge b) => a.Count + b.Count > 0 ? MenuBadge.Of(a.Count + b.Count) : a.IsMark || b.IsMark ? MenuBadge.Mark : MenuBadge.None;

    private static void PopoverOf(ref Html h, ShellInfo info, Caller caller, string next, List<(string Href, string Icon, string TextKey)>? phone = null, MenuItem[]? page = null, List<(string Href, string Icon, string TextKey, MenuBadge Badge)>? bar = null)
    {
        var role = info.RoleName?.Invoke(caller.Role, h.Texts.Language) ?? "";
        Profile.Popover(ref h, caller.Name, role, caller.Theme, ProfileState.Of(info, caller), RequestChecks.LocalOrNull(next.Split('?')[0]) ?? "/", phone, page, bar);       // the path alone: nothing of the query is written back into the page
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
            Icon.WriteSmall(ref h, p.Icon);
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
        AccountKey.Write(ref h, "menu-item"u8, "grow"u8);
        Form.Begin(ref h, "/sign-out", "");
        h.Open(Tag.Button); h.Class("menu-item"u8); h.Set(Attr.Type, "submit"); h.Set(Attr.Role, "menuitem");
        Icon.WriteSmall(ref h, Ic.Logout);
        h.Open(Tag.Span); h.Class("grow"u8); h.T("shell.sign_out"); h.Close(Tag.Span);
        h.Close(Tag.Button);
        h.Close(Tag.Form);
        h.Close(Tag.Div);
    }

    /// <summary>The administration as an icon of the top bar frame (it has no side list and no bottom bar), for whoever may open an area of it.</summary>
    private static void AdminGear(ref Html h, bool current)
    {
        h.Open(Tag.A); h.Class("btn"u8); h.Class("ghost"u8); h.Class("icon-only"u8); h.Class("top-gear"u8);
        h.Set(Attr.Href, AdministrationPath); h.AttrT(Attr.AriaLabel, "shell.admin"); h.AttrT(Attr.Title, "shell.admin");
        if (current) h.Set(Attr.AriaCurrent, "page");
        Icon.WriteSmall(ref h, Ic.ShieldUser);
        h.Close(Tag.A);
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
        Icon.WriteSmall(ref h, icon);
        h.Open(Tag.Span); h.Class("grow"u8); h.T(textKey); h.Close(Tag.Span);
        if (on) Icon.WriteSmall(ref h, Ic.Check);
        h.Close(Tag.Button);
        h.Close(Tag.Form);
    }
}

/// <summary>What the frame knows of a page's content before it writes it (the parts standing directly in the page; one nested deeper is still found by the stylesheet's <c>:has()</c>).</summary>
[Flags]
internal enum PageMarks { None = 0, Panel = 1, Search = 2, SplitTitle = 4, KeepsTitle = 8, Tray = 16, HeadTabs = 32, SplitLine = 64, MenuPage = 128 }

/// <summary>A part that says which <see cref="PageMarks"/> it brings.</summary>
internal interface IMarksFrame { PageMarks Marks { get; } }
