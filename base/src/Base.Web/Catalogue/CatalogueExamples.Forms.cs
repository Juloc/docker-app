using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>The two forms of the charts and small measures and the three forms of an area, side by side (decision 953): one and several series, zero, very small, very large and a long name.</summary>
internal static partial class CatalogueExamples
{
    private static readonly string[] FormDays = ["Mo", "Tu", "We", "Th", "Fr", "Sa", "Su"];
    private const string LongName = "North-west region with a very long name";

    private static ChartPoint[] FormPoints(params double[][] series) =>
        [.. FormDays.Select((d, i) => new ChartPoint(d, [.. series.Select(s => s[i])]))];

    private static readonly double[] Planned = [12, 18, 9, 22, 15, 7, 0], Done = [10, 14, 0.2, 17, 13, 5, 3], Late = [2, 3, 6, 4, 1, 0, 1];

    private static Chart FormChart(string id, ChartKind kind, PartForm form, int count, IReadOnlyList<ChartTarget>? targets = null)
    {
        ChartSeries[] all = [new("Planned", 0), new("Done", 4), new("Late", 6)];
        var points = FormPoints([.. new[] { Planned, Done, Late }.Take(count)]);
        return new Chart(id, all.Take(count).ToArray(), points) { Kind = kind, Form = form, Height = 190, Targets = targets };
    }

    [Example("Charts", "Forms of the columns", "Vertical bars in form A (raised plates) and form B (a pill in a groove): one series, several side by side and stacked, with a target line. An app says its default once (BaseAppOptions.Look with Forms), a chart may name its own (Form).", typeof(Chart), typeof(PartForm), typeof(PartForms), Wide = true)]
    private static IComponent FormColumnsExample() =>
        // show
        new El(Tag.Div,
            new PanelRow((1, FormChart("f-col-a1", ChartKind.Bars, PartForm.A, 1)), (1, FormChart("f-col-b1", ChartKind.Bars, PartForm.B, 1))),
            new PanelRow((1, FormChart("f-col-a2", ChartKind.Bars, PartForm.A, 2, [new(20, "Goal")])), (1, FormChart("f-col-b2", ChartKind.Bars, PartForm.B, 2, [new(20, "Goal")]))),
            new PanelRow((1, FormChart("f-col-a3", ChartKind.BarsStacked, PartForm.A, 3)), (1, FormChart("f-col-b3", ChartKind.BarsStacked, PartForm.B, 3)))).Class("stack");
        // end

    private static Chart FormRows(string id, ChartKind kind, PartForm form, int count, IReadOnlyList<ChartTarget>? targets = null)
    {
        ChartSeries[] all = count == 1 ? [new("Open")] : [new("Open", 0), new("Late", 4), new("Done", 6)];
        double[][] rows = [[14, 6, 20], [9, 11, 15], [18, 0.2, 22], [0, 8, 12]];
        string[] names = ["North", "South", LongName, "West"];
        return new Chart(id, all.Take(count).ToArray(), [.. names.Select((n, i) => new ChartPoint(n, [.. rows[i].Take(count)]))]) { Kind = kind, Form = form, Targets = targets };
    }

    [Example("Charts", "Forms of the horizontal bars", "Rows in form A (names beside the bars, the value at each end) and form B (a ranking, the value above a groove): one series, several and stacked, with a target line.", typeof(Chart), typeof(PartForm), Wide = true)]
    private static IComponent FormRowsExample() =>
        // show
        new El(Tag.Div,
            new PanelRow((1, FormRows("f-row-a1", ChartKind.BarsHorizontal, PartForm.A, 1)), (1, FormRows("f-row-b1", ChartKind.BarsHorizontal, PartForm.B, 1))),
            new PanelRow((1, FormRows("f-row-a2", ChartKind.BarsHorizontal, PartForm.A, 3, [new(16, "Goal")])), (1, FormRows("f-row-b2", ChartKind.BarsHorizontal, PartForm.B, 3, [new(16, "Goal")]))),
            new PanelRow((1, FormRows("f-row-a3", ChartKind.BarsHorizontalStacked, PartForm.A, 3)), (1, FormRows("f-row-b3", ChartKind.BarsHorizontalStacked, PartForm.B, 3)))).Class("stack");
        // end

    private static Chart FormArea(string id, AreaForm form, bool stacked)
    {
        double[] rate = [46, 55, 50, 62, 58, 71, 66, 57, 68, 79, 74, 86, 82, 91];
        double[][] state = [[6, 8, 7, 11, 10, 12, 14, 13], [4, 5, 6, 5, 8, 9, 8, 10], [2, 3, 3, 4, 4, 6, 7, 7]];
        ChartSeries[] all = [new("Open", 0), new("Late", 4), new("Done", 6)];
        var points = stacked
            ? Enumerable.Range(0, 8).Select(i => new ChartPoint("D" + (i + 1), [state[0][i], state[1][i], state[2][i]])).ToArray()
            : Enumerable.Range(0, 14).Select(i => new ChartPoint((i + 1) + ".", [rate[i]])).ToArray();
        return new Chart(id, stacked ? all : [new("Rate in %")], points) { AreaForm = form, Targets = stacked ? null : [new(80, "Goal")] };
    }

    [Example("Charts", "Forms of an area", "The area chart, the default kind, as Plate (default), Band and dense Columns: one series with a target line, and three stacked (a band draws every series on its own).", typeof(Chart), typeof(AreaForm), Wide = true)]
    private static IComponent FormAreaExample() =>
        // show
        new El(Tag.Div,
            new PanelRow((1, FormArea("f-ar-c1", AreaForm.Plate, false)), (1, FormArea("f-ar-d1", AreaForm.Band, false)), (1, FormArea("f-ar-e1", AreaForm.Columns, false))),
            new PanelRow((1, FormArea("f-ar-c3", AreaForm.Plate, true)), (1, FormArea("f-ar-d3", AreaForm.Band, true)), (1, FormArea("f-ar-e3", AreaForm.Columns, true)))).Class("stack");
        // end

    private static IComponent FormSmall(PartForm form)
    {
        double[] up = [4, 6, 5, 9, 8, 12, 11, 15, 14, 19, 17, 22], down = [20, 18, 19, 15, 16, 12, 13, 9, 10, 8, 6, 7];
        return new El(Tag.Div,
            new NumberStrip("catalog.chart.now",
                new NumberBox(Ic.Activity, 1284, "catalog.chart.now") { ShowIcon = true, Sub = "+12 % since yesterday", Spark = up, SparkLabel = "Views, 4 to 22", SparkForm = form },
                new NumberBox(Ic.Alert, 7, "catalog.chart.before") { ShowIcon = true, Sub = "3 less than yesterday", Spark = down, SparkForm = form }),
            new El(Tag.Div,
                new Spark([0, 0, 0, 0]) { Form = form, Tone = "ok" }, new Spark([1000000, 3, 2, 900000]) { Form = form, Tone = "warn" }, new Spark([0.001, 0.002, 0.001]) { Form = form, Tone = "danger" }).Class("stack"));
    }

    [Example("Charts", "Forms of the spark and the number tile", "The sparkline as a line with a dot on the last value (A) or small columns in a groove (B), in the number tile (ShowIcon) and alone with zeros, huge and tiny values. The tile draws the spark's form.", typeof(Spark), typeof(NumberBox), Wide = true)]
    private static IComponent FormSparkExample() =>
        // show
        new PanelRow((1, FormSmall(PartForm.A)), (1, FormSmall(PartForm.B)));
        // end

    private static IComponent FormMeters(PartForm form) => new Card("catalog.chart.now",
        new Meter(62, 100) { Form = form, LabelText = "Storage", Text = "62 of 100 GB", Mark = 80 },
        new Meter(81, 100) { Form = form, LabelText = "Processor", Tone = "warn", Mark = 80 },
        new Meter(94, 100) { Form = form, LabelText = "Error rate", Tone = "danger", Mark = 80 },
        new Meter(0, 100) { Form = form, LabelText = "Nothing yet" },
        new Meter(1, 100000) { Form = form, LabelText = "Almost nothing" },
        new Meter(1000000, 1000000) { Form = form, LabelText = LongName, Tone = "ok" },
        new Meter(40, 100) { Form = form, Bare = true, LabelText = "Bare" });

    [Example("Charts", "Forms of the meter", "A raised fill in a set-in track (A) or twenty segments (B), with a mark at a limit, zero, almost nothing, full and a long name.", typeof(Meter), Wide = true)]
    private static IComponent FormMeterExample() =>
        // show
        new PanelRow((1, FormMeters(PartForm.A)), (1, FormMeters(PartForm.B)));
        // end

    private static PanelRow FormParts(string id, double[] values, string[] names, params string[] tones)
    {
        Chart Of(ChartParts parts) => new($"{id}-{parts}", names.Select((name, i) => new ChartSeries(name, -1, i < tones.Length ? tones[i] : "")).ToArray(), [new ChartPoint("Now", values)])
        {
            Kind = ChartKind.Donut, Parts = parts, TitleKey = "catalog.chart.donut",
        };
        return new PanelRow((1, Of(ChartParts.Groove)), (1, Of(ChartParts.Ring)));
    }

    [Example("Records and totals", "Forms of the chart of parts", "A whole in parts (Kind = ChartKind.Donut) in its two forms (Parts, decision 1012): one straight groove, the standard, and a ring in a groove with a raised disc; one legend of chips. With two, three and five parts, a part of 1 %, a part of nothing and long names.", typeof(Chart), typeof(ChartParts), Wide = true)]
    private static IComponent FormPartsExample() =>
        // show
        new El(Tag.Div,
            FormParts("f-part-2", [12, 5], ["Under warranty", "Expired"], "ok", "danger"),
            FormParts("f-part-3", [14, 6, 3], ["Under warranty", "Ends soon", "Expired"], "ok", "warn", "danger"),
            FormParts("f-part-5", [42, 27, 18, 12, 8], ["Heating", "Power", "Water", "Internet and telephone for the whole house", "Waste"]),
            FormParts("f-part-t", [99, 1, 0, 30], ["Heating", "Power", "Water", "Grundstücksverwaltungsgesellschaftsbeitrag"])).Class("stack");
        // end

    private static IComponent FormRings(PartForm form) => new El(Tag.Div,
        new Card("catalog.chart.now", new El(Tag.Div,
            new Ring(0, 30) { Form = form }, new Ring(1, 30) { Form = form }, new Ring(21, 30) { Form = form }, new Ring(85, 100) { Form = form, State = "warn" },
            new Ring(30, 30) { Form = form, State = "ok" }, new Ring(95, 100) { Form = form, State = "danger", Text = "95" }).Class("form-actions")),
        new Chart("f-don-" + form, [new("Web", 0), new("Mobile", 4), new("Desktop", 6)], [new ChartPoint("", [72, 20, 8])]) { Kind = ChartKind.Donut, Form = form }).Class("stack");

    [Example("Charts", "Forms of the ring", "A groove with a raised disc (A) or a slim open ring (B), with zero, a small, a middle and a full share; a donut takes the same form.", typeof(Ring), typeof(Chart), Wide = true)]
    private static IComponent FormRingExample() =>
        // show
        new PanelRow((1, FormRings(PartForm.A)), (1, FormRings(PartForm.B)));
        // end

    // the words are the page's: here made in English for the sample; an app makes them with its formats in the person's language and time zone
    private static SparkMoment[] FormMoments(int n, Func<int, string> at, Func<int, string> span, IReadOnlyList<double> values, string word) =>
        [.. Enumerable.Range(0, n).Select(i => new SparkMoment(at(i), values[i] + " " + word, span(i)))];

    private static IComponent FormTimes(PartForm form)
    {
        double[] day = [261, 302, 288, 308, 275, 235, 236, 195, 156, 170, 151, 141, 184, 191, 246, 251, 280, 312, 340, 322, 298, 270, 244, 230];
        double[] month = [.. Enumerable.Range(0, 30).Select(i => (double)(40 + (i * 37 + 11) % 45))];
        double[] few = [3, 7, 11];
        var hours = FormMoments(day.Length, i => $"{i:00}:00", i => $"{i:00}:00 to {(i + 1) % 24:00}:00", day, "requests");
        var days = FormMoments(month.Length, i => $"{i + 1} Nov", i => $"{i + 1} November", month, "visits");
        var short3 = FormMoments(few.Length, i => $"{i + 9:00}:00", i => $"{i + 9:00}:00 to {i + 10:00}:00", few, "refused");
        return new El(Tag.Div,
            new NumberStrip("catalog.chart.now",
                new NumberBox(Ic.Activity, 246, "catalog.chart.now") { ShowIcon = true, Spark = day, SparkLabel = "Requests of the day", SparkMoments = hours, SparkForm = form },
                new NumberBox(Ic.Alert, 11, "catalog.chart.before", "/base/catalog?group=charts") { ShowIcon = true, Spark = few, SparkLabel = "Refused this morning", SparkMoments = short3, SparkForm = form }),
            new Card("catalog.chart.now", new Spark(month) { Moments = days, Label = "Visits of the month", Form = form })).Class("stack");
    }

    [Example("Charts", "Spark with its times", "A spark that is given one SparkMoment per value names the first, middle and last time under it; a mouse, a finger or the arrow keys show the time and the value: a day by hours, a month by days and three points, in both forms, one of them in a link.", typeof(Spark), typeof(SparkMoment), typeof(NumberBox), Wide = true)]
    private static IComponent FormTimesExample() =>
        // show
        new PanelRow((1, FormTimes(PartForm.A)), (1, FormTimes(PartForm.B)));
        // end
}
