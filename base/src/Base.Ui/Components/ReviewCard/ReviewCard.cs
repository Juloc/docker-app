namespace Base.Ui;

/// <summary>
/// A list of changes that are proposed and confirmed one by one (the AI's way of tidying): a <see cref="ReviewGroup"/> with one choice for all of it, and in it a <see cref="ReviewCard"/> for each entry. A script of the app may read the
/// <c>data-</c> attributes it gives; the look and what shows and hides are the part's.
/// </summary>
public sealed class ReviewGroup(IComponent title, int count, IComponent choice, IReadOnlyList<IComponent> cards) : IComponent
{
    /// <summary>A quiet sentence under the head; null: none.</summary>
    public IComponent? Note { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/ReviewCard.css"); h.Use("c/FieldForms.css");
        h.Open(Tag.Div); h.Class("rv-group"u8);
        h.Open(Tag.Div); h.Class("rv-group-head"u8);
        h.Open(Tag.H3); title.Write(ref h); h.Open(Tag.Span); h.Class("muted"u8); h.Text(count.ToString(System.Globalization.CultureInfo.InvariantCulture)); h.Close(Tag.Span); h.Close(Tag.H3);
        choice.Write(ref h);
        h.Close(Tag.Div);
        if (Note is not null) { h.Open(Tag.P); h.Class("rv-note"u8); Note.Write(ref h); h.Close(Tag.P); }
        foreach (var c in cards) c.Write(ref h);
        h.Close(Tag.Div);
    }
}

/// <summary>One fact of a <see cref="ReviewCard"/>'s small line. <paramref name="Lead"/> (an icon or a mark) stands before it; <paramref name="Replaced"/> is hidden while the card has a <see cref="ReviewMark.Replaces"/> mark that says it.</summary>
public sealed record ReviewFact(IComponent Words, IComponent? Lead = null, bool Replaced = false, bool Reason = false);

/// <summary>
/// One change a <see cref="ReviewCard"/> would make, with a key that takes it back; shown only while <paramref name="Words"/> says something. <see cref="Spark"/> puts a spark before it, <see cref="ByAi"/> shows it (while the value is still the AI's).
/// </summary>
public sealed record ReviewMark(string Field, string Words, IComponent Key)
{
    public bool Spark { get; init; }
    public bool ByAi { get; init; }

    /// <summary>This mark says before and after of the fact with <see cref="ReviewFact.Replaced"/>, which then is not named twice.</summary>
    public bool Replaces { get; init; }

    /// <summary>Data attributes for the app's script (<c>data-mark</c> is the field's name already).</summary>
    public (string Name, string Value)[] Data { get; init; } = [];
}

/// <summary>
/// One proposed change as a calm card: its box, its title (which unfolds its <see cref="Fields"/>), its own small choice, a mark for each value that changes, and a small line of facts. Unticked it stays, and is paler.
/// </summary>
/// <param name="tick">The box (a <see cref="CheckList"/> of one row); its words are for a screen reader.</param>
/// <param name="title">The title.</param>
/// <param name="choice">The card's own choice (a <see cref="FormSelect"/> with a hidden label).</param>
public sealed class ReviewCard(IComponent tick, string title, IComponent choice) : IComponent
{
    public IReadOnlyList<ReviewMark> Marks { get; init; } = [];
    public IReadOnlyList<ReviewFact> Facts { get; init; } = [];

    /// <summary>What the title unfolds. A field shown only while a choice of the card is "new" is a <see cref="ReviewNew"/>.</summary>
    public IReadOnlyList<IComponent> Fields { get; init; } = [];

    /// <summary>Hidden fields that travel with the card.</summary>
    public IReadOnlyList<IComponent> Hidden { get; init; } = [];

    public (string Name, string Value)[] Data { get; init; } = [];

    public void Write(ref Html h)
    {
        h.Use("c/ReviewCard.css"); h.Use("c/FieldForms.css");
        var box = new El(Tag.Div, [.. Hidden.Take(1), tick, new El(Tag.Details, new El(Tag.Summary, new Text(title)).Class("rv-title")).Class("rv-open"), choice]).Class("rv-card");
        box.Add(new El(Tag.Div, [.. Marks.Select(Mark)]).Class("rv-marks"));
        if (Facts.Count > 0) box.Add(new El(Tag.Div, [.. Facts.Select(Fact)]).Class("rv-meta"));
        box.Add(new El(Tag.Div, [.. Fields]).Class("rv-fields"));
        foreach (var x in Hidden.Skip(1)) box.Add(x);
        foreach (var (name, value) in Data) box.Set(Attr.Data(name), value);
        box.Write(ref h);
    }

    private static IComponent Mark(ReviewMark m)
    {
        List<IComponent> parts = m.Spark ? [new Icon(Ic.Spark)] : [];
        parts.Add(new El(Tag.Span, new Text(m.Words)));
        parts.Add(m.Key);
        var mark = new El(Tag.Span, [.. parts]).Class("rv-mark").Set(Attr.Data("mark"), m.Field);
        if (m.ByAi) mark.Class("by-ai");
        if (m.Replaces) mark.Set(Attr.Data("replaces"), "");
        foreach (var (name, value) in m.Data) mark.Set(Attr.Data(name), value);
        return m.Words.Length > 0 ? mark : mark.Set(Attr.Hidden, "");
    }

    private static IComponent Fact(ReviewFact f)
    {
        var span = f.Lead is null ? new El(Tag.Span, f.Words) : new El(Tag.Span, f.Lead, new El(Tag.Span, f.Words));
        if (f.Replaced) span.Class("rv-replaced"); else if (f.Reason) span.Class("rv-why");
        return span;
    }
}

/// <summary>A field of a <see cref="ReviewCard"/> shown only while a choice of the card holds the value <c>new</c> (the name of a new list).</summary>
public sealed class ReviewNew(IComponent field) : IComponent
{
    public void Write(ref Html h) => new El(Tag.Div, field).Class("rv-new").Write(ref h);
}

/// <summary>The quiet underlined key under the fields of a <see cref="ReviewCard"/> ("all fields"): posts its form with the name and value given.</summary>
public sealed class ReviewMore(string textKey, string name, string value) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/ReviewCard.css");
        new El(Tag.Button, new T(textKey)).Set(Attr.Type, "submit").Set(Attr.NameOf, name).Set(Attr.Value, value).Class("rv-more").Write(ref h);
    }
}

/// <summary>The × of a <see cref="ReviewMark"/>: posts <c>name=value</c> (without script the page takes the change back).</summary>
public sealed class ReviewUndo(string name, string value, string label) : IComponent
{
    public void Write(ref Html h) => new El(Tag.Button, new Icon(Ic.X)).Set(Attr.Type, "submit").Set(Attr.NameOf, name).Set(Attr.Value, value).Set(Attr.AriaLabel, label).Write(ref h);
}
