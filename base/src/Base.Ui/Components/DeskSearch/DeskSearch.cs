using Base.Service;

namespace Base.Ui;

/// <summary>
/// One hit of the search of the desk (decision 398): where it leads and how it is shown. <see cref="Title"/> is a text as it is (an app's name, a note's title); <see cref="TitleKey"/> a text of the texts files (a page of the
/// settings), written in the language of the person. <see cref="Icon"/> is a name of the one icon file, <see cref="Image"/> a picture of this server (an app's icon); with neither, a dot. The address is a path of this server or an
/// https address; the search drops every other (<see cref="IsShown"/>).
/// </summary>
public sealed record SearchHit(string Title, string Href)
{
    public string? TitleKey { get; init; }
    public string? Sub { get; init; }
    public string? Icon { get; init; }
    public string? Image { get; init; }

    /// <summary>The symbol of the kit's icon set that an app hit is drawn with (the themed app icon, KIT-04); with an <see cref="Image"/> and none, the first letter of the title.</summary>
    public string? Symbol { get; init; }

    /// <summary>Whether the hit may be written: it has words, its address leads to this server or to an https address, and its picture is of this server.</summary>
    public bool IsShown =>
        (TitleKey is not null || !string.IsNullOrWhiteSpace(Title))
        && (RequestChecks.IsLocalPath(Href) || Href.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(Href, UriKind.Absolute, out _))
        && (Image is null || RequestChecks.IsLocalPath(Image))
        && (Icon is null || IconSprite.Has(Icon));
}

/// <summary>The hits of one source, under the name of the source (a text key).</summary>
public sealed record SearchGroup(string Id, string NameKey, IReadOnlyList<SearchHit> Hits);

/// <summary>A source the person may switch on or off, and whether it is on.</summary>
public sealed record SearchSourceChoice(string Id, string NameKey, bool On);

/// <summary>
/// The groups of a search as the page and the live part write them (decision 398): per source its name and its hits as a dense list; nothing asked says how to start; nothing found says so. Written by the server only,
/// so the script that types live puts exactly this markup in the panel (SEC-05).
/// </summary>
public sealed class SearchResults(string query, IReadOnlyList<SearchGroup> groups) : IComponent
{
    /// <summary>The most lines suggestions show, over all groups.</summary>
    public const int SuggestLines = 10;

    /// <summary>
    /// The answer of the part a <see cref="FilterBar.SuggestAt"/> names (decision 1181): the typed words are marked in every title, at most <see cref="SuggestLines"/> lines, no words of a hint or of "nothing found" (Enter searches anyway).
    /// </summary>
    public bool Suggest { get; init; }

    // the title with the typed part marked; case and accents do not count
    private void Marked(ref Html h, string title)
    {
        var typed = query.Trim();
        var length = 0;
        var at = typed.Length == 0 ? -1 : System.Globalization.CultureInfo.InvariantCulture.CompareInfo.IndexOf(title.AsSpan(), typed, System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace, out length);
        if (at < 0 || length == 0) { h.Text(title); return; }
        h.Text(title[..at]);
        h.Open(Tag.Mark); h.Text(title.Substring(at, length)); h.Close(Tag.Mark);
        h.Text(title[(at + length)..]);
    }

    public void Write(ref Html h)
    {
        h.Use("c/SearchResults.css");
        h.Open(Tag.Div); h.Class("search-results"u8); h.Set(Attr.AriaLive, "polite");
        if (Suggest) { }
        else if (DeskFrame.Searching(query) && groups.Count == 0)
        {
            h.Open(Tag.P); h.Class("search-none"u8); h.T("search.none"); h.Close(Tag.P);
        }
        else if (!DeskFrame.Searching(query))
        {
            h.Open(Tag.P); h.Class("search-hint"u8); h.T("search.hint"); h.Close(Tag.P);
        }
        var left = Suggest ? SuggestLines : int.MaxValue;
        foreach (var group in groups)
        {
            if (left <= 0) break;
            if (Suggest && group.Hits.Count == 0) continue;
            h.Open(Tag.Section); h.Class("search-group"u8);
            h.Open(Tag.H3); h.Class("search-group-name"u8); h.T(group.NameKey); h.Close(Tag.H3);
            h.Open(Tag.Ul); h.Class("list"u8); if (Suggest) h.Class("v-rows"u8); else h.Class("v-dense"u8);      // under a field no stripes: one tinted line is the chosen one
            foreach (var hit in group.Hits)
            {
                if (Suggest && !hit.IsShown) continue;
                if (left-- <= 0) break;
                h.Open(Tag.Li);
                h.Open(Tag.A); h.Class("row"u8); h.Set(Attr.Href, hit.Href);
                if (!RequestChecks.IsLocalPath(hit.Href)) h.NewTab();
                if (hit.Image is { } image) new AppIcon(image, hit.Title, hit.Symbol).Write(ref h);
                else { h.Open(Tag.Span); h.Class("dot"u8); if (hit.Icon is { } icon) Icon.WriteSmall(ref h, icon); h.Close(Tag.Span); }
                h.Open(Tag.Div); h.Class("g"u8);
                h.Open(Tag.Span); h.Class("rn"u8); if (hit.TitleKey is { } key) h.T(key); else if (Suggest) Marked(ref h, hit.Title); else h.Text(hit.Title); h.Close(Tag.Span);
                if (hit.Sub is { } sub) { h.Open(Tag.Span); h.Class("rm"u8); h.Text(sub); h.Close(Tag.Span); }
                h.Close(Tag.Div);
                h.Close(Tag.A);
                h.Close(Tag.Li);
            }
            h.Close(Tag.Ul);
            h.Close(Tag.Section);
        }
        h.Close(Tag.Div);
    }
}

/// <summary>The field of the search: a GET form to the search page (<c>?q=</c>), the same with and without script.</summary>
public sealed class SearchField(string action, string? query) : IComponent
{
    /// <summary>The cursor is in the field when the page or the panel opens (the page of the search and the panel; an example in a page of other things never takes the focus).</summary>
    public bool Focus { get; init; }

    public void Write(ref Html h)
    {
        h.Open(Tag.Form); h.Class("grid-search"u8); h.Set(Attr.Method, "get"); h.Set(Attr.Action, action); h.Set(Attr.Role, "search");
        h.Open(Tag.Div); h.Class("search"u8); Icon.Write(ref h, Ic.Search);
        h.Open(Tag.Input); h.Class("input"u8); h.Set(Attr.Type, "search"); h.Set(Attr.NameOf, "q"); h.Set(Attr.Value, query ?? ""); h.AttrT(Attr.Placeholder, "search.placeholder"); h.AttrT(Attr.AriaLabel, "search.placeholder");
        h.Set(Attr.Autocomplete, "off"); if (Focus) h.Flag(Attr.Autofocus);
        h.Close(Tag.Input);
        h.Close(Tag.Div);
        h.Open(Tag.Button); h.Class("btn"u8); h.Set(Attr.Type, "submit"); h.T("search.go"); h.Close(Tag.Button);
        h.Close(Tag.Form);
    }
}

/// <summary>
/// The sources the person may use, as boxes in a form posted to <paramref name="action"/> (the page hands the fields to <c>ChangeDesk</c>, kind <c>sources</c>): the sources that are checked are on, none checked is none on.
/// </summary>
public sealed class SearchSourceForm(string action, string? query, IReadOnlyList<SearchSourceChoice> sources) : IComponent
{
    public void Write(ref Html h)
    {
        h.Use("c/DeskFrame.css");
        if (sources.Count == 0) return;
        h.Open(Tag.Div); h.Class("search-sources"u8);
        h.Open(Tag.H2); h.Class("grid-title"u8); h.T("search.sources"); h.Close(Tag.H2);
        Form.Begin(ref h, action, "stack");
        Hidden(ref h, "kind", "sources");
        Hidden(ref h, "q", query ?? "");
        h.Open(Tag.Div); h.Class("grid-pick"u8); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, "search.sources");
        foreach (var s in sources)
        {
            h.Open(Tag.Label); h.Class("check"u8);
            h.Open(Tag.Input); h.Set(Attr.Type, "checkbox"); h.Set(Attr.NameOf, "apps"); h.Set(Attr.Value, s.Id); if (s.On) h.Flag(Attr.Checked);
            h.Open(Tag.Span); h.T(s.NameKey); h.Close(Tag.Span);
            h.Close(Tag.Label);
        }
        h.Close(Tag.Div);
        h.Open(Tag.Div); h.Class("grid-form-foot"u8);
        h.Open(Tag.Button); ButtonLook.Classes(ref h, ButtonKind.Primary, false, false); h.Set(Attr.Type, "submit"); h.T("search.sources_save"); h.Close(Tag.Button);
        h.Close(Tag.Div);
        h.Close(Tag.Form);
        h.Close(Tag.Div);
    }

    private static void Hidden(ref Html h, string name, string value)
    {
        h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, value);
    }
}

/// <summary>
/// The panel that opens from the menu bar's search button, the phone's search pill and Ctrl or Cmd with K (decision 398): the browser's popover with the field (a GET form to <paramref name="searchAt"/>, so without script
/// Enter leads to the search page) and, inside the element <c>b-search</c>, the room for the results the script types live from <c>searchAt/results</c>. It is written by <see cref="DeskFrame"/> when the page names its search.
/// </summary>
internal static class SearchPanel
{
    public const string Id = "d-spot";

    public static void Write(ref Html h, string searchAt)
    {
        h.Use("c/DeskFrame.css");
        h.Use("c/Search.js");
        h.Open(Tag.Div); h.Class("d-spot"u8); h.Set(Attr.Id, Id); h.Flag(Attr.Popover);
        h.Open(Tag.BSearch); h.Set(Attr.Data("src"), searchAt.TrimEnd('/') + "/results");
        new SearchField(searchAt, null) { Focus = true }.Write(ref h);
        new SearchResults("", []).Write(ref h);
        h.Open(Tag.A); h.Class("search-open"u8); h.Set(Attr.Href, searchAt); h.T("search.open"); h.Close(Tag.A);
        h.Close(Tag.BSearch);
        h.Close(Tag.Div);
    }
}
