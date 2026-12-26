using System.Globalization;
using Base.Ui;

namespace Base.Web.Catalogue;

/// <summary>The examples of <c>DayMarks</c> (decision 1050). Everything shown is made up; a tap is kept in the address (<c>?marks=</c>), so it works without a store. Same rules as <c>CatalogueExamples.cs</c>.</summary>
internal static partial class CatalogueExamples
{
    [Example("Calendar", "Day marks", "Rows by up to seven days with round signs one can tick: done, planned, skipped, missed, nothing and does not fit, each with a shape of its own. The head is the week grid's (today in a circle), the end of a row is words with a small bar or a key, a part can stand under a row, a resting row is pale. A sign is a small form; with script only its row is swapped. Narrower than 700 px of its own box the signs stand under the name and the head stays at the top.", typeof(DayMarks), typeof(MarkRow), typeof(DayMark), typeof(MarkState), typeof(MarkEnd), typeof(DayHead), Wide = true)]
    private static IComponent DayMarksExample()
    {
        // show
        return new DayMarks("catalog.daymarks.label", MarkDays(),
        [
            MarkRow("stretch", "Stretching", "15 min · daily", Ic.Activity, 2, "DDDDPPP", "07:30", new MarkEnd("4 of 7", 4, 7)),
            MarkRow("walk", "A walk", "30 min · daily", Ic.MapPin, 8, "DXDPPPP", "13:00", new MarkEnd("2 of 7", 2, 7)),
            MarkRow("training", "Training", "60 min · 3 times a week", Ic.Bolt, 1, "DS....P", "17:00", new MarkEnd("1 of 3", 1, 3)),
            MarkRow("clean", "Clean the flat", "90 min · Saturdays", Ic.Spark, 4, ".....C.", "", new MarkEnd("0 of 1", 0, 1)) with
            {
                Under = new El(Tag.Div, new El(Tag.Span, new Text("Saturday is full.")).Class("late-text"), new LinkButton("/base/catalog", "catalog.daymarks.take", ButtonKind.Primary) { IconName = Ic.Calendar }).Class("cluster"),
            },
            MarkRow("evening", "Evening round", "paused", Ic.Moon, 7, ".......", "", new MarkEnd(new LinkButton("/base/catalog", "catalog.daymarks.resume", ButtonKind.Tonal) { IconName = Ic.Refresh })) with { Pale = true },
        ]);
        // end
    }

    [Example("Calendar", "Day marks on a phone", "The same part in a narrow box: the name and the end of a row on one line, the seven signs under their days, each at least 44 px high to the touch and as wide as its column.", typeof(DayMarks))]
    private static IComponent DayMarksNarrowExample()
    {
        // show
        return new DayMarks("catalog.daymarks.label", MarkDays(),
        [
            MarkRow("read", "Reading", "30 min · daily", Ic.Book, 0, "DDXPPPP", "20:30", new MarkEnd("2 of 7", 2, 7)),
            MarkRow("piano", "Piano", "20 min · 5 times a week", Ic.Music, 6, "DD.PP.P", "16:30", new MarkEnd("2 of 5", 2, 5)),
        ]);
        // end
    }

    [Example("Calendar", "Day marks, small", "The last weeks of one thing: a row for each week with seven small signs that only say. No card, no head, no keys; each sign has its day and its state as words for a screen reader.", typeof(DayMarks))]
    private static IComponent DayMarksSmallExample()
    {
        // show
        static MarkRow Week(string id, string title, params MarkState[] states) => new(id, title) { Cat = 8, Cells = [.. states.Select(s => new DayMark(s))] };
        return new DayMarks("catalog.daymarks.label", MarkDays(),
        [
            Week("w50", "Week 50", MarkState.Done, MarkState.Done, MarkState.Missed, MarkState.Done, MarkState.Done, MarkState.Skipped, MarkState.Done),
            Week("w51", "Week 51", MarkState.Done, MarkState.Missed, MarkState.Done, MarkState.Done, MarkState.Done, MarkState.None, MarkState.None),
        ]) { Small = true };
        // end
    }

    // Monday 21 to Sunday 27 December, today is Thursday
    private static DayHead[] MarkDays() => [.. Enumerable.Range(1, 7).Select(i => new DayHead(i, 20 + i, i == 4))];

    // one letter a day: D done, P planned, S skipped, X missed, . nothing, C does not fit; a tapped sign (in ?marks=) turns into done or back
    private static MarkRow MarkRow(string id, string title, string sub, string icon, int cat, string week, string time, MarkEnd end)
    {
        var tapped = Catalogue.Pick("marks") ?? "";
        var cells = week.Select((c, i) =>
        {
            var state = c switch { 'D' => MarkState.Done, 'P' => MarkState.Planned, 'S' => MarkState.Skipped, 'X' => MarkState.Missed, 'C' => MarkState.Conflict, _ => MarkState.None };
            var key = id + "." + i.ToString(CultureInfo.InvariantCulture);
            if (tapped.Split(',').Contains(key)) state = state == MarkState.Done ? MarkState.Planned : MarkState.Done;
            var note = state is MarkState.Done or MarkState.Planned ? time : null;
            return c switch
            {
                '.' => new DayMark(state),
                'C' => new DayMark(state) { Href = "/base/catalog" },
                _ => new DayMark(state) { Note = note, Action = Catalogue.Here("hint=marks"), Fields = [("key", key), ("marks", tapped)] },
            };
        }).ToArray();
        return new MarkRow(id, title) { Sub = sub, Icon = icon, Cat = cat, Cells = cells, End = end };
    }
}
