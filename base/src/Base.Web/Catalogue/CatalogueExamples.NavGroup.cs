using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>The foldable groups of the side menu (decision 876): one open with the current page, one closed.</summary>
internal static partial class CatalogueExamples
{
    [Example("Frame", "Side menu with groups", "A place of the side menu can be the head of a group (Place.Under names it): the head has an icon, a name and a chevron, its places stand under it without icons (here each asks for its own with ShowIcon) and fold away. The group of the current page is written open and stays open; the other groups are written closed and open with a click (without script a closed head leads to its first place). On a phone the bottom bar has the head only and the places are in the menu of the \"⋮\". Here the markup is shown with made-up places: \"Discover\" is open, \"Library\" closed.", typeof(NavGroupView), typeof(Place), Wide = true, Files = ["c/NavGroup.css"])]
    private static IComponent NavGroupExample()
    {
        // show
        Place Head(string path, string key, string icon) => new(path, key, icon, "");
        Place Sub(string path, string key, string under, string icon = Ic.Grid) => new(path, key, icon, "") { Under = under, ShowIcon = true };
        var discover = Head("/discover", "catalog.navgroup.discover", Ic.Spark);
        var library = Head("/library", "catalog.navgroup.library", Ic.Library);
        Place[] discoverPlaces = [Sub("/discover/all", "catalog.navgroup.all", "/discover"), Sub("/discover/movies", "catalog.navgroup.movies", "/discover", Ic.Film), Sub("/discover/series", "catalog.navgroup.series", "/discover", Ic.Tv)];
        Place[] libraryPlaces = [Sub("/library/all", "catalog.navgroup.all", "/library"), Sub("/library/movies", "catalog.navgroup.movies", "/library", Ic.Film), Sub("/library/series", "catalog.navgroup.series", "/library", Ic.Tv)];
        var current = discoverPlaces[1];
        static IComponent Item(string icon, string key, string path) =>
            new El(Tag.A, new Icon(icon), new El(Tag.Span, new T(key))).Class("nav-item").Set(Attr.Href, path).Set(Attr.DataNav, path);
        return new El(Tag.Div,
            new El(Tag.Nav,
                Item(Ic.List, "catalog.navgroup.start", "/"),
                new NavGroupView(discover, discoverPlaces, current, "ng-discover"),
                new NavGroupView(library, libraryPlaces, current, "ng-library"),
                Item(Ic.Inbox, "catalog.navgroup.downloads", "/downloads")).Class("nav")).Class("side inline");
        // end
    }

    [Example("Frame", "Menu with the person's own entries", "What an app cannot name in its places because each person has other ones: the accounts of a mail app with their folders (IPersonMenu, decision 946). Each group folds as a group of places, shows its count while it is closed and may hold one inner group. On a phone the place leads to a page with the same groups as plates.", typeof(PersonMenuNav), typeof(PersonMenuList), typeof(MenuFold), typeof(MenuEntry))]
    private static IComponent PersonMenuExample()
    {
        // show
        MenuFold Account(string id, string name, int unread, params string[] folders) =>
            new(id, Ic.User, [new MenuEntry($"/box/{id}/inbox", "catalog.navgroup.start") { Badge = MenuBadge.Of(unread, MenuBadgeTone.Quiet) }, new MenuEntry($"/box/{id}/all", "catalog.navgroup.all")], Text: name)
            {
                Badge = MenuBadge.Of(unread, MenuBadgeTone.Quiet),
                Inner = new MenuFold(id + "-folders", Ic.Folder, [.. folders.Select((f, n) => new MenuEntry($"/box/{id}/{n}", Text: f))], "catalog.navgroup.library"),
            };
        MenuFold[] accounts = [Account("private", "Private", 5, "Family", "Bills", "Travel"), Account("work", "Work", 7, "Offers", "Contracts")];
        return new El(Tag.Div,
            new El(Tag.Div, new El(Tag.Nav, new PersonMenuNav(accounts, "/box/private/inbox")).Class("nav")).Class("side inline"),
            new PersonMenuList(accounts));
        // end
    }
}
