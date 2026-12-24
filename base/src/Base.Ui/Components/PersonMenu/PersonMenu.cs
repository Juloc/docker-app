using System.Globalization;
using Base.Service;

namespace Base.Ui;

/// <summary>
/// The person's OWN entries in the menu (decision 946): what an app cannot name in its <see cref="Place"/> list because each person has other ones (the accounts of a mail app with their folders). They stand where the place with
/// <see cref="Place.PersonMenu"/> is. The shell asks it on EVERY page, so it MUST answer from the app's own memory: no await, no database, no lock that waits. An answer that throws or is empty shows the place itself as an ordinary entry.
/// It only decides what the menu shows; every page behind an entry checks its own permission and the owner of what it shows (SEC-03, DATA-01). Register it as a singleton: <c>services.AddSingleton&lt;IPersonMenu, MyMenu&gt;()</c>.
/// </summary>
public interface IPersonMenu
{
    IReadOnlyList<MenuFold> For(Caller caller);
}

/// <summary>An entry of the person's menu: where it leads (a path of this app, without a query) and its name, a text key or the person's own words (written as text, never as markup).</summary>
public sealed record MenuEntry(string Path, string? TextKey = null, string? Text = null)
{
    public MenuBadge Badge { get; init; } = MenuBadge.None;
}

/// <summary>
/// A foldable group of the person's menu: a name with an icon and its entries, which stand under it without icons as in a group of places (decision 876). <paramref name="Id"/> is short (letters, digits, dashes) and the group's own.
/// <see cref="Inner"/> is one more group at its end that folds by itself (the folders of an account); an inner group has none itself. The badge shows while the group is closed.
/// </summary>
public sealed record MenuFold(string Id, string Icon, IReadOnlyList<MenuEntry> Entries, string? TextKey = null, string? Text = null)
{
    public MenuBadge Badge { get; init; } = MenuBadge.None;
    public MenuFold? Inner { get; init; }

    internal string? First => Entries.Count > 0 ? Entries[0].Path : Inner?.Entries.Count > 0 ? Inner.Entries[0].Path : null;
}

internal static class PersonMenus
{
    public const int MaxFolds = 50;

    /// <summary>The person's groups, or none: a provider that throws never breaks a page.</summary>
    public static IReadOnlyList<MenuFold> Of(ShellInfo info, Caller caller)
    {
        if (info.PersonMenu is not { } provider) return [];
        try { return [.. provider.For(caller).Where(f => Html.IsRowKey(f.Id) && f.First is not null).Take(MaxFolds)]; }
        catch (Exception e) when (e is not OutOfMemoryException) { return []; }
    }

    /// <summary>The entry that holds the page: the one with the page's path, else the longest that is a parent of it. Null: none.</summary>
    public static MenuEntry? Current(IReadOnlyList<MenuFold> folds, string? path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        var cut = path.IndexOfAny(['?', '#']);
        var at = cut < 0 ? path : path[..cut];
        MenuEntry? best = null;
        foreach (var e in folds.SelectMany(f => f.Entries.Concat(f.Inner?.Entries ?? [])))
            if ((at == e.Path || at.StartsWith(e.Path + "/", StringComparison.Ordinal)) && (best is null || e.Path.Length > best.Path.Length)) best = e;
        return best;
    }
}

/// <summary>The groups in the side menu of a wide screen, written by the shell: the group that holds the page <paramref name="path"/> is written open, every other closed; without script a closed head is a link to the group's first entry (<c>c/NavGroup.js</c>, as the groups of places).</summary>
public sealed class PersonMenuNav(IReadOnlyList<MenuFold> folds, string? path) : IComponent
{
    private readonly MenuEntry? current = PersonMenus.Current(folds, path);
    private static readonly Attr Expanded = Attr.Of("aria-expanded"), Controls = Attr.Of("aria-controls");

    public void Write(ref Html h)
    {
        if (folds.Count == 0) return;
        h.Use("c/NavGroup.css"); h.Use("c/NavGroup.js"); h.Use("c/PersonMenu.css");
        foreach (var f in folds) Fold(ref h, f, "pm-" + f.Id);
    }

    // a name this short is never cut in the side menu, so it needs no title: a person with fifty folders has them on every page (PERF-04)
    private const int ShortName = 14;

    internal static void Name(ref Html h, string? key, string? text)
    {
        h.Open(Tag.Span); h.Class("pm-name"u8);
        if (key is not null) h.T(key); else { if (text?.Length > ShortName) h.Set(Attr.Title, text); h.Text(text ?? ""); }
        h.Close(Tag.Span);
    }

    private bool Holds(MenuFold f) => current is not null && (f.Entries.Contains(current) || f.Inner is { } i && i.Entries.Contains(current));

    private void Fold(ref Html h, MenuFold f, string id)
    {
        var open = Holds(f);
        var list = id + "-list";
        h.Open(Tag.BNavGroup); h.Class("ng"u8); h.Class("pm"u8); if (open) h.Class("open"u8);
        h.Open(open ? Tag.Button : Tag.A); h.Class("nav-item"u8); h.Class("ng-head"u8);
        if (open) h.Set(Attr.Type, "button"); else h.Set(Attr.Href, f.First ?? "/");
        h.Set(Expanded, open ? "true" : "false"); h.Set(Controls, list);
        Icon.Write(ref h, f.Icon);
        Name(ref h, f.TextKey, f.Text);
        f.Badge.Write(ref h);
        Icon.WriteSmall(ref h, Ic.Down, "ng-chev");
        h.Close(open ? Tag.Button : Tag.A);
        h.Open(Tag.Div); h.Class("ng-list"u8); h.Set(Attr.Id, list); h.Set(Attr.Role, "group"); if (f.TextKey is not null) h.AttrT(Attr.AriaLabel, f.TextKey); else h.Set(Attr.AriaLabel, f.Text ?? "");
        foreach (var e in f.Entries)
        {
            h.Open(Tag.A); h.Class("nav-item"u8); h.Class("ng-sub"u8); h.Set(Attr.Href, e.Path); if (ReferenceEquals(e, current)) h.Set(Attr.AriaCurrent, "page");
            Name(ref h, e.TextKey, e.Text);
            e.Badge.Write(ref h);
            h.Close(Tag.A);
        }
        if (f.Inner is { Entries.Count: > 0 } inner) Fold(ref h, inner with { Inner = null }, id + "-in");
        h.Close(Tag.Div);
        h.Close(Tag.BNavGroup);
    }
}

/// <summary>
/// The same groups as the content of a page, for a phone, which has no side menu (decision 946): the page of the place with <see cref="Place.PersonMenu"/> shows one plate per group that folds without script (<c>details</c>), each entry a row
/// high enough for a finger. The group of <paramref name="open"/> (its id) is written open, else the first one.
/// </summary>
public sealed class PersonMenuList(IReadOnlyList<MenuFold> folds, string? open = null) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/PersonMenu.css");
        h.Open(Tag.Div); h.Class("pm-list"u8);
        var first = folds.FirstOrDefault(f => f.Id == open) ?? (folds.Count > 0 ? folds[0] : null);
        foreach (var f in folds) Fold(ref h, f, ReferenceEquals(f, first), false);
        h.Close(Tag.Div);
    }

    private static void Fold(ref Html h, MenuFold f, bool open, bool inner)
    {
        h.Open(Tag.Details); h.Class(inner ? "pm-in"u8 : "pm-card"u8); if (open) h.Flag(Attr.Open);
        h.Open(Tag.Summary); h.Class("pm-row"u8);
        Icon.Write(ref h, f.Icon); PersonMenuNav.Name(ref h, f.TextKey, f.Text); f.Badge.Write(ref h); Icon.WriteSmall(ref h, Ic.Down, "ng-chev");
        h.Close(Tag.Summary);
        foreach (var e in f.Entries)
        {
            h.Open(Tag.A); h.Class("pm-row"u8); h.Class("pm-sub"u8); h.Set(Attr.Href, e.Path);
            PersonMenuNav.Name(ref h, e.TextKey, e.Text); e.Badge.Write(ref h);
            h.Close(Tag.A);
        }
        if (f.Inner is { Entries.Count: > 0 } i) Fold(ref h, i with { Inner = null }, false, true);
        h.Close(Tag.Details);
    }
}
