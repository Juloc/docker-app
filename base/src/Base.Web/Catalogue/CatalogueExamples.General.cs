using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>The general parts taken from Jularr (decision 825): the pager that loads in place, the cut text, the sortable list and the filter sheet. Each stands in the group of its kind.</summary>
internal static partial class CatalogueExamples
{
    internal static readonly string[] MoreRowNames = ["Receipt scan", "Bank letter", "Tax notice", "Holiday photos", "Warranty card", "Rent contract", "Insurance offer", "Meter reading"];

    internal static IComponent MoreRow(int i) => new ListRow(new Lead(Ic.Folder), new Text(MoreRowNames[i % MoreRowNames.Length] + " " + (i + 1)), new Text("Added " + (i + 1) + " days ago"));

    [Example("Parts with script", "Pager that loads in place", "The pager with a Part: the link stays the real link to the next rows (a cursor in the address, LIST-01), and with script the next rows load into the list when its end comes near, or on a click, through the part (it answers one ul with the items and the next pager). The address of the page stays; a failure leaves the link. Put the pager right after the list it extends.", typeof(Pager))]
    private static IComponent PagerInPlaceExample()
    {
        // show
        return new El(Tag.Div,
            new El(Tag.Ul, Enumerable.Range(0, 3).Select(MoreRow).ToArray()).Class("list").Set(Attr.Id, "catalog-more-list"),
            new Pager("/base/catalog/more") { Part = "/base/catalog/more", Into = "catalog-more-list" });
        // end
    }

    [Example("Lists", "Text cut after some lines", "A long text of the data cut after a number of lines (1 to 6), with more and less. The text is a paragraph the stylesheet cuts; the browser's own details beside it lifts the cut, so it works without script, by keyboard and for a screen reader, and the cut holds its room from the first paint. A short text is written whole without the link.", typeof(MoreText))]
    private static IComponent MoreTextExample()
    {
        // show
        return new El(Tag.Div,
            new MoreText("The contract runs for twelve months from the first of the month after signing and renews by one month each time unless it is ended in writing six weeks before its end. The deposit is paid back within three months of the last day, less what the meter readings and the handover report show to be owed.", 2),
            new MoreText("A short note stays whole.", 2)).Class("stack");
        // end
    }

    [Example("Forms", "Sortable list", "A list the person puts in order and switches on and off, inside the page's own form. Every row posts its key in the order it stands, its switch posts the key when on, and Up and Down are submit buttons that post key:up or key:down: so it works without script, and the page reads it with SortableList.Read (a pressed move is applied, a forged key is dropped). With script a row is also dragged by its grip, the arrow keys on the grip move it, and the buttons move it in place.", typeof(SortableList), typeof(SortItem))]
    private static IComponent SortableListExample()
    {
        // show
        // the page reads the post with SortableList.Read(form, "order", "shown", "move", offeredKeys) and draws the list again FROM THAT RESULT
        // (Result.Order, Result.Shown), not from what it saved before: a pressed move (Result.Moved) shows the list again, a plain post saves it
        return new Form(Here,
            new SortableList("order", "shown", "move", "catalog.general.sort.label",
                new SortItem("recent", null, true, "Recent files", SubText: "The last ones opened"),
                new SortItem("storage", null, true, "Storage", SubText: "What is used and what is left"),
                new SortItem("backups", null, false, "Backups", SubText: "Last run and next run"),
                new SortItem("activity", null, true, "Activity", SubText: "Sign-ins and changes")),
            new Button("common.save", ButtonKind.Primary)) { Layout = "" };
        // end
    }

    [Example("Dialogs", "Filter sheet", "The filters of a list in a bottom sheet that a link opens by the address (the filter button of the Toolbar leads to #id). Groups of choices drawn as chips and number ranges (two number fields, or one bound), one choice (radio, with an All choice) or several (check boxes); Apply sends a GET form, so the choice lands in the address and a reload shows the same list; Reset leads to the list without filters; the foot says how many entries are shown. On a phone the sheet rises from the bottom edge, on a wide window it stands centred. It works without script.", typeof(FilterSheet), typeof(FilterGroup), typeof(FilterOption))]
    private static IComponent FilterSheetExample()
    {
        // show
        return new El(Tag.Div,
            new LinkButton(FilterSheet.Opener("catalog-filters"), "catalog.general.filter.open", ButtonKind.Tonal) { IconName = Ic.Sliders },
            new FilterSheet("catalog-filters", "catalog.general.filter.title", Here,
                new FilterGroup("status", "catalog.general.filter.status", [new("open", null, true, "Open", 12), new("paid", null, false, "Paid", 31), new("late", null, false, "Late", 3)], AnyKey: "catalog.general.filter.all"),
                new FilterGroup("tag", "catalog.general.filter.tags", [new("home", null, true, "Home"), new("work", null, false, "Work"), new("travel", null, false, "Travel", Not: true), new("tax", null, false, "Tax"), new("health", null, false, "Health")], Multi: true, Exclude: true),
                new FilterGroup("lang", "catalog.general.filter.lang", [new("en", null, true, "English"), new("de", null, false, "German"), new("fr", null, false, "French"), new("ja", null, false, "Japanese")], Multi: true, Own: 2))
            {
                Ranges = [new FilterRange("year_from", "year_to", "catalog.general.filter.year", 1950, 2026, 1990, 2026), new FilterRange("rating", null, "catalog.general.filter.rating", 0, 10, 6)],
                Quick = [new Chip(Here, "catalog.general.filter.quick_late", Text: null), new Chip(Here, null, Text: "Paid this year")],
                Keep = [("sort", "new")],
                ResetHref = Here,
                Count = 14,
            }).Class("stack");
        // end
    }
}

/// <summary>The next rows of the catalogue's pager: a part like any other, answered as one ul with the items; the last page, so no further pager.</summary>
[Part("/base/catalog/more", Base.Service.Permissions.Session)]
internal sealed class CatalogueMorePart : Part
{
    public override ValueTask Load(PageContext c) => ValueTask.CompletedTask;

    public override string? TitleKey => "catalog.title";

    public override IComponent Define() => new El(Tag.Ul, Enumerable.Range(3, 3).Select(CatalogueExamples.MoreRow).Append(new Pager(null)).ToArray()).Class("list");
}
