using System.Globalization;

namespace Base.Ui;

/// <summary>
/// One row one can choose in a <see cref="PickList"/>, a <see cref="PickField"/> or a <see cref="CheckTree"/>: a category, an account, a contract. <paramref name="ParentId"/> is the row it stands under (one that is not in
/// the list makes it a top row). The sign is <see cref="Sign"/>, else a square mark with <see cref="Icon"/> (else the first letter) on <see cref="Colour"/> (0 to 9, <c>--cat-n</c>).
/// </summary>
public sealed record PickRow(string Id, string Name, string? ParentId = null)
{
    public int Colour { get; init; } = -1;
    public string? Icon { get; init; }
    /// <summary>A sign of the app's own (a bank's plate); it wins over <see cref="Icon"/> and <see cref="Colour"/>.</summary>
    public IComponent? Sign { get; init; }
    /// <summary>A quiet second line: the bank, a currency, an amount.</summary>
    public string? Sub { get; init; }
    /// <summary>A figure at the end of the row.</summary>
    public string? End { get; init; }
    /// <summary>False: only the heading of what stands under it (a bank over its accounts).</summary>
    public bool Choosable { get; init; } = true;
    /// <summary>Where the row is changed: the pencil at it (not in a <see cref="CheckTree"/>).</summary>
    public string? EditHref { get; init; }
    /// <summary>Where one under it is made: the last row of what it holds, or a plus at it while it holds nothing (not in a <see cref="CheckTree"/>).</summary>
    public string? AddHref { get; init; }
}

/// <summary>The rows as a tree, and what every kind of list writes of one row.</summary>
internal static class PickRows
{
    public static (IEnumerable<PickRow> Top, ILookup<string, PickRow> Under) Tree(IReadOnlyList<PickRow> rows)
    {
        var known = rows.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        bool Stands(PickRow r) => r.ParentId is { Length: > 0 } p && known.Contains(p);
        return (rows.Where(r => !Stands(r)), rows.Where(Stands).ToLookup(r => r.ParentId!, StringComparer.Ordinal));
    }

    /// <summary>The row as a closed field shows it: without a sign of its own it has its heading's (a bank's plate over its accounts).</summary>
    public static PickRow Closed(PickRow r, PickRow? heading) => Borrows(r, heading) ? r with { Sign = heading!.Sign } : r;

    /// <summary>Marks such a row in the window (<c>data-pf-borrow</c>), so the script writes the field the same way.</summary>
    public static void Borrow(ref Html h, PickRow r, PickRow? heading)
    {
        if (Borrows(r, heading)) h.Flag(Attr.Data("pf-borrow"));
    }

    private static bool Borrows(PickRow r, PickRow? heading) => r.Sign is null && heading?.Sign is not null;

    public static void Sign(ref Html h, PickRow r)
    {
        if (r.Sign is { } own) own.Write(ref h);
        else new Avatar(r.Name) { IconName = r.Icon, Cat = r.Colour is >= 0 and <= 9 ? r.Colour : null, Square = true }.Write(ref h);
    }

    /// <summary>The name with its second line. A row with a figure at its end holds it too (<c>pf-valued</c>): it floats beside the name and, where both do not fit, goes on behind the second line; a name is never broken inside a word for it.</summary>
    public static void Name(ref Html h, string name, string? sub, string? end = null)
    {
        h.Open(Tag.Span); h.Class("pf-name"u8); if (!string.IsNullOrEmpty(end)) h.Class("pf-valued"u8);
        h.Open(Tag.Span); h.Text(name); h.Close(Tag.Span);
        if (!string.IsNullOrEmpty(end)) { h.Open(Tag.Span); h.Class("pf-end"u8); h.Text(end); h.Close(Tag.Span); }      // before the second line: a float stands in the first line it fits
        if (!string.IsNullOrEmpty(sub)) { h.Open(Tag.Span); h.Class("pf-sub"u8); h.Text(sub); h.Close(Tag.Span); }
        h.Close(Tag.Span);
    }

    public static void Search(ref Html h, string key, string? field = null, string value = "")
    {
        h.Open(Tag.Div); h.Class("search"u8); h.Class("pf-search"u8);
        Icon.Write(ref h, Ic.Search);
        h.Open(Tag.Input); h.Class("input"u8); h.Set(Attr.Type, "search"); h.Flag(Attr.Data("pf-find"));
        if (field is not null) { h.Set(Attr.NameOf, field); h.Set(Attr.Value, value); }
        h.AttrT(Attr.Placeholder, key); h.AttrT(Attr.AriaLabel, key); h.Set(Attr.Autocomplete, "off"); h.Set(Attr.Of("enterkeyhint"), "search");
        h.Close(Tag.Div);
    }
}

/// <summary>
/// Everything one can choose, one of it: a search on top, what was used last, then one list whose groups fold with the browser's own <c>details</c>. The rows are real radio buttons of the form around the list, so the choice
/// is sent with it and works without script. This is the inside of a <see cref="PickField"/>'s window; on its own it is a window (or a page) whose only question is the choice: with script a press on a row sends the form
/// (<see cref="Submits"/>). A row with <see cref="PickRow.EditHref"/> has its pencil, the last row in a group is "New in {name}" and a row that holds nothing has a plus (<see cref="PickRow.AddHref"/>).
/// With <see cref="Source"/> and script those keys lay the app's own dialog page over the window and the rows are read anew; without a source they are plain links.
/// </summary>
public sealed class PickList(string name, IReadOnlyList<PickRow> rows) : IComponent
{
    private static readonly Attr DataId = Attr.Data("id"), DataTake = Attr.Data("pf-take"), DataSource = Attr.Data("pf-source"), DataCard = Attr.Data("pf-card"), DataSubmits = Attr.Data("pf-submits");

    /// <summary>The chosen id; empty or null: none (with <see cref="NoneKey"/> its row is the chosen one).</summary>
    public string? Value { get; init; }
    /// <summary>The words of the first row "none of them" (a text key), which posts an empty value; null: one must be chosen.</summary>
    public string? NoneKey { get; init; }
    public string NoneIcon { get; init; } = Ic.X;
    /// <summary>What was used last, newest first: chips over the list (at most six, with script).</summary>
    public IReadOnlyList<string> Recent { get; init; } = [];
    /// <summary>The page of the app that writes these rows anew (a page whose content is a <see cref="PickList"/>), read after one was added or changed over the window. The page that saves a new one redirects to an address with <c>?made=&lt;id&gt;</c>.</summary>
    public string? Source { get; init; }
    /// <summary>The key "New" under the list (a standalone list; a field has <see cref="PickField.NewHref"/>): where a new top row is made.</summary>
    public string? NewHref { get; init; }
    public string NewKey { get; init; } = "picklist.new";
    /// <summary>The name of the group for a screen reader (a text key).</summary>
    public string TitleKey { get; init; } = "picklist.title";
    /// <summary>With script a press on a row sends the form around the list. False for a list beside other fields.</summary>
    public bool Submits { get; init; } = true;
    /// <summary>False: no search field. Else there is one from <see cref="FilterBar.SearchFrom"/> rows that can be chosen on.</summary>
    public bool Search { get; init; } = true;

    internal string SearchKey { get; init; } = "picklist.search";
    internal string NothingKey { get; init; } = "picklist.nothing";
    /// <summary>The rows are the matches of a search of the server: none at all says so.</summary>
    internal bool Searched { get; init; }

    public void Write(ref Html h)
    {
        Use(ref h);
        h.Open(Tag.BChoose); h.Class("pf-form"u8); if (Submits) h.Flag(DataSubmits);
        Inner(ref h, null);
        if (NewHref is not null) Key(ref h, NewHref, NewKey, Ic.Plus, "go", "pf-new", Source is not null);
        h.Close(Tag.BChoose);
    }

    internal static void Use(ref Html h) { h.Use("c/PickField.css"); h.Use("c/PickField.js"); }

    /// <summary>A key of the window. With a source it is a button the script lays the page over the window for, else a plain link.</summary>
    internal static void Key(ref Html h, string href, string textKey, string icon, string kind, string cls, bool laid, string? name = null, bool only = false)
    {
        var tag = laid ? Tag.Button : Tag.A;
        h.Open(tag); h.Class("btn"u8); h.Class(kind); h.Class(cls); if (only) h.Class("icon-only"u8);
        if (laid) { h.Set(Attr.Type, "button"); h.Set(DataCard, href); } else h.Set(Attr.Href, href);
        if (only) { if (name is null) h.AttrT(Attr.AriaLabel, textKey); else h.AttrT(Attr.AriaLabel, textKey, ("name", name)); }
        Icon.WriteSmall(ref h, icon);
        if (!only) { h.Open(Tag.Span); if (name is null) h.T(textKey); else h.T(textKey, ("name", name)); h.Close(Tag.Span); }
        h.Close(tag);
    }

    internal void Inner(ref Html h, string? labelledBy)
    {
        if (Search && rows.Count(r => r.Choosable) >= FilterBar.SearchFrom) PickRows.Search(ref h, SearchKey);
        var recent = Recent.Select(id => rows.FirstOrDefault(r => r.Id == id && r.Choosable)).OfType<PickRow>().Take(6).ToList();
        if (recent.Count > 0)
        {
            h.Open(Tag.Div); h.Class("pf-recent"u8);
            h.Open(Tag.Span); h.Class("field-label"u8); h.T("picklist.recent"); h.Close(Tag.Span);
            h.Open(Tag.Div); h.Class("pf-chips"u8);
            foreach (var r in recent) { h.Open(Tag.Button); h.Class("chip"u8); h.Set(Attr.Type, "button"); h.Set(DataTake, r.Id); PickRows.Sign(ref h, r); h.Open(Tag.Span); h.Text(r.Name); h.Close(Tag.Span); h.Close(Tag.Button); }
            h.Close(Tag.Div);
            h.Close(Tag.Div);
        }
        var (top, under) = PickRows.Tree(rows);
        var roots = top.ToList();
        var chosen = Value ?? "";
        h.Open(Tag.Div); h.Class("pf-list"u8); if (roots.Count > 11) h.Class("long"u8); h.Set(Attr.Role, "radiogroup");
        if (labelledBy is null) h.AttrT(Attr.AriaLabel, TitleKey); else h.Set(Attr.AriaLabelledBy, labelledBy);
        if (Source is not null) h.Set(DataSource, Source);
        if (NoneKey is not null)
        {
            h.Open(Tag.Div); h.Class("pf-item"u8); h.Class("pf-none"u8);
            h.Open(Tag.Label); h.Class("pf-row"u8); Radio(ref h, "", chosen.Length == 0); None(ref h, NoneKey, NoneIcon); h.Close(Tag.Label);
            h.Close(Tag.Div);
        }
        foreach (var root in roots) Item(ref h, root, under, chosen);
        h.Close(Tag.Div);
        h.Open(Tag.P); h.Class("pf-nothing"u8); if (!Searched || rows.Count > 0) h.Flag(Attr.Hidden); h.T(NothingKey); h.Close(Tag.P);
    }

    internal static void None(ref Html h, string key, string icon)
    {
        new Avatar(h.Plain(key)) { IconName = icon, Square = true }.Write(ref h);
        h.Open(Tag.Span); h.Class("pf-name"u8); h.Open(Tag.Span); h.T(key); h.Close(Tag.Span); h.Close(Tag.Span);
    }

    private void Radio(ref Html h, string value, bool on)
    {
        h.Open(Tag.Input); h.Class("sr-only"u8); h.Set(Attr.Type, "radio"); h.Set(Attr.NameOf, name); h.Set(Attr.Value, value); if (on) h.Flag(Attr.Checked);
    }

    private static bool Holds(PickRow r, ILookup<string, PickRow> under, string chosen) => under[r.Id].Any(k => k.Id == chosen || Holds(k, under, chosen));

    // one row with its keys and, folded under it, what it holds, however deep
    private void Item(ref Html h, PickRow r, ILookup<string, PickRow> under, string chosen, PickRow? heading = null)
    {
        var kids = under[r.Id].ToList();
        h.Open(Tag.Div); h.Class("pf-item"u8); if (kids.Count > 0) h.Class("pf-group"u8);
        h.Open(Tag.Div); h.Class("pf-head"u8);
        var tag = r.Choosable ? Tag.Label : Tag.Div;
        h.Open(tag); h.Class("pf-row"u8); if (!r.Choosable) h.Class("pf-title"u8); h.Set(DataId, r.Id); PickRows.Borrow(ref h, r, heading);
        if (r.Choosable) Radio(ref h, r.Id, r.Id == chosen);
        PickRows.Sign(ref h, r);
        PickRows.Name(ref h, r.Name, r.Sub, r.End);
        h.Close(tag);
        if (r.EditHref is not null) Key(ref h, r.EditHref, "picklist.edit", Ic.Edit, "ghost", "pf-key-edit", Source is not null, r.Name, only: true);
        if (kids.Count == 0 && r.AddHref is not null) Key(ref h, r.AddHref, "picklist.new_in", Ic.Plus, "ghost", "pf-key-add", Source is not null, r.Name, only: true);
        h.Close(Tag.Div);
        if (kids.Count > 0)
        {
            h.Open(Tag.Details); h.Class("pf-fold"u8); if (Holds(r, under, chosen)) h.Flag(Attr.Open);
            h.Open(Tag.Summary); h.AttrT(Attr.AriaLabel, "picklist.fold", ("name", r.Name));
            h.Open(Tag.Span); h.Text(kids.Count.ToString(CultureInfo.InvariantCulture)); h.Close(Tag.Span); Icon.WriteSmall(ref h, Ic.Down);
            h.Close(Tag.Summary);
            h.Open(Tag.Div); h.Class("pf-kids"u8);
            foreach (var k in kids) Item(ref h, k, under, chosen, r);
            if (r.AddHref is not null) Key(ref h, r.AddHref, "picklist.new_in", Ic.Plus, "ghost", "pf-new-in", Source is not null, r.Name);
            h.Close(Tag.Div);
            h.Close(Tag.Details);
        }
        h.Close(Tag.Div);
    }
}
