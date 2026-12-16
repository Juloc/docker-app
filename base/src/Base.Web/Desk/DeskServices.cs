using System.Text.Json;
using Base.Core;
using Base.Service;
using Base.Ui;
using Base.Web.Settings;

namespace Base.Web.Desk;

/// <summary>
/// The app has a desk (decision 389): the person's layout of the desktop is kept at the account as settings of the person (<see cref="DeskRules"/>). Allowed only together with <see cref="BaseAppOptions.Connect"/> (the desk shows
/// the apps that are connected to this one); the start fails otherwise. Without it there is no desk setting and no door.
/// </summary>
public sealed record DeskOptions
{
    /// <summary>
    /// The origins of the programs the desktop may show in a window (SEC-02, decision 390): all the apps the host knows, also foreign ones it finds (a program in a container). Held by the host, read when a desktop page is written
    /// (<see cref="Base.Ui.DeskFrames"/>); each origin must be https (http only for this machine) in origin form, or it is dropped. A program that refuses to be framed must not be listed: it opens in its own tab. None: no window shows a program.
    /// </summary>
    public Func<IReadOnlyList<string>>? AppOrigins { get; init; }

    /// <summary>
    /// The apps the host knows for this person (decision 398): what the search source <c>apps</c> looks through. The icon is a path of this server. None: that source finds nothing. Held by the host, asked once per search.
    /// </summary>
    public Func<Caller, IReadOnlyList<AppEntry>>? Apps { get; init; }

    /// <summary>
    /// The real icons of the apps the host lists (decision 414): given an app id, where the app lives and how to draw its icon when its own picture cannot be had; null for an id the host does not know (the door answers 404). Held by the host, never from a request.
    /// With it the base maps <see cref="DeskPaths.IconPattern"/>, and the host puts <see cref="DeskPaths.Icon"/> into <see cref="AppEntry.IconHref"/>. None: no door.
    /// </summary>
    public Func<string, ForeignAppIcon?>? AppIcons { get; init; }

    /// <summary>
    /// The host is also the sign-in centre of the apps in its windows (decision 464): an app's frame goes to this server's own <c>/oidc/authorize</c> (which answers <c>frame-ancestors 'self'</c>), so the desktop page lists <c>'self'</c> next to the app origins in
    /// <c>frame-src</c>. The base has no sign-in centre of its own to read this from, so the host says it. Default false: only the app origins (and <c>'self'</c> for an own widget). Nothing else about framing changes; the desktop page is still never framed.
    /// </summary>
    public bool FramesOwnSignIn { get; init; }

    /// <summary>
    /// The places of this app (its own pages: the settings, the store, the people) open as windows of its desk (decisions 502 and 503; the owner's pattern D2): the pages that are not the desk itself, a door, a never-framed page or another workspace
    /// answer <c>frame-ancestors 'self'</c> (so only this origin frames them), the desktop page may frame its own server (<c>frame-src 'self'</c>), and a visit that navigates to such a page from the address bar (<c>Sec-Fetch-Dest: document</c>) of a signed-in person
    /// leads to the desk with that window open (<c>?open=</c>, a path of this server only). The desktop page itself is never framed. Default false: nothing changes.
    /// </summary>
    public bool OwnPlaces { get; init; }
}

/// <summary>Where an app lives and how to draw its icon when its own cannot be had (<see cref="DeskOptions.AppIcons"/>).</summary>
/// <param name="Origin">scheme://host[:port] of the app as the host holds it; an internal address (http://todo.example:8080) is fine, it is never taken from a request.</param>
/// <param name="Icon">The name of an icon of the base's icon file: the symbol of the app's themed icon on the desk (KIT-04) and the drawn fallback of the PNG door; an unknown name counts as none (the desk then asks the app's manifest, else shows the letter).</param>
/// <param name="AccentHue">The hue of the app for the drawn fallback; none draws a neutral grey.</param>
public sealed record ForeignAppIcon(string Origin, string? Icon = null, int? AccentHue = null);

/// <summary>The addresses of the desk that a host app names (the pages of the desk are the base's own).</summary>
public static class DeskPaths
{
    /// <summary>The search page of the desk (exists only with <see cref="BaseAppOptions.Desk"/>).</summary>
    public const string Search = "/desk/search";

    /// <summary>The route of the icon door: GET, the session (<see cref="DeskOptions.AppIcons"/>).</summary>
    public const string IconPattern = "/desk/icons/{id}.png";

    /// <summary>The address of an app's icon on THIS server, for <see cref="AppEntry.IconHref"/> (SEC-02: images only from self). The id is lower-case letters, digits and dashes, up to 64.</summary>
    public static string Icon(string appId) => IsIconId(appId) ? "/desk/icons/" + appId + ".png" : throw new ArgumentException("An app id is a-z, 0-9 and dash, up to 64 characters.", nameof(appId));

    internal static bool IsIconId(string id) => id.Length is > 0 and <= 64 && id.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-');
}

/// <summary>Marks a service that exists only for an app that sets <see cref="BaseAppOptions.Desk"/>: its address is not mapped otherwise.</summary>
[AttributeUsage(AttributeTargets.Class)]
internal sealed class OnlyWithDeskAttribute : Attribute;

internal static class DeskServices
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>The desk of the stored settings (as <c>PersonAsync</c> gives them, only the declared keys): a value that no rule accepts any more is dropped, the dock falls back to the bottom.</summary>
    internal static DeskState Read(SettingRules rules, IReadOnlyDictionary<string, string> stored, string? device = null)
    {
        // the windows are the device's own (decision 391): the value is a map of device marks, only this device's entry is read
        IReadOnlyList<DeskWindow> Windows()
        {
            if (device is null || !stored.TryGetValue(DeskRules.Windows, out var json) || rules.Find(SettingScope.Person, DeskRules.Windows) is not { } rule) return [];
            try
            {
                using var doc = JsonDocument.Parse(json);
                if (rule.Normalize(doc.RootElement.Clone()) is not { } ok) return [];
                using var norm = JsonDocument.Parse(ok);
                return DeskRules.WindowsOf(norm.RootElement, device);
            }
            catch (JsonException) { return []; }
        }

        // the cells of the wall's icons are the device's own too (decision 737)
        IReadOnlyList<DeskIcon> Icons()
        {
            if (device is null || !stored.TryGetValue(DeskRules.Icons, out var json) || rules.Find(SettingScope.Person, DeskRules.Icons) is not { } rule) return [];
            try
            {
                using var doc = JsonDocument.Parse(json);
                if (rule.Normalize(doc.RootElement.Clone()) is not { } ok) return [];
                using var norm = JsonDocument.Parse(ok);
                return DeskRules.IconsOf(norm.RootElement, device);
            }
            catch (JsonException) { return []; }
        }

        List<T> List<T>(string key)
        {
            if (!stored.TryGetValue(key, out var json) || rules.Find(SettingScope.Person, key) is not { } rule) return [];
            try
            {
                using var doc = JsonDocument.Parse(json);
                return rule.Normalize(doc.RootElement.Clone()) is { } ok ? JsonSerializer.Deserialize<List<T>>(ok, Json) ?? [] : [];
            }
            catch (JsonException) { return []; }
        }

        var dock = DeskState.DefaultDock;
        if (stored.TryGetValue(DeskRules.Dock, out var d))
            try { if (JsonSerializer.Deserialize<string>(d, Json) is { } side && DeskRules.DockSides.Contains(side)) dock = side; } catch (JsonException) { }
        return new DeskState(dock, List<string>(DeskRules.Pinned), List<string>(DeskRules.Favourites), List<DeskFolder>(DeskRules.Folders), List<DeskWidget>(DeskRules.Widgets), Windows(), List<string>(DeskRules.Sources), stored.TryGetValue(DeskRules.Arranged, out var arranged) && arranged.Trim() == "true", Icons(), stored.ContainsKey(DeskRules.Known) ? List<string>(DeskRules.Known) : null);
    }
}

/// <summary>The person's desk, in one statement on the request's read connection. Any signed-in person; the statement names the caller (DATA-03).</summary>
[NoTool("the desk is the person's own screen, not a thing for an AI to read")]
[OnlyWithDesk]
public sealed class ReadDesk(SettingRules rules) : Service<None, DeskState>
{
    public override ServiceInfo Info => new(Op.Read, Permissions.Session);

    protected override async ValueTask<Result<DeskState>> Run(Call<None> c) =>
        DeskServices.Read(rules, await c.Sql.PersonAsync(rules, c.UserId, c.Ct), c.Client.Device);
}

/// <summary>
/// One change of the desk. <see cref="Kind"/> is <c>pin</c> and <c>favourite</c> (<see cref="Value"/> is the app, <see cref="On"/> says add or take away), <c>dock</c> (<see cref="Value"/> is the side), <c>folder</c> (the folder
/// <see cref="Name"/> holds exactly <see cref="Apps"/>, <see cref="Was"/> is the name it had before when it is renamed; none: the folder is gone), <c>widget</c> (<see cref="Value"/> is the app, <see cref="Widget"/> and <see cref="Size"/> the widget; <see cref="On"/> adds or takes away),
/// <c>folders</c> (all folders at once, <see cref="Folders"/>: the script's drag and drop), <c>order</c> (the favourites in the order of <see cref="Apps"/>; no app is added by it),
/// <c>home</c> (the phone's home screen, decision 469: <see cref="Value"/> is the app, <see cref="Name"/> where it goes, see <see cref="HomeArrange"/>, at <see cref="At"/> of the list the person saw, <see cref="Apps"/> the favourites and <see cref="Pins"/> the dock as shown),
/// <c>icons</c> (the cells of the wall's icons on THIS device, <see cref="Icons"/>: all at once, each inside the grid, none twice, only apps the host knows, decision 737),
/// <c>windows</c> (the whole layout of THIS device, <see cref="Windows"/>; the device is the one whose mark the request's cookie carries, never a field of the input) and <c>sources</c> (the switched-on sources, <see cref="Apps"/>). There is no person in it: it is always the caller's own desk.
/// </summary>
public sealed record DeskChange(string Kind, string? Value = null, bool On = true, string? Name = null, IReadOnlyList<string>? Apps = null, IReadOnlyList<DeskWindow>? Windows = null, string? Widget = null, string? Size = null, string? Was = null, IReadOnlyList<DeskFolder>? Folders = null, int? At = null, IReadOnlyList<string>? Pins = null, IReadOnlyList<DeskIcon>? Icons = null)
{
    public static readonly string[] Kinds = ["pin", "favourite", "folder", "folders", "order", "home", "dock", "windows", "icons", "widget", "widget_move", "widgets", "sources"];

    /// <summary>The change a form without script posts: the fields <c>kind</c>, <c>value</c>, <c>name</c>, <c>widget</c>, <c>size</c>, <c>apps</c> (one or more), <c>was</c> (the name a folder had) and <c>on</c> (<c>0</c> takes away; anything else adds); a folder form with <c>delete=1</c> sends no apps, so its folder is gone. The windows and all the folders at once are the script's.</summary>
    public static DeskChange FromForm(FormData form) =>
        new(form.Get("kind"), Blank(form.Get("value")), form.Get("on") != "0", Blank(form.Get("name")), form.Get("delete") == "1" ? [] : form.GetAll("apps"), null, Blank(form.Get("widget")), Blank(form.Get("size")), Blank(form.Get("was")), null, int.TryParse(form.Get("at"), out var at) ? at : null, form.GetAll("pins") is { Count: > 0 } pins ? pins : null);

    private static string? Blank(string s) => s.Length == 0 ? null : s;
}

/// <summary>
/// Changes the caller's desk: one setting, read and written inside the write's transaction (AUTH-12), checked by the rule of its key like every setting (OPS-03). The statements take the caller's id, never an input (DATA-03): a person writes
/// only their own row. The script posts to <c>/api/desk</c> with the header <c>X-Base</c> and this origin; a page without script posts a form to the same service (<see cref="DeskChange.FromForm"/>).
/// </summary>
[NoTool("the desk is arranged by the person on the desktop")]
[OnlyWithDesk]
[ServiceEndpoint("POST", "/api/desk")]
public sealed class ChangeDesk(SettingRules rules, BaseAppOptions options) : Service<DeskChange, None>
{
    public override ServiceInfo Info => new(Op.Write, Permissions.Session);

    protected override Error? Validate(DeskChange i)
    {
        var v = new Validator();
        if (!DeskChange.Kinds.Contains(i.Kind)) { v.Fail("kind", Validator.NotValid); return v.Error; }
        switch (i.Kind)
        {
            case "pin" or "favourite": if (!DeskRules.IsId(i.Value)) v.Fail("value", Validator.NotValid); break;
            case "dock": if (i.Value is null || !DeskRules.DockSides.Contains(i.Value)) v.Fail("value", Validator.NotValid); break;
            case "folder":
                v.OptionalText("name", i.Name, DeskRules.MaxFolderName);
                if (string.IsNullOrWhiteSpace(i.Name)) v.Fail("name", Validator.Required);
                v.OptionalText("was", i.Was, DeskRules.MaxFolderName);
                break;
            case "icons":
                if (i.Icons is null || i.Icons.Count > DeskRules.MaxFavourites) { v.Fail("icons", Validator.NotValid); break; }
                if (i.Icons.Any(x => x is null || !DeskRules.IsId(x.App) || x.Col < 0 || x.Col >= DeskRules.IconCols || x.Row < 0 || x.Row >= DeskRules.IconRows)
                    || i.Icons.Select(x => x.App).Distinct().Count() != i.Icons.Count
                    || i.Icons.Select(x => (x.Col, x.Row)).Distinct().Count() != i.Icons.Count) v.Fail("icons", Validator.NotValid);
                break;
            case "folders": if (i.Folders is null) v.Fail("folders", Validator.Required); break;
            case "home":
                if (!DeskRules.IsId(i.Value)) v.Fail("value", Validator.NotValid);
                if (i.Name is null || !HomeArrange.Targets.Contains(i.Name)) v.Fail("name", Validator.NotValid);
                if (i.At is < 0 or > DeskRules.MaxFavourites) v.Fail("at", Validator.NotValid);
                if (i.Apps is not null && (i.Apps.Count > DeskRules.MaxFavourites || !i.Apps.All(a => DeskRules.IsId(a)))) v.Fail("apps", Validator.NotValid);
                if (i.Pins is not null && (i.Pins.Count > DeskRules.MaxPinned || !i.Pins.All(a => DeskRules.IsId(a)))) v.Fail("pins", Validator.NotValid);
                break;
            case "order": if (i.Apps is null) v.Fail("apps", Validator.Required); break;
            case "widget_move":
                if (!DeskRules.IsId(i.Value)) v.Fail("value", Validator.NotValid);
                if (!DeskRules.IsId(i.Widget)) v.Fail("widget", Validator.NotValid);
                if (i.Name is not ("earlier" or "later")) v.Fail("name", Validator.NotValid);
                break;
            case "widgets": if (i.Apps is null) v.Fail("apps", Validator.Required); break;
            case "widget":
                if (!DeskRules.IsId(i.Value)) v.Fail("value", Validator.NotValid);
                if (!DeskRules.IsId(i.Widget)) v.Fail("widget", Validator.NotValid);
                if (i.On && (i.Size is null || !DeskRules.WidgetSizes.Contains(i.Size))) v.Fail("size", Validator.NotValid);
                break;
        }
        return v.Error;
    }

    protected override async ValueTask<Result<None>> Run(Call<DeskChange> c)
    {
        var i = c.In;
        if (i.Kind is "windows" or "icons" && c.Client.Device is null)
        {
            var v = new Validator();
            v.Fail("device", Validator.Required);                         // no mark, no device to keep a layout for: the desktop page sets it before it shows
            return v.Error!;
        }
        if (i.Kind == "icons" && options.Desk?.Apps?.Invoke(c.Caller) is { } known && i.Icons!.Any(x => !known.Any(a => a.Id == x.App)))
        {
            var v = new Validator();
            v.Fail("icons", Validator.NotValid);                         // an app the host does not know has no place on the wall
            return v.Error!;
        }
        await Settle(c);
        if (i.Kind == "home") return await Home(c);
        if (i.Kind is "folder" or "folders") return await Folders(c);
        (string Key, object Value) change = i.Kind switch
        {
            "pin" => (DeskRules.Pinned, Toggle([.. (await Current(c, DeskRules.Pinned)).Pinned], i.Value!, i.On)),
            "favourite" => (DeskRules.Favourites, Toggle([.. (await Current(c, DeskRules.Favourites)).Favourites], i.Value!, i.On)),
            "dock" => (DeskRules.Dock, i.Value!),
            "sources" => (DeskRules.Sources, i.Apps ?? []),
            "windows" => (DeskRules.Windows, DeskRules.WithLayout(await Raw(c, DeskRules.Windows), c.Client.Device!, i.Windows ?? [])),
            "icons" => (DeskRules.Icons, DeskRules.WithIcons(await Raw(c, DeskRules.Icons), c.Client.Device!, i.Icons!)),
            "order" => (DeskRules.Favourites, Ordered((await Current(c, DeskRules.Favourites)).Favourites, i.Apps!)),
            "widgets" => (DeskRules.Widgets, Reordered([.. (await Current(c, DeskRules.Widgets)).Widgets], i.Apps!)),
            "widget_move" => (DeskRules.Widgets, Moved([.. (await Current(c, DeskRules.Widgets)).Widgets], i)),
            _ => (DeskRules.Widgets, Widgets([.. (await Current(c, DeskRules.Widgets)).Widgets], i)),
        };
        var (key, value) = change;
        // the rule decides what is stored; a value over a limit is refused here and nothing is written
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(value, DeskServices.Json));
        if (rules.Find(SettingScope.Person, key)!.Normalize(doc.RootElement.Clone()) is not { } stored)
        {
            var v = new Validator();
            v.Fail("value", Validator.OutOfRange);
            return v.Error!;
        }
        var (keys, values) = WithKnown(c, [key], [stored]);
        await c.Tx.ExecAsync(SettingsStore.UpsertManySql, c.Ct, c.UserId, keys, values);
        return new None();
    }

    /// <summary>
    /// Before a change: an app that is new to the person and shown at the end of their arranged grid becomes a favourite for good (decision 773), so saving anything else never makes it vanish and removing it afterwards works like for any icon.
    /// Nothing happens for a desk without Known (none counts as new) or one that shows every app anyway.
    /// </summary>
    private async ValueTask Settle(Call<DeskChange> c)
    {
        if (options.Desk?.Apps?.Invoke(c.Caller) is not { } apps) return;
        var favourites = (await Current(c, DeskRules.Favourites)).Favourites;
        if (favourites.Count == 0 && !(await Current(c, DeskRules.Arranged)).Arranged) return;
        var folders = (await Current(c, DeskRules.Folders)).Folders;
        var inFolder = folders.Where(f => f.Apps.Count >= 2).SelectMany(f => f.Apps).ToHashSet(StringComparer.Ordinal);
        // no Known stored (a desk from before): the favourites, the apps of folders and the pinned ones count as known
        var known = (await Current(c, DeskRules.Known)).Known ?? [.. favourites, .. folders.SelectMany(f => f.Apps), .. (await Current(c, DeskRules.Pinned)).Pinned];
        var added = apps.Select(a => a.Id).Distinct(StringComparer.Ordinal).Where(id => DeskRules.IsId(id) && !known.Contains(id) && !inFolder.Contains(id) && !favourites.Contains(id)).ToList();
        if (added.Count == 0) return;
        var after = favourites.Concat(added).Take(DeskRules.MaxFavourites).ToList();
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(after, DeskServices.Json));
        if (rules.Find(SettingScope.Person, DeskRules.Favourites)!.Normalize(doc.RootElement.Clone()) is not { } stored) return;
        await c.Tx.ExecAsync(SettingsStore.UpsertManySql, c.Ct, c.UserId, new[] { DeskRules.Favourites }, new[] { stored });
        return;
    }

    /// <summary>Every save of the desk also keeps the apps the person has now as known, so an icon they removed stays removed and only an app that comes later is new to them (decision 773). The host knows no apps: nothing is added.</summary>
    private (string[] Keys, string[] Values) WithKnown(Call<DeskChange> c, string[] keys, string[] values)
    {
        if (options.Desk?.Apps?.Invoke(c.Caller) is not { } apps) return (keys, values);
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(apps.Select(a => a.Id).Where(DeskRules.IsId).Distinct(StringComparer.Ordinal).Take(DeskRules.MaxKnown).ToList(), DeskServices.Json));
        if (rules.Find(SettingScope.Person, DeskRules.Known)!.Normalize(doc.RootElement.Clone()) is not { } known) return (keys, values);
        return ([.. keys.Where(k => k != DeskRules.Known), DeskRules.Known], [.. values.Where((_, n) => keys[n] != DeskRules.Known), known]);
    }

    /// <summary>Normalizes each value by the rule of its key and stores them all in one write; nothing is written when one is refused.</summary>
    private async ValueTask<Result<None>> Store(Call<DeskChange> c, params (string Key, object Value)[] changes)
    {
        var stored = new List<string>(changes.Length);
        foreach (var (key, value) in changes)
        {
            using var doc = JsonDocument.Parse(JsonSerializer.Serialize(value, DeskServices.Json));
            if (rules.Find(SettingScope.Person, key)!.Normalize(doc.RootElement.Clone()) is not { } one)
            {
                var v = new Validator();
                v.Fail("value", Validator.OutOfRange);
                return v.Error!;
            }
            stored.Add(one);
        }
        var (keys, values) = WithKnown(c, [.. changes.Select(x => x.Key)], [.. stored]);
        await c.Tx.ExecAsync(SettingsStore.UpsertManySql, c.Ct, c.UserId, keys, values);
        return new None();
    }

    /// <summary>The home screen of a phone (decision 469): the favourites, the pinned apps and the mark "arranged" change together, each checked by the rule of its key.</summary>
    private async ValueTask<Result<None>> Home(Call<DeskChange> c)
    {
        var i = c.In;
        var favourites = (await Current(c, DeskRules.Favourites)).Favourites;
        var pinned = (await Current(c, DeskRules.Pinned)).Pinned;
        var arranged = (await Current(c, DeskRules.Arranged)).Arranged;
        var (fav, pins) = HomeArrange.Apply(favourites, pinned, arranged, i.Apps ?? [], i.Pins ?? [], i.Value!, i.Name!, i.At ?? int.MaxValue);
        return await Store(c, (DeskRules.Favourites, fav), (DeskRules.Pinned, pins), (DeskRules.Arranged, true));
    }

    /// <summary>
    /// The folders change (kinds <c>folder</c> and <c>folders</c>). An app that was in a folder on the home screen and is in none now (a folder dissolved, an app taken out) would be on no screen, so it goes back to the favourites, at the end
    /// (decision 469); a desk that has not been arranged and has no favourites shows every app anyway, so nothing is added there.
    /// </summary>
    private async ValueTask<Result<None>> Folders(Call<DeskChange> c)
    {
        var i = c.In;
        var before = (await Current(c, DeskRules.Folders)).Folders;
        var after = i.Kind == "folder" ? Tidy(Folder([.. before], i)) : Tidy([.. i.Folders!]);
        var kept = new HashSet<string>(after.SelectMany(f => f.Apps), StringComparer.Ordinal);
        var orphans = before.Where(f => f.Apps.Count >= 2).SelectMany(f => f.Apps).Distinct().Where(a => !kept.Contains(a)).ToList();
        if (orphans.Count == 0) return await Store(c, (DeskRules.Folders, after));
        var favourites = (await Current(c, DeskRules.Favourites)).Favourites;
        var arranged = (await Current(c, DeskRules.Arranged)).Arranged;
        if (favourites.Count == 0 && !arranged) return await Store(c, (DeskRules.Folders, after));
        return await Store(c, (DeskRules.Folders, after), (DeskRules.Favourites, favourites.Concat(orphans.Where(a => !favourites.Contains(a))).ToList()));
    }

    /// <summary>The desk as one key of it is stored now, read inside the transaction and locked (a second change of the same person waits); a value no rule accepts any more counts as empty.</summary>
    private async ValueTask<DeskState> Current(Call<DeskChange> c, string key)
    {
        var rows = await c.Tx.QueryAsync("select value::text from user_settings where user_id = $1 and key = $2 for update", r => r.GetString(0), c.Ct, c.UserId, key);
        return DeskServices.Read(rules, rows.Count == 0 ? new Dictionary<string, string>() : new Dictionary<string, string> { [key] = rows[0] });
    }

    /// <summary>The stored value of one key as the transaction sees it, locked; null when there is none or it is no JSON.</summary>
    private static async ValueTask<JsonElement?> Raw(Call<DeskChange> c, string key)
    {
        var rows = await c.Tx.QueryAsync("select value::text from user_settings where user_id = $1 and key = $2 for update", r => r.GetString(0), c.Ct, c.UserId, key);
        if (rows.Count == 0) return null;
        try { using var doc = JsonDocument.Parse(rows[0]); return doc.RootElement.Clone(); }
        catch (JsonException) { return null; }
    }

    private static List<string> Toggle(List<string> list, string id, bool on)
    {
        list.Remove(id);
        if (on) list.Add(id);
        return list;
    }

    /// <summary>The folder <see cref="DeskChange.Name"/> holds exactly <see cref="DeskChange.Apps"/> (a rename keeps its place; none: it is gone); an app that joins it leaves the folder it was in.</summary>
    private static List<DeskFolder> Folder(List<DeskFolder> list, DeskChange i)
    {
        var name = i.Name!.Trim();
        var was = i.Was?.Trim() is { Length: > 0 } w ? w : name;
        var at = list.FindIndex(f => AppSearch.Fold(f.Name) == AppSearch.Fold(was));
        list.RemoveAll(f => AppSearch.Fold(f.Name) == AppSearch.Fold(was) || AppSearch.Fold(f.Name) == AppSearch.Fold(name));
        var apps = (i.Apps ?? []).Distinct().ToList();
        if (apps.Count == 0) return list;
        list = [.. list.Select(f => new DeskFolder(f.Name, [.. f.Apps.Where(a => !apps.Contains(a))]))];
        list.Insert(at < 0 ? list.Count : Math.Min(at, list.Count), new DeskFolder(name, apps));
        return list;
    }

    /// <summary>What a person may leave in the folders (decision 392): an app in the first folder that names it only, and a folder of fewer than two apps is no folder, it dissolves.</summary>
    private static List<DeskFolder> Tidy(List<DeskFolder> folders)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var tidy = new List<DeskFolder>();
        foreach (var f in folders)
        {
            var apps = f.Apps?.Where(seen.Add).ToList() ?? [];
            if (apps.Count >= 2) tidy.Add(new DeskFolder((f.Name ?? "").Trim(), apps));
        }
        return tidy;
    }

    /// <summary>The favourites in the order the person gave: only apps that already are favourites count, one that the order leaves out stays at the end.</summary>
    private static List<string> Ordered(IReadOnlyList<string> current, IReadOnlyList<string> order)
    {
        var list = order.Where(current.Contains).Distinct().ToList();
        list.AddRange(current.Where(a => !list.Contains(a)));
        return list;
    }

    /// <summary>A widget is added at the end; one that is there changes its size where it stands (decision 402); <c>on=0</c> takes it away.</summary>
    private static List<DeskWidget> Widgets(List<DeskWidget> list, DeskChange i)
    {
        var at = list.FindIndex(w => w.App == i.Value && w.Widget == i.Widget);
        if (!i.On) { if (at >= 0) list.RemoveAt(at); return list; }
        var made = new DeskWidget(i.Value!, i.Widget!, i.Size!);
        if (at >= 0) list[at] = made; else list.Add(made);
        return list;
    }

    /// <summary>One step earlier or later; at an end nothing happens, and a widget that is not there changes nothing.</summary>
    private static List<DeskWidget> Moved(List<DeskWidget> list, DeskChange i)
    {
        var at = list.FindIndex(w => w.App == i.Value && w.Widget == i.Widget);
        var to = i.Name == "earlier" ? at - 1 : at + 1;
        if (at < 0 || to < 0 || to >= list.Count) return list;
        (list[at], list[to]) = (list[to], list[at]);
        return list;
    }

    /// <summary>The order the script sends (<c>app/widget</c> each): the ones named in that order, then the ones it left out as they were; a name that is no widget of the person is ignored, and none is added.</summary>
    private static List<DeskWidget> Reordered(List<DeskWidget> list, IReadOnlyList<string> keys)
    {
        var result = new List<DeskWidget>(list.Count);
        foreach (var key in keys)
        {
            var at = list.FindIndex(w => w.App + "/" + w.Widget == key);
            if (at >= 0) { result.Add(list[at]); list.RemoveAt(at); }
        }
        result.AddRange(list);
        return result;
    }
}
