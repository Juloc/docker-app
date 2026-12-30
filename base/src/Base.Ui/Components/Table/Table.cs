namespace Base.Ui;

/// <summary>
/// What a table's <see cref="Table{TRow}.Head"/> can say about itself so the table keeps it when a search or filter finds nothing: whether a search or filter is on and the address of the list without them
/// ("Reset filters"). The <see cref="Toolbar"/> and the <see cref="FilterBar"/> have it; an app part that wraps them can pass it on.
/// </summary>
public interface IFilterHead
{
    /// <summary>True when a search or a filter is on.</summary>
    bool Filtered { get; }

    /// <summary>The address of the list with no search and no filter (what is kept, a sort for example, stays).</summary>
    string ResetHref { get; }
}

/// <summary>The cell of a column: writes the content of one cell straight into the writer. Make it <c>static</c>, so a row costs no object.</summary>
public delegate void Cell<in TRow>(ref Html h, TRow row);

/// <summary>Sets the address a cell links to (<c>h.SetUrl(Attr.Href, "/items/", row.Id)</c>), straight into the writer. Make it <c>static</c> too.</summary>
public delegate void RowLink<in TRow>(ref Html h, TRow row);

/// <summary>Sets the <c>value</c> of the check box of a row (<c>h.SetValue(Attr.Value, row.Id)</c>), straight into the writer. Make it <c>static</c> too.</summary>
public delegate void RowValue<in TRow>(ref Html h, TRow row);

/// <summary>One action on the chosen rows: a submit button of the form that holds the check boxes (it posts <c>do=<paramref name="Value"/></c>). The page answers it like any form: a confirmation page, or a redirect.</summary>
public readonly record struct BulkAction(string LabelKey, string Value, string Icon, ButtonKind Kind = ButtonKind.Quiet);

/// <summary>
/// Choosing several rows (<c>selection.mode: 'button'</c> of 0.x) as a plain form. Without script every row has a visible check box and the actions are buttons under the table: it posts the chosen
/// values as <paramref name="name"/> (one per row) and the pressed action as <c>do</c> to <paramref name="action"/>. With script the check boxes are hidden until "Select" is pressed, a bar shows how many are
/// chosen and holds the same buttons; Escape or "Done" ends it. The action itself is still a normal form POST (D1).
/// </summary>
public sealed class TableSelection<TRow>(string action, string name, RowValue<TRow> value, params BulkAction[] actions)
{
    public const string ActionField = "do";
    public string Action => action;
    public string Name => name;
    public RowValue<TRow> Value => value;
    public IReadOnlyList<BulkAction> Actions => actions;

    /// <summary>Which rows can be chosen (a static lambda); null: every row. A row that cannot be has no check box, only its empty cell, which keeps its room (a row of a plan that is only shown, a built-in entry).</summary>
    public Func<TRow, bool>? Choosable { get; init; }

    /// <summary>The answer of the action is a dialog page (a question): with script it opens over the list (<c>DialogHost.js</c>, decision 483), without it is a page.</summary>
    public bool Dialog { get; init; }

    /// <summary>The id of the form the check boxes and the buttons belong to (the form stands beside the table, because a row may hold forms of its own and forms do not nest).</summary>
    public string FormId => "bulk-" + name;

    /// <summary>The bulk actions as buttons of the form, for the page's action pill: <c>new ActionBar(...) { Pill = true, SelectionForm = sel.FormId, SelectionActions = sel.PillActions() }</c>. The table then shows no bar of its own when the pill is on the page (script).</summary>
    public IComponent[] PillActions() => [.. actions.Select(a => new Button(a.LabelKey, a.Kind) { IconName = a.Icon, FormId = FormId, Name = ActionField, Value = a.Value })];
}

/// <summary>
/// The sort of a table (decision 421): the key of the column the rows are in order of, the way, and the address of the list <b>without</b> its <c>sort</c>, <c>dir</c> and <c>after</c> (the search and the filter stay in it).
/// A header of a column with a <see cref="Column{TRow}.SortKey"/> is a plain link to that address with <c>sort</c> and <c>dir</c> added, so sorting works without script. <see cref="Parse"/> is the one door for the
/// two query values: only a key the page declared passes, anything else is the default, so a request can never name a column the server did not offer.
/// </summary>
public readonly record struct TableSort(string Key, bool Descending, string Base)
{
    public const string SortField = "sort", DirField = "dir";

    /// <summary>The key and the way from the query: <paramref name="sort"/> is kept only when it is one of <paramref name="allowed"/> (compared as written, case sensitive); <paramref name="dir"/> is <c>desc</c> or <c>asc</c>, anything else the default way.</summary>
    public static (string Key, bool Descending) Parse(string? sort, string? dir, ReadOnlySpan<string> allowed, string defaultKey, bool defaultDescending)
    {
        var key = defaultKey;
        foreach (var a in allowed) if (string.Equals(a, sort, StringComparison.Ordinal)) { key = a; break; }
        var descending = dir switch { "desc" => true, "asc" => false, _ => defaultDescending };
        return (key, descending);
    }

    /// <summary>True when this is the order the list has without any query (so a link to it needs no <c>sort</c>).</summary>
    public bool IsDefault(string defaultKey, bool defaultDescending) => Key == defaultKey && Descending == defaultDescending;
}

/// <summary>
/// The opt-in that shows a row's details folded open directly under the row, on a wide screen and on a phone, in place of the side panel (<see cref="TablePanel{TRow}.Under"/>, decision 882). A click or Enter on the row, or on the chevron at its
/// end, opens a row of its own under it, again closes it, and opening another closes the first; links, buttons, forms and the speaker inside a row do not. With script the details are fetched from the panel's address (the <see cref="Part"/>
/// answers the details ALONE, no <see cref="SidePanel"/>) and the address gets <c>?panel=&lt;id&gt;</c>. Without script the chevron is a link to <paramref name="Page"/> with <c>?panel=&lt;id&gt;</c> and the server writes
/// <paramref name="Details"/> under the row that <see cref="TablePanel{TRow}.IsOpen"/> names. <paramref name="Page"/> is the list's own address without <c>panel</c> (its search and sort stay in it); the open row's chevron leads back to it.
/// </summary>
public sealed record TableUnder<TRow>(string Page, Cell<TRow> Details);

/// <summary>
/// The side panel a click on a row opens (decision 421). With script a click loads the list's address with <c>?panel=&lt;id&gt;</c> (<see cref="Query"/>), a plain page (decision 1091; <paramref name="Start"/> and <paramref name="End"/> name no request
/// of a script any more). The page answers that address itself: it reads <c>panel</c>, writes the <see cref="SidePanel"/> on the page and says
/// <paramref name="IsOpen"/> for the row that is open, so it works without script (PAGE-01). Without script the row's own link still leads to the row's page.
/// </summary>
public readonly record struct TablePanel<TRow>(string Start, string End, Func<TRow, Guid> Id)
{
    /// <summary>The name of the query value that holds the id of the open row.</summary>
    public const string Query = "panel";

    /// <summary>Which row is open now (a static lambda); null: none is marked.</summary>
    public Func<TRow, bool>? IsOpen { get; init; }

    /// <summary>Which rows have a panel (a static lambda); null: all. A row without one (a placeholder row of a group, a row of a kind that has no details) has no panel address and a click follows its link, as in a table without a panel (decision 432).</summary>
    public Func<TRow, bool>? Has { get; init; }

    /// <summary>The details fold open under the row in place of the side panel (<see cref="TableUnder{TRow}"/>); null (the default): the side panel. Not with <see cref="Table{TRow}.Detail"/>.</summary>
    public TableUnder<TRow>? Under { get; init; }
}

/// <summary>
/// The menu of a row (decision 421): one list of entries for every row, written ONCE as a template (a menu per row would be most of the page's bytes: PERF-04), with <c>{id}</c> in an address or a value where the row's id belongs and
/// <c>{here}</c> where the page the person is on belongs (a form's <c>next</c>). Script (Table.js) puts a "⋯" button with this menu in every row and opens it at the pointer on a right click, a long press or the menu key. Without script the
/// row's title is a link to the row's own page, which has the same actions (PAGE-01: the menu only improves).
/// </summary>
public sealed record TableMenu<TRow>(Func<TRow, Guid> Id, params MenuItem[] Items)
{
    /// <summary>The short text key of a row (<see cref="Html.IsRowKey"/>: a number, a rule's name) when the row has no id; set by <see cref="ByKey"/>, <c>{id}</c> is then the key. A key that is not one throws when the row is written.</summary>
    public Func<TRow, string>? Key { get; init; }

    /// <summary>The menu of rows that are named or numbered instead of having an id.</summary>
    public static TableMenu<TRow> ByKey(Func<TRow, string> key, params MenuItem[] items) => new(static _ => Guid.Empty, items) { Key = key };

    /// <summary>Where the id of the row stands in an address of an entry.</summary>
    public const string IdMark = "{id}";

    /// <summary>Where the page the person is on stands in a value (the <c>next</c> field of a form).</summary>
    public const string HereMark = "{here}";

    /// <summary>Whether script puts a "⋯" button at the end of every row (default: yes). Set it to false when every action of the row is visible in its fixed place (<see cref="RowAction"/>, <see cref="RowAction.Gap"/>): the row still has its menu, opened by a right click, a long press or the menu key.</summary>
    public bool Button { get; init; } = true;

    /// <summary>
    /// The "⋯" stands only where the row's quiet buttons do not (a phone, a narrow table): a wide table shows the actions as icons in the row (<see cref="Table{TRow}.Actions"/>, the red one last), a phone shows one "⋯" with the same actions
    /// (the owner's rule of 22 December 2026 for rows with actions). The menu still opens on a right click, a long press or the menu key at every width. Give both <c>Actions</c> and this menu the same actions.
    /// </summary>
    public bool PhoneOnly { get; init; }

    /// <summary>The words that describe a row ("unread starred"), a space between: an entry made with <see cref="MenuItem.Only"/> or <see cref="MenuItem.Not"/> stands only where they say so. Null: every row has every entry.</summary>
    public Func<TRow, string>? Flags { get; init; }

    /// <summary>With entries that are icons in the row (<see cref="MenuItem.Icon"/>): the pixels the widest free column must keep beside them; where it would get less, the row keeps its "⋯" alone. Script decides it, so without script there are no icons (the row's page has the actions).</summary>
    public int KeepColumn { get; init; } = 300;
}

/// <summary>
/// What the app says at the right end of an explorer's one bar (decision 424): a short status (<c>"26 changes"</c>, a <see cref="Say"/> or any component) and, beside it, one action (<c>"Review"</c>) as a link. Plain text and a link, no card of its own.
/// <paramref name="TextCh"/> reserves the width of the text in characters (a multiple of 4, 4 to 60; 0 = as wide as it is; a deferred status that brings its own button counts the button's word too, and the height of a small button is always kept): a text that comes later (a <see cref="Deferred"/>) fills the room and the bar does not move (SHELL-02); the text stands at the right, against the action.
/// </summary>
public readonly record struct TableStatus(IComponent Text, string? ActionHref = null, string? ActionKey = null, int TextCh = 0)
{
    public const int ChStep = 4, ChMin = 4, ChMax = 60;

    /// <summary>Whether a reserved width of the text is allowed: a multiple of 4 from 4 to 60 characters (a class of the stylesheet; a page may not write a style, SEC-02), or 0 for none.</summary>
    public static bool IsCh(int ch) => ch == 0 || (ch is >= ChMin and <= ChMax && ch % ChStep == 0);
}

/// <summary>From which width of its own panel a column shows (a container query, as in 0.x: <c>m</c> 800 px, <c>l</c> 1000 px, <c>xl</c> 1200 px); below 640 px the rows have two lines.</summary>
public enum ColumnFrom { Always, M, L, Xl }

/// <summary>
/// Opt-in folding of a column by the room of its table, in addition to <see cref="ColumnFrom"/> (a container query too): <see cref="Medium"/> folds away below 900 px of the table's panel, <see cref="Low"/> below 1100 px, so a table with
/// many fixed-width columns gives up the low ones before the title is squeezed (see <see cref="Column{TRow}.KeepWide"/>). <see cref="None"/> (the default) changes nothing.
/// </summary>
public enum ColumnPriority { None, Medium, Low }

/// <summary>The width of a column on a wide explorer table (decision 431): <see cref="Auto"/> shares what is left (the title takes 44 % then); <see cref="Small"/> 5.5rem for one or two marks (icons), <see cref="Narrow"/> 8rem for a short value (a place, a number), <see cref="Medium"/> 12rem for a date and time or a short word. The title column with a width no longer takes 44 %; the columns left on Auto share the rest.</summary>
public enum ColumnWidth
{
    Auto, Narrow, Medium, Small, Wide,
    /// <summary>The first column: room for a long network address, 13.5rem, 20rem from 900 px of table.</summary>
    Address,
    /// <summary>The first column: 14rem for a short name, so the sentence beside it keeps the room.</summary>
    Name,
    /// <summary>7rem, a little less than <see cref="Narrow"/>.</summary>
    Tight,
    /// <summary>10rem, between <see cref="Narrow"/> and <see cref="Medium"/>.</summary>
    Mid,
}

/// <summary>A fixed width of the actions column of a wide table: <see cref="Keys"/> 9rem (a key with its word), <see cref="WideKeys"/> 15rem (two).</summary>
public enum ActionsWidth { Auto, Keys, WideKeys }

/// <summary>
/// A column: the key of its header text, and how a row writes its cell. <see cref="Link"/> turns the cell into a link to the row's page; <see cref="From"/> shows the column only from a width on;
/// <see cref="End"/> aligns numbers to the right; <see cref="PhoneHide"/> keeps a column out of the second line of a phone row; <see cref="OwnLine"/> gives a column a line of its own there; <see cref="PhoneOrder"/> sets its place there. The first column is the title of a phone row, the others its second line.
/// </summary>
public readonly record struct Column<TRow>(string HeaderKey, Cell<TRow> Write)
{
    public RowLink<TRow>? Link { get; init; }

    /// <summary>The link of <see cref="Link"/> opens in a new tab (<c>target="_blank"</c> with <c>rel="noopener noreferrer"</c>); a click on the row does the same.</summary>
    public bool NewTab { get; init; }
    public ColumnFrom From { get; init; }
    public bool End { get; init; }
    public bool PhoneHide { get; init; }

    /// <summary>Opt-in, the first column only: on a wide explorer table the title keeps at least 14rem (or its 44 %, the larger) however many fixed-width columns stand beside it. Off by default: the title column is as before. Use it with <see cref="Priority"/> on the columns that may fold away.</summary>
    public bool KeepWide { get; init; }

    /// <summary>Opt-in: the column folds away on a narrower table before the title column is squeezed (<see cref="ColumnPriority"/>); <see cref="ColumnPriority.None"/> by default. Not the first column.</summary>
    public ColumnPriority Priority { get; init; }

    /// <summary>Opt-in: the text this column writes in the second line of a phone row instead of its cell (a progress column writes "45 %" there); null (the default), or null for a row, writes the cell as on a wide table. The text is encoded.</summary>
    public Func<TRow, string?>? PhoneText { get; init; }

    /// <summary>The column holds a <see cref="StateTag"/> (<c>StateTag.Write</c>): on a wide table it is as wide as the fixed tag plus the cell's padding, so a tag is never cut by a narrow column (UI-08, decision 429).</summary>
    public bool State { get; init; }

    /// <summary>Opt-in, with <see cref="State"/> or any last column of a phone row: it stands at the right end of the second line instead of after the other facts with a dot (a state badge at the right, as the lists of rows show it). Wide, nothing changes.</summary>
    public bool PhoneEnd { get; init; }

    /// <summary>A fixed width on a wide explorer table (decision 431); the columns left on <see cref="ColumnWidth.Auto"/> share the rest. Also for the first column. <see cref="ColumnWidth.Wide"/> is <c>Medium</c> (12rem) on a narrow table and 18rem on a wide one (from 90rem of table).</summary>
    public ColumnWidth Width { get; init; }

    /// <summary>The key of this column in the sort (letters, digits, dashes): its header becomes a link that sorts by it (see <see cref="TableSort"/>). Null: not sortable.</summary>
    public string? SortKey { get; init; }

    /// <summary>On a phone row this column stands on a line of its own under the title (the others share one line, side by side with dots): for a cell that is a sentence or a status with its own parts, so each cell of a row has one line.</summary>
    public bool OwnLine { get; init; }

    /// <summary>With <see cref="Table{TRow}.OneLineRows"/>: in the second line of a narrow row this column stays whole, the others give way.</summary>
    public bool PhoneKeep { get; init; }

    /// <summary>With <see cref="OwnLine"/>: that line is one line and ends in dots instead of breaking over several, for text of any length of which the first words are enough (the start of a mail). Without it an own line may break.</summary>
    public bool OneLine { get; init; }

    /// <summary>Opt-in: the place of this column in the second line of a phone row; columns are put in the order of these numbers; a column without one counts as its place in the wide order (the first after the title is 1), so a high number moves a column to the end and a low one to the front. The first column stays the title. Wide, the order of the columns does not change. Null (the default) keeps the wide order.</summary>
    public int? PhoneOrder { get; init; }

    /// <summary>
    /// On a phone row the title (the first column) may break over several lines instead of ending in dots, anywhere in a word: for a first line that is content and cannot be short (an IPv6 address, a path, a host name) and that a cut would make unreadable.
    /// Another column that sets it breaks its cell on a wide screen the same way (<c>c-wrap</c>: the target of a redirect), so the row grows instead of cutting. The default is one line with an ellipsis.
    /// </summary>
    public bool Wrap { get; init; }

    /// <summary>
    /// The person may hide this column and show it again (decision 445, the owner's wish of 9 December 2026: as in a file explorer): a right click or the menu key on the header opens a menu with a tick for each such column. Kept in this
    /// browser by the table's <see cref="Table{TRow}.Key"/> (as the widths are); without script every column shows as the server wrote it. Not the first column.
    /// </summary>
    public bool Hideable { get; init; }

    /// <summary>Hidden until the person shows it with the header's menu (a column that is <see cref="Hideable"/> and off at first); without script it stays hidden. Not the first column.</summary>
    public bool Hidden { get; init; }

    /// <summary>
    /// The name of this column in the live stream of the table (<see cref="Table{TRow}.Live"/>, decision 446): a-z, 0-9, dot, dash, underscore, 1 to 40. Its cells carry <c>data-live</c>, and an event <c>cell</c> of the stream for this row and
    /// column puts its new words (or the new state of a <see cref="StateTag"/>) into the cell; nothing else of the table changes.
    /// </summary>
    public string? LiveKey { get; init; }
}

/// <summary>
/// The live stream of a table (decision 446, from the Docker app; the owner's choice for its lists: values change, ticks, search, sort, open groups and the scroll stay). <paramref name="Stream"/> is the app's stream address (the same as a
/// <see cref="LiveRegion"/> or <see cref="LiveFeed"/> of the page: one connection per address); <paramref name="Id"/> names a row (written as <c>data-id</c>). The server sends <c>LiveHub.PublishCell(topic, row, col, text, state)</c>.
/// </summary>
public sealed record TableLive<TRow>(string Stream, Func<TRow, string> Id)
{
    /// <summary>The address of the "Show" link of the list-changed notice (decision 838); null: the current address, so the link reloads this page.</summary>
    public string? Reload { get; init; }

    /// <summary>
    /// The ids of the whole list this table is a part of, before paging, search and filter (decision 838). The page writes <see cref="TableRows.Mark"/> of them as <c>data-rows</c> of the notice, and the server publishes the mark of the same list
    /// with <c>LiveHub.PublishRows</c>; publish with the same list the page counts. Null: the ids of the rows given to the table.
    /// </summary>
    public IEnumerable<string>? AllIds { get; init; }
}

/// <summary>
/// The mark of a set of row ids (decision 838): 16 hex characters of SHA-256 over the sorted, distinct ids, each written as its length in bytes (4 bytes) and its UTF-8 bytes, so ["a","bc"] and ["ab","c"] differ, the order does not matter, a
/// repeated id counts once, and an empty list has a mark too. The page and the stream carry only this mark, never an id.
/// </summary>
public static class TableRows
{
    public static string Mark(IEnumerable<string> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var sorted = ids.Distinct(StringComparer.Ordinal).OrderBy(static x => x, StringComparer.Ordinal).ToArray();
        using var sha = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        Span<byte> len = stackalloc byte[4];
        foreach (var id in sorted)
        {
            var bytes = System.Text.Encoding.UTF8.GetBytes(id);
            System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(len, bytes.Length);
            sha.AppendData(len); sha.AppendData(bytes);
        }
        return Convert.ToHexStringLower(sha.GetHashAndReset().AsSpan(0, 8));
    }

    /// <summary>True for a mark as <see cref="Mark"/> writes it: 16 lower-case hex characters.</summary>
    public static bool IsMark(string? value) => value is { Length: 16 } && value.All(static c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f'));
}

/// <summary>Writes a piece of a group's head (the buttons at its right: add, a menu) straight into the writer.</summary>
public delegate void GroupCell(ref Html h);

/// <summary>
/// The switch of a group head or a row (<c>active</c> of 0.x): a small form that posts <c>active=1</c> (or <c>0</c>, the opposite of what it shows now) and <c>next</c> to <paramref name="Action"/>, and looks like a switch: a button with
/// <c>role="switch"</c> and <c>aria-checked</c>, so it works without script and carries the form token. A row or group that is off is greyed.
/// </summary>
public readonly record struct TableSwitch(string Action, bool On, string LabelKey, string Next);

/// <summary>
/// A group of a table (<c>groups</c> of 0.x): a folding block with a head (the title, the count, a switch, and what <see cref="Actions"/> writes) and its rows under it. A group is a <c>&lt;tbody&gt;</c>, and it folds with a check box inside the
/// fold button (<c>:has()</c> in Table.css), so it needs no script; <see cref="Open"/> is its state when the page comes. A group that is switched off (<see cref="Active"/> with <c>On</c> false) greys its rows.
/// </summary>
public sealed class TableGroup<TRow>(string title, IReadOnlyList<TRow> rows)
{
    public string Title => title;
    public IReadOnlyList<TRow> Rows => rows;

    /// <summary>The title as a component (the name in the person's language, with a count or marks of its own), written in place of the plain <see cref="Title"/> in the head. <see cref="Title"/> stays the name of the fold button for a screen reader and is the text of a group that has no <c>Head</c>; <see cref="Count"/> still follows it when set.</summary>
    public IComponent? Head { get; init; }

    /// <summary>The number shown beside the title, when the page knows it (a count the page already has, for example from one grouped count in its own read; a service call per group would be a trip per group, PERF-02).</summary>
    public int? Count { get; init; }

    /// <summary>Whether the group is open when the page comes (default: open).</summary>
    public bool Open { get; init; } = true;

    /// <summary>The group's own switch (its address, its state); null for a group without one.</summary>
    public TableSwitch? Active { get; init; }

    /// <summary>The buttons at the right of the head (an add link, a menu), written by the page. They stand at the places of the rows' same actions: write a <see cref="RowAction.Gap"/> before them for every action of the rows that comes first, so the group's "+" is exactly above the rows' "+".</summary>
    public GroupCell? Actions { get; init; }

    public bool Off => Active is { On: false };
}

/// <summary>The groups of a table, as a type of its own so that a table of groups and a table of rows cannot be mistaken for each other.</summary>
public readonly record struct TableGroups<TRow>(IReadOnlyList<TableGroup<TRow>> Items);

/// <summary>
/// The switch column of a table (<c>active</c> of 0.x), the last one (or the first, <see cref="Leads"/>): one small form per row (<paramref name="Start"/>, the id, <paramref name="End"/>) that posts <c>active</c> and <c>next</c>, drawn as a switch; a row that is off is greyed,
/// and so are its children. <paramref name="IsOn"/> and <paramref name="Id"/> should be <c>static</c> lambdas.
/// </summary>
public sealed record TableActive<TRow>(string LabelKey, Func<TRow, bool> IsOn, Func<TRow, Guid> Id, string Start, string End, string Next)
{
    /// <summary>Which rows have a switch (a static lambda); null: every row. A row without one has an empty cell that keeps its room, and is never greyed by it (<c>IsOn</c> is not asked for it).</summary>
    public Func<TRow, bool>? Has { get; init; }

    /// <summary>The switch stands before the name, for a list whose first question is what is watched (the episodes of a season). Not with groups or a selection, whose own marks stand there.</summary>
    public bool Leads { get; init; }

    /// <summary>The short text key of a row (<see cref="Html.IsRowKey"/>: letters, digits, dashes; a rule's name) when the row has no id; set by <see cref="ByKey"/>. A key that is not one throws when the row is written.</summary>
    public Func<TRow, string>? Key { get; init; }

    /// <summary>A switch column over rows that are named, not numbered: the form posts to <c>Start</c> + the key + <c>End</c>.</summary>
    public static TableActive<TRow> ByKey(string labelKey, Func<TRow, bool> isOn, Func<TRow, string> key, string start, string end, string next) =>
        new(labelKey, isOn, static _ => Guid.Empty, start, end, next) { Key = key };
}

/// <summary>
/// A table over rows, in the markup of the 0.x <c>table()</c> (<c>panel table-panel</c>, <c>table rich</c>), so the same stylesheet draws it. It holds the rows and the columns and writes every row straight
/// into the writer: no object and no string is made per row or cell, so a list of 200 rows allocates what a list of 2 does. Without rows it writes an empty state instead of a table (LIST-02).
/// On a narrow panel each row becomes two lines (MOBILE-02): the first cell, and under it the other columns. An action cell holds the row buttons of <see cref="RowAction"/>.
/// With <see cref="Selection"/> rows can be chosen and acted on together; a click on a row opens its link (script). No sorting.
/// Step 7d: <b>groups</b> (<see cref="TableGroup{TRow}"/>: folding blocks with a head), <b>tree rows</b> (<see cref="Children"/>: the children of a row in a soft block under it, a second level in a block inside it; the children are always shown),
/// <b>row detail</b> (<see cref="Detail"/>: a row folds open to a body that is already in the page, by a check box in the fold button, no script) and the <b>switch column</b> (<see cref="Active"/>) with the greyed "off" row (<see cref="Off"/>).
/// Rows are still written straight into the buffer: the lambdas are <c>static</c>, so a row costs no object.
/// </summary>
public sealed class Table<TRow> : IComponent, IMarksFrame
{
    PageMarks IMarksFrame.Marks => Head is IMarksFrame head ? head.Marks : PageMarks.None;

    private readonly IReadOnlyList<TRow> _rows;
    private readonly IReadOnlyList<TableGroup<TRow>>? _groups;
    private readonly Column<TRow>[] columns;
    private readonly string emptyKey;
    private readonly int[] phoneOrder;     // the indexes 1..n-1 in the order of the phone row's second line (Column.PhoneOrder), made once when the table is built

    public Table(IReadOnlyList<TRow> rows, Column<TRow>[] columns, string emptyKey)
    {
        _rows = rows;
        this.columns = columns;
        phoneOrder = PhoneOrderOf(columns);
        this.emptyKey = emptyKey;
    }

    /// <summary>A table of groups (<c>new Table&lt;R&gt;(new TableGroups&lt;R&gt;(groups), columns, key)</c>): every group is a folding block with its own head. Without a group the empty state shows. A wrapper type, so <c>new Table(<![CDATA[[]]]>, ...)</c> stays unambiguous.</summary>
    public Table(TableGroups<TRow> groups, Column<TRow>[] columns, string emptyKey)
    {
        _rows = [];
        _groups = groups.Items;
        this.columns = columns;
        phoneOrder = PhoneOrderOf(columns);
        this.emptyKey = emptyKey;
    }

    /// <summary>The children of a row (a static lambda that returns the list the row already has, or null): drawn under it as a tree of at most two blocks. A row with children has no <see cref="Detail"/>.</summary>
    public Func<TRow, IReadOnlyList<TRow>?>? Children { get; init; }

    /// <summary>The body a row folds open to (its fold button is a check box, so it works without script); written into the page with the row, in the first state, hidden until the row is opened.</summary>
    public Cell<TRow>? Detail { get; init; }

    /// <summary>Which rows are open when the page comes (default: none).</summary>
    public Func<TRow, bool>? DetailOpen { get; init; }

    /// <summary>The switch column.</summary>
    public TableActive<TRow>? Active { get; init; }

    /// <summary>A row that is off without a switch (greys it and its children).</summary>
    public Func<TRow, bool>? Off { get; init; }

    /// <summary>
    /// This table's own look (<see cref="ListVariant"/>, written as a class <c>v-table</c> and so on, decision 387): <c>Table</c> and <c>Dense</c> tint every second row (no lines), the others leave it plain; null leaves it to the
    /// app's default (<c>data-lists</c> on the page).
    /// </summary>
    public ListVariant? Variant { get; init; }

    /// <summary>What the table is, for a screen reader (a text key).</summary>
    public string? LabelKey { get; init; }

    /// <summary>
    /// The explorer look (decision 421; the owner's mockups of 8 December 2026): rows as small raised cards (one card per row), a header that sorts, columns that the person can widen by script, a card around the toolbar, the table and its
    /// foot, and on a phone two-line rows. It is the same table, so groups, selection and row actions all work in it.
    /// </summary>
    public bool Explorer { get; init; }

    /// <summary>
    /// For an explorer with many columns that must all stay (decision 941): on 640 px and wider the table scrolls sideways inside its card, the check box and the first column stay at the left and the row actions at the right. The app sets
    /// the table's least width with the CSS property <c>--t-min</c> (default 100%). Not for a table that fits. The head cannot stick to the window here, since it stands inside a box that scrolls. Without <see cref="Explorer"/> it does nothing.
    /// </summary>
    public bool Pinned { get; init; }

    /// <summary>Sorting by the header (see <see cref="TableSort"/>): a column with a <see cref="Column{TRow}.SortKey"/> becomes a link. The page sorts the rows (its service asks for the key and the way); the table only draws.</summary>
    public TableSort? Sort { get; init; }

    /// <summary>Names the table for the widths the person gave its columns (script, kept in the browser): letters, digits and dashes. Without it the widths are not kept.</summary>
    public string? Key { get; init; }

    /// <summary>The panel a click on a row opens beside the table (see <see cref="TablePanel{TRow}"/>); null: a click follows the row's link.</summary>
    public TablePanel<TRow>? Panel { get; init; }

    /// <summary>The menu of every row (see <see cref="TableMenu{TRow}"/>): a "⋯" at the end of the row, and a right click, a long press or the menu key opens it at the pointer. Script only; the row's own page has the same actions.</summary>
    public TableMenu<TRow>? RowMenu { get; init; }

    /// <summary>
    /// What goes into the ONE bar at the top of an explorer's card (decision 424): the search and the filters (a <see cref="Toolbar"/> and <see cref="Chips"/>), written as they are, with no wrapper of their own: the table writes the bar
    /// (<c>table-bar</c>), puts the "Select" toggle of a phone in it and <see cref="Status"/> at its right end. On a phone the search stands alone on the first line and the chips swipe on the second, with a soft edge where there is more.
    /// </summary>
    public IComponent? Head { get; init; }

    /// <summary>
    /// True when the table is empty because of a search or filter: the bar and the header of the table stay and the body says "No matches" with the button "Reset filters". A <see cref="Head"/> that is a <see cref="Toolbar"/> or a
    /// <see cref="FilterBar"/> (or any <see cref="IFilterHead"/>) says so itself, so the page passes only its rows; set this for a head the table cannot ask. False: an empty table without a filter shows only its empty state.
    /// </summary>
    public bool KeepHeadWhenEmpty { get; init; }

    /// <summary>A status with one action at the right end of the bar (<see cref="TableStatus"/>), for example "26 changes" and "Review"; null: none.</summary>
    public TableStatus? Status { get; init; }

    /// <summary>The foot of an explorer's card: what the page says about the rows (how many are shown) and its <see cref="Pager"/>.</summary>
    public IComponent? Foot { get; init; }

    /// <summary>Writes the row buttons of a row (<see cref="RowAction"/>); the column has no header text but "Actions" for a screen reader. Write every action of the column in the same order in every row, and a <see cref="RowAction.Gap"/> where a row lacks one: the same icon then stands exactly above the same icon in every row (UI-19). A group head writes its actions at the places of the rows' same actions (a Gap before them).</summary>
    public Cell<TRow>? Actions { get; init; }

    /// <summary>The live values of the cells (<see cref="TableLive{TRow}"/>, decision 446): the columns with a <see cref="Column{TRow}.LiveKey"/> follow the stream; null: nothing is live.</summary>
    public TableLive<TRow>? Live { get; init; }

    /// <summary>Choosing several rows and acting on them together (see <see cref="TableSelection{TRow}"/>); null for a table whose rows are not chosen.</summary>
    public TableSelection<TRow>? Selection { get; init; }

    /// <summary>What stands in place of the table when there is no row (an <see cref="EmptyState"/>); an <see cref="EmptyState"/> with the words of <c>emptyKey</c> when null (decision 810).</summary>
    public IComponent? Empty { get; init; }

    /// <summary>On a phone the row's quiet buttons stay in the row (they are hidden there otherwise: the row's own page has them). A table with no "⋯" menu whose row link opens something else (a column with <see cref="Column{TRow}.NewTab"/>) has this on by itself (Remote, round 2b), because then no page of the row offers its actions.</summary>
    public bool ShowActionsOnPhone { get; init; }

    /// <summary>Opt-in: every row is one line, 48 high; a narrow table has two lines, the second one line of small facts that are cut, not wrapped (<see cref="Column{TRow}.PhoneKeep"/>). Columns of <see cref="ColumnFrom.Xl"/> show from 1480 px of table only.</summary>
    public bool OneLineRows { get; init; }

    /// <summary>With <see cref="OneLineRows"/>: a window of 600 px and more with a narrow table (a side menu takes its part) puts the two lines side by side; the facts of the second line end in an ellipsis where the room ends.</summary>
    public bool SideBySide { get; init; }

    /// <summary>Opt-in: the table's bar is there on a phone too (for fields of the page itself in <see cref="Head"/>), and a switch in a row has no margin of its own.</summary>
    public bool BarOnPhone { get; init; }

    /// <summary>Opt-in, for a bar that opens on a phone's search key only (<c>FilterBar.PhoneOnAsk</c>): while the search is shut the bar takes no room there, the "Select" toggle is left out.</summary>
    public bool QuietBar { get; init; }

    /// <summary>Opt-in: a fixed width of the actions column.</summary>
    public ActionsWidth ActionsWidth { get; init; }

    /// <summary>A row has two keys with their words ("Queue" and "Start now"): the column of the keys is wide enough for both from the first drawing on, also while the rows are only on their way. From 640 px on; below, the keys are round.</summary>
    public bool TwoWordActions { get; init; }

    /// <summary>So many rows are still on their way (a search whose sources have not all answered): skeleton rows after the last one (decision 810), in the columns of the table. Not in a table with groups.</summary>
    public int Waiting { get; init; }

    private static bool HasNewTabLink(Column<TRow>[] columns) { for (var c = 0; c < columns.Length; c++) if (columns[c].NewTab) return true; return false; }

    private static ReadOnlySpan<byte> PriorityClass(ColumnPriority p) => p switch { ColumnPriority.Medium => "t-p-m"u8, ColumnPriority.Low => "t-p-l"u8, _ => default };

    private static ReadOnlySpan<byte> FromClass(ColumnFrom from) => from switch { ColumnFrom.M => "t-from-m"u8, ColumnFrom.L => "t-from-l"u8, ColumnFrom.Xl => "t-from-xl"u8, _ => default };

    public void Write(ref Html h)
    {
        var none = Waiting == 0 && (_groups is null ? _rows.Count == 0 : _groups.Count == 0);
        // a search or filter that finds nothing keeps the bar and the header and says so in the body; a table that is empty without one shows only the empty state
        var noMatches = none && Explorer && Head is not null && (KeepHeadWhenEmpty || Head is IFilterHead { Filtered: true });
        if (none && !noMatches)
        {
            (Empty ?? new EmptyState(Ic.Inbox, emptyKey)).Write(ref h);
            return;
        }
        var rowLink = Detail is not null || Panel is not null;      // a click on a row with a detail opens it (script), as a click on a row with a link opens the link or the panel
        for (var c = 0; c < columns.Length; c++) rowLink |= columns[c].Link is not null;
        // the end columns exist when the rows have them or when a group's head does: a group's buttons and switch stand in the same columns as the rows' ones (decision 424)
        _under = Panel?.Under;
        if (_under is not null && Detail is not null) throw new ArgumentException("A table folds its rows open with Detail or with Panel.Under, not both.", nameof(Panel));
        _underStart = _under is null ? "" : _under.Page + (_under.Page.Contains('?') ? "&" : "?") + TablePanel<TRow>.Query + "=";
        _acts = Actions is not null || RowMenu is not null; _switchLeads = Active is { Leads: true }; _switch = Active is not null && !_switchLeads;
        if (_switchLeads && (_groups is not null || Selection is not null)) throw new ArgumentException("A switch leads only in a table without groups and without a selection.", nameof(Active));
        if (_groups is not null) foreach (var g in _groups) { _acts |= g.Actions is not null; _switch |= g.Active is not null; }
        var hasActs = _acts;
        var cells = (Selection is not null ? 1 : 0) + columns.Length + (hasActs ? 1 : 0) + (_switch || _switchLeads ? 1 : 0) + (_under is null ? 0 : 1);
        _underCells = cells;
        for (var c = 1; c < columns.Length; c++) if (columns[c].Hidden) _underCells--;
        if (Key is not null && !Html.IsRowKey(Key)) throw new ArgumentException("The key of a table is 1 to 60 letters, digits and dashes.", nameof(Key));
        if (Selection is { } choose)
        {
            // the form of the bulk actions stands beside the table: it holds the session's token; the check boxes and the buttons name it with form="..."
            Form.Begin(ref h, choose.Action, "", choose.FormId, dialog: choose.Dialog);
            h.Close(Tag.Form);
        }
        // a click on a row opens the row's link, and rows can be chosen, only with script: <b-table> is the panel itself, so nothing is wrapped and nothing moves (Table.js)
        var hideable = false;
        for (var c = 0; c < columns.Length; c++)
        {
            if (!columns[c].Hideable && !columns[c].Hidden) continue;
            if (c == 0) throw new ArgumentException("The first column of a table is its title and cannot be hidden.", nameof(columns));
            hideable = true;
        }
        for (var c = 0; c < columns.Length; c++)
            if (columns[c].LiveKey is { } liveKey && !LiveRegion.IsName(liveKey)) throw new ArgumentException("The live key of a column is 1 to 40 characters of a-z, 0-9, dot, dash, underscore.", nameof(columns));
        var scripted = rowLink || Selection is not null || Explorer || RowMenu is not null || hideable || Live is not null;
        var root = scripted ? Tag.BTable : Tag.Div;
        if (scripted) h.Use("c/Table.js");
        if (Panel is not null && _under is null) h.Use("c/SidePanel.js");
        if (Explorer && Pinned) h.Use("c/TablePinned.css");
        if (Explorer && columns.Any(c => c.Width == ColumnWidth.Wide)) h.Use("c/TableWide.css");
        if (columns.Any(static c => c.PhoneEnd)) h.Use("c/TableEnd.css");
        h.Open(root); h.Class("panel"u8); h.Class("table-panel"u8);
        if (Variant is { } v) h.Class(Look.ListClasses[(int)v]);
        if (Explorer) { h.Class("t-explorer"u8); }
        if (Explorer && Pinned) h.Class("t-pinned"u8);
        if (rowLink) h.Class("rowlink"u8);
        if (Detail is not null) h.Class("has-folds"u8);
        if (ShowActionsOnPhone || (RowMenu is null && Actions is not null && HasNewTabLink(columns))) h.Class("t-showq"u8);
        if (Panel is not null) h.Class(_under is null ? "has-panel"u8 : "has-under"u8);
        if (Selection is not null) h.Class("has-select"u8);
        if (OneLineRows) { h.Use("c/TableOneLine.css"); h.Class("one-line"u8); if (SideBySide) h.Class("beside"u8); }
        if (BarOnPhone) { h.Use("c/TableOneLine.css"); h.Class("bar-phone"u8); }
        if (QuietBar) { h.Use("c/TableOneLine.css"); h.Class("quiet-bar"u8); }
        if (Selection is not null) { h.AttrT(DataSelected, "table.selected"); h.AttrT(DataDone, "table.done"); h.AttrT(DataClear, "table.clear"); h.AttrT(DataMore, "bar.more"); h.AttrT(DataAll, "table.select_all"); }
        if (Key is not null) h.Set(DataKey, Key);
        if (Live is { } live) h.Set(DataStream, live.Stream);
        if (Explorer) h.AttrT(DataResize, "table.resize");
        if (hideable) h.AttrT(DataCols, "table.columns");
        // the icons a script draws (the selection bar, the tick of the columns menu, the icon of a live state tag) come from the one icon file
        if (Selection is not null || hideable || Live is not null) { h.Set(DataIcons, h.Icons.File); if (h.Icons.Filled) h.Set(DataPack, "filled"); }
        if (Explorer && (Head is not null || Status is not null)) WriteBar(ref h);
        if (Selection is not null && !Explorer)
        {
            // the button that starts choosing exists only with script (Table.css shows it only then), and holds its room from the first paint
            h.Open(Tag.Div); h.Class("bulk-tools"u8);
            h.Open(Tag.Button); h.Class("btn"u8); h.Class("cmp"u8); h.Class("ghost"u8); h.Set(Attr.Type, "button"); h.Set(Attr.AriaPressed, "false"); h.Flag(DataSelect); h.T("table.select"); h.Close(Tag.Button);
            h.Close(Tag.Div);
        }
        if (Live is not null)
        {
            // decision 838: the notice that the set of rows changed; written hidden, the script of the table shows it when the event "rows" carries another mark than data-rows; a plain link, so it works as a reload
            h.Open(Tag.Div); h.Class("t-changed"u8); h.Set(Attr.Role, "status"); h.Set(Attr.AriaLive, "polite"); h.Set(DataRows, TableRows.Mark(Live.AllIds ?? (_groups is null ? _rows : _groups.SelectMany(static g => g.Rows)).Select(Live.Id))); h.Flag(Attr.Hidden);
            h.Open(Tag.Span); h.T("table.changed"); h.Close(Tag.Span); h.Text(" ");
            h.Open(Tag.A); h.Set(Attr.Href, Live.Reload ?? ""); h.T("table.changed_show"); h.Close(Tag.A);
            h.Close(Tag.Div);
        }
        h.Open(Tag.Div); h.Class("table-wrap"u8);
        h.Open(Tag.Table); h.Class("table"u8); h.Class("rich"u8);
        if (LabelKey is not null) h.AttrT(Attr.AriaLabel, LabelKey);
        h.Open(Tag.Thead); h.Open(Tag.Tr);
        if (Selection is not null)
        {
            h.Open(Tag.Th); h.Class("c-sel"u8); h.Set(Attr.Scope, "col");
            // an explorer's header cell is the key, and the select-all box stands on it; written here so it is there from the first paint (decision 878), wired by Table.js; without script there is none; the label stays for a reader
            if (Explorer) { h.Open(Tag.Span); h.Class("t-hl"u8); }
            h.Open(Tag.Span); h.Class("sr-only"u8); h.T("table.select_row"); h.Close(Tag.Span);
            h.Open(Tag.Input); h.Class("t-check"u8); h.Class("t-all"u8); h.Set(Attr.Type, "checkbox"); h.AttrT(Attr.AriaLabel, "table.select_all"); h.Close(Tag.Input);
            if (Explorer) h.Close(Tag.Span);
            h.Close(Tag.Th);
        }
        if (_switchLeads) WriteSwitchHead(ref h);
        for (var c = 0; c < columns.Length; c++)
        {
            var col = columns[c];
            h.Open(Tag.Th);
            if (c == 0) h.Class("c-title"u8);
            if (col.End) h.Class("r"u8);
            if (col.PhoneHide) h.Class("m-hide"u8);
            if (col.State && c > 0) h.Class("c-state"u8);
            if (col.Width == ColumnWidth.Narrow) h.Class("c-w-n"u8); else if (col.Width == ColumnWidth.Medium) h.Class("c-w-m"u8); else if (col.Width == ColumnWidth.Small) h.Class("c-w-s"u8); else if (col.Width == ColumnWidth.Wide) h.Class("c-w-w"u8);
            if (col.Width >= ColumnWidth.Address) { h.Use("c/TableWidths.css"); h.Class(col.Width switch { ColumnWidth.Address => "c-w-address"u8, ColumnWidth.Name => "c-w-name"u8, ColumnWidth.Tight => "c-w-tight"u8, _ => "c-w-mid"u8 }); }
            if (c == 0 && col.KeepWide) h.Class("c-keep"u8);
            if (c > 0) { var from = FromClass(col.From); if (!from.IsEmpty) h.Class(from); var pri = PriorityClass(col.Priority); if (!pri.IsEmpty) h.Class(pri); }
            if (col.Hidden) h.Class("t-hid"u8);
            if (col.Hideable || col.Hidden) h.Set(DataCol, c.ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (col.SortKey is { } sortKey && Sort is { } sort)
            {
                if (!Html.IsRowKey(sortKey)) throw new ArgumentException("The key of a sort is 1 to 60 letters, digits and dashes.", nameof(columns));
                var current = sortKey == sort.Key;
                h.Set(Attr.Scope, "col");
                if (current) h.Set(AriaSort, sort.Descending ? "descending" : "ascending");
                // a plain link: the list again, in the order of this column (the other way when it is the column in order now)
                if (Explorer) { h.Open(Tag.Span); h.Class("t-hl"u8); }
                h.Open(Tag.A); h.Class("t-sort"u8); h.Set(Attr.Href, SortHref(sort, sortKey, current && !sort.Descending ? "desc" : "asc"));
                h.T(col.HeaderKey); Icon.WriteSmall(ref h, Ic.Down);
                h.Close(Tag.A); if (Explorer) h.Close(Tag.Span);
            }
            else { h.Set(Attr.Scope, "col"); if (Explorer) { h.Open(Tag.Span); h.Class("t-hl"u8); } h.T(col.HeaderKey); if (Explorer) h.Close(Tag.Span); }
            h.Close(Tag.Th);
        }
        if (hasActs)
        {
            h.Open(Tag.Th); h.Class("c-act"u8); if (TwoWordActions) h.Class("c-act-2"u8); if (ActionsWidth != ActionsWidth.Auto) { h.Use("c/TableWidths.css"); h.Class(ActionsWidth == ActionsWidth.Keys ? "c-act-keys"u8 : "c-act-wide"u8); } h.Set(Attr.Scope, "col");
            h.Open(Tag.Span); h.Class("sr-only"u8); h.T("table.actions"); h.Close(Tag.Span);
            h.Close(Tag.Th);
        }
        if (_switch)
        {
            WriteSwitchHead(ref h);
        }
        if (_under is not null)
        {
            h.Open(Tag.Th); h.Class("c-under"u8); h.Set(Attr.Scope, "col");
            h.Open(Tag.Span); h.Class("sr-only"u8); h.T("table.details"); h.Close(Tag.Span);
            h.Close(Tag.Th);
        }
        h.Close(Tag.Tr); h.Close(Tag.Thead);
        var previous = 0;
        if (noMatches)
        {
            h.Open(Tag.Tbody); h.Class("t-none"u8);
            h.Open(Tag.Tr); h.Open(Tag.Td); h.Set(Attr.Colspan, cells.ToString(System.Globalization.CultureInfo.InvariantCulture));
            new NoMatches((Head as IFilterHead)?.ResetHref).Write(ref h);
            h.Close(Tag.Td); h.Close(Tag.Tr);
            h.Close(Tag.Tbody);
        }
        else if (_groups is null)
        {
            h.Open(Tag.Tbody);
            WriteRows(ref h, _rows, 0, false, false, ref previous, 0, cells);
            for (var i = 0; i < Waiting; i++) WriteWaiting(ref h, cells);
            h.Close(Tag.Tbody);
        }
        else
        {
            foreach (var group in _groups)
            {
                h.Open(Tag.Tbody); h.Class("t-grp"u8);
                WriteGroupHead(ref h, group, cells);
                previous = 0;
                WriteRows(ref h, group.Rows, 0, true, group.Off, ref previous, 0, cells);
                h.Close(Tag.Tbody);
            }
        }
        h.Close(Tag.Table); h.Close(Tag.Div);
        if (Explorer && Foot is not null) { h.Open(Tag.Div); h.Class("table-foot"u8); Foot.Write(ref h); h.Close(Tag.Div); }
        if (RowMenu is { } rowMenu)
        {
            // one menu for every row: the script copies it into each row and fills in the id (Table.js); a template is inert, so nothing of it is shown or focused until then
            h.Open(Tag.Template); h.Class("t-menu"u8);
            if (Explorer && rowMenu.Items.Any(i => i.InRow)) { h.Use("c/TableIcons.css"); h.Set(DataKeep, rowMenu.KeepColumn.ToString(System.Globalization.CultureInfo.InvariantCulture)); }
            new Menu("table.row_menu", rowMenu.Items) { KeyClasses = "tbl" }.Write(ref h);
            h.Close(Tag.Template);
        }
        if (Selection is { } bulk)
        {
            // without script these buttons are how the chosen rows are acted on; with script the bar of the page holds copies of them and the stylesheet hides this row
            h.Open(Tag.Div); h.Class("bulk-actions"u8);
            foreach (var action in bulk.Actions)
            {
                h.Open(Tag.Button); ButtonLook.Classes(ref h, action.Kind, false, false); h.Set(Attr.Type, "submit"); h.Set(Attr.FormId, bulk.FormId); h.Set(Attr.NameOf, TableSelection<TRow>.ActionField); h.Set(Attr.Value, action.Value);
                ButtonLook.Inside(ref h, action.LabelKey, action.Icon, false);
                h.Close(Tag.Button);
            }
            h.Close(Tag.Div);
        }
        h.Close(root);
    }

    /// <summary>The one bar of an explorer: the page's search and chips, the "Select" toggle (script only, a phone's way to choose rows) and the status at the right end.</summary>
    private void WriteBar(ref Html h)
    {
        h.Open(Tag.Div); h.Class("table-bar"u8);
        Head?.Write(ref h);
        if (Selection is not null)
        {
            // exists only with script (kit.css shows it only then, and only where the rows are two lines); it stands in the bar so it never floats alone (on a phone a small icon button at the end of the search row, its word only for a reader)
            h.Open(Tag.Button); h.Class("btn"u8); h.Class("field-h"u8); h.Class("icon-only"u8); h.Class("quiet"u8); h.Class("t-select"u8); h.Set(Attr.Type, "button"); h.Set(Attr.AriaPressed, "false"); h.Flag(DataSelect); h.AttrT(Attr.Title, "table.select"); Icon.Write(ref h, Ic.CheckCircle); h.Open(Tag.Span); h.Class("t-select-label"u8); h.T("table.select"); h.Close(Tag.Span); h.Close(Tag.Button);
        }
        if (Status is { } status)
        {
            h.Open(Tag.Div); h.Class("table-status"u8);
            if (!TableStatus.IsCh(status.TextCh)) throw new ArgumentOutOfRangeException(nameof(status), "A reserved width is a multiple of 4 characters from 4 to 60.");
            h.Open(Tag.Span); h.Class("table-status-text"u8); if (status.TextCh > 0) h.Class("tsw-" + status.TextCh); status.Text.Write(ref h); h.Close(Tag.Span);
            if (status.ActionHref is not null && status.ActionKey is not null)
            { h.Open(Tag.A); h.Class("btn"u8); h.Class("cmp"u8); h.Set(Attr.Href, status.ActionHref); h.T(status.ActionKey); h.Close(Tag.A); }
            h.Close(Tag.Div);
        }
        h.Close(Tag.Div);
    }

    private static readonly Attr AriaSort = Attr.Of("aria-sort"), DataKey = Attr.Data("key"), DataResize = Attr.Data("resize"), DataPanel = Attr.UrlOf("data-panel"), DataId = Attr.Data("id"), DataCols = Attr.Data("cols"), DataCol = Attr.Data("col"), DataLive = Attr.Data("live"), DataF = Attr.Data("f"), DataKeep = Attr.Data("keep"), DataRows = Attr.Data("rows"), DataStream = Attr.UrlOf("data-stream");

    private static string SortHref(TableSort sort, string key, string dir) =>
        sort.Base + (sort.Base.Contains('?') ? "&" : "?") + TableSort.SortField + "=" + key + "&" + TableSort.DirField + "=" + dir;

    private static readonly Attr DataSelected = Attr.Data("selected"), DataDone = Attr.Data("done"), DataClear = Attr.Data("clear"), DataMore = Attr.Data("more"), DataAll = Attr.Data("all"), DataIcons = Attr.Data("icons"), DataPack = Attr.Data("pack"), DataSelect = Attr.Data("select");

    private static readonly Attr DataLevel = Attr.Data("level");
    private static readonly string[] Levels = ["0", "1", "2", "3", "4", "5", "6", "7", "8"];

    /// <summary>
    /// The head of a group: the fold button (a check box inside a label, so it needs no id and no script), the title, the count, what the page puts at the right, and the switch. A group that is off greys its title.
    /// </summary>
    private bool _acts, _switch;      // the end columns of this write: set by Write, read by the heads and the rows
    private bool _switchLeads;        // the switch is the first column (TableActive.Leads)
    private TableUnder<TRow>? _under;     // set by Write, as the end columns are
    private string _underStart = "";
    private int _underCells;     // the columns the person has not hidden: what the details under a row span
    private static string Span(int n) => n < Levels.Length ? Levels[n] : n.ToString(System.Globalization.CultureInfo.InvariantCulture);
    private static readonly Attr AriaExpanded = Attr.Of("aria-expanded"), AriaControls = Attr.Of("aria-controls");
    private const string UnderId = "u-";

    private static bool Folds(Column<TRow> col) => col.From != ColumnFrom.Always || col.Priority != ColumnPriority.None;

    private int FromColumns()
    {
        var n = 0;
        for (var c = 1; c < columns.Length; c++) if (Folds(columns[c])) n++;
        return n;
    }

    private void WriteGroupHead(ref Html h, TableGroup<TRow> group, int cells)
    {
        // the head has the cells of the rows' own columns at its right end, so a group's buttons and switch stand in the same columns as the switch and the "⋯" of its rows (decision 424, C5)
        var hasActs = _acts;
        var tail = (hasActs ? 1 : 0) + (_switch ? 1 : 0) + (_under is null ? 0 : 1);
        h.Open(Tag.Tr); h.Class("t-group"u8); if (group.Off) h.Class("off"u8); if (group.Open && group.Rows.Count > 0) h.Class("t-open"u8);
        // the name spans only the columns that are always there; each column that shows only from a width gets an empty cell of its own with the same class,
        // so a container query hides it with the column and the buttons and the switch stay in the last visible cells at every width (decision 432)
        var lead = cells - tail - FromColumns();
        // a column hidden at first (Column.Hidden) that the name spans makes the span one shorter; one that shows only from a width has an empty cell of its own, hidden with it (the script does the same when the person hides or shows one)
        for (var c = 1; c < columns.Length; c++) if (columns[c].Hidden && !Folds(columns[c])) lead--;
        h.Open(Tag.Td); h.Class("c-gname"u8); h.Set(Attr.Colspan, _under is not null ? Span(lead) : lead < Levels.Length ? Levels[lead] : "9");
        h.Open(Tag.Div); h.Class("t-ghead"u8);
        FoldButton(ref h, group.Open, group.Title);
        h.Open(Tag.Span); h.Class("t-gname"u8); if (group.Head is { } head) head.Write(ref h); else h.Text(group.Title); h.Close(Tag.Span);
        if (group.Count is { } count) { h.Open(Tag.Span); h.Class("t-gcount"u8); h.Number(count); h.Close(Tag.Span); }
        h.Close(Tag.Div); h.Close(Tag.Td);
        for (var c = 1; c < columns.Length; c++)
        {
            var from = FromClass(columns[c].From);
            var pri = PriorityClass(columns[c].Priority);
            if (from.IsEmpty && pri.IsEmpty) continue;
            h.Open(Tag.Td); if (!from.IsEmpty) h.Class(from); if (!pri.IsEmpty) h.Class(pri); if (columns[c].Hidden) h.Class("t-hid"u8);
            if (columns[c].Hideable || columns[c].Hidden) h.Set(DataCol, c.ToString(System.Globalization.CultureInfo.InvariantCulture));
            h.Close(Tag.Td);
        }
        if (hasActs)
        {
            h.Open(Tag.Td); h.Class("c-act"u8); h.Open(Tag.Div); h.Class("t-acts"u8);
            group.Actions?.Invoke(ref h);
            h.Close(Tag.Div); h.Close(Tag.Td);
        }
        if (_switch)
        {
            h.Open(Tag.Td); h.Class("c-active"u8);
            if (group.Active is { } sw)
            {
                Form.Begin(ref h, sw.Action, "");
                h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, "next"); h.Set(Attr.Value, sw.Next);
                PostSwitch.Button(ref h, sw.On, sw.LabelKey);
                h.Close(Tag.Form);
            }
            h.Close(Tag.Td);
        }
        if (_under is not null) { h.Open(Tag.Td); h.Class("c-under"u8); h.Close(Tag.Td); }
        h.Close(Tag.Tr);
    }

    /// <summary>The fold button of a group or a row with a detail: a label around a check box (checked: open) and the chevron. Without script the browser toggles it, and Table.css shows or hides what it governs.</summary>
    private static void FoldButton(ref Html h, bool open, string? label, string? labelKey = null)
    {
        h.Open(Tag.Label); h.Class("t-fold"u8);
        h.Open(Tag.Input); h.Class("t-fold-in"u8); h.Set(Attr.Type, "checkbox");
        if (labelKey is not null) h.AttrT(Attr.AriaLabel, labelKey); else h.Set(Attr.AriaLabel, label ?? "");
        if (open) h.Flag(Attr.Checked);
        Icon.WriteSmall(ref h, Ic.Down);
        h.Close(Tag.Label);
    }

    /// <summary>
    /// A list of rows at one level, each with its detail row or its children below it, in the order the table shows them. <paramref name="previous"/> is the level of the row written before (for the corners of a block), and
    /// <paramref name="after"/> is the level of the row that follows this whole list (what stands after the last of them), so a row knows where its block ends without a second pass.
    /// </summary>
    private void WriteRows(ref Html h, IReadOnlyList<TRow> list, int level, bool grouped, bool off, ref int previous, int after, int cells)
    {
        for (var i = 0; i < list.Count; i++)
        {
            var row = list[i];
            var kids = Children?.Invoke(row);
            var hasKids = kids is { Count: > 0 };
            var afterSubtree = i == list.Count - 1 ? after : level;
            var rowOff = off || (Off is { } isOff && isOff(row)) || (Active is { } a && (a.Has is null || a.Has(row)) && !a.IsOn(row));
            WriteRow(ref h, row, level, grouped, rowOff, hasKids, previous, hasKids ? level + 1 : afterSubtree);
            previous = level;
            if (_under is { } under && IsUnderOpen(row)) WriteUnder(ref h, under, row);
            if (hasKids) WriteRows(ref h, kids!, level + 1, grouped, rowOff, ref previous, afterSubtree, cells);
            else if (Detail is { } detail)
            {
                h.Open(Tag.Tr); h.Class("t-detail"u8);
                h.Open(Tag.Td); h.Set(Attr.Colspan, cells < Levels.Length ? Levels[cells] : "9");
                h.Open(Tag.Div); h.Class("t-detail-body"u8);
                detail(ref h, row);
                h.Close(Tag.Div); h.Close(Tag.Td); h.Close(Tag.Tr);
            }
        }
    }

    private bool IsUnderOpen(TRow row) => Panel is { IsOpen: { } isOpen } p && (p.Has is not { } has || has(row)) && isOpen(row);

    /// <summary>The details of the open row, in a row of their own. The empty hidden row after it keeps every second row's tint where it was (an added row would shift it); Table.js writes and takes away the same two.</summary>
    private void WriteUnder(ref Html h, TableUnder<TRow> under, TRow row)
    {
        h.Open(Tag.Tr); h.Class("t-under"u8); h.Set(Attr.Id, UnderId + Panel!.Value.Id(row));
        h.Open(Tag.Td); h.Set(Attr.Colspan, Span(_underCells));
        h.Open(Tag.Div); h.Class("t-under-body"u8);
        under.Details(ref h, row);
        h.Close(Tag.Div); h.Close(Tag.Td); h.Close(Tag.Tr);
        h.Open(Tag.Tr); h.Class("t-under-gap"u8); h.Flag(Attr.Hidden); h.Close(Tag.Tr);
    }

    /// <summary>The chevron at a row's end: a plain link (so it works without script) that says whether the details are open.</summary>
    private void WriteChevron(ref Html h, TablePanel<TRow> panel, TRow row)
    {
        var open = panel.IsOpen is { } isOpen && isOpen(row);
        var id = panel.Id(row);
        h.Open(Tag.A); h.Class("t-under-btn"u8);
        if (open) h.Set(Attr.Href, _under!.Page); else h.SetUrl(Attr.Href, _underStart, id, "");
        h.Set(AriaExpanded, open ? "true" : "false");
        if (open) h.Set(AriaControls, UnderId + id);
        h.AttrT(Attr.AriaLabel, "table.details"); h.AttrT(Attr.Title, "table.details");
        Icon.WriteSmall(ref h, Ic.Down);
        h.Close(Tag.A);
    }

    /// <summary>The head and the cell of the switch column, at the end of a row or, with <see cref="TableActive{TRow}.Leads"/>, before its name.</summary>
    private void WriteSwitchHead(ref Html h)
    {
        h.Open(Tag.Th); h.Class("c-active"u8); if (_switchLeads) h.Class("c-lead"u8); h.Set(Attr.Scope, "col");
        if (_switchLeads) { h.Open(Tag.Span); h.Class("sr-only"u8); }
        h.T(Active?.LabelKey ?? "table.active");
        if (_switchLeads) h.Close(Tag.Span);
        h.Close(Tag.Th);
    }

    private void WriteSwitchCell(ref Html h, TRow row)
    {
        h.Open(Tag.Td); h.Class("c-active"u8); if (_switchLeads) h.Class("c-lead"u8);
        if (Active is { } sw && (sw.Has is not { } has || has(row)))
        {
            if (sw.Key is { } key) Form.Begin(ref h, "", sw.Start, key(row), sw.End); else Form.Begin(ref h, "", sw.Start, sw.Id(row), sw.End);
            h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, "next"); h.Set(Attr.Value, sw.Next);
            PostSwitch.Button(ref h, sw.IsOn(row), sw.LabelKey);
            h.Close(Tag.Form);
        }
        h.Close(Tag.Td);
    }

    private void WriteRow(ref Html h, TRow row, int level, bool grouped, bool off, bool hasKids, int before, int after)
    {
        h.Open(Tag.Tr); h.Class("t-row"u8);
        if (off) h.Class("off"u8);
        var panelOf = Panel is { } p && (p.Has is not { } hasPanel || hasPanel(row)) ? Panel : null;
        if (panelOf is { IsOpen: { } isOpen } && isOpen(row)) h.Class("opened"u8);
        if (level > 0)
        {
            h.Class("t-child"u8);
            // where the block of this level begins and ends, for its round corners (decision 91): the levels are counted up to two
            int l = Math.Min(level, 2), b = Math.Min(before, 2), a = Math.Min(after, 2);
            if (b < l) h.Class("t-top"u8);
            if (a < l) h.Class("t-bot"u8);
            if (l > 1 && a < 1) h.Class("t-end1"u8);
            h.Set(DataLevel, Levels[Math.Min(level, Levels.Length - 1)]);
        }
        if (panelOf is { } panel) { var id = panel.Id(row); h.SetUrl(DataPanel, panel.Start, id, panel.End); h.SetValue(DataId, id); }
        else if (RowMenu is { Key: { } keyOf })
        {
            var key = keyOf(row);
            if (!Html.IsRowKey(key)) throw new ArgumentException("The key of a row is 1 to 60 letters, digits and dashes.", nameof(RowMenu));
            h.Set(DataId, key);
        }
        else if (RowMenu is { } menuOf) h.SetValue(DataId, menuOf.Id(row));
        else if (Live is { } liveOf) h.Set(DataId, liveOf.Id(row));
        if (RowMenu?.Flags is { } flags && flags(row) is { Length: > 0 } words) h.Set(DataF, words);
        if (Selection is { } choose)
        {
            h.Open(Tag.Td); h.Class("c-sel"u8);
            if (choose.Choosable is not { } can || can(row))
            {
                h.Open(Tag.Input); h.Class("t-check"u8); h.Set(Attr.Type, "checkbox"); h.Set(Attr.NameOf, choose.Name); choose.Value(ref h, row); h.Set(Attr.FormId, choose.FormId); h.AttrT(Attr.AriaLabel, "table.select_row");
            }
            h.Close(Tag.Td);
        }
        if (_switchLeads) WriteSwitchCell(ref h, row);
        for (var c = 0; c < columns.Length; c++)
        {
            var col = columns[c];
            h.Open(Tag.Td);
            if (c == 0) h.Class("c-title"u8); else h.Class("c-col"u8);
            if (col.End) h.Class("r"u8);
            if (c > 0 && col.State) h.Class("c-state"u8);
            if (c > 0 && col.Wrap) h.Class("c-wrap"u8);
            // on a two-line row the other columns stand in the second line of the first cell, so their own cells are hidden there
            if (c > 0) h.Class("m-hide"u8);
            if (c > 0) { var from = FromClass(col.From); if (!from.IsEmpty) h.Class(from); var pri = PriorityClass(col.Priority); if (!pri.IsEmpty) h.Class(pri); }
            if (col.Hidden) h.Class("t-hid"u8);
            if (Live is not null && col.LiveKey is { } cellKey) h.Set(DataLive, cellKey);
            if (c == 0)
            {
                h.Open(Tag.Div); h.Class("t-name"u8);
                var depth = level + (grouped ? 1 : 0);
                for (var d = 0; d < depth; d++) { h.Open(Tag.Span); h.Class("t-ln"u8); h.Set(Attr.AriaHidden, "true"); h.Close(Tag.Span); }
                if (Detail is not null && !hasKids) FoldButton(ref h, DetailOpen is { } open && open(row), null, "table.details");
                else if (Detail is not null) { h.Open(Tag.Span); h.Class("t-fold-gap"u8); h.Set(Attr.AriaHidden, "true"); h.Close(Tag.Span); }
                h.Open(Tag.Span); h.Class("t-text"u8); if (col.Wrap) h.Class("wrap"u8);
                WriteCell(ref h, col, row, withLink: true);
                h.Close(Tag.Span);
                h.Close(Tag.Div);
                WriteSecondLine(ref h, row);
            }
            else WriteCell(ref h, col, row, withLink: true);
            h.Close(Tag.Td);
        }
        if (_acts)
        {
            h.Open(Tag.Td); h.Class("c-act"u8);
            h.Open(Tag.Div); h.Class("t-acts"u8);
            Actions?.Invoke(ref h, row);
            // the place of the "⋯" (of no width on a wide table with PhoneOnly, before and after script alike), which script fills in (a link per row would cost 300 bytes a row, PERF-04): without script the row's title is the link to the row's own page, which has the same actions
            if (RowMenu is { Button: true } more) { h.Open(Tag.Span); h.Class("t-more"u8); if (more.PhoneOnly) h.Class("t-narrow"u8); h.Close(Tag.Span); }
            h.Close(Tag.Div);
            h.Close(Tag.Td);
        }
        if (_switch)
        {
            WriteSwitchCell(ref h, row);
        }
        if (_under is not null)
        {
            h.Open(Tag.Td); h.Class("c-under"u8);
            if (panelOf is { } opens) WriteChevron(ref h, opens, row);
            h.Close(Tag.Td);
        }
        h.Close(Tag.Tr);
    }

    /// <summary>A row that is on its way: as high as a row, a skeleton over its whole width; said once, by the page's own words, so it is hidden from a screen reader.</summary>
    private static void WriteWaiting(ref Html h, int cells)
    {
        h.Open(Tag.Tr); h.Class("t-wait"u8); h.Set(Attr.AriaHidden, "true");
        h.Open(Tag.Td); h.Set(Attr.Colspan, cells.ToString(System.Globalization.CultureInfo.InvariantCulture));
        h.Open(Tag.Span); h.Class("skeleton"u8); h.Close(Tag.Span);
        h.Open(Tag.Span); h.Class("skeleton"u8); h.Class("short"u8); h.Close(Tag.Span);
        h.Close(Tag.Td); h.Close(Tag.Tr);
    }

    private static void WriteCell(ref Html h, Column<TRow> col, TRow row, bool withLink)
    {
        if (withLink && col.Link is { } link) { h.Open(Tag.A); link(ref h, row); if (col.NewTab) h.NewTab(); col.Write(ref h, row); h.Close(Tag.A); }
        else col.Write(ref h, row);
    }

    private static void WriteSecondCell(ref Html h, Column<TRow> col, TRow row)
    {
        if (col.PhoneText?.Invoke(row) is { } text) h.Text(text);
        else WriteCell(ref h, col, row, withLink: false);
    }

    /// <summary>The columns after the title by their phone key: <see cref="Column{TRow}.PhoneOrder"/>, or for a column without one its place in the wide order (1, 2, 3 ...); the same number keeps the wide order, and a number comes before a column without one at that place (insertion sort, stable).</summary>
    private static int[] PhoneOrderOf(Column<TRow>[] columns)
    {
        var order = new int[Math.Max(columns.Length - 1, 0)];
        for (var i = 0; i < order.Length; i++)
        {
            var at = i;
            while (at > 0 && PhoneKey(columns, i + 1) < PhoneKey(columns, order[at - 1])) { order[at] = order[at - 1]; at--; }
            order[at] = i + 1;
        }
        return order;
    }

    private static long PhoneKey(Column<TRow>[] columns, int c) => columns[c].PhoneOrder is { } n ? n * 2L : c * 2L + 1;     // a number comes before a column without one at the same place

    private void WriteSecondLine(ref Html h, TRow row)
    {
        // the second line of a phone row: the columns side by side in one block; a column that says OwnLine closes that block and stands in a block of its own (class t-own), the next ones start a new block
        var opened = false;
        foreach (var c in phoneOrder)
        {
            if (columns[c].PhoneHide || columns[c].Hidden) continue;     // a column hidden at first stays out of a phone row (the header's menu is for a wide table)
            if (columns[c].OwnLine)
            {
                if (opened) { h.Close(Tag.Div); opened = false; }
                h.Open(Tag.Div); h.Class("t-sub-m"u8); h.Class("t-own"u8); if (columns[c].OneLine) h.Class("t-one"u8);
                h.Open(Tag.Span);
                if (Live is not null && columns[c].LiveKey is { } ownKey) h.Set(DataLive, ownKey);
                WriteSecondCell(ref h, columns[c], row);
                h.Close(Tag.Span);
                h.Close(Tag.Div);
                continue;
            }
            if (!opened) { h.Open(Tag.Div); h.Class("t-sub-m"u8); opened = true; }
            h.Open(Tag.Span);
            if (columns[c].State) h.Class("c-state"u8);     // the tag keeps its word; the other parts give way (decision 430)
            if (columns[c].PhoneEnd) h.Class("c-end"u8);
            if (columns[c].PhoneKeep) h.Class("t-keep"u8);
            if (Live is not null && columns[c].LiveKey is { } subKey) h.Set(DataLive, subKey);
            WriteSecondCell(ref h, columns[c], row);
            h.Close(Tag.Span);
        }
        if (opened) h.Close(Tag.Div);
    }
}

/// <summary>
/// The kind of a row button: the next step as a tonal text button, or a quiet icon button (danger tints it). <c>Done</c> is the button of a row that is done (it takes the step back): on a phone it
/// is the filled tick box, where <c>Main</c> is the empty one; on a wide screen it is a quiet icon button. Added in the B2 draft; the other three keep their numbers.
/// <c>Wide</c> and <c>WideDanger</c> are quiet icon buttons that stand only in a wide table, also with <see cref="Table{TRow}.ShowActionsOnPhone"/>: give the row's menu the same action, on a phone it is there.
/// </summary>
public enum RowKind { Main, Quiet, Danger, Done, Wide, WideDanger }

/// <summary>
/// The small buttons of a row (<c>btn sm</c>), written straight into the action cell: a link to another page, or a small form that posts. The address is made of a fixed start, the id of the row and a
/// fixed end, so nothing is built per row. On a phone only the main action stays beside the row; the quiet ones are reached on the row's own page.
/// </summary>
public static class RowAction
{
    /// <summary>A tick (the main action that is a check mark) and the button of a done row are not buttons to the eye: the round tick of a row, a part of its own (<c>row-tick</c>).</summary>
    private static bool IsTick(RowKind kind, string icon) => kind == RowKind.Done || (kind == RowKind.Main && icon == Ic.Check);

    private static void Look(ref Html h, RowKind kind, string icon)
    {
        if (IsTick(kind, icon)) { h.Use("c/RowTick.css"); h.Class("row-tick"u8); if (kind == RowKind.Done) h.Class("done"u8); return; }
        h.Class("btn"u8); h.Class("tbl"u8);
        if (kind != RowKind.Main) { h.Class("quiet"u8); h.Class("icon-only"u8); }
        if (kind is RowKind.Danger or RowKind.WideDanger) h.Class("danger-ink"u8);
        if (kind is RowKind.Wide or RowKind.WideDanger) h.Class("wide-only"u8);
    }

    private static void Inside(ref Html h, RowKind kind, string labelKey, string icon)
    {
        if (kind != RowKind.Main || IsTick(kind, icon)) { h.AttrT(Attr.AriaLabel, labelKey); h.AttrT(Attr.Title, labelKey); }
        else h.AttrT(Attr.Title, labelKey);                    // on a phone the main action is its icon (the text is for a screen reader there): a long press tells what it is
        Icon.WriteSmall(ref h, icon);
        if (kind == RowKind.Main && !IsTick(kind, icon)) { h.Open(Tag.Span); h.Class("btn-text"u8); h.T(labelKey); h.Close(Tag.Span); }
    }

    /// <summary>The empty place of an action that a row lacks: as wide and as high as one small icon button, so the other icons of the row keep their places and nothing shifts. Hidden on a phone, where the quiet buttons are hidden too. A group head writes it for the actions of the rows that come before its own.</summary>
    public static void Gap(ref Html h) { h.Open(Tag.Span); h.Class("t-gap"u8); h.Set(Attr.AriaHidden, "true"); h.Close(Tag.Span); }

    /// <summary>A button that leads to another page (a way to the row's edit page); <paramref name="newTab"/> opens it in a new tab, <paramref name="dialog"/> says that the page is a dialog page (a <see cref="DialogCard"/>): with script it opens over the list, as <see cref="LinkButton.Dialog"/> does.</summary>
    public static void Link(ref Html h, string start, Guid id, string end, string labelKey, string icon, RowKind kind = RowKind.Quiet, bool newTab = false, bool dialog = false)
    {
        h.Open(Tag.A); Look(ref h, kind, icon); h.SetUrl(Attr.Href, start, id, end); if (newTab) h.NewTab(); if (dialog) { h.Use("c/DialogHost.js"); h.Flag(Attr.DataDialog); }
        Inside(ref h, kind, labelKey, icon);
        h.Close(Tag.A);
    }

    /// <summary>A button that leads to another page, for a row with a short text key (<see cref="Html.IsRowKey"/>) instead of an id.</summary>
    public static void Link(ref Html h, string start, string key, string end, string labelKey, string icon, RowKind kind = RowKind.Quiet, bool newTab = false, bool dialog = false)
    {
        h.Open(Tag.A); Look(ref h, kind, icon); h.SetUrl(Attr.Href, start, key, end); if (newTab) h.NewTab(); if (dialog) { h.Use("c/DialogHost.js"); h.Flag(Attr.DataDialog); }
        Inside(ref h, kind, labelKey, icon);
        h.Close(Tag.A);
    }

    /// <summary>A button that posts a small form, for a row with a short text key (<see cref="Html.IsRowKey"/>) instead of an id.</summary>
    public static void Post(ref Html h, string start, string key, string end, string labelKey, string icon, RowKind kind, string name, string value, string next, string? confirms = null)
    {
        Form.Begin(ref h, "", start, key, end);
        if (confirms is not null) Form.WriteConfirms(ref h, confirms);
        h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, "next"); h.Set(Attr.Value, next);
        h.Open(Tag.Button); Look(ref h, kind, icon); h.Set(Attr.Type, "submit"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, value);
        Inside(ref h, kind, labelKey, icon);
        h.Close(Tag.Button);
        h.Close(Tag.Form);
    }

    /// <summary>
    /// A button that posts a small form (a tick that marks a row done). <paramref name="name"/> and <paramref name="value"/> are posted with it, and <paramref name="next"/> is where the page
    /// returns to afterwards (the page the person is on, kept as it is, so the list does not jump).
    /// </summary>
    public static void Post(ref Html h, string start, Guid id, string end, string labelKey, string icon, RowKind kind, string name, string value, string next, string? confirms = null)
    {
        Form.Begin(ref h, "", start, id, end);
        if (confirms is not null) Form.WriteConfirms(ref h, confirms);
        h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, "next"); h.Set(Attr.Value, next);
        h.Open(Tag.Button); Look(ref h, kind, icon); h.Set(Attr.Type, "submit"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, value);
        Inside(ref h, kind, labelKey, icon);
        h.Close(Tag.Button);
        h.Close(Tag.Form);
    }
}
