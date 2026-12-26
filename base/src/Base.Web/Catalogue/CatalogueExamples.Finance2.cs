using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>The examples of the money pages' parts: cards by day, card columns, the head of an item, the share bar, rows with a slot or a fold, cards that wrap.</summary>
internal static partial class CatalogueExamples
{
    [Example("Records and totals", "Days as cards", "DayList with HeadAbove: every day is one raised card with its head above it, days to come are flat, a line with a word (DividerKey) stands between them and today. Dense keeps one card per day. DaySelectButton with an icon is a key of the action pill and of the phone's top bar.", typeof(DayList<>), typeof(DaySelectButton), Wide = true)]
    private static IComponent DayCardsExample()
    {
        // show
        var rows = new List<Spend>(Spending(0, 3));
        rows.Insert(0, new(new Guid(98, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0), Today.AddDays(2), "Rent", "Landlord", -780.00m));
        return new El(Tag.Div,
            new DayList<Spend>(rows, static r => r.Day, "catalog.live.days.label", static (ref Html h, Spend r) => h.Text(r.Name))
            {
                Sub = static (ref Html h, Spend r) => h.Text(r.Place),
                Amount = static (ref Html h, Spend r) => h.Text(Money(r.Amount)),
                Quiet = static r => r.Day > Today,
                Today = Today,
                Id = "days-cards",
                HeadAbove = true, Dense = true, DividerKey = "catalog.fin.planned",
                SelectInBar = true,
                Selection = new TableSelection<Spend>(Here, "spend-cards", static (ref Html h, Spend r) => h.SetValue(Attr.Value, r.Id), new BulkAction("common.delete", "delete", Ic.Trash, ButtonKind.QuietDanger)),
            },
            new ActionBar(null, null, new DaySelectButton("days-cards") { IconName = Ic.CheckAll }));
        // end
    }

    [Example("Records and totals", "Columns of cards", "CardColumns: two or three columns that each stack cards of their own height; three from 1000 px of content, two from 680 px, one below, where CardColumn.PhoneOrder says what comes first. CardGrid: cards that wrap by the width, one per row on a phone.", typeof(CardColumns), typeof(CardColumn), typeof(CardGrid), Wide = true)]
    private static IComponent CardColumnsExample() =>
        // show
        new El(Tag.Div,
            new CardColumns(
                new CardColumn(new Card("catalog.fin.attention", new Text("Gym: cancel until 31 December"), new Text("Power gets dearer from March"), new Text("A new subscription was found"))) { PhoneOrder = 2 },
                new CardColumn(new Card("catalog.fin.next", new Text("Streaming, 25 Dec"), new Text("Phone, 27 Dec")), new Card("catalog.fin.ended", new Text("1 contract"))) { PhoneOrder = 3 },
                new CardColumn(new Card("catalog.fin.fixed", new Text("1,004.04 a month"))) { PhoneOrder = 1 }),
            new CardGrid(
                new Card(null, new Meter(1240, 3000) { LabelText = "Holiday", Text = "1,240 of 3,000" }),
                new Card(null, new Meter(600, 1800) { LabelText = "Bicycle", Text = "600 of 1,800", Cat = 3 }, new Text("20 short this month")),
                new Card(null, new Meter(5000, 5000) { LabelText = "Reserve", Text = "reached", Tone = "ok" }))).Class("stack");
        // end

    [Example("Records and totals", "Head of an item", "ItemHead with Figures (one large amount, or up to three labelled figures) and Tiles (facts with an icon tile). It is a component of its own and also the Head of an ItemPage.", typeof(ItemHead), typeof(ItemFigure), typeof(ItemTile), Wide = true)]
    private static IComponent ItemHeadFiguresExample() =>
        // show
        new El(Tag.Div,
            new ItemHead
            {
                Lead = new Lead(Ic.Folder, "cat-6 cat-soft"), NameText = "Market Hall", SubText = "Today, 22 December",
                Figures = [new(null, new Text("-48.37"))],
                Tiles =
                [
                    new(Ic.Folder, "catalog.fin.category", new Text("Food")) { Cat = 6 },
                    new(Ic.Globe, "catalog.fin.account", new Text("Current account ...9012")) { Cat = 0, Href = "/base/catalog" },
                    new(Ic.Edit, "catalog.fin.purpose", new Text("Weekly shopping")) { Cat = 3 },
                    new(Ic.Clock, "catalog.fin.contract", new Text("none")) { Cat = 7 },
                ],
            },
            new ItemHead
            {
                Lead = new Lead(Ic.Calendar, "cat-3 cat-soft"), NameText = "Example Fitness Studio With A Long Name", SubText = "Leisure, monthly",
                Figures =
                [
                    new("catalog.fin.costs", new Text("29.90")) { Sub = new Text("358.80 a year") },
                    new("catalog.fin.next_payment", new Text("28 Dec")) { Sub = new Text("in 6 days") },
                    new("catalog.fin.cancel_by", new Text("31 Dec")) { Sub = Badge.OfText("9 days", BadgeKind.Gone) },
                ],
            }).Class("stack");
        // end

    [Example("Records and totals", "Share bar with legend", "ShareBar: the total large, one bar cut into the parts in their category colours, a legend with every value, and figures under it.", typeof(ShareBar), typeof(Share))]
    private static IComponent ShareBarExample() =>
        // show
        new Card("catalog.fin.fixed", new ShareBar("catalog.fin.fixed",
            new Share("Home", 883.99, "883.99", 3), new Share("Travel", 58, "58.00", 5), new Share("Leisure", 29.90, "29.90", 2),
            new Share("Subscriptions", 26.98, "26.98", 4), new Share("Insurance with a very long name", 5.17, "5.17", 7))
        {
            Total = "1,004.04", TotalKey = "catalog.fin.a_month",
            Foot = [new("catalog.fin.a_year", new Text("12,048")), new("catalog.fin.until_end", new Text("96.87"))],
        });
        // end

    [Example("Records and totals", "Rows with a chart, amount and fold", "ListRow.Slot holds a small chart or meter: beside the text on a wide row, under it on a narrow one, the amount (RowAmount) stays at the right. ListRow.Fold makes the same row open (details); buttons at its end do not toggle it.", typeof(ListRow), typeof(RowAmount), Wide = true)]
    private static IComponent SlotRowsExample() =>
        // show
        new Card("catalog.fin.budgets", new RowList(
            new ListRow(new Lead(Ic.Folder, "cat-6 cat-soft"), new Text("Food"), Badge.OfText("tight", BadgeKind.Gone), new RowAmount(new Text("52 left"), new Text("5.20 a day")))
            { Slot = new Meter(298, 350) { LabelText = "Spent", Text = "298 of 350", Cat = 6 } },
            new ListRow(new Lead(Ic.Calendar, "cat-3 cat-soft"), new Text("Leisure"), new Text("7 months"), new RowAmount(new Text("29 left")))
            { Slot = new Spark([110, 260, 95, 130, 118, 115, 121]) { Label = "121 this month" } },
            new ListRow(new Lead(Ic.Globe, "cat-5 cat-soft"), new Text("Travel with a very long category name"), new Text("2 subcategories, 25 bookings"),
                new RowAmount(new Text("94")), new LinkButton("/base/catalog", "common.edit", ButtonKind.Quiet) { IconName = Ic.Edit, IconOnly = true })
            { Slot = new Meter(94, 120) { LabelText = "26 left of 120", Text = "", Cat = 5 }, Fold = [new Text("Train: 58.00"), new Text("Bus: 36.00")], Open = true },
            new ListRow(new Lead(Ic.Info, "cat-1 cat-soft"), new Text("Other"), new Text("no budget"), new RowAmount(new Text("48")))
            { Fold = [new Text("Gifts: 24.90")] }))
        { Flush = true };
        // end
}
