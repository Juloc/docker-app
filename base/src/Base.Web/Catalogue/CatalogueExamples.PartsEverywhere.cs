using Base.Ui;

namespace Base.Web.Catalogue;

internal static partial class CatalogueExamples
{
    // ---- Parts in every place: the proof that a switch, a badge, a field, a segmented choice, a pill and a chip each have ONE look (the walkthrough compares the computed style of the same part across every place of this entry) ----

    /// <summary>One of each part that has its look in a file of its own (Switch.css, Badge.css, Field.css, Tabs.css, Chips.css), with names that are unique to the place.</summary>
    private static IComponent[] EachPart(string place)
    {
        var state = FormState.Empty;
        NavLink[] items = [new("/base/catalog", "catalog.nav.all", Current: true), new("/base/catalog?open=1", "catalog.nav.open")];
        return
        [
            new FormControl(place + "-text", "catalog.p7d.dialog.name", state, start: "files.example"),
            new FormSelect(place + "-list", "catalog.field.list", state, [new("home", "catalog.field.home"), new("work", "catalog.field.work")], start: "work"),
            new FormSwitch(place + "-switch", "catalog.field.switch", state, start: true),
            new FormSegmented(place + "-view", "catalog.field.view", state, [new("list", "catalog.field.list_view"), new("table", "catalog.field.table_view")], start: "table"),
            new El(Tag.Div, Badge.Neutral("catalog.badge.open"), Badge.Ok("catalog.badge.done"), Badge.Danger("catalog.badge.failed")).Class("cluster"),
            new Capsule("catalog.nav.label", items),
            new Tabs("catalog.nav.label", items),
            new Chips("catalog.p7a.chips.label", new Chip("/base/catalog", null, On: true, Text: "All"), new Chip("/base/catalog", null, Text: "Open"), new Chip("/base/catalog", null, Text: "+ Model", Add: true)),
        ];
    }

    [Example("Building blocks", "Parts in every place", "The switch, the badge, the field and the select, the segmented choice (capsule, tabs and the choice of a form), the chip and the pill in a page, a card, a form, a dialog, a table, the filter strip and the action pill. Each has ONE definition of its look in its own file (Switch.css, Badge.css, Field.css, Tabs.css, Chips.css, ActionPill.css); the walkthrough compares the computed style of the same part across all these places, at rest and hovered, light and dark. A place may only place a part, so the same part looks the same in each. The menu's badge for something new is the small info icon in the accent, never a dot: look at the side list or the bar of a phone, where this page marks a place with it.", typeof(FormSwitch), typeof(Badge), typeof(FormControl), typeof(FormSelect), typeof(FormSegmented), typeof(Capsule), typeof(Tabs), typeof(Chips), typeof(ActionBar), Wide = true)]
    private static IComponent PartsEverywhereExample()
    {
        // show
        Column<Route>[] columns =
        [
            new("catalog.p7d.table.name", static (ref Html h, Route r) => h.Text(r.Name)),
            new("catalog.p7d.table.target", static (ref Html h, Route r) => Badge.Ok("catalog.badge.done").Write(ref h)),
        ];
        var table = new Table<Route>([Plain[0], Plain[1]], columns, "catalog.empty.title") { LabelKey = "catalog.p7d.table.label" };
        return new El(Tag.Div,
            Place("page", new Form(Here, EachPart("page")) { Layout = "" }),
            Place("card", new Card("catalog.btn.primary", new Form(Here, EachPart("card")) { Layout = "" })),
            Place("form", new Form(Here, [.. EachPart("form"), Button.Primary("catalog.btn.primary")])),
            Place("dialog", new DialogCard("catalog.p7d.dialog.title", "/base/catalog", [new Form(Here, EachPart("dialog")) { Layout = "" }], [], [new LinkButton("/base/catalog", "catalog.btn.tonal", ButtonKind.Tonal), new Button("catalog.btn.primary", ButtonKind.Primary)])),
            Place("table", table),
            Place("filter-strip", new El(Tag.Div,
                new Toolbar("catalog.p7d.table.label", "/base/catalog") { SearchPlaceholderKey = "common.search" },
                new Chips("catalog.p7a.chips.label", new Chip("/base/catalog", null, On: true, Text: "All"), new Chip("/base/catalog", null, Text: "Open"), new Chip("/base/catalog", null, Text: "+ Model", Add: true))).Class("stack")),
            Place("action-pill", new ActionBar(null, null, Button.Primary("catalog.btn.primary"), Button.Tonal("catalog.btn.tonal")) { Pill = true })).Class("stack");
        // end
    }
}
