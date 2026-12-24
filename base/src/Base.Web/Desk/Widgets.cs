using System.Text.Json;
using System.Text.RegularExpressions;
using Base.Core;
using Base.Ui;

namespace Base.Web.Desk;

/// <summary>
/// A widget an app declares (<see cref="BaseAppOptions.Widgets"/>, SHELL-04, decision 402): its id (a plain id), its name in both languages, the sizes it has (some of <see cref="WidgetSize.All"/>), the path of its <see cref="Widget"/> part (always
/// <c>/widgets/&lt;name&gt;</c>) and the permission the part needs (the desk of the app itself offers the widget only to a person who holds it). <c>/api/about</c> tells id, name, sizes and path, never the permission.
/// </summary>
public sealed record WidgetInfo(string Id, Localized Name, IReadOnlyList<string> Sizes, string Path, string Permission);

/// <summary>What <c>/api/about</c> says of a widget (CONTRACT-02): the part of <see cref="WidgetInfo"/> a hub needs.</summary>
public sealed record WidgetAbout(string Id, Localized Name, string[] Sizes, string Path);

/// <summary>Where the widgets of a desk come from: the app's own (<see cref="Own"/>) and those another app tells in its <c>/api/about</c> (<see cref="FromAbout"/>, for a hub).</summary>
public static partial class WidgetCatalog
{
    public const int MaxPerApp = 12, MaxName = 60;

    [GeneratedRegex(@"^/widgets/[a-z0-9][a-z0-9._-]{0,63}$")]
    private static partial Regex PathShape();

    internal static bool PathOk(string? path) => path is not null && PathShape().IsMatch(path);

    /// <summary>The widgets of this app a person may have on their desk: the ones whose permission they hold, with the names in their language (German, else English).</summary>
    public static IReadOnlyList<WidgetEntry> Own(BaseAppOptions options, PageContext c)
    {
        var lang = c.Caller?.Language == "de" ? "de" : "en";
        var list = new List<WidgetEntry>();
        var app = options.NameOnPage(c);
        foreach (var w in options.Widgets)
            if (c.Allows(w.Permission)) list.Add(new WidgetEntry(options.Id, app, w.Id, w.Name.For(lang), w.Sizes, w.Path));
        return list;
    }

    /// <summary>
    /// The widgets of another app from the <c>widgets</c> field of its <c>/api/about</c> (a hub reads it): nothing the app says is trusted. The origin must be one the desk may frame (<see cref="DeskFrames.Normalize"/>), the id a plain id, the name at most
    /// <see cref="MaxName"/> characters without control characters, the path exactly <c>/widgets/&lt;name&gt;</c> (no query, no other place of the app), the sizes only of the three (none left: the widget is dropped), at most <see cref="MaxPerApp"/>.
    /// The address of a widget is the origin and its path: the person's own browser opens it, so the person's session at that app is what shows (decision 402).
    /// </summary>
    public static IReadOnlyList<WidgetEntry> FromAbout(string appId, string appName, string origin, JsonElement widgets, string language)
    {
        var list = new List<WidgetEntry>();
        if (DeskFrames.Normalize(origin) is not { } safe || !DeskRules.IsId(appId) || widgets.ValueKind != JsonValueKind.Array) return list;
        foreach (var e in widgets.EnumerateArray())
        {
            if (list.Count == MaxPerApp) break;
            if (e.ValueKind != JsonValueKind.Object) continue;
            var id = e.TryGetProperty("id", out var i) && i.ValueKind == JsonValueKind.String ? i.GetString() : null;
            var path = e.TryGetProperty("path", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
            if (!DeskRules.IsId(id) || !PathOk(path) || list.Any(x => x.Id == id)) continue;
            if (!e.TryGetProperty("name", out var n) || n.ValueKind != JsonValueKind.Object) continue;
            var name = Say(n, language);
            if (name is null || name.Length > MaxName || name.Any(char.IsControl)) continue;
            if (!e.TryGetProperty("sizes", out var s) || s.ValueKind != JsonValueKind.Array) continue;
            var sizes = s.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? WidgetSize.Parse(x.GetString()) : null).OfType<string>().Distinct().ToList();
            if (sizes.Count == 0) continue;
            list.Add(new WidgetEntry(appId, appName, id!, name, sizes, safe + path));
        }
        return list;
    }

    private static string? Say(JsonElement localized, string language)
    {
        string? Of(string key) => localized.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String && v.GetString()?.Trim() is { Length: > 0 } t ? t : null;
        return (language == "de" ? Of("de") : null) ?? Of("en");
    }
}
