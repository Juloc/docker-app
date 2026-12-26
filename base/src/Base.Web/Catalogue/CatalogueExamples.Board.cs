using System.Globalization;
using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>The board of a start page (decision 1066) with six made-up cards. It really can be arranged: what each device shows travels in the address (nothing is kept), so the example works without script too.</summary>
internal static partial class CatalogueExamples
{
    [Example("Records and totals", "Widget board", "The cards of a start page on the page itself (decision 1066): one markup for computer and phone (4 and 2 columns by classes), arranged in place for each device apart. Press Arrange: a bar with computer or phone, reset and done; every card in a dashed frame with keys to change, widen and remove; below what can be added. With script a card is dragged (mouse at once, finger after a short hold, the page scrolls at its edges), the focused card moves with the arrows, + and - set its width, Delete removes it. Without script the keys back and forward take the place of dragging. BoardChange.Read says what a post asks; the page keeps it where it likes (here in the address).", typeof(WidgetBoard), typeof(WidgetBoardEdit), typeof(BoardCard), typeof(BoardPlace), typeof(BoardOffer), typeof(BoardChange), typeof(BoardDevice), typeof(BoardDo), Wide = true)]
    private static IComponent WidgetBoardExample()
    {
        // show
        // state: what this person keeps for each device (ids and widths in order); the address here, a setting in an app
        var state = CatalogueBoard.Read(Catalogue.Pick("wb"));
        var cards = CatalogueBoard.Cards(state, Catalogue.Here("edit=1"));
        if (Catalogue.Pick("edit") != "1")
            return new El(Tag.Div,
                new LinkButton(CatalogueBoard.Address(Catalogue.Here("edit=1"), state), "catalog.board.arrange", ButtonKind.Neutral) { IconName = Ic.Edit },
                new WidgetBoard(cards)).Class("stack");
        // the page reads the post with BoardChange.Read(form) and applies it to what it keeps (here: CatalogueBoard.Apply)
        return new WidgetBoardEdit(CatalogueBoard.Address(Catalogue.Here("hint=board"), state) + "&edit=1" + (Catalogue.Pick("bare") == "1" ? "&bare=1" : ""), CatalogueBoard.Address(Catalogue.Here(), state), cards)
        {
            Device = Catalogue.Pick("device") switch { "phone" => BoardDevice.Phone, "pc" => BoardDevice.Wide, _ => null },
            Pool = CatalogueBoard.Offers,
            OwnHref = Catalogue.Here(),
        };
        // end
    }
}

/// <summary>The made-up board of the catalogue: six cards, what each device shows as one short text (<c>worth1.in1~worth2</c>: computer, then phone), and what a press does with it.</summary>
internal static class CatalogueBoard
{
    internal sealed record State(List<(string Id, int Width)> Pc, List<(string Id, int Width)> Phone)
    {
        public List<(string Id, int Width)> Of(BoardDevice device) => device == BoardDevice.Phone ? Phone : Pc;
    }

    private static readonly (string Id, string Name, int Pc, int Phone)[] All =
        [("worth", "Net worth", 1, 2), ("income", "Income", 1, 1), ("spending", "Spending", 1, 1), ("budgets", "Budgets", 1, 2), ("important", "Important", 2, 2), ("trend", "Net worth, 12 months", 2, 2)];

    internal static IReadOnlyList<BoardOffer> Offers { get; } = [.. All.Select(c => new BoardOffer(c.Id, c.Name))];

    internal static State Standard() => new(
        [.. All.Select(c => (c.Id, c.Pc))],
        [.. new[] { "worth", "income", "spending", "important", "budgets", "trend" }.Select(id => (id, All.First(c => c.Id == id).Phone))]);

    /// <summary>The state a <c>wb</c> of the address says; only known cards, once each, with a width the device allows. Nothing or nonsense: the standard.</summary>
    internal static State Read(string? text)
    {
        var halves = text?.Split('~');
        return halves is [var pc, var phone] ? new State(List(pc, 4), List(phone, 2)) : Standard();
    }

    private static List<(string, int)> List(string text, int most)
    {
        var list = new List<(string, int)>();
        foreach (var item in text.Split('.', StringSplitOptions.RemoveEmptyEntries).Take(All.Length))
        {
            var id = item[..^1];
            var width = item[^1] - '0';
            if (width >= 1 && width <= most && All.Any(c => c.Id == id) && list.All(x => x.Item1 != id)) list.Add((id, width));
        }
        return list;
    }

    internal static string Write(State state) => Half(state.Pc) + "~" + Half(state.Phone);

    private static string Half(List<(string Id, int Width)> list) => string.Join('.', list.Select(x => x.Id + x.Width.ToString(CultureInfo.InvariantCulture)));

    /// <summary>The address with the state in its query, before a fragment if it has one.</summary>
    internal static string Address(string address, State state)
    {
        var at = address.IndexOf('#');
        var (head, anchor) = at < 0 ? (address, "") : (address[..at], address[at..]);
        return head + (head.Contains('?') ? "&" : "?") + "wb=" + Write(state) + anchor;
    }

    /// <summary>What a press does with the kept state (an app does the same with its setting).</summary>
    internal static State Apply(State state, BoardChange change)
    {
        var list = state.Of(change.Device);
        switch (change.Do)
        {
            case BoardDo.Order:
                var order = change.Ids.Select(id => list.FindIndex(x => x.Id == id)).Where(i => i >= 0).Select(i => list[i]).ToList();
                order.AddRange(list.Where(x => !change.Ids.Contains(x.Id)));
                list.Clear(); list.AddRange(order);
                break;
            case BoardDo.Width:
                for (var i = 0; i < list.Count; i++) if (list[i].Id == change.Id) list[i] = (list[i].Id, change.Width);
                break;
            case BoardDo.Remove:
                list.RemoveAll(x => x.Id == change.Id);
                break;
            case BoardDo.Add:
                if (All.FirstOrDefault(c => c.Id == change.Card) is { Id: not null } card && list.All(x => x.Id != card.Id)) list.Add((card.Id, change.Device == BoardDevice.Phone ? card.Phone : card.Pc));
                break;
            case BoardDo.Reset:
                list.Clear(); list.AddRange(Standard().Of(change.Device));
                break;
        }
        return state;
    }

    internal static BoardCard[] Cards(State state, string edit)
    {
        BoardPlace? At(List<(string Id, int Width)> list, string id) => list.FindIndex(x => x.Id == id) is var i && i >= 0 ? new BoardPlace(i, list[i].Width) : null;
        return [.. All.Select(c => new BoardCard(c.Id, c.Name, Body(c.Id)) { Wide = At(state.Pc, c.Id), Phone = At(state.Phone, c.Id), EditHref = c.Id is "important" ? null : edit })];
    }

    private static IComponent Body(string id) => id switch
    {
        "worth" => Figure(Ic.Coin, "150,034", "Net worth", 4),
        "income" => Figure(Ic.ArrowDown, "3,150", "Income", 7),
        "spending" => Figure(Ic.ArrowUp, "1,486", "Spending", 2),
        "budgets" => new Card("catalog.board.budgets",
            new Meter(248, 300) { LabelText = "Groceries", Cat = 7 },
            new Meter(121, 150) { LabelText = "Leisure", Cat = 2 },
            new Meter(74, 100) { LabelText = "Travel", Cat = 5 }),
        "important" => new Card("catalog.board.important", new RowList(
            new ListRow(new Lead(Ic.Clock), new Text("Cancel the gym by 31 December"), new Text("Else it runs on for a year")),
            new ListRow(new Lead(Ic.TrendUp), new Text("Electricity gets dearer"), new Text("From March 71 instead of 64 a month")),
            new ListRow(new Lead(Ic.Bang), new Text("An unusual payment"), new Text("Dentist on 14 November")))) { Flush = true },
        _ => new Card("catalog.board.trend", new Spark([140, 141, 142, 141, 143, 144, 146, 147, 147, 148, 149, 150]) { Label = "Net worth over 12 months: 140 to 150 thousand" }),
    };

    private static IComponent Figure(string icon, string number, string name, int colour) =>
        new Card(null, new NumberStrip("catalog.board.figure", new NumberBox(icon, number, "catalog.board.figure") { LabelText = name, ShowIcon = true, Cat = colour }));
}
