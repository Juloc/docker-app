using System.Globalization;

namespace Base.Ui;

/// <summary>
/// The room of a phone's top bar (decision 877): the page's name and the keys share it half and half, and what one side does not need the other takes. The server knows the name and counts the keys, so it can say for every key that may
/// leave the bar from which screen width on it stands in it (class <c>kw-N</c>, TopBar.css); below it the same action is a line of the "⋮". By width alone: nothing is measured and nothing moves after load.
/// </summary>
/// <param name="fixedKeys">The keys that always stay: the bell and the picture, and in the top bar frame its gears.</param>
/// <param name="name">The page's name as it is shown (empty: none).</param>
/// <param name="back">The bar has a way back before the name.</param>
/// <param name="slot">The room in px a part asks for that stands in the bar in place of the name (<see cref="CalendarBar.InTopBar"/>); 0: the name counts.</param>
internal sealed class BarFit(int fixedKeys, string name, bool back, int slot = 0)
{
    private const int Key44 = 44, Edges = 32, Letter10 = 95, NamePadding = 20, NameLeast = 116;
    private const int SmallLetter10 = 79, SmallPadding = 8;     // a name that may be written a step smaller (PageBody.FitBarTitle)

    /// <summary>The name may be written at 15 px before it is cut (<see cref="PageBody.FitBarTitle"/>): it asks for less room, so a key may stand earlier.</summary>
    public bool Small { get; set; }

    /// <summary>The estimated width of the name at 17 px, or 15 px with <see cref="Small"/> (the stylesheet cuts it with "…" when the estimate is short).</summary>
    private int _name => slot > 0 ? slot : name.Length == 0 ? 0 : Small ? name.Length * SmallLetter10 / 10 + SmallPadding : name.Length * Letter10 / 10 + NamePadding;

    /// <summary>
    /// How many keys may leave the bar when no "⋮" stands for another reason (0 otherwise, the default). The last of them needs no room for a "⋮" when everything fits without one; a search key (only a page with a search has one,
    /// which the server cannot know) keeps the rule with the "⋮".
    /// </summary>
    public int Alone { get; set; }

    /// <summary>The bar has no search key at all (<see cref="PageBody.SearchInPage"/>): the last of <see cref="Alone"/> then needs no second class.</summary>
    public bool NoSearch { get; set; }

    /// <summary>The class of the key at place <paramref name="place"/> (1: the first to keep) of those that may leave the bar: it needs the fixed keys, the "⋮" and <paramref name="place"/> keys; the last one of <see cref="Alone"/> only the keys.</summary>
    public string Key(int place) => Class(Step(Width(fixedKeys + 1 + place)), place);

    /// <summary>The class of the "⋮" that stands only for what left the bar (the search is the first to leave).</summary>
    public string Rest() => Both(Step(Width(fixedKeys + Alone)), Step(Width(fixedKeys + Alone + 1)));

    private string Class(int step, int place) => place == Alone ? Both(Math.Min(step, Step(Width(fixedKeys + Alone))), step) : "kw-" + step.ToString(CultureInfo.InvariantCulture);

    // kw- is for a page without a search key, ks- for a page with one
    private string Both(int alone, int withSearch) => NoSearch ? "kw-" + alone.ToString(CultureInfo.InvariantCulture) : alone < withSearch ? $"kw-{alone.ToString(CultureInfo.InvariantCulture)} ks-{withSearch.ToString(CultureInfo.InvariantCulture)}" : "kw-" + withSearch.ToString(CultureInfo.InvariantCulture);

    /// <summary>The class of the page's main action, the last to leave: it stays also when the name gets a little less than half, as long as the name has <c>NameLeast</c> px (at 375 px it always stands).</summary>
    public string Main() => Class(Step(MainWidth), 1);

    /// <summary>From which width on the main action stands in the bar.</summary>
    public int MainWidth => Math.Min(Width(fixedKeys + 2), Key44 * (fixedKeys + 2) + NameLeast + Edges + (back ? Key44 : 0));

    /// <summary>The class of the search's key, the first to leave: after all <paramref name="movable"/> others, with the "⋮" counted only when it stands anyway.</summary>
    public string Search(int movable, bool menuStands) => Slots(fixedKeys + movable + 1 + (menuStands ? 1 : 0));

    /// <summary>From which width on <paramref name="keys"/> keys have room: half of the bar, or all the name leaves.</summary>
    public int Width(int keys)
    {
        var edges = Edges + (back ? Key44 : 0);
        return Math.Min(2 * Key44 * keys, Key44 * keys + _name) + edges;
    }

    private string Slots(int keys) => "kw-" + Step(Width(keys)).ToString(CultureInfo.InvariantCulture);

    /// <summary>Rounded up to a step of TopBar.css: every 8 px up to 448, then every 32 px up to 896.</summary>
    public static int Step(int width) => width <= 256 ? 256 : width <= 448 ? (width + 7) / 8 * 8 : Math.Min(896, 448 + (width - 448 + 31) / 32 * 32);
}
