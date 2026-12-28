using System.Globalization;
using Base.Ui;

namespace DockerApp.Machine;

/// <summary>
/// What the five lists (stacks, containers, images, volumes, networks) share: one bar of base's filters above base's explorer table, the words of a choice with its number, the sort that stays in the address and the foot that says how
/// many rows are shown.
/// </summary>
public static class Lists
{
    /// <summary>The words of the person's language for a place that takes plain text and no key (the choices of a filter).</summary>
    public sealed class Words(TextCatalog catalog, PageContext c)
    {
        private readonly TextSet _set = catalog.For(c.Caller!.Language);

        public string this[string key] => System.Net.WebUtility.HtmlDecode(System.Text.Encoding.UTF8.GetString(_set.Get(key)));

        /// <summary>One choice with its number: "Läuft (5)".</summary>
        public Choice Counted(string value, string labelKey, int n) => new(value, "", Text: this[labelKey] + " (" + n.ToString(CultureInfo.InvariantCulture) + ")");

        public Choice Plain(string value, string labelKey) => new(value, labelKey);
    }

    /// <summary>A name in the title of a row: the room that is left, two lines at most, then an ellipsis; the whole name is its tooltip.</summary>
    public static void Name(ref Html h, string name) { h.Open(Tag.Span); h.Class("dk-two"u8); h.Set(Attr.Title, name); h.Text(name); h.Close(Tag.Span); }

    /// <summary>The choice of a filter from the address: only one of <paramref name="allowed"/>, else none.</summary>
    public static string Pick(string? text, params string[] allowed) => text is not null && allowed.Contains(text, StringComparer.Ordinal) ? text : "";

    /// <summary>The bar of a list: the search, then the filters; the sort stays in every link.</summary>
    public static FilterBar Bar(string labelKey, string path, string? query, FilterItem[] filters, (string Key, bool Descending) sort, string defaultKey = "name")
    {
        List<(string, string)> keep = [];
        if (sort != (defaultKey, false)) { keep.Add(("sort", sort.Key)); keep.Add(("dir", sort.Descending ? "desc" : "asc")); }
        return new FilterBar(labelKey, path, filters) { SearchValue = query ?? "", SearchPlaceholderKey = labelKey, Keep = keep };
    }

    /// <summary>A list shows at most this many rows and goes on with "Next", so a page of a big machine stays light.</summary>
    public const int PageSize = 80;

    /// <summary>One page of a list, cut by a cursor: <paramref name="after"/> is the key of the last row shown before; the next cursor is null on the last page.</summary>
    public static (IReadOnlyList<T> Rows, string? Next) Cut<T>(IReadOnlyList<T> all, string? after, Func<T, string> key)
    {
        var start = 0;
        if (after is not null) for (var i = 0; i < all.Count; i++) if (key(all[i]) == after) { start = i + 1; break; }
        List<T> rows = [.. all.Skip(start).Take(PageSize)];
        return (rows, start + rows.Count < all.Count ? key(rows[^1]) : null);
    }

    /// <summary>The cursor of the address.</summary>
    public static string? After(PageContext c) => c.Query("after") is { Length: > 0 and <= 200 } a ? a : null;

    /// <summary>The address of a list with its words and its sort.</summary>
    public static string Address(string path, (string Key, bool Descending) sort, params (string Name, string? Value)[] words) =>
        Explorer.Address(path, [.. words, ("sort", sort != ("name", false) ? sort.Key : null), ("dir", sort != ("name", false) ? (sort.Descending ? "desc" : "asc") : null)]);

    /// <summary>The foot: how many rows ("4 von 14" when a search or a filter cuts them), the next page where there is one, and when Docker was asked.</summary>
    public static IComponent Foot(int shown, int all, string? next = null, IComponent? line = null) =>
        new El(Tag.Div, new Say(shown == all ? "table.shown" : "list.count", ("n", shown.ToString(CultureInfo.InvariantCulture)), ("m", all.ToString(CultureInfo.InvariantCulture))), new Pager(next), line ?? new Text("")).Class("table-foot-row");
}
