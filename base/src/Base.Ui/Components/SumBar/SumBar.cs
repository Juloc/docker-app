using System.Globalization;

namespace Base.Ui;

/// <summary>The figure of a <see cref="SumBar"/>: a number in large writing and a word ("34,112 mails"). <paramref name="live"/> gives it <c>data-pick-sum</c>, which <c>PickBoard.js</c> writes.</summary>
public sealed class SumFigure(string figure, string? word = null, bool live = false) : IComponent
{
    /// <summary>More words that only a wide screen shows, after <c>word</c>.</summary>
    public string? More { get; init; }

    public void Write(ref Html h)
    {
        h.Open(Tag.Span); h.Class("sum-figure"u8);
        h.Open(Tag.B); if (live) h.Flag(Attr.Data("pick-sum")); h.Text(figure); h.Close(Tag.B);
        if (word is not null) { h.Gap(); h.Open(Tag.Span); h.Class("sum-word"u8); h.Text(word); h.Close(Tag.Span); }
        if (More is not null) { h.Gap(); h.Open(Tag.Span); h.Class("sum-word"u8); h.Class("sum-long"u8); h.Text(More); h.Close(Tag.Span); }
        h.Close(Tag.Span);
    }
}

/// <summary>
/// A key of a <see cref="SumBar"/>: a button of the form <paramref name="formId"/> (or a link, <see cref="Href"/>) with an icon and words. <see cref="ShortOnPhone"/>: a phone shows the icon alone (the words stay for a screen reader).
/// <see cref="NeedsPick"/>: off while <c>PickBoard.js</c> counts nothing.
/// </summary>
public sealed class SumKey(string labelKey, string icon, string? formId = null) : IComponent
{
    public string? Name { get; init; }
    public string Value { get; init; } = "";
    public string? Href { get; init; }
    public bool Primary { get; init; }
    public bool ShortOnPhone { get; init; }
    public bool NeedsPick { get; init; }
    public bool Disabled { get; init; }
    /// <summary>A word a script of the app knows the link by (<c>data-group</c>).</summary>
    public string? Group { get; init; }

    public void Write(ref Html h)
    {
        var tag = Href is null ? Tag.Button : Tag.A;
        h.Open(tag); ButtonLook.Classes(ref h, Primary ? ButtonKind.Primary : ButtonKind.Neutral, false, false);
        if (ShortOnPhone) h.Class("short-phone"u8);
        if (Href is not null) { h.Set(Attr.Href, Href); if (Group is not null) h.Set(Attr.Data("group"), Group); }
        else
        {
            h.Set(Attr.Type, "submit");
            if (formId is not null) h.Set(Attr.FormId, formId);
            if (Name is not null) { h.Set(Attr.NameOf, Name); h.Set(Attr.Value, Value); }
            if (NeedsPick) h.Flag(Attr.Data("pick-need"));
            if (Disabled) h.Flag(Attr.Disabled);
        }
        if (ShortOnPhone) h.AttrT(Attr.Title, labelKey);
        Icon.WriteSmall(ref h, icon);
        h.Open(Tag.Span); h.Class("sum-label"u8); h.T(labelKey); h.Close(Tag.Span);
        h.Close(tag);
    }
}

/// <summary>A quiet set-in link of a <see cref="SumBar"/> with an icon, a figure and words that only a wide screen shows ("418 to the trash, look"). <paramref name="mark"/>: <c>PickBoard.js</c> adds the counts of the tiles with this mark into the figure.</summary>
public sealed class SumLink(string href, string icon, string figure, string words, string? mark = null) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.A); h.Class("sum-link"u8); h.Set(Attr.Href, href); h.Flag(Attr.Data("pick-keep"));
        Icon.WriteSmall(ref h, icon);
        h.Open(Tag.B); if (mark is not null) h.Set(Attr.Data("pick-sum"), mark); h.Text(figure); h.Close(Tag.B);
        h.Open(Tag.Span); h.Class("sum-long"u8); h.Gap(); h.Text(words); h.Close(Tag.Span);
        h.Close(Tag.A);
    }
}

/// <summary>A thin track that fills as <paramref name="done"/> of <paramref name="total"/>; without a total (0) it shows an empty track.</summary>
public sealed class SumTrack(int done, int total, string labelKey) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Progress); h.Class("sum-track"u8); h.AttrT(Attr.AriaLabel, labelKey);
        h.Set(Attr.Of("max"), Math.Max(1, total).ToString(CultureInfo.InvariantCulture));
        h.Set(Attr.Value, Math.Clamp(done, 0, Math.Max(1, total)).ToString(CultureInfo.InvariantCulture));
        h.Close(Tag.Progress);
    }
}

/// <summary>
/// The floating bar at the bottom of a page of choices (decision 990): a figure, a few quiet pieces and the keys, in one rounded plate over the content. The keys are the base's buttons (a button of a form elsewhere on the page
/// names it with <see cref="Button.FormId"/>).
/// </summary>
public sealed class SumBar(string labelKey, params IComponent[] parts) : IComponent
{
    /// <summary>
    /// A part of this server asked every two seconds, while something runs: it answers the bar again (<c>SumBar.js</c> puts it in place), and with <see cref="Done"/> set the named parts of the page at that address are put in place (<c>data-swap</c>, as <c>b-swap</c> does; only a page without any is loaded). Without script
    /// the page says what stood when it was written.
    /// </summary>
    public string? Follow { get; init; }
    /// <summary>Set by the part of <see cref="Follow"/> when the run has ended: where the page goes on.</summary>
    public string? Done { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/SumBar.css");
        if (Follow is not null || Done is not null) h.Use("c/SumBar.js");
        h.Open(Tag.BSumBar); h.Class("sum-bar"u8); h.Set(Attr.Role, "region"); h.AttrT(Attr.AriaLabel, labelKey);
        if (Follow is not null) h.Set(Attr.UrlOf("data-follow"), Follow);
        if (Done is not null) h.Set(Attr.UrlOf("data-done"), Done);
        foreach (var p in parts) p.Write(ref h);
        h.Close(Tag.BSumBar);
    }
}
