using System.Globalization;

namespace Base.Ui;

/// <summary>
/// Several choices from a tree: check boxes as raised rows in a tray, in groups that fold open with the browser's own <c>details</c>. The box stands before its sign and name; the box of a row that holds others ticks all of
/// them and shows a dash while only some are ticked (script; without it each box is for itself). The rows are the <see cref="PickRow"/>s of the choice of one; their edit and add addresses are not used here.
/// Every ticked box posts its id under <c>name</c>, a row that holds others under <see cref="ParentName"/>; one that cannot be chosen posts nothing and only turns its rows.
/// </summary>
/// <param name="name">The name of the field.</param>
/// <param name="labelKey">The heading and the name of the group (a text key).</param>
/// <param name="rows">Flat, in the order the list shows them.</param>
public sealed class CheckTree(string name, string labelKey, IReadOnlyList<PickRow> rows) : IComponent
{
    /// <summary>The ticked ids before anything was sent.</summary>
    public IReadOnlyList<string> Selected { get; init; } = [];
    /// <summary>The field name of the rows that hold others; null: the same as the rows'.</summary>
    public string? ParentName { get; init; }
    /// <summary>The form's state: what was sent wins over <see cref="Selected"/>, and the field's error shows over the list.</summary>
    public FormState State { get; init; } = FormState.Empty;
    /// <summary>The heading over the list; false: the card it stands in has the same one.</summary>
    public bool Titled { get; init; } = true;
    /// <inheritdoc cref="PickList.Search"/>
    public bool Search { get; init; } = true;
    internal string SearchKey { get; init; } = "picklist.search";
    internal string NothingKey { get; init; } = "picklist.nothing";
    /// <summary>The rows are the matches of a search of the server: none at all says so.</summary>
    internal bool Searched { get; init; }
    /// <summary>Rows that are chosen but can no longer be (<see cref="PickManyField"/> marks them).</summary>
    internal IReadOnlySet<string>? Gone { get; init; }
    /// <summary>A group that holds a tick stands open (<see cref="PickManyField"/>).</summary>
    internal bool OpenTicked { get; init; }

    public void Write(ref Html h)
    {
        h.Use("c/PickField.css"); h.Use("c/CheckTree.css"); h.Use("c/CheckTree.js");
        var error = State.Error(name);
        var own = State.Values(name, Selected).ToHashSet(StringComparer.Ordinal);
        var parents = ParentName is null ? own : State.Values(ParentName, Selected).ToHashSet(StringComparer.Ordinal);
        h.Open(Tag.BCheckTree); h.Class("ck"u8);
        if (Titled) { h.Open(Tag.H3); h.T(labelKey); h.Close(Tag.H3); }
        if (error is not null) { h.Open(Tag.P); h.Class("field-error"u8); Icon.WriteSmall(ref h, Ic.Alert); h.Open(Tag.Span); h.T(FieldFrame.ErrorKey(in h, error)); h.Close(Tag.Span); h.Close(Tag.P); }
        if (Search && rows.Count(r => r.Choosable) >= FilterBar.SearchFrom) PickRows.Search(ref h, SearchKey);
        h.Open(Tag.Div); h.Class("ck-list"u8); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, labelKey);
        var (top, under) = PickRows.Tree(rows);
        foreach (var r in top) Item(ref h, r, under, own, parents);
        h.Close(Tag.Div);
        h.Open(Tag.P); h.Class("pf-nothing"u8); if (!Searched || rows.Count > 0) h.Flag(Attr.Hidden); h.T(NothingKey); h.Close(Tag.P);
        h.Close(Tag.BCheckTree);
    }

    // whether a row's box is ticked, and whether something under it is not: a ticked row under it ticks it, and so does its own tick
    internal static (bool On, bool Partly) Ticked(PickRow r, ILookup<string, PickRow> under, HashSet<string> own, HashSet<string> parents)
    {
        var kids = under[r.Id].ToList();
        if (kids.Count == 0) return (own.Contains(r.Id), false);
        var states = kids.Select(k => Ticked(k, under, own, parents)).ToList();
        var on = states.Any(s => s.On) || (r.Choosable && parents.Contains(r.Id));
        return (on, on && !states.All(s => s.On && !s.Partly));
    }

    private void Item(ref Html h, PickRow r, ILookup<string, PickRow> under, HashSet<string> own, HashSet<string> parents, PickRow? heading = null)
    {
        var kids = under[r.Id].ToList();
        var (on, partly) = Ticked(r, under, own, parents);
        h.Open(Tag.Div); h.Class("ck-item"u8); if (Gone?.Contains(r.Id) == true) h.Class("ck-gone"u8);
        if (kids.Count == 0)
        {
            h.Open(Tag.Label); h.Class("check"u8); h.Class("ck-row"u8); PickRows.Borrow(ref h, r, heading);
            Box(ref h, r.Choosable ? name : null, r.Id, on);
            Face(ref h, r);
            h.Close(Tag.Label);
            h.Close(Tag.Div);
            return;
        }
        h.Open(Tag.Label); h.Class("check"u8); h.Class("ck-all"u8); Box(ref h, r.Choosable ? ParentName ?? name : null, r.Id, on, partly, r.Name); h.Close(Tag.Label);
        h.Open(Tag.Details); h.Class("ck-fold"u8); if (OpenTicked && on) h.Flag(Attr.Open);
        h.Open(Tag.Summary); h.Class("ck-row"u8); PickRows.Borrow(ref h, r, heading);
        Face(ref h, r);
        if (string.IsNullOrEmpty(r.End)) { h.Open(Tag.Span); h.Class("pf-end"u8); h.Text(kids.Count.ToString(CultureInfo.InvariantCulture)); h.Close(Tag.Span); }      // a figure of its own stands with the name
        Icon.WriteSmall(ref h, Ic.Down);
        h.Close(Tag.Summary);
        h.Open(Tag.Div); h.Class("ck-rows"u8); foreach (var k in kids) Item(ref h, k, under, own, parents, r); h.Close(Tag.Div);
        h.Close(Tag.Details);
        h.Close(Tag.Div);
    }

    private static void Face(ref Html h, PickRow r)
    {
        PickRows.Sign(ref h, r);
        PickRows.Name(ref h, r.Name, r.Sub, r.End);
    }

    private static void Box(ref Html h, string? field, string value, bool on, bool partly = false, string? label = null)
    {
        h.Open(Tag.Input); if (partly) h.Class("ck-part"u8); h.Set(Attr.Type, "checkbox"); if (field is not null) { h.Set(Attr.NameOf, field); h.Set(Attr.Value, value); } if (label is not null) h.Set(Attr.AriaLabel, label); if (on) h.Flag(Attr.Checked);
    }
}
