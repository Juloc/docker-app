using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>
/// The four states of the parts (UI plan step 5b, decision 810): loading, empty, error and disabled, one example each, with every part that has the state next to the others, so the one look can be seen at once.
/// </summary>
internal static partial class CatalogueExamples
{
    private static El StateButton(string kind, string key, bool busy = false, bool disabled = false)
    {
        var e = new El(Tag.Button, new T(key)).Class("btn").Class(kind).Set(Attr.Type, "button");
        if (busy) e = e.Class("busy");
        return disabled ? e.Flag(Attr.Disabled) : e;
    }

    private static El StateSkeleton(bool box) => new El(Tag.Div,
        new El(Tag.Span).Class("skeleton").Class("title").Set(Attr.AriaHidden, "true"),
        new El(Tag.Span).Class("skeleton").Set(Attr.AriaHidden, "true"),
        new El(Tag.Span).Class("skeleton").Class("short").Set(Attr.AriaHidden, "true")).Class(box ? "deferred-box" : "loading");

    private static El Cap(string text) => new El(Tag.P, new Text(text)).Class("muted");

    [Example("Messages", "State loading", "Whatever waits looks the same: a button shows its spinner, a place that waits for content is a skeleton (never a pulsing line of text or a bare spinner), and anything busy, a form being sent or a list fetching more, fades and takes no tap.", typeof(Deferred))]
    private static IComponent StateLoadingExample()
    {
        // show
        return new Card("catalog.states.loading",
            new El(Tag.Div,
                Cap("Button that is sending"),
                new El(Tag.Div, StateButton("go", "common.save", busy: true), StateButton("", "common.save", busy: true), StateButton("danger", "common.delete", busy: true)).Class("cluster"),
                Cap("Part that arrives later (Deferred)"),
                StateSkeleton(box: true),
                Cap("Notification panel while it fetches (dimmed)"),
                new El(Tag.Div, new El(Tag.Div, new El(Tag.Span, new Text("Loading")).Class("sr-only"),
                    new El(Tag.Span).Class("skeleton").Class("title").Set(Attr.AriaHidden, "true"),
                    new El(Tag.Span).Class("skeleton").Set(Attr.AriaHidden, "true"),
                    new El(Tag.Span).Class("skeleton").Class("short").Set(Attr.AriaHidden, "true")).Class("notice-loading")).Class("notice-panel").Set(Attr.Of("aria-busy"), "true"),
                Cap("Page or list that waits"),
                StateSkeleton(box: false),
                Cap("Form being sent (the fields stay)"),
                new El(Tag.Div, new El(Tag.Input).Class("input").Set(Attr.Type, "text").Set(Attr.Of("value"), "Water the plants")).Class("field").Set(Attr.Of("aria-busy"), "true")).Class("stack")) { Id = "st-loading" };
        // end
    }

    [Example("Messages", "State empty", "Every empty place is the same EmptyState: an icon, one sentence, an action when it helps. A table, a day list, a live feed, a chart and a spark without data write it, in a smaller size where the place is small. A search or filter that finds nothing writes NoMatches instead: the bar stays, with a way to reset the filters.", typeof(EmptyState), typeof(NoMatches), typeof(Table<>), typeof(LiveFeed), typeof(Chart), typeof(Spark))]
    private static IComponent StateEmptyExample()
    {
        // show
        Column<Row>[] columns = [new("catalog.table.name", static (ref Html h, Row r) => h.Text(r.Title))];
        return new Card("catalog.states.empty",
            new El(Tag.Div,
                Cap("Empty state (list card)"),
                new EmptyState(Ic.Bookmark, "catalog.empty.title", "catalog.empty.text", "/base/catalog", "catalog.page.action"),
                Cap("No matches (a filter is on)"),
                new NoMatches("/base/catalog"),
                Cap("Table without rows"),
                new Table<Row>([], columns, "catalog.empty.title"),
                Cap("Day list without entries"),
                new DayList<Spend>([], static r => r.Day, "catalog.live.days.label", static (ref Html h, Spend r) => h.Text(r.Name)) { Today = Today },
                Cap("Live feed without rows"),
                new LiveFeed("catalog.live.feed.label", []) { TitleKey = "catalog.live.feed.title" },
                Cap("Chart without data"),
                new Chart("catalog-chart-empty", [new ChartSeries("A")], []) { TitleKey = "catalog.live.chart.title" },
                Cap("Spark without values"),
                new Spark([])).Class("stack")) { Id = "st-empty" };
        // end
    }

    [Example("Messages", "State error", "A problem with one thing (a field, a job, a file, a part that did not load) is the warning mark and the words in the danger colour, with Try again on the same line where it helps; a problem with the whole form or page is the danger notice, and the error page stays.", typeof(Notice), typeof(ErrorCard))]
    private static IComponent StateErrorExample()
    {
        // show
        var state = Wrong("title", "required");
        El Retry() => new El(Tag.Button, new Text("Try again")).Class("btn").Class("sm").Class("ghost").Set(Attr.Type, "button");
        return new Card("catalog.states.error",
            new El(Tag.Div,
                Cap("Notice about the whole form"),
                Notice.Danger("catalog.notice.danger"),
                Cap("Field"),
                new Form(Here, new FormControl("title", "catalog.field.title", state, maxLength: 100).Required()),
                Cap("Job"),
                new El(Tag.Div, new El(Tag.Div, new Icon(Ic.Alert), new El(Tag.Span, new Text("The job stopped: the disk is full.")), Retry()).Class("line-error").Class("job-error")).Class("job"),
                Cap("File drop"),
                new El(Tag.P, new Icon(Ic.Alert), new El(Tag.Span, new Text("This file is too large."))).Class("drop-error").Class("line-error"),
                Cap("Part that did not arrive"),
                new El(Tag.Div, new Icon(Ic.Alert), new El(Tag.Span, new Text("This part could not be loaded.")), Retry()).Class("line-error"),
                Cap("Error page"),
                new ErrorCard(404)).Class("stack")) { Id = "st-error" };
        // end
    }

    [Example("Messages", "State disabled", "Everything that cannot be used now fades to half, shows the not-allowed cursor and takes no hover or tap, with its label still readable: buttons, fields, switches, check boxes, chips and menu items.", typeof(Chips), typeof(Menu))]
    private static IComponent StateDisabledExample()
    {
        // show
        return new Card("catalog.states.disabled",
            new El(Tag.Div,
                Cap("Buttons"),
                new El(Tag.Div, StateButton("go", "common.save", disabled: true), StateButton("", "common.edit", disabled: true), StateButton("danger", "common.delete", disabled: true), StateButton("ghost", "catalog.btn.quiet", disabled: true)).Class("cluster"),
                Cap("Field"),
                new El(Tag.Div, new El(Tag.Input).Class("input").Set(Attr.Type, "text").Set(Attr.Of("value"), "A field that cannot be changed").Flag(Attr.Disabled)).Class("field"),
                Cap("Check box"),
                new El(Tag.Label, new El(Tag.Input).Set(Attr.Type, "checkbox").Flag(Attr.Disabled), new Text(" A check box that is off limits")).Class("check"),
                Cap("Chips (the second cannot be chosen now)"),
                new Chips("catalog.states.disabled", new Chip("/base/catalog", null, Text: "Chip"), new Chip("/base/catalog", null, Text: "Chip, not available", Disabled: true)),
                Cap("Menu items (the second is not available now)"),
                new El(Tag.Div,
                    new El(Tag.A, new Text("Open")).Class("menu-item").Set(Attr.Href, "/base/catalog"),
                    new El(Tag.A, new Text("Export, not available")).Class("menu-item").Set(Attr.AriaDisabled, "true"))).Class("stack")) { Id = "st-disabled" };
        // end
    }
}
