using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>The page patterns (decision 812): the list and the item, written from a spec; the title, the way back and the main action are the page's own and are set by the page's base class.</summary>
internal static partial class CatalogueExamples
{
    [Example("Lists", "List page", "The body of a ListPage (decision 812): the page derives from ListPage<T> and gives a ListSpec: title, ONE main action, the bar, filter chips with counts, rows as a row spec or the app's own Body (a DayList), the empty state, the next link, bulk Selection.", typeof(ListBody<Row>), typeof(ListSpec<Row>), typeof(ListPage<Row>), Wide = true)]
    private static IComponent ListPageExample()
    {
        // show
        var spec = new ListSpec<Row>
        {
            TitleKey = "catalog.page.title",
            Action = new ListAction("/base/catalog", "catalog.page.action"),
            Bar = new ListBar("/base/catalog") { SearchPlaceholderKey = "catalog.list.search" },
            Filters = [new CountChip("/base/catalog", "catalog.list.all", 2, On: true), new CountChip("/base/catalog", "catalog.badge.open", 1, On: false), new CountChip("/base/catalog", "catalog.badge.done", 1, On: false)],
            FiltersLabelKey = "catalog.list.filters",
            Items = Rows[..2],
            Rows = new ListRowSpec<Row>
            {
                Name = static r => r.Title,
                Lead = static _ => new Lead(Ic.Bookmark),
                Fact = static r => new Text(r.At.ToString("d MMM", System.Globalization.CultureInfo.InvariantCulture)),
                State = static r => r.Done ? Badge.Ok("catalog.badge.done") : Badge.Wait("catalog.badge.open"),
                Href = static r => "/base/catalog?row=" + r.Id,
            },
            Empty = new ListEmpty(Ic.Bookmark, "catalog.empty.title", "catalog.empty.text"),
        };
        return new ListBody<Row>(spec);
        // end
    }

    [Example("Frame", "Item page", "The body of an ItemPage (decision 812): the page derives from ItemPage<T> and gives an ItemSpec: a head with an End and an Under slot, facts, sections, the actions in one row with Delete last, going to a page that asks first.", typeof(ItemBody), typeof(ItemSpec), typeof(ItemPage<Row>))]
    private static IComponent ItemPageExample()
    {
        // show
        var spec = new ItemSpec
        {
            TitleKey = "catalog.item.title",
            BackHref = "/base/catalog",
            Head = new ItemHead
            {
                Lead = new Lead(Ic.Bookmark),
                NameText = "Water the plants",
                SubText = "Added yesterday",
                End = Badge.Wait("catalog.badge.open"),
                Under = new El(Tag.P, new T("catalog.item.under")).Class("muted"),
            },
            Facts = [new ItemFact("catalog.table.state", Badge.Wait("catalog.badge.open")), ItemFact.Of("catalog.item.due", "Today 18:00")],
            Sections = [new ItemSection("catalog.item.note", new El(Tag.P, new T("catalog.item.note_text")))],
            Actions = [ItemAction.Edit("/base/catalog"), ItemAction.Post("/base/catalog", "catalog.item.mark_done", Ic.Check, ButtonKind.Primary)],
            Delete = new ItemDelete("/base/catalog"),
        };
        return new ItemBody(spec);
        // end
    }
}
