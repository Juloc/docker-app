using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>The examples of the coloured cards (<c>ColorCard</c>, <c>ColorCardGrid</c>). Same rules as <c>CatalogueExamples.cs</c>.</summary>
internal static partial class CatalogueExamples
{
    [Example("Records and totals", "Coloured cards", "ColorCardGrid and ColorCard: a thing as one coloured surface with white writing: a plate, a tick, the name (a link over the whole card), a large figure and up to two facts. The colour is a class that sets --card-color, or a category. Off greys it; a note says what is wrong.", typeof(ColorCard), typeof(ColorCardGrid), typeof(ColorPlate), typeof(ColorNote), Wide = true)]
    private static IComponent ColorCardsExample()
    {
        // show
        static ColorCard Thing(int cat, string name, string? figure, bool done = true, ColorNote? note = null) => new(name)
        {
            Color = "cat-" + cat, Href = "/base/catalog", Off = !done, Note = note,
            Plate = new ColorPlate("Sample", "Sample Store") { Color = "cat-" + cat },
            Keys = new TickButton("/base/catalog", done, "catalog.p7a.tick.named") { LabelValues = [("title", name)] },
            Figure = figure is null ? null : new Text(figure),
            Foot = new Text("Updated today"), Tail = new Text("…0042"),
        };
        return new ColorCardGrid([
            Thing(1, "Loyalty card", "1 240 points"),
            Thing(2, "Cellar shelf with a name that is far longer than any card has room for", "18 boxes"),
            Thing(3, "Garden shed", null),
            Thing(4, "Old scanner", "0", false),
            Thing(5, "Printer", "12 %", note: new ColorNote(Ic.Alert, new Text("Ink is low"), "/base/catalog")),
            Thing(6, "Door sensor", "21 °C", note: new ColorNote(Ic.Key, new Text("Sign in"), "/base/catalog") { Beside = true }),
        ]);
        // end
    }

    [Example("Records and totals", "One coloured card", "ColorCardGrid with one card, and the small plate of a row (ColorPlate with Small).", typeof(ColorCardGrid), typeof(ColorPlate))]
    private static IComponent ColorCardOneExample()
    {
        // show
        return new El(Tag.Div,
            new ColorCardGrid([new ColorCard("Loyalty card") { Color = "cat-6", Figure = new Text("40 points") }]),
            new ColorPlate("Sample", "Sample Store") { Color = "cat-6", Small = true }).Class("stack");
        // end
    }

    [Example("Records and totals", "Coloured head of a page", "ColorCard with Size Large or Compact: the head of a thing's own page with its sign (ColorSign, a pencil where it may be changed) or its state (ColorState). Compact becomes a short head below 1200 px.", typeof(ColorCard), typeof(ColorSign), typeof(ColorState), typeof(ColorCardSize))]
    private static IComponent ColorCardHeadExample()
    {
        // show
        static IComponent Mark() => new ColorSign(new Avatar("Shed") { IconName = Ic.Folder, Cat = 0, Square = true }) { Href = "/base/catalog", LabelKey = "catalog.nav.open" };
        return new El(Tag.Div,
            new ColorCard("Garden shed") { Color = "cat-2", Size = ColorCardSize.Large, Plate = new ColorPlate("Shed", "Garden shed") { Color = "cat-2" }, Sign = Mark(), Label = new Text("Boxes"), Figure = new Text("18"), Line = new Text("2 are empty"), Foot = new Text("Counted today") },
            new ColorCard("Sample Store, the branch with the long name") { Color = "cat-5", Size = ColorCardSize.Compact, NameWraps = true, Plate = new ColorPlate("Sample", "Sample Store") { Color = "cat-5" }, State = new ColorState(Ic.CheckCircle, new Text("Read today")), Label = new Text("Together"), Figure = new Text("1 240 points"), Line = new Text("3 cards") }).Class("stack");
        // end
    }
}
