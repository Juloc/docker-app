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

/// <summary>The colour of a count on a place of the menu: <c>Alert</c> (red, the one every app has), <c>Accent</c> (something waits) or <c>Amber</c> (something that closes a security hole waits). Only a count has a tone.</summary>
public enum MenuBadgeTone
{
    Alert, Accent, Amber,
    /// <summary>A plain grey number without a plate (decision 946): a count that is only good to know, such as the unread mails of each account.</summary>
    Quiet,
}

/// <summary>
/// A mark or a count on a place of the menu (<c>navBadge()</c> of 0.x): <see cref="Dot"/> (the name stays) is the small info icon in the accent (something new; it was a dot, which the owner forbids as a status), a count is a red number (99 or more shows <c>99+</c>), <see cref="Mark"/> a red <c>!</c> (needs a look).
/// A page gives it from what it has already read (<c>PageBody.Badge</c>), so it costs no trip: the frame reads nothing of its own (SHELL-01), and a count that must be asked for is a deferred part or comes over a live channel (design 1.0, section 6).
/// </summary>
public readonly record struct MenuBadge
{
    private readonly int _count;      // 0: the dot, -1: the mark, else the count

    private MenuBadge(int count, MenuBadgeTone tone = MenuBadgeTone.Alert) { _count = count; Tone = tone; }

    /// <summary>The colour of the count (<see cref="MenuBadgeTone"/>).</summary>
    public MenuBadgeTone Tone { get; }

    public static MenuBadge Dot => new(0);
    public static MenuBadge Mark => new(-1);

    /// <summary>A count; none (zero or less) is no badge at all: <c>Of(0)</c> is <see cref="None"/>.</summary>
    public static MenuBadge Of(int count) => count > 0 ? new(count) : None;

    /// <summary>A count in a tone an app asks for; none (zero or less) is no badge.</summary>
    public static MenuBadge Of(int count, MenuBadgeTone tone) => count > 0 ? new(count, tone) : None;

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
        if (Tone != MenuBadgeTone.Alert) h.Use("c/MenuBadge.css");
        // something new is the small icon "info" in the size of the count's pill, never a dot (the owner forbids a dot as a status)
        h.Open(Tag.Span); h.Class("nav-badge"u8); h.Class("count"u8); if (IsDot) h.Class("glyph"u8); if (Tone == MenuBadgeTone.Accent) h.Class("nv-accent"u8); else if (Tone == MenuBadgeTone.Amber) h.Class("nv-amber"u8); else if (Tone == MenuBadgeTone.Quiet) h.Class("nv-quiet"u8);
        if (IsDot) Icon.WriteSmall(ref h, Ic.Info);
        else
        {
            h.Open(Tag.Span); h.Set(Attr.AriaHidden, "true");
            if (IsMark) h.Text("!"); else if (_count > 99) h.Text("99+"); else h.Number(_count);
            h.Close(Tag.Span);
        }
        h.Open(Tag.Span); h.Class("sr-only"u8);
        if (IsDot) h.T("shell.badge_new");
        else if (Tone == MenuBadgeTone.Quiet) h.Number(_count);      // good to know, nothing to attend to
        else { if (!IsMark) { h.Number(_count); h.Text(" "); } h.T("shell.badge_attention"); }
        h.Close(Tag.Span);
        h.Close(Tag.Span);
    }
}

/// <summary>
/// The badges of the menu as they are now for one caller, which the base's part answers with after the event <c>menu</c> (<c>MenuCountsLive</c>, decision 1040): each place the caller may open with its badge, asked of
/// <see cref="IMenuBadges"/> and written as the frame writes it. <paramref name="allows"/> is the permission check of the request.
/// </summary>
public sealed class MenuBadgeSnapshot(ShellInfo info, Base.Service.Caller caller, Func<string, bool> allows) : IComponent
{
    public void Write(ref Html h) => ShellFrame.Badges(ref h, info, allows, caller);
}
