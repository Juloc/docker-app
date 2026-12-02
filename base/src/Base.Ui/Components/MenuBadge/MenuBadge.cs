namespace Base.Ui;

/// <summary>
/// The badges of the menu on every page, from the app's memory: the shell asks it for each place the signed-in person may open (the places are filtered by permission before). It MUST answer from memory (counts the app keeps current from its own
/// events, a flag it set when a write committed): no await, no database, no lock that waits, because every page of every person calls it for every place. A page's own <c>PageBody.Badge</c> wins over it. Register it as a singleton:
/// <c>services.AddSingleton&lt;IMenuBadges, MyBadges&gt;()</c>.
/// </summary>
public interface IMenuBadges
{
    /// <summary>The badge of a place for this person; <see cref="MenuBadge.None"/> for none.</summary>
    MenuBadge For(Place place, Base.Service.Caller caller);
}

/// <summary>
/// A dot or a count on a place of the menu (<c>navBadge()</c> of 0.x): <see cref="Dot"/> is the accent dot (something new), a count is a red number (99 or more shows <c>99+</c>), <see cref="Mark"/> a red <c>!</c> (needs a look).
/// A page gives it from what it has already read (<c>PageBody.Badge</c>), so it costs no trip: the frame reads nothing of its own (SHELL-01), and a count that must be asked for is a deferred part or comes over a live channel (design 1.0, section 6).
/// </summary>
public readonly record struct MenuBadge
{
    private readonly int _count;      // 0: the dot, -1: the mark, else the count

    private MenuBadge(int count) => _count = count;

    public static MenuBadge Dot => new(0);
    public static MenuBadge Mark => new(-1);

    /// <summary>A count; none (zero or less) is no badge at all: <c>Of(0)</c> is <see cref="None"/>.</summary>
    public static MenuBadge Of(int count) => count > 0 ? new(count) : None;

    /// <summary>No badge.</summary>
    public static MenuBadge None => new(int.MinValue);

    public bool IsNone => _count == int.MinValue;
    public bool IsDot => _count == 0;
    public bool IsMark => _count == -1;
    public int Count => _count > 0 ? _count : 0;

    /// <summary>Writes the badge into the link of a place (the side list) or the pill of a phone tab: the shape as 0.x drew it, and the words for a screen reader.</summary>
    internal void Write(ref Html h)
    {
        if (IsNone) return;
        h.Open(Tag.Span); h.Class("nav-badge"u8); h.Class(IsDot ? "dot"u8 : "count"u8);
        if (!IsDot)
        {
            h.Open(Tag.Span); h.Set(Attr.AriaHidden, "true");
            if (IsMark) h.Text("!"); else if (_count > 99) h.Text("99+"); else h.Number(_count);
            h.Close(Tag.Span);
        }
        h.Open(Tag.Span); h.Class("sr-only"u8);
        if (IsDot) h.T("shell.badge_new");
        else { if (!IsMark) { h.Number(_count); h.Text(" "); } h.T("shell.badge_attention"); }
        h.Close(Tag.Span);
        h.Close(Tag.Span);
    }
}
