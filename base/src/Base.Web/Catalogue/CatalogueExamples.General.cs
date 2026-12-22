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

    [Example("Building blocks", "Code view", "A text file shown read only with line numbers: every line goes through the Html builder (encoded), the numbers are drawn by a stylesheet counter so copying the text takes none along, and a long line scrolls sideways inside the box instead of widening the page. An optional title and a language word (only a class, nothing is coloured); an empty text shows a quiet line, and more than MaxLines (5000) lines end in a note of how many are left out.", typeof(CodeView))]
    private static IComponent CodeViewExample()
    {
        // show
        return new El(Tag.Div,
            new CodeView("services:\n  web:\n    image: example.com/web:1.4\n    ports:\n      - \"8080:80\"\n    environment:\n      GREETING: \"a long value that scrolls sideways inside the box and never makes the page wider than the window\"\n") { Title = "compose.yaml", Language = "yaml" },
            new CodeView("")).Class("stack");
        // end
    }

    [Example("Building blocks", "Difference of two texts", "The difference of two texts by lines, computed on the server (TextDiff: Myers' algorithm with a cap on lines and on changes, over it the box says too large to compare and shows both sizes). Old and new line numbers and a + or - column say what changed (the tint only helps), a long run of unchanged lines folds into one row, and the numbers and signs cannot be selected, so copying takes only the text.", typeof(DiffView))]
    private static IComponent DiffViewExample()
    {
        // show
        var before = string.Join("\n", Enumerable.Range(1, 24).Select(i => "key" + i + ": value" + i));
        var after = before.Replace("key12: value12", "key12: changed <12>", StringComparison.Ordinal) + "\nkey25: value25";
        return new El(Tag.Div,
            new DiffView(before, after) { Title = "settings.yaml" },
            new DiffView(before, before)).Class("stack");
        // end
    }

    [Example("Building blocks", "Inline change", "The new text with only the part that changed marked: the start and the end both texts share stay plain, the differing middle is in a mark (a rename marks only \" [1080p]\"). ShowOld writes the old text and marks what was taken out; equal texts are plain; text is always encoded.", typeof(InlineChange))]
    private static IComponent InlineChangeExample()
    {
        // show
        const string before = "Film (2020).mkv";
        const string after = "Film (2020) [1080p].mkv";
        return new El(Tag.Div,
            new El(Tag.P, new InlineChange(before, after)),
            new El(Tag.P, new InlineChange("Film [720p].mkv", "Film [1080p].mkv") { ShowOld = true }),
            new El(Tag.P, new InlineChange(before, before)),
            new El(Tag.P, new InlineChange("a < b", "a <b> & c"))).Class("stack");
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

    [Example("Dialogs", "Filter dialog", "The filter of a media list as ONE wide dialog (a full-height sheet on a phone), titled with words of the data (TitleText, \"Filter · Anime\"). Sections: at the left the list of the groups (with script a tap scrolls to the group and the one in view is marked; without script it is not shown), at the right ALL groups one under the other in one scrolling column. Each FilterSection has its heading, its quick picks as chips first (links with a preset), then its exact controls: a FormSegmented for one of a few, a FilterRow of multi-choice FormSelects with Dropdown side by side, a FilterGroup with Tri (a tap turns a chip from off to with, again to without; the legend \"with / without\"; without script a small box beside it says without), a FormRange or FilterRange with From and To fields. The foot has \"Reset\" and \"Show n results\" (Count). One text style in the whole dialog and a chip changes only its fill when chosen. It is a GET form, so it works without script. The groups, Ranges and Quick of the constructor are for the older sheet and are not written when Sections is set.", typeof(FilterSection), typeof(FilterRow), typeof(FilterRange))]
    private static IComponent FilterDialogExample()
    {
        // show
        return new El(Tag.Div,
            new LinkButton(FilterSheet.Opener("catalog-filter-dialog"), "catalog.general.filter.open", ButtonKind.Tonal) { IconName = Ic.Filter },
            new FilterSheet("catalog-filter-dialog", "catalog.general.filter.title", Here)
            {
                TitleText = "Filter \u00b7 Anime",
                Keep = [("sort", "new")],
                ResetHref = Here,
                Count = 34,
                Sections =
                [
                    new FilterSection("often", "catalog.general.filter.status") { Text = "Often searched", Quick = [new Chip(Here, null, Text: "Only available"), new Chip(Here, null, Text: "In German"), new Chip(Here, null, Text: "Rated 8 and up")] },
                    new FilterSection("status", "catalog.general.filter.status",
                        new FormSegmented("avail", "catalog.general.filter.status", FormState.Empty, [new("", "catalog.general.filter.all"), new("have", "", Text: "Available"), new("ask", "", Text: "Requestable"), new("mine", "", Text: "Asked by me")])) { Text = "Availability" },
                    new FilterSection("lang", "catalog.general.filter.lang",
                        new FilterRow(
                            new FormSelect("snd", "catalog.general.filter.lang", FormState.Empty, [new("de", "", Text: "German"), new("ja", "", Text: "Japanese"), new("en", "", Text: "English")]) { Multiple = true, Dropdown = true, Id = "fd-snd" },
                            new FormSelect("sub", "catalog.general.filter.lang", FormState.Empty, [new("de", "", Text: "German"), new("en", "", Text: "English")]) { Multiple = true, Dropdown = true, Id = "fd-sub" })) { Text = "Language" },
                    new FilterSection("genres", "catalog.general.filter.tags",
                        new FilterGroup("genre", "catalog.general.filter.tags", [new("action", null, true, "Action"), new("drama", null, false, "Drama", Not: true), new("scifi", null, false, "Sci-Fi"), new("slice", null, false, "Slice of life")], Multi: true, Tri: true),
                        new FormSegmented("genre_mode", "catalog.general.filter.tags", FormState.Empty, [new("any", "", Text: "At least one"), new("all", "", Text: "All chosen")], "any")) { Text = "Genres" },
                    new FilterSection("period", "catalog.general.filter.year",
                        new FormRange("year_from", "year_to", "catalog.general.filter.year", FormState.Empty, 1960, 2026, 1960, 2026)) { Text = "Period", Quick = [new Chip(Here, null, Text: "This year"), new Chip(Here, null, Text: "2020s"), new Chip(Here, null, Text: "Before 1990")] },
                    new FilterSection("rating", "catalog.general.filter.rating",
                        new FormRange("rate_from", "rate_to", "catalog.general.filter.rating", FormState.Empty, 0, 10, 0, 10)) { Text = "Rating", Quick = [new Chip(Here, null, Text: "From 7"), new Chip(Here, null, Text: "From 8"), new Chip(Here, null, Text: "From 9")] },
                ],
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
