using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Base.Service;
using Base.Ui;
using Base.Web.Settings;

namespace Base.Web.Desk;

/// <summary>
/// The settings of a person's desk (decision 389, OPS-03): the side of the dock, the pinned apps, the favourites, the folders, the widgets, the windows and the switched-on search sources. They follow the PERSON (stored at the account, so a second
/// device shows the same desk), except the windows: the value of <c>desk.windows</c> is a list of the layouts of the devices, each <c>{device, windows}</c> with the mark of its device (<see cref="DeviceMark"/>), the one written to last at the end (decision 391; a list because the database's jsonb keeps no order of the keys of an object), so each device keeps its own open windows and their places. Registered only for an app that sets <see cref="BaseAppOptions.Desk"/>. Each rule checks and writes a value anew: unknown fields fall away,
/// counts and lengths are limited, an id has a plain shape (it is checked for its shape only, the desk does not know which apps exist: the grid drops the ones nobody has).
/// </summary>
public static partial class DeskRules
{
    public const string Dock = "desk.dock", Pinned = "desk.pinned", Favourites = "desk.favourites", Folders = "desk.folders", Widgets = "desk.widgets", Windows = "desk.windows", Sources = "desk.sources", Arranged = "desk.arranged", Icons = "desk.icons", Known = "desk.known", Machines = "desk.machines";

    public const int MaxPinned = 20, MaxFavourites = 200, MaxFolders = 20, MaxFolderName = 40, MaxFolderApps = 24, MaxWidgets = 12, MaxWindows = 20, MaxDevices = 8, MaxSources = 20, MaxKnown = 400, MaxPages = 20, MaxHref = 500, IconCols = 32, IconRows = 24, MaxMachines = 20, MaxMachinePath = 300, MaxMachineName = 80;

    public static readonly string[] DockSides = ["bottom", "left", "right"];
    public static readonly string[] WidgetSizes = WidgetSize.All;
    public static readonly string[] WindowStates = [.. DeskWindow.States];

    /// <summary>An id of an app, a widget or a source: lower case, digits, dot, dash and underscore, 1 to 64 characters.</summary>
    [GeneratedRegex(@"^[a-z0-9][a-z0-9._-]{0,63}$")]
    private static partial Regex IdShape();

    public static bool IsId(string? s) => s is not null && IdShape().IsMatch(s);

    private static readonly JsonWriterOptions Plain = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>The eleven rules, all for a person.</summary>
    public static IReadOnlyList<SettingRule> All { get; } =
    [
        SettingRule.OneOf(Dock, SettingScope.Person, DockSides),
        new(Pinned, SettingScope.Person, v => IdList(v, MaxPinned)),
        new(Favourites, SettingScope.Person, v => IdList(v, MaxFavourites)),
        new(Folders, SettingScope.Person, NormalizeFolders),
        new(Widgets, SettingScope.Person, NormalizeWidgets),
        new(Windows, SettingScope.Person, NormalizeWindows),
        new(Sources, SettingScope.Person, v => IdList(v, MaxSources)),
        SettingRule.Bool(Arranged, SettingScope.Person),
        new(Icons, SettingScope.Person, NormalizeIcons),
        new(Known, SettingScope.Person, v => IdList(v, MaxKnown)),
        new(Machines, SettingScope.Person, NormalizeMachines),
    ];

    private static string Write(Action<Utf8JsonWriter> write)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms, Plain)) write(w);
        return System.Text.Encoding.UTF8.GetString(ms.ToArray());
    }

    /// <summary>A text without control characters, trimmed, of 1 to <paramref name="max"/> characters.</summary>
    private static string? Name(JsonElement e, string property, int max) =>
        e.TryGetProperty(property, out var p) && p.ValueKind == JsonValueKind.String && p.GetString()?.Trim() is { Length: > 0 } s && s.Length <= max && !s.Any(char.IsControl) ? s : null;

    private static string? Id(JsonElement e, string property) =>
        e.TryGetProperty(property, out var p) && p.ValueKind == JsonValueKind.String && p.GetString() is { } s && IsId(s) ? s : null;

    /// <summary>The ids of an array (at most <paramref name="max"/>, each of the shape of an id, none twice), or null.</summary>
    private static List<string>? Ids(JsonElement v, int max)
    {
        if (v.ValueKind != JsonValueKind.Array || v.GetArrayLength() > max) return null;
        var ids = new List<string>();
        foreach (var e in v.EnumerateArray())
            if (e.ValueKind != JsonValueKind.String || e.GetString() is not { } s || !IsId(s) || ids.Contains(s)) return null;
            else ids.Add(s);
        return ids;
    }

    private static string? IdList(JsonElement v, int max) =>
        Ids(v, max) is { } ids ? Write(w => { w.WriteStartArray(); foreach (var id in ids) w.WriteStringValue(id); w.WriteEndArray(); }) : null;

    /// <summary>The path of a pinned session inside its app: begins with one "/", no "//", backslash, space or control character (never an address of another server).</summary>
    private static bool PathOk(string? path) =>
        path is { Length: > 0 and <= MaxMachinePath } && path[0] == '/' && !path.Contains("//", StringComparison.Ordinal) && !path.Contains('\\') && !path.Any(c => char.IsControl(c) || char.IsWhiteSpace(c));

    /// <summary>Whether the pinned machines are right (decision 969): at most <see cref="MaxMachines"/>, each with an app id, a path of its own (<see cref="PathOk"/>), a name, one of ten colours, a label of at most two visible characters and a kind; no machine twice.</summary>
    internal static bool MachinesFit(IReadOnlyList<DeskMachine>? list) =>
        list is { Count: <= MaxMachines }
        && list.All(m => m is not null && IsId(m.App) && PathOk(m.Path) && m.Name is { Length: > 0 and <= MaxMachineName } && !m.Name.Any(char.IsControl) && m.Colour is >= 0 and <= 9
            && m.Label is { Length: > 0 } && ServerMark.CleanLabel(m.Label) == m.Label && DeskMachine.Kinds.Contains(m.Kind))
        && list.Select(m => (m.App, m.Path)).Distinct().Count() == list.Count;

    private static string? NormalizeMachines(JsonElement v)
    {
        if (v.ValueKind != JsonValueKind.Array || v.GetArrayLength() > MaxMachines) return null;
        List<DeskMachine>? list;
        try { list = v.Deserialize<List<DeskMachine>>(DeskServices.Json); }
        catch (JsonException) { return null; }
        return MachinesFit(list) ? JsonSerializer.Serialize(list, DeskServices.Json) : null;
    }

    private static string? NormalizeFolders(JsonElement v)
    {
        if (v.ValueKind != JsonValueKind.Array || v.GetArrayLength() > MaxFolders) return null;
        var folders = new List<(string Name, List<string> Apps)>();
        foreach (var e in v.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.Object || Name(e, "name", MaxFolderName) is not { } name) return null;
            if (!e.TryGetProperty("apps", out var apps) || Ids(apps, MaxFolderApps) is not { } ids) return null;
            if (folders.Any(f => AppSearch.Fold(f.Name) == AppSearch.Fold(name))) return null;           // two folders of one name are one too many
            if (folders.Any(f => f.Apps.Intersect(ids).Any())) return null;                              // an app is in one folder at most (decision 392)
            folders.Add((name, ids));
        }
        return Write(w =>
        {
            w.WriteStartArray();
            foreach (var (name, apps) in folders)
            {
                w.WriteStartObject(); w.WriteString("name", name);
                w.WriteStartArray("apps"); foreach (var a in apps) w.WriteStringValue(a); w.WriteEndArray();
                w.WriteEndObject();
            }
            w.WriteEndArray();
        });
    }

    private static string? NormalizeWidgets(JsonElement v)
    {
        if (v.ValueKind != JsonValueKind.Array || v.GetArrayLength() > MaxWidgets) return null;
        var list = new List<(string App, string Widget, string Size)>();
        foreach (var e in v.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.Object || Id(e, "app") is not { } app || Id(e, "widget") is not { } widget) return null;
            if (!e.TryGetProperty("size", out var size) || size.ValueKind != JsonValueKind.String || size.GetString() is not { } s || !WidgetSizes.Contains(s)) return null;
            list.Add((app, widget, s));
        }
        return Write(w =>
        {
            w.WriteStartArray();
            foreach (var (app, widget, size) in list) { w.WriteStartObject(); w.WriteString("app", app); w.WriteString("widget", widget); w.WriteString("size", size); w.WriteEndObject(); }
            w.WriteEndArray();
        });
    }

    /// <summary>The address in a window: a path of this server or the address of an app (http or https, a host, no user), never anything else (a script address, a path that leaves for another site).</summary>
    private static bool HrefOk(string href) =>
        href.Length <= MaxHref && !href.Any(char.IsControl)
        && (RequestChecks.IsLocalPath(href) || (Uri.TryCreate(href, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" && u.Host.Length > 0 && u.UserInfo.Length == 0));

    /// <summary>A fraction of the work area: any finite number, held inside 0 and 1 (a window cannot be written off the screen).</summary>
    private static double? Fraction(JsonElement e, string property) =>
        e.TryGetProperty(property, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetDouble(out var d) && double.IsFinite(d) ? Math.Clamp(d, 0, 1) : null;

    /// <summary>The windows of one layout (at most <see cref="MaxWindows"/>), or null when one is not a window.</summary>
    private static List<DeskWindow>? Layout(JsonElement v)
    {
        if (v.ValueKind != JsonValueKind.Array || v.GetArrayLength() > MaxWindows) return null;
        var list = new List<DeskWindow>();
        foreach (var e in v.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.Object || Id(e, "app") is not { } app) return null;
            if (!e.TryGetProperty("href", out var h) || h.ValueKind != JsonValueKind.String || h.GetString() is not { } href || !HrefOk(href)) return null;
            if (Fraction(e, "x") is not { } x || Fraction(e, "y") is not { } y || Fraction(e, "w") is not { } w || Fraction(e, "h") is not { } hh) return null;
            if (!e.TryGetProperty("state", out var st) || st.ValueKind != JsonValueKind.String || st.GetString() is not { } state || !WindowStates.Contains(state)) return null;
            var was = state == "min" && e.TryGetProperty("was", out var before) && before.ValueKind == JsonValueKind.String && before.GetString() is { } b && b is not ("min" or "normal") && WindowStates.Contains(b) ? b : null;
            list.Add(new DeskWindow(app, href, x, y, w, hh, state) { Was = was });
        }
        return list;
    }

    /// <summary>The layouts of a stored (or sent) value in the order they stand: the device mark and its windows, or null when the value is no list of layouts. More than <see cref="MaxDevices"/>: the first, the oldest, fall away.</summary>
    private static List<(string Device, List<DeskWindow> Windows)>? Layouts(JsonElement v)
    {
        if (v.ValueKind != JsonValueKind.Array) return null;
        var map = new List<(string Device, List<DeskWindow> Windows)>();
        foreach (var e in v.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty("device", out var d) || d.ValueKind != JsonValueKind.String || d.GetString() is not { } device || !DeviceMark.IsValid(device) || map.Any(m => m.Device == device)) return null;
            if (!e.TryGetProperty("windows", out var w) || Layout(w) is not { } windows) return null;
            map.Add((device, windows));
        }
        if (map.Count > MaxDevices) map.RemoveRange(0, map.Count - MaxDevices);
        return map;
    }

    private static string WriteLayouts(List<(string Device, List<DeskWindow> Windows)> map) => Write(w =>
    {
        w.WriteStartArray();
        foreach (var (device, windows) in map)
        {
            w.WriteStartObject(); w.WriteString("device", device);
            w.WriteStartArray("windows");
            foreach (var win in windows)
            {
                w.WriteStartObject(); w.WriteString("app", win.App); w.WriteString("href", win.Href);
                w.WriteNumber("x", win.X); w.WriteNumber("y", win.Y); w.WriteNumber("w", win.W); w.WriteNumber("h", win.H); w.WriteString("state", win.State); if (win.Was is { } was) w.WriteString("was", was);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        w.WriteEndArray();
    });

    private static string? NormalizeWindows(JsonElement v) => Layouts(v) is { } map ? WriteLayouts(map) : null;

    /// <summary>The windows of one device in a stored value (empty when the value is no list of layouts, the device is not in it or there is no device).</summary>
    internal static IReadOnlyList<DeskWindow> WindowsOf(JsonElement stored, string? device)
    {
        if (device is null || Layouts(stored) is not { } map) return [];
        foreach (var (d, windows) in map) if (d == device) return windows;
        return [];
    }

    /// <summary>
    /// The value to store when <paramref name="device"/> keeps <paramref name="windows"/>: the stored list (an old or broken value counts as empty) without that device, then the device at the end, so the one written to longest ago is the first
    /// and the one that falls away at <see cref="MaxDevices"/>. The rule of the key still checks the whole value.
    /// </summary>
    internal static JsonElement WithLayout(JsonElement? stored, string device, IEnumerable<DeskWindow> windows)
    {
        var map = (stored is { } s ? Layouts(s) : null) ?? [];
        map.RemoveAll(m => m.Device == device);
        map.Add((device, [.. windows]));
        using var doc = JsonDocument.Parse(WriteLayouts(map.Count > MaxDevices ? map[^MaxDevices..] : map));
        return doc.RootElement.Clone();
    }
}

public static partial class DeskRules
{
    /// <summary>
    /// The cells of the wall's icons (decision 737): a list of <c>{device, icons}</c> like the windows (each device keeps its own), each item <c>{app, col, row, widget?, w?, h?, page?}</c> (<see cref="IconsFit"/>). At most <see cref="MaxFavourites"/> icons and <see cref="MaxDevices"/> devices.
    /// </summary>
    private static List<DeskIcon>? IconList(JsonElement v)
    {
        if (v.ValueKind != JsonValueKind.Array || v.GetArrayLength() > MaxFavourites) return null;
        var list = new List<DeskIcon>();
        foreach (var e in v.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.Object || Id(e, "app") is not { } app) return null;
            if (!e.TryGetProperty("col", out var c) || !c.TryGetInt32(out var col)) return null;
            if (!e.TryGetProperty("row", out var r) || !r.TryGetInt32(out var row)) return null;
            string? widget = null;
            if (e.TryGetProperty("widget", out var wd) && wd.ValueKind != JsonValueKind.Null) { widget = Id(e, "widget"); if (widget is null) return null; }
            if (Int(e, "w", 1) is not { } w || Int(e, "h", 1) is not { } h || Int(e, "page", 0) is not { } page) return null;
            list.Add(new DeskIcon(app, col, row, widget, w, h, page));
        }
        return IconsFit(list) ? list : null;
    }

    private static int? Int(JsonElement e, string name, int fallback) => !e.TryGetProperty(name, out var p) ? fallback : p.ValueKind == JsonValueKind.Number && p.TryGetInt32(out var n) ? n : null;

    /// <summary>
    /// Whether the items are a layout of the free grid (decision 900): at most <see cref="MaxFavourites"/>, each width 1 to <see cref="IconCols"/>, height 1 to <see cref="IconRows"/>, the page 0 to <see cref="MaxPages"/> - 1, the box inside the grid, a folder only as
    /// <c>folder-N</c> without a widget, no item twice and no two on the same cells of a page. The same rule the script of the grid (DeskGrid.js) keeps.
    /// </summary>
    internal static bool IconsFit(IReadOnlyList<DeskIcon>? list)
    {
        if (list is null || list.Count > MaxFavourites) return false;
        for (var n = 0; n < list.Count; n++)
        {
            var a = list[n];
            if (a is null || !IsId(a.App) || (a.Widget is not null && !IsId(a.Widget))) return false;
            if (a.Widget is not null && a.App.StartsWith(DeskIcon.FolderPrefix, StringComparison.Ordinal)) return false;
            if (a.W < 1 || a.W > IconCols || a.H < 1 || a.H > IconRows || a.Page < 0 || a.Page >= MaxPages) return false;
            if (a.Col < 0 || a.Row < 0 || a.Col + a.W > IconCols || a.Row + a.H > IconRows) return false;
            for (var m = 0; m < n; m++)
            {
                var b = list[m];
                if (a.Key == b.Key) return false;
                if (a.Page == b.Page && a.Col < b.Col + b.W && b.Col < a.Col + a.W && a.Row < b.Row + b.H && b.Row < a.Row + a.H) return false;
            }
        }
        return true;
    }

    private static List<(string Device, List<DeskIcon> Icons)>? IconLayouts(JsonElement v)
    {
        if (v.ValueKind != JsonValueKind.Array) return null;
        var map = new List<(string Device, List<DeskIcon> Icons)>();
        foreach (var e in v.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty("device", out var d) || d.ValueKind != JsonValueKind.String || d.GetString() is not { } device || !DeviceMark.IsValid(device) || map.Any(m => m.Device == device)) return null;
            if (!e.TryGetProperty("icons", out var i) || IconList(i) is not { } icons) return null;
            map.Add((device, icons));
        }
        if (map.Count > MaxDevices) map.RemoveRange(0, map.Count - MaxDevices);
        return map;
    }

    private static string WriteIconLayouts(List<(string Device, List<DeskIcon> Icons)> map) => Write(w =>
    {
        w.WriteStartArray();
        foreach (var (device, icons) in map)
        {
            w.WriteStartObject(); w.WriteString("device", device);
            w.WriteStartArray("icons");
            foreach (var i in icons)
            {
                w.WriteStartObject(); w.WriteString("app", i.App); w.WriteNumber("col", i.Col); w.WriteNumber("row", i.Row);
                if (i.Widget is not null) w.WriteString("widget", i.Widget);
                if (i.W != 1) w.WriteNumber("w", i.W);
                if (i.H != 1) w.WriteNumber("h", i.H);
                if (i.Page != 0) w.WriteNumber("page", i.Page);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        w.WriteEndArray();
    });

    private static string? NormalizeIcons(JsonElement v) => IconLayouts(v) is { } map ? WriteIconLayouts(map) : null;

    /// <summary>
    /// The stored layouts with the cells of one widget of one device changed (a widget sized by its menu or taken away): <paramref name="cells"/> null removes the item; else it gets that size at its own place, or loses its place when the box would stick out or cover another item.
    /// Null when nothing changes.
    /// </summary>
    internal static JsonElement? WidgetCells(JsonElement stored, string device, string app, string widget, (int W, int H)? cells)
    {
        var all = IconsOf(stored, device).ToList();
        var at = all.FindIndex(i => i.App == app && i.Widget == widget);
        if (at < 0) return null;
        var was = all[at];
        all.RemoveAt(at);
        if (cells is { } c)
        {
            var made = was with { W = c.W, H = c.H };
            if (IconsFit([.. all, made])) all.Insert(at, made);
        }
        return WithIcons(stored, device, all);
    }

    /// <summary>The icon cells of one device in a stored value (empty when there is none, the value is no list of layouts or there is no device).</summary>
    internal static IReadOnlyList<DeskIcon> IconsOf(JsonElement stored, string? device)
    {
        if (device is null || IconLayouts(stored) is not { } map) return [];
        foreach (var (d, icons) in map) if (d == device) return icons;
        return [];
    }

    /// <summary>The value to store when <paramref name="device"/> keeps <paramref name="icons"/>: the other devices as they were, this one at the end (as <see cref="WithLayout"/>).</summary>
    internal static JsonElement WithIcons(JsonElement? stored, string device, IEnumerable<DeskIcon> icons)
    {
        var map = (stored is { } s ? IconLayouts(s) : null) ?? [];
        map.RemoveAll(m => m.Device == device);
        map.Add((device, [.. icons]));
        using var doc = JsonDocument.Parse(WriteIconLayouts(map.Count > MaxDevices ? map[^MaxDevices..] : map));
        return doc.RootElement.Clone();
    }
}
