namespace Base.Ui;

/// <summary>
/// The rules of the foldable groups of the side menu (decision 876), pure logic: which places are heads, which are under them, and what is wrong with a list of places. An app that gives no <see cref="Place.Under"/> has no groups.
/// </summary>
internal static class NavGroups
{
    /// <summary>Throws when a place names a head that does not exist or that stands under another place (one level only). Called once at start, by <see cref="ShellInfo"/>.</summary>
    public static void Check(IReadOnlyList<Place> places)
    {
        foreach (var p in places)
        {
            if (p.Under is null) continue;
            var head = places.FirstOrDefault(h => h.Path == p.Under);
            if (head is null) throw new ArgumentException($"The place '{p.Path}' is under '{p.Under}', which is no place of the menu: Under names the Path of the head place.", nameof(places));
            if (head.Under is not null) throw new ArgumentException($"The place '{p.Path}' is under '{p.Under}', which is itself under '{head.Under}': a group has one level only.", nameof(places));
        }
    }

    /// <summary>Whether others are under this place (it is the head of a group).</summary>
    public static bool IsHead(IReadOnlyList<Place> places, Place head) => head.Under is null && places.Any(p => p.Under == head.Path);

    /// <summary>The places under a head, in the order of the list.</summary>
    public static List<Place> Under(IReadOnlyList<Place> places, Place head) => places.Where(p => p.Under == head.Path).ToList();

    /// <summary>
    /// The place a closed head leads to: its first place, or, for a head with <see cref="Place.KeepsPlace"/>, the one that has the same name under this head as <paramref name="current"/> has under its own (<c>/discover/films</c> to <c>/library/films</c>).
    /// <paramref name="places"/> are the places under the head the person may open (at least one).
    /// </summary>
    public static Place Lead(Place head, IReadOnlyList<Place> places, Place? current)
    {
        if (head.KeepsPlace && current?.Under is { } from && current.Path.StartsWith(from.TrimEnd('/') + "/", StringComparison.Ordinal))
        {
            var same = head.Path.TrimEnd('/') + current.Path[from.TrimEnd('/').Length..];
            foreach (var p in places) if (p.Path == same) return p;
        }
        return places[0];
    }

    /// <summary>Whether the app has any group.</summary>
    public static bool Any(IReadOnlyList<Place> places) => places.Any(p => p.Under is not null);
}

/// <summary>
/// One foldable group of the side menu (decision 876, the owner's look B): the head (icon, name, a chevron) and the places under it, which stand without icons in a list of their own (with their icons for a place or a head with <see cref="Place.ShowIcon"/>). The group of the current page is written OPEN and its head does not close it;
/// every other group is written closed. Written by the shell from the places that name a head in <see cref="Place.Under"/>; the catalogue shows it. Without script a closed head is a link to the group's first place, so every place can be reached; with script
/// (<c>c/NavGroup.js</c>, linked only by a page that has a group) a click on a head opens or closes its group. The closed head of a group with <see cref="Place.KeepsPlace"/> stays a link (decision 1018).
/// </summary>
public sealed class NavGroupView(Place head, IReadOnlyList<Place> places, Place? current, string id, Func<Place, MenuBadge>? badge = null) : IComponent
{
    private static readonly Attr Expanded = Attr.Of("aria-expanded"), Controls = Attr.Of("aria-controls");

    public void Write(ref Html h)
    {
        h.Use("c/NavGroup.css"); h.Use("c/NavGroup.js");
        var open = current is not null && (current.Path == head.Path || places.Any(p => p.Path == current.Path));
        var list = id + "-list";
        h.Open(Tag.BNavGroup); h.Class("ng"u8); if (open) h.Class("open"u8);
        // open: a button, which the script keeps open for the group of the current page; closed: a link to the first place (no script needed), which the script turns into the button of the group
        var leads = !open && head.KeepsPlace;
        h.Open(open ? Tag.Button : Tag.A); h.Class("nav-item"u8); h.Class("ng-head"u8); if (leads) h.Class("ng-link"u8);
        if (open) h.Set(Attr.Type, "button"); else h.Set(Attr.Href, places.Count > 0 ? NavGroups.Lead(head, places, current).Path : head.Path);
        if (!leads) { h.Set(Expanded, open ? "true" : "false"); h.Set(Controls, list); }
        Icon.WriteSmall(ref h, head.Icon);
        h.Open(Tag.Span); h.T(head.TextKey); h.Close(Tag.Span);
        Icon.WriteSmall(ref h, Ic.Down, "ng-chev");
        h.Close(open ? Tag.Button : Tag.A);
        var icons = head.ShowIcon || places.Any(p => p.ShowIcon);
        h.Open(Tag.Div); h.Class("ng-list"u8); if (icons) h.Class("with-icons"u8); h.Set(Attr.Id, list); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, head.TextKey);
        foreach (var p in places)
        {
            h.Open(Tag.A); h.Class("nav-item"u8); h.Class("ng-sub"u8); h.Set(Attr.Href, p.Path); h.Set(Attr.DataNav, p.Path); if (current is not null && p.Path == current.Path) h.Set(Attr.AriaCurrent, "page");
            if (head.ShowIcon || p.ShowIcon) Icon.WriteSmall(ref h, p.Icon);
            h.Open(Tag.Span); h.T(p.TextKey); h.Close(Tag.Span);
            (badge?.Invoke(p) ?? MenuBadge.None).Write(ref h);
            h.Close(Tag.A);
        }
        h.Close(Tag.Div);
        h.Close(Tag.BNavGroup);
    }
}
