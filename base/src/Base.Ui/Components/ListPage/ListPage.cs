using Base.Core;

namespace Base.Ui;

/// <summary>The one main action of a list page (UI-30): where it leads, its words (a text key) and its icon. <see cref="Dialog"/> opens the address as a dialog over the page with script, as a page without.</summary>
public sealed record ListAction(string Href, string LabelKey, string Icon = Ic.Plus)
{
    public bool Dialog { get; init; }
}

/// <summary>
/// The bar above the rows (UI-20): a search that asks (method get, so what is typed lands in the address), the filter buttons, the active filters as chips that can be taken off, and a menu. It is a <see cref="Toolbar"/> in the
/// words of the page. <paramref name="Action"/> is the address of the list the form asks (the search and the other values of the address, <see cref="Keep"/>, stay in it).
/// </summary>
public sealed record ListBar(string Action)
{
    /// <summary>The words that stand in the empty search field; null leaves the search out (only the buttons, the chips and the menu).</summary>
    public string? SearchPlaceholderKey { get; init; }

    /// <summary>What is in the search field now.</summary>
    public string SearchValue { get; init; } = "";

    /// <summary>The name of the query value of the search (<c>q</c>).</summary>
    public string SearchName { get; init; } = "q";

    /// <summary>The other values of the address (a filter, a sort) that a search keeps, as hidden fields.</summary>
    public IReadOnlyList<(string Name, string Value)> Keep { get; init; } = [];

    /// <summary>A button that leads to the place where a filter is chosen (a page or a dialog page), with the number of values chosen.</summary>
    public ToolbarFilter[] FilterButtons { get; init; } = [];

    /// <summary>The filters that are on, each a chip with the address of the list without it. A list in review mode says so here ("To review").</summary>
    public ToolbarChip[] ActiveChips { get; init; } = [];

    /// <summary>The bar's own menu (import, share, the other things of the list); the page's other lines go into it, not into a second bar.</summary>
    public IComponent? Menu { get; init; }
}

/// <summary>What a list says when it holds nothing: an icon, a title, the words of what belongs here and, when it helps, the first step as a link (LIST-02). It is the one <see cref="EmptyState"/>.</summary>
public sealed record ListEmpty(string Icon, string TitleKey, string? TextKey = null, string? ActionHref = null, string? ActionKey = null)
{
    /// <summary>The first step opens as a dialog over the page.</summary>
    public bool Dialog { get; init; }

    internal EmptyState Part() => new(Icon, TitleKey, TextKey, ActionHref, ActionKey) { Dialog = Dialog };
}

/// <summary>
/// How one item of a list is a row (UI-23: on a phone two lines, the name and the key fact, the state at the right). Every part is a small function of the item, written once for all rows. The row is one link to the item's own page
/// when <see cref="Href"/> gives an address (UI-22).
/// </summary>
public sealed class ListRowSpec<T>
{
    /// <summary>The name, the first line (data, encoded).</summary>
    public required Func<T, string> Name { get; init; }

    /// <summary>The round mark at the start (a <see cref="Lead"/>, an <see cref="Avatar"/>); null for none.</summary>
    public Func<T, IComponent?>? Lead { get; init; }

    /// <summary>The key fact, the second line (a day, a sum, a place); null for none.</summary>
    public Func<T, IComponent?>? Fact { get; init; }

    /// <summary>The state at the right, a <see cref="Badge"/> or anything else small.</summary>
    public Func<T, IComponent?>? State { get; init; }

    /// <summary>The address of the item's own page.</summary>
    public Func<T, string?>? Href { get; init; }

    /// <summary>A row that is tinted red (late, failed).</summary>
    public Func<T, bool>? Danger { get; init; }

    internal ListRow Row(T item) =>
        new(Lead?.Invoke(item), new Text(Name(item)), Fact?.Invoke(item), State?.Invoke(item) is { } state ? [state] : [])
        { Href = Href?.Invoke(item), Danger = Danger?.Invoke(item) ?? false };
}

/// <summary>
/// What a list page is, as the app gives it (decision 812): the title, ONE main action, the bar with its search and filters, then the rows, EITHER from a <see cref="Rows"/> spec over the <see cref="Items"/> OR as the app's own
/// <see cref="Body"/> (a <see cref="DayList{TRow}"/>), the empty state, the way to the next rows. The base fixes the structure and writes it from parts that exist; the app builds no layout.
/// </summary>
public sealed class ListSpec<T>
{
    public required string TitleKey { get; init; }

    /// <summary>The second line under the title, a text key.</summary>
    public string? SubKey { get; init; }

    /// <summary>The page keeps its title for the screen reader and the tab only and draws no head (a list whose first line is the bar). The title is then an invisible heading.</summary>
    public bool HeadHidden { get; init; }

    /// <summary>The main action: in the page's head on a computer, an icon beside the title on a phone (UI-30). Null: the person may not add (no button).</summary>
    public ListAction? Action { get; init; }

    /// <summary>The bar above the rows; null for a list that needs none.</summary>
    public ListBar? Bar { get; init; }

    /// <summary>The filter chips with their counts ("All 6"), links so the choice lives in the address. The group's name for a screen reader is <see cref="FiltersLabelKey"/>.</summary>
    public IReadOnlyList<CountChip> Filters { get; init; } = [];

    public string? FiltersLabelKey { get; init; }

    /// <summary>What stands between the bar and the rows, in the list's card: a notice, a line of what the review mode shows, a count.</summary>
    public IComponent? Above { get; init; }

    /// <summary>The items of this page. With <see cref="Rows"/> they are the rows; with a <see cref="Body"/> they only say whether there is anything (null: the body knows, and writes its own empty state).</summary>
    public IReadOnlyList<T>? Items { get; init; }

    /// <summary>The rows as a spec (the first way). Exactly one of this and <see cref="Body"/>.</summary>
    public ListRowSpec<T>? Rows { get; init; }

    /// <summary>The rows as the app's own component (the second way: a <see cref="DayList{TRow}"/> with its days, its check boxes and its own way on).</summary>
    public IComponent? Body { get; init; }

    /// <summary>Written instead of the rows when <see cref="Items"/> holds none. A body that is given no items writes its own.</summary>
    public ListEmpty? Empty { get; init; }

    /// <summary>The address of the next rows, with the cursor in it (LIST-01); null: no more rows. With <see cref="Rows"/> they are added by scrolling.</summary>
    public string? Next { get; init; }

    /// <summary>
    /// A list that knows its number of rows (<see cref="ListPlace.Of"/>): the <see cref="Items"/> are this page's rows, "Page x of y" stands in the page's actions and jumps, and it takes the place of <see cref="Next"/>. With <see cref="Rows"/> only.
    /// </summary>
    public ListPlace? Place { get; init; }

    /// <summary>
    /// Choosing rows to act on them together: the bulk actions join the page's bar as it turns into the selection bar while rows are ticked (UI-30). The check boxes themselves are the rows' own: the <see cref="Body"/> writes them from
    /// the same <see cref="TableSelection{TRow}"/>.
    /// </summary>
    public TableSelection<T>? Selection { get; init; }

    /// <summary>Sets the title and the main action of the page and adds the list.</summary>
    public void Apply(PageBody page)
    {
        if ((Rows is null) == (Body is null)) throw new InvalidOperationException("A list is given its rows as a spec or as a body, exactly one of them.");
        if (Place is not null && Rows is null) throw new InvalidOperationException("Page numbers belong to a list with a row spec; a body writes its own Pager.");
        if (Rows is not null && Items is null) throw new InvalidOperationException("A list with a row spec needs its items.");
        page.Title(TitleKey);
        if (SubKey is not null) page.Sub(SubKey);
        if (HeadHidden) page.HeadUnseen();
        page.Add(new ListBody<T>(this));
        if (Action is null && Selection is null && Place is null) return;
        var main = Action is { } a ? new IComponent[] { new LinkButton(a.Href, a.LabelKey, ButtonKind.Primary) { IconName = a.Icon, Dialog = a.Dialog } } : [];
        if (Place is { } place) main = [.. main, new PageKey(place)];
        page.Add(Selection is { } sel
            ? new ActionBar(null, null, main) { Pill = true, InHeadWide = true, SelectionForm = sel.FormId, SelectionActions = sel.PillActions() }
            : new ActionBar(null, null, main) { InHeadWide = true });
    }
}

/// <summary>
/// The body of a list page (decision 812): the bar with its search and chips, then the rows (a <see cref="ListRow"/> each, in one card) or the app's own body, the empty state in place of the rows when there are none, and the link to the
/// next rows. Written by <see cref="ListPage{T}"/>; a part of its own so the catalogue and the tests can write it.
/// </summary>
public sealed class ListBody<T>(ListSpec<T> spec) : IComponent
{
    public void Write(ref Html h)
    {
        var empty = spec.Items is { Count: 0 };
        var barPart = Bar();
        if (spec.Rows is { } rows)
        {
            // one card: the bar on top, the rows or the empty state under it, the link to the next rows at the foot
            h.Open(Tag.Section); h.Class("card"u8); h.Class("flush"u8); h.Class("t-explorer"u8);
            if (barPart is not null) { h.Open(Tag.Div); h.Class("table-bar"u8); barPart.Write(ref h); h.Close(Tag.Div); }
            spec.Above?.Write(ref h);
            if (empty) Nothing(ref h);
            else new RowList(spec.Items!.Select(i => (IComponent)rows.Row(i)).ToArray()) { Id = RowsId }.Write(ref h);
            h.Close(Tag.Section);
        }
        else
        {
            // the app's own body stands as it is (a day list is a card of its own for every day); the bar is above it
            barPart?.Write(ref h);
            spec.Above?.Write(ref h);
            if (empty) Nothing(ref h); else spec.Body!.Write(ref h);
        }
        // the rows go on by themselves: from a spec by the list's id, an app's own body by the list, day list or table it is
        if (spec.Place is { } place) Pager.Numbered(place, RowsId).Write(ref h);
        else new Pager(spec.Next) { Into = spec.Rows is not null ? RowsId : null }.Write(ref h);
    }

    private const string RowsId = "list-rows";

    // no rows: with a search or filter on, "No matches" and the way back (the bar above stays); else the list's own empty state
    private void Nothing(ref Html h)
    {
        if (Toolbar() is { Filtered: true } toolbar) new NoMatches(toolbar.ResetHref).Write(ref h);
        else spec.Empty?.Part().Write(ref h);
    }

    private Toolbar? Toolbar() => spec.Bar is { } bar ? new Toolbar(spec.TitleKey, bar.Action)
    {
        Search = bar.SearchPlaceholderKey is not null, SearchPlaceholderKey = bar.SearchPlaceholderKey, SearchValue = bar.SearchValue, SearchName = bar.SearchName, Keep = bar.Keep,
        Filters = bar.FilterButtons, Chips = bar.ActiveChips, Menu = bar.Menu,
    } : null;

    private IComponent? Bar()
    {
        var bar = spec.Bar;
        var chips = spec.Filters.Count > 0 ? new FilterChips(spec.FiltersLabelKey ?? throw new InvalidOperationException("Filter chips need the key of their group's name (FiltersLabelKey)."), [.. spec.Filters]) : null;
        if (bar is null) return chips;
        var toolbar = Toolbar()!;
        return chips is null ? toolbar : new El(Tag.Div, toolbar, chips).Class("table-bar-head");
    }
}

/// <summary>
/// The page pattern of a list (decision 812, UI-20 to UI-23, UI-30): a base class that a page of an app derives from. The page loads in <see cref="Page.Load"/> as every page does and gives <see cref="Spec"/>; the base writes the title,
/// the one main action, the bar, the rows or the body, the empty state and the way on. Why a base class and not a component the page adds: the title, the way back and the main action belong to the page's frame (<see cref="PageBody"/>), which only
/// a page sets, and the page keeps its own load, its post and its route; the rows, which a component can write, are <see cref="ListBody{T}"/>.
/// </summary>
public abstract class ListPage<T> : Page
{
    /// <summary>What this list is, from what <see cref="Page.Load"/> read. Called once, while the page is defined.</summary>
    protected abstract ListSpec<T> Spec();

    public sealed override void Define(PageBody page) => Spec().Apply(page);
}
