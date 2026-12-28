using System.Globalization;

namespace Base.Ui;

/// <summary>
/// The fields of a short entry beside each other, each as wide as the others: <see cref="Columns"/> in a row where there is room, else two; on a phone two as well (short fields: a date, a count), one under the other on a very narrow one.
/// </summary>
public sealed class EntryGrid(params IComponent[] fields) : IComponent
{
    /// <summary>The most fields in one row: 3 (the default), 4 or 5.</summary>
    public int Columns { get; init; } = 3;

    /// <summary>The order on a phone as the places of the fields (0 is the first), so what belongs together stands in one row there; null: as given.</summary>
    public int[]? OnPhone { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/EntryFields.css");
        h.Open(Tag.Div); h.Class("entry-grid"u8); if (Columns >= 4) h.Class("four"u8); if (Columns >= 5) h.Class("five"u8);
        for (var i = 0; i < fields.Length; i++)
        {
            if (OnPhone is null) { fields[i].Write(ref h); continue; }
            h.Open(Tag.Div); h.Class("entry-cell"u8); h.Class("at-" + (Array.IndexOf(OnPhone, i) + 1).ToString(CultureInfo.InvariantCulture)); fields[i].Write(ref h); h.Close(Tag.Div);
        }
        h.Close(Tag.Div);
    }
}

/// <summary>
/// A score in a <see cref="ScoreSet"/>, as a number one can type and a slider one can pull, kept in step (<c>EntryFields.js</c>); the arrow keys work in both. Only the number is posted, in the reader's own way of writing it ("8,2"), so without script the field works alone and the slider is not
/// drawn; <see cref="TryRead"/> takes a comma and a point. An empty number is "no score". The label stands above, the slider under the number; on a phone label, slider and number stand in one line. The scores of a set give their average to the
/// field with an <see cref="OwnName"/>.
/// </summary>
/// <param name="name">The name of the number in the post.</param>
/// <param name="labelKey">The text key of the label; <see cref="Label"/> writes words of the data instead.</param>
/// <param name="state">The state of the form.</param>
/// <param name="max">The highest score (the least is 0).</param>
/// <param name="step">The smallest difference one can type (0.1, 1).</param>
/// <param name="start">The score now; null for none.</param>
public sealed class ScoreField(string name, string labelKey, FormState state, decimal max, decimal step, decimal? start) : IComponent
{
    private static readonly Attr Part = Attr.Data("score"), StepBy = Attr.Data("step"), Auto = Attr.Data("score-auto"), Mean = Attr.Data("score-mean");

    /// <summary>The label as words of the data (a person's own category), written encoded; null: the text key.</summary>
    public string? Label { get; init; }

    /// <summary>How far one move of the slider goes (null: the step): a larger one is easier to hit, the exact number is typed.</summary>
    public decimal? Pull { get; init; }

    /// <summary>The field is the total of its <see cref="ScoreSet"/>, a number without a slider: the average of the scores until the person sets it. This is the name of the hidden field that says so (<c>1</c>: set by the person); null: a score like the others.</summary>
    public string? OwnName { get; init; }

    /// <summary>With <see cref="OwnName"/>: the person has set the total.</summary>
    public bool Own { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/EntryFields.css"); h.Use("kit.js");
        var invariant = CultureInfo.InvariantCulture; var id = "f-" + name; var error = state.Error(name);
        var value = state.ValueIn(h.FormId, name, start is > 0 ? start.Value.ToString("0.##", invariant).Replace(".", h.Texts.Format.Decimal, StringComparison.Ordinal) : "");
        FieldFrame.Begin(ref h, error); h.Class("score-field"u8); if (OwnName is null) h.Class("pulled"u8);
        h.Open(Tag.Div); h.Class("score-head"u8);
        h.Open(Tag.Label); h.Set(Attr.For, id); if (Label is null) h.T(labelKey); else h.Text(Label); h.Close(Tag.Label);
        if (OwnName is not null)
        {
            h.Open(Tag.Span); h.Class("score-mean"u8); h.Set(Mean, ""); if (Own || start is null) h.Flag(Attr.Hidden); h.T("score.average"); h.Close(Tag.Span);
            h.Open(Tag.Button); h.Class("score-own"u8); h.Set(Attr.Type, "button"); h.Set(Auto, ""); h.AttrT(Attr.Title, "score.take_average"); if (!Own) h.Flag(Attr.Hidden);
            h.Open(Tag.Span); h.T("score.own"); h.Close(Tag.Span); Icon.WriteSmall(ref h, Ic.Undo); h.Open(Tag.Span); h.Class("sr-only"u8); h.T("score.take_average"); h.Close(Tag.Span); h.Close(Tag.Button);
            h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, OwnName); h.Set(Attr.Value, Own ? "1" : "0"); h.Close(Tag.Input);
        }
        h.Close(Tag.Div);
        if (OwnName is null)
        {
            var at = TryRead(value, max, step, out var score) ? score ?? 0 : 0;
            h.Open(Tag.Span); h.Class("score-pull"u8);
            h.Open(Tag.Input); h.Class("rng"u8); PercentClass.Write(ref h, (int)Math.Round(at * 100 / max)); h.Set(Attr.Type, "range"); h.Set(Attr.Min, "0"); h.Set(Attr.Max, max.ToString(invariant)); h.Set(Attr.Step, (Pull ?? step).ToString(invariant)); h.Set(Attr.Value, at.ToString(invariant));
            if (Label is null) h.AttrT(Attr.AriaLabel, labelKey); else h.Set(Attr.AriaLabel, Label); h.Close(Tag.Input);
            h.Close(Tag.Span);
        }
        h.Open(Tag.Input); h.Class("input"u8); h.Set(Attr.Id, id); h.Set(Attr.NameOf, name); h.Set(Attr.Type, "text"); h.Set(Attr.Inputmode, step == decimal.Truncate(step) ? "numeric" : "decimal"); h.Set(Attr.Autocomplete, "off"); h.Set(Attr.Maxlength, "6");
        h.Set(Attr.Value, value); h.Set(Attr.Placeholder, "\u2013"); h.Set(Part, OwnName is null ? "part" : "total"); h.Set(StepBy, step.ToString(invariant)); h.Set(Attr.Data("max"), max.ToString(invariant)); FieldFrame.Described(ref h, id, null, error); h.Close(Tag.Input);
        FieldFrame.End(ref h, id, null, error);
    }

    /// <summary>Reads a posted score, written with a comma or a point: null for none (empty or 0). False for anything that is no score of this scale: too high, negative, finer than <paramref name="step"/>, no number.</summary>
    public static bool TryRead(string? raw, decimal max, decimal step, out decimal? score)
    {
        score = null;
        if (string.IsNullOrWhiteSpace(raw)) return true;
        if (raw.Length > 12 || !decimal.TryParse(raw.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number) || number > max || number % step != 0) return false;
        score = number == 0 ? null : number;
        return true;
    }

    /// <summary>The average of the scores that are given, rounded to <paramref name="step"/>; null when none is. The same sum the script shows while one pulls.</summary>
    public static decimal? Average(IEnumerable<decimal?> scores, decimal step)
    {
        decimal sum = 0; var n = 0;
        foreach (var score in scores) if (score is > 0) { sum += score.Value; n++; }
        return n == 0 ? null : Math.Round(sum / n / step, MidpointRounding.AwayFromZero) * step;
    }
}

/// <summary>The room in which scores belong together: the <see cref="ScoreField"/>s in it, wherever they stand, give their average to the one with an <see cref="ScoreField.OwnName"/>, until the person sets that one; the small key beside its label takes the average again.</summary>
public sealed class ScoreSet(params IComponent[] children) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/EntryFields.css"); h.Use("c/EntryFields.js");
        h.Open(Tag.BScores); foreach (var child in children) child.Write(ref h); h.Close(Tag.BScores);
    }
}

/// <summary>A few boxes to tick under ONE label (the lists something stands on), each row as high as a field.</summary>
public sealed class EntryChecks(string labelKey, params IComponent[] checks) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/EntryFields.css");
        h.Open(Tag.Div); h.Class("field"u8); h.Class("entry-checks"u8); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, labelKey);
        h.Open(Tag.Span); h.Class("field-label"u8); h.Set(Attr.AriaHidden, "true"); h.T(labelKey); h.Close(Tag.Span);
        foreach (var check in checks) check.Write(ref h);
        h.Close(Tag.Div);
    }
}

/// <summary>
/// An entry on its plate, as the editor of a list has it: the short fields, under them the <paramref name="note"/> and the <paramref name="scores"/>, at the right what it stands on (<paramref name="lists"/>) and the <paramref name="foot"/>, level with the rows at the
/// left. On a very wide screen the note stands in the middle as high as both rows, so the room is used and no short field grows long; on a phone everything stands in one column.
/// </summary>
public sealed class EntryLayout(IComponent fields, IComponent note, IComponent scores, IComponent lists, IComponent foot) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/EntryFields.css");
        h.Open(Tag.Div); h.Class("entry-layout"u8);
        Area(ref h, "entry-fields", fields); Area(ref h, "entry-note", note); Area(ref h, "entry-scores", scores); Area(ref h, "entry-lists", lists); Area(ref h, "entry-end", foot);
        h.Close(Tag.Div);
    }

    private static void Area(ref Html h, string name, IComponent part) { h.Open(Tag.Div); h.Class(name); part.Write(ref h); h.Close(Tag.Div); }
}

/// <summary>The foot of an entry: quiet words (saved by itself, when it was last sent) and the few keys that are not a field, under the words.</summary>
public sealed class EntryFoot(IComponent words, params IComponent[] keys) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/EntryFields.css");
        h.Open(Tag.Div); h.Class("entry-foot"u8); h.Open(Tag.P); words.Write(ref h); h.Close(Tag.P); h.Open(Tag.Div); foreach (var key in keys) key.Write(ref h); h.Close(Tag.Div); h.Close(Tag.Div);
    }
}
