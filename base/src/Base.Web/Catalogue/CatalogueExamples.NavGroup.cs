using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>The foldable groups of the side menu (decision 876): one open with the current page, one closed.</summary>
internal static partial class CatalogueExamples
{
    [Example("Frame", "Side menu with groups", "A place of the side menu can be the head of a group (Place.Under names it): the head has an icon, a name and a chevron, its places stand under it without icons and fold away. The group of the current page is written open and stays open; the other groups are written closed and open with a click (without script a closed head leads to its first place). On a phone the bottom bar has the head only and the places are in the menu of the \"⋮\". Here the markup is shown with made-up places: \"Discover\" is open, \"Library\" closed.", typeof(NavGroupView), typeof(Place), Wide = true, Files = ["c/NavGroup.css"])]
    private static IComponent NavGroupExample()
    {
        // show
        Place Head(string path, string key, string icon) => new(path, key, icon, "");
        Place Sub(string path, string key, string under) => new(path, key, Ic.Search, "") { Under = under };
        var discover = Head("/discover", "catalog.navgroup.discover", Ic.Search);
        var library = Head("/library", "catalog.navgroup.library", Ic.Archive);
        Place[] discoverPlaces = [Sub("/discover/all", "catalog.navgroup.all", "/discover"), Sub("/discover/movies", "catalog.navgroup.movies", "/discover"), Sub("/discover/series", "catalog.navgroup.series", "/discover")];
        Place[] libraryPlaces = [Sub("/library/all", "catalog.navgroup.all", "/library"), Sub("/library/movies", "catalog.navgroup.movies", "/library"), Sub("/library/series", "catalog.navgroup.series", "/library")];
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
}
