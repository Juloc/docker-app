namespace Base.Ui;

/// <summary>Which rows of the two columns of a <see cref="NeedsList"/> show (pure; the owner's rule of 24 December 2026).</summary>
internal static class NeedsPlan
{
    /// <summary>The most "soon" shows before "Show all".</summary>
    public const int Most = 3;

    /// <summary>From so many rows a column is set closer.</summary>
    public const int Tight = 6;

    /// <summary>What presses now is never held back. What comes soon shows three alone, and beside "now" one more than stands there (two at least, three at most), so both columns end about level.</summary>
    public static (int Now, int Soon) Shown(int now, int soon, bool all) => (now, all ? soon : Math.Min(soon, now == 0 ? Most : Math.Clamp(now + 1, 2, Most)));

    /// <summary>The column the quiet lines stand under: the one with fewer rows; null (under both) when they are level or one column is empty.</summary>
    public static NeedStep? Under(int nowShown, int soonShown) =>
        nowShown == 0 || soonShown == 0 || nowShown == soonShown ? null : nowShown < soonShown ? NeedStep.Now : NeedStep.Soon;
}

/// <summary>
/// "Braucht dich": what needs the person, each with up to two keys of one size. In two forms. As a list (the default): a heading with the count of what is open, the first <see cref="Rows"/> rows and "Show all", one look for every row; an empty list says so. As two columns (<see cref="Lanes"/>): "Now" then "Soon" side by side from 900 px of its own width, "Now" first below that; an empty column gives its width to the other,
/// whose keys then stand at the end of the row; "Now" always shows all (closer from six), "Soon" as <see cref="NeedsPlan.Shown"/> says; the counts are of what is still open; what is only good to know (<see cref="NeedStep.Note"/>) is a quiet line
/// without keys under the shorter column, last when they are one under the other. The part always writes its element, so a page can wrap it in a <see cref="SwapPart"/> or a <see cref="LiveRegion"/>; with script a row that left fades and the others
/// glide (<c>NeedsList.js</c>). Without script everything works: the keys are forms and links, "Show all" is a link.
/// </summary>
public sealed class NeedsList(IReadOnlyList<Need> needs) : IComponent
{
    /// <summary>The id on the page, stable between two answers; two lists of one page need two.</summary>
    public string Id { get; init; } = "needs";

    /// <summary>Two columns by how pressing (<see cref="Need.Step"/>).</summary>
    public bool Lanes { get; init; }

    /// <summary>The list's heading (a text key).</summary>
    public string TitleKey { get; init; } = "needs.title";

    /// <summary>How many rows the list shows before "Show all" (at least 1). The columns have their own rule.</summary>
    public int Rows { get; init; } = 2;

    /// <summary>The list without its heading, for a row that stands alone where the page already says what it is. Every row shows: nothing is held back without a way to it.</summary>
    public bool Headless { get; init; }

    /// <summary>Show everything (the page read it from its address).</summary>
    public bool All { get; init; }

    /// <summary>The address of this page with "all" turned the other way: what "Show all" and "Show less" lead to. Needed as soon as something is held back.</summary>
    public string? MoreHref { get; init; }

    public void Write(ref Html h)
    {
        Check();
        h.Use("c/NeedsList.css");
        h.Use("c/NeedsList.js");
        h.Use("c/NeedKeys.css");
        h.Open(Tag.BNeeds); h.Class("nl"u8); h.Class(Lanes ? "nl-columns" : "nl-listform"); h.Set(Attr.Id, Id);
        if (Lanes) Columns(ref h); else List(ref h);
        h.Close(Tag.BNeeds);
    }

    private void Check()
    {
        if (!Swap.IsName(Id)) throw new ArgumentException("A list's id is 1 to 40 characters of a-z, 0-9, dot, dash, underscore.");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var need in needs)
            if (!Swap.IsName(need.Id) || !seen.Add(need.Id)) throw new ArgumentException("A need's id is 1 to 40 characters of a-z, 0-9, dot, dash, underscore, once in its list.");
    }

    private void List(ref Html h)
    {
        if (needs.Count == 0)
        {
            new EmptyState(Ic.CheckCircle, "needs.done") { Compact = true }.Write(ref h);
            return;
        }
        var shown = All || Headless ? needs.Count : Math.Min(needs.Count, Math.Max(1, Rows));
        if (!Headless)
        {
            h.Open(Tag.Div); h.Class("nl-head"u8);
            h.Open(Tag.H2); h.T(TitleKey);
            h.Gap(); h.Open(Tag.Span); h.Class("nl-open"u8); h.Number(needs.Count(n => !n.Done)); h.Close(Tag.Span);
            h.Close(Tag.H2);
            if (needs.Count > Math.Max(1, Rows)) More(ref h, "ghost");
            h.Close(Tag.Div);
        }
        h.Open(Tag.Ul); h.Class("nl-tray"u8); h.Class("nl-side"u8);
        foreach (var need in needs.Take(shown)) new NeedRow(Id, need, keys: true).Write(ref h);
        h.Close(Tag.Ul);
    }

    private void Columns(ref Html h)
    {
        var now = needs.Where(n => n.Step == NeedStep.Now).ToList();
        var soon = needs.Where(n => n.Step == NeedStep.Soon).ToList();
        var know = needs.Where(n => n.Step is NeedStep.Note or NeedStep.None).ToList();
        if (now.Count + soon.Count + know.Count == 0) return;
        var shown = NeedsPlan.Shown(now.Count, soon.Count, All);
        h.Open(Tag.Div); h.Class("nl-lanes"u8);
        if (now.Count > 0 && soon.Count > 0) h.Class("nl-two"u8);
        switch (NeedsPlan.Under(shown.Now, shown.Soon))
        {
            case NeedStep.Now: h.Class("nl-under-now"u8); break;
            case NeedStep.Soon: h.Class("nl-under-soon"u8); break;
        }
        var alone = now.Count == 0 || soon.Count == 0;
        Column(ref h, now, shown.Now, "nl-now", Ic.Alert, "needs.now", alone, more: false);
        // the link stands as soon as "soon" holds something back, and stays to close it again
        Column(ref h, soon, shown.Soon, "nl-soon", Ic.Clock, "needs.soon", alone, more: soon.Count > NeedsPlan.Shown(now.Count, soon.Count, false).Soon);
        if (know.Count > 0)
        {
            h.Open(Tag.Ul); h.Class("nl-know"u8);
            foreach (var need in know) new NeedRow(Id, need, keys: false).Write(ref h);
            h.Close(Tag.Ul);
        }
        h.Close(Tag.Div);
    }

    private void Column(ref Html h, List<Need> all, int shown, string step, string icon, string wordKey, bool alone, bool more)
    {
        if (all.Count == 0) return;
        h.Open(Tag.Section); h.Class("nl-lane"u8); h.Class(step);
        h.Open(Tag.Div); h.Class("nl-head"u8);
        h.Open(Tag.H2); Icon.Write(ref h, icon); h.T(wordKey);
        h.Gap(); h.Open(Tag.Span); h.Class("nl-count"u8); h.Number(all.Count(n => !n.Done)); h.Close(Tag.Span);
        h.Close(Tag.H2);
        if (more) More(ref h, "quiet");
        h.Close(Tag.Div);
        h.Open(Tag.Ul); h.Class("nl-tray"u8); if (alone) h.Class("nl-side"u8); if (shown >= NeedsPlan.Tight) h.Class("nl-tight"u8);
        foreach (var need in all.Take(shown)) new NeedRow(Id, need, keys: true).Write(ref h);
        h.Close(Tag.Ul);
        h.Close(Tag.Section);
    }

    private void More(ref Html h, string look)
    {
        var href = MoreHref ?? throw new InvalidOperationException("A list that holds rows back needs MoreHref: \"Show all\" is a link.");
        h.Open(Tag.A); h.Class("btn"u8); h.Class("sm"u8); h.Class(look); h.Class("nl-more"u8); h.Set(Attr.Href, href);
        h.T(All ? "needs.less" : "needs.all"); Icon.WriteSmall(ref h, All ? Ic.Up : Ic.Down);
        h.Close(Tag.A);
    }
}
