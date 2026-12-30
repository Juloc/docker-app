using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>
/// The charts of the kit in the new look (the owner, 19 Dec): one chart part in a raised card with a set-in plot, every kind with sample data of five series over 7 days, 30 days or 12 months, and under it the data selector (range and series, plain links
/// that work without script and are swapped in place with script). The data are <see cref="ChartSample"/>; an app gives its own.
/// </summary>
internal static partial class CatalogueExamples
{
    // ---- Charts ----

    private static IComponent Demo(string id, string titleKey, ChartKind kind, int height)
    {
        var pick = ChartPick.Read(id, Catalogue.Pick, ChartSample.Names.Count);
        var today = ChartSample.Today;
        return new Chart(id, ChartSample.Series(pick.Active), ChartSample.Points(pick.Range, pick.Active, today)) { TitleKey = titleKey, Kind = kind, Height = height, Select = pick.Select(Catalogue.Path, "group=charts", ChartSample.Names) };
    }

    [Example("Charts", "Chart area stacked", "Stacked areas, the default kind (form Plate): solid plates in the vivid chart colours in a raised card, the plot set in, soft dotted guides and a legend of raised chips (with script they hide a layer). Under it the data selector: a range (7 d, 30 d, 12 mo) and one chip per series. It is a set of plain links (the page reads ChartPick from its query and builds the chart again), so it works without script; with script a click swaps the chart in place.", typeof(Chart), typeof(ChartSeries), typeof(ChartPoint), typeof(ChartMath), typeof(ChartPick))]
    private static IComponent ChartAreaExample()
    {
        // show
        var pick = ChartPick.Read("catalog-area", Catalogue.Pick, ChartSample.Names.Count);        // ?catalog-area-r=30d&catalog-area-s=10111
        var points = ChartSample.Points(pick.Range, pick.Active, ChartSample.Today);
        return new Chart("catalog-area", ChartSample.Series(pick.Active), points)
        {
            TitleKey = "catalog.chart.area",
            Height = 220,
            Select = pick.Select("/base/catalog", "group=charts", ChartSample.Names),
        };
        // end
    }

    [Example("Charts", "Chart bars", "Grouped vertical bars (Kind = ChartKind.Bars): one raised bar per series side by side, the scale the highest single value. With the selector under it.", typeof(Chart), typeof(ChartKind))]
    private static IComponent ChartBarsExample() =>
        // show
        Demo("catalog-bars", "catalog.chart.bars", ChartKind.Bars, 220);
        // end

    [Example("Charts", "Chart bars stacked", "Stacked vertical bars (Kind = ChartKind.BarsStacked): one bar per place, the series on top of each other, the scale the highest sum.", typeof(Chart), typeof(ChartKind))]
    private static IComponent ChartBarsStackedExample() =>
        // show
        Demo("catalog-stacked", "catalog.chart.stacked", ChartKind.BarsStacked, 220);
        // end

    [Example("Charts", "Chart bars horizontal", "Horizontal bars (Kind = ChartKind.BarsHorizontal) for a ranking: one row per channel with this period against the one before, raised bars on the set-in plot. Stacked rows are ChartKind.BarsHorizontalStacked (below).", typeof(Chart), typeof(ChartKind))]
    private static IComponent ChartBarsHorizontalExample()
    {
        // show
        var pick = ChartPick.Read("catalog-hbars", Catalogue.Pick, 2);
        var rows = ChartSample.Compare(pick.Range, pick.Active, ChartSample.Today);
        ChartSeries[] all = [ChartSeries.Keyed("catalog.chart.now", 0), ChartSeries.Keyed("catalog.chart.before", 4)];
        return new Chart("catalog-hbars", pick.Active.Select(i => all[i]).ToArray(), rows)
        {
            TitleKey = "catalog.chart.hbars",
            Kind = ChartKind.BarsHorizontal,
            Height = 230,
            Select = pick.Select("/base/catalog", "group=charts", ["This period", "Period before"], colours: [0, 4]),      // a chip has the colour of its series (not its index)
        };
        // end
    }

    [Example("Charts", "Chart bars horizontal stacked", "Horizontal stacked bars (Kind = ChartKind.BarsHorizontalStacked): one row per place with the series end to end.", typeof(Chart), typeof(ChartKind))]
    private static IComponent ChartBarsHorizontalStackedExample()
    {
        // show
        var pick = ChartPick.Read("catalog-hstacked", Catalogue.Pick, ChartSample.Names.Count, 0);
        var points = ChartSample.Points(pick.Range, pick.Active, ChartSample.Today);
        return new Chart("catalog-hstacked", ChartSample.Series(pick.Active), points)
        {
            TitleKey = "catalog.chart.hstacked",
            Kind = ChartKind.BarsHorizontalStacked,
            Height = pick.Range == "7d" ? 230 : pick.Range == "30d" ? 400 : 340,
            Select = pick.Select("/base/catalog", "group=charts", ChartSample.Names),
        };
        // end
    }

    [Example("Charts", "Chart lines", "Several smooth lines (Kind = ChartKind.Lines), one per series, each with a dot on its places (up to 16 places) and a soft lift; the scale is the highest single value. The tip and the keys of the legend work as on the other kinds.", typeof(Chart), typeof(ChartKind))]
    private static IComponent ChartLinesExample() =>
        // show
        Demo("catalog-lines", "catalog.chart.lines", ChartKind.Lines, 220);
        // end

    [Example("Charts", "Chart close to its values", "A course that would be a flat line from zero: a chart of lines with Scale = ChartScale.Close (round steps around the values, the numbers at the bottom and the top written too) and a target line with its name (Targets). The other kinds take target lines as well, but always start at zero. A series may take a category colour (Cat).", typeof(Chart), typeof(ChartScale), typeof(ChartTarget), typeof(ChartSeries))]
    private static IComponent ChartScaleExample()
    {
        // show
        double[] weight = [84.3, 83.8, 84.0, 83.1, 82.4, 82.6, 81.7, 81.2, 80.9, 80.1];
        var points = weight.Select((kg, i) => new ChartPoint("", [kg]) { Day = ChartSample.Today.AddDays(i - weight.Length + 1) }).ToArray();
        return new Chart("catalog-scale", [ChartSeries.Keyed("catalog.chart.weight") with { Cat = 2 }], points)
        {
            TitleKey = "catalog.chart.scale",
            Kind = ChartKind.Lines,
            Height = 220,
            Scale = ChartScale.Close,
            Targets = [ChartTarget.Keyed("catalog.chart.goal", 80)],
        };
        // end
    }

    [Example("Charts", "Chart with gaps", "Two lines on one axis where a series has days without a value (double.NaN): the line ends and begins again, a day alone is a dot, the hidden table says \"no value\" and the scale ignores it. Only a chart of lines.", typeof(Chart), typeof(ChartSeries), typeof(ChartPoint))]
    private static IComponent ChartGapsExample()
    {
        // show
        var no = double.NaN;
        double[] file = [84.3, 83.8, 84.0, 83.1, no, no, 82.0, no, 80.9, 80.4];
        double[] there = [no, no, no, 83.4, 82.9, 82.6, 81.9, 81.3, no, no];
        var points = file.Select((kg, i) => new ChartPoint("", [kg, there[i]]) { Day = ChartSample.Today.AddDays(i - file.Length + 1) }).ToArray();
        return new Chart("catalog-gaps", [ChartSeries.Keyed("catalog.gaps.file") with { Cat = 1 }, ChartSeries.Keyed("catalog.gaps.there") with { Cat = 0 }], points)
        {
            TitleKey = "catalog.gaps.title",
            Kind = ChartKind.Lines,
            Scale = ChartScale.Close,
        };
        // end
    }

    [Example("Charts", "Chart donut", "A whole in parts (Kind = ChartKind.Donut): each series is a part with its total over the places, the sum and a legend of chips with value and share; its three looks are under Forms of the chart of parts.", typeof(Chart), typeof(ChartKind))]
    private static IComponent ChartDonutExample() =>
        // show
        Demo("catalog-donut", "catalog.chart.donut", ChartKind.Donut, 220);
        // end

    [Example("Charts", "Chart on a card", "A chart on a card of the page's own (Bare: no plate) with its legend under the plot (Legend = ChartLegend.Under; UnderReversed names the last series first; None writes no legend).", typeof(Chart), typeof(ChartLegend))]
    private static IComponent ChartOnCardExample() =>
        new Card(null, new Chart("cat-oncard", [new("Spent", 0), new("Even", 9)], [new("1", [3, 4]), new("2", [6, 8]), new("3", [11, 12])]) { Bare = true, Legend = ChartLegend.UnderReversed, Height = 150 });

    [Example("Charts", "Chart with legend", "A chart without a selector writes its own legend: raised keys for the series. With script a key is a button that hides or shows its layer (the scale and the table stay, the tip leaves it out); without script the legend is plain text. A selector whose chips pick series replaces this legend.", typeof(Chart))]
    private static IComponent ChartLegendExample()
    {
        // show
        int[] on = [0, 1, 2, 3];
        return new Chart("catalog-legend", ChartSample.Series(on), ChartSample.Points("12m", on, ChartSample.Today)) { TitleKey = "catalog.chart.legend", Height = 220 };
        // end
    }

    [Example("Charts", "Chart data selector", "The selector alone (ChartSelect): a set-in track with a white raised key on the chosen part, a list of plain links. ChartPick reads the choice from the query (range and which series are on, never all off) and writes the links; with script (Chart.js) a click fetches the page and puts the new chart in place.", typeof(ChartSelect), typeof(ChartChoice), typeof(ChartPick))]
    private static IComponent ChartSelectExample()
    {
        // show
        var pick = ChartPick.Read("catalog-select", Catalogue.Pick, ChartSample.Names.Count);
        return new ChartSelect(
            [new("7 d", "/base/catalog?group=charts&catalog-select-r=7d", pick.Range == "7d"), new("30 d", "/base/catalog?group=charts&catalog-select-r=30d", pick.Range == "30d"), new("12 mo", "/base/catalog?group=charts&catalog-select-r=12m", pick.Range == "12m")],
            [new("Web", "/base/catalog?group=charts", true) { Colour = 0 }, new("Mobile", "/base/catalog?group=charts", false) { Colour = 1 }]);
        // end
    }

    [Example("Charts", "Spark and meter", "The small ones in the same look: a sparkline (a line with a soft area, in a colour) and a meter (a raised fill on a set-in track), in a card with a number.", typeof(Spark), typeof(Meter))]
    private static IComponent ChartSmallExample()
    {
        // show
        var today = ChartSample.Today;
        var rows = new IComponent[ChartSample.Names.Count];
        for (var s = 0; s < rows.Length; s++)
        {
            var values = ChartSample.Points("30d", [s], today).Select(p => p.Values[0]).ToArray();
            rows[s] = new ListRow(new Lead(Ic.Activity), new Text(ChartSample.Names[s]),
                new Spark(values) { Cat = s, Label = ChartSample.Names[s] + ", 30 days" },
                new Meter((int)values.Sum() / 30, 90) { Cat = s, Bare = true, LabelText = ChartSample.Names[s] });
        }
        return new Card("catalog.chart.now", new RowList(rows) { Variant = ListVariant.Dense }) { Flush = true };
        // end
    }
}
