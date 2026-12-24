namespace Base.Ui;

/// <summary>One choice of a <see cref="FilterGroup"/>: the value it sends, its words (a text key or a text of the data), whether it is chosen, and how many entries it would show.</summary>
public readonly record struct FilterOption(string Value, string? TextKey, bool On = false, string? Text = null, int? Count = null, bool Not = false);

/// <summary>
/// A group of choices in a <see cref="FilterSheet"/>: <paramref name="Name"/> is the field they send, <paramref name="LabelKey"/> names the group. <paramref name="Own"/> is how many of the first options are the person's own (their languages): they stand in a row of their own before the rest.
/// With <paramref name="Tri"/> (several choices; implies <paramref name="Exclude"/>) every option is the pair of the chip and its "without" box, and with script (<c>FilterSheet.js</c>) the pair is ONE chip that a tap turns from off to with (<c>genre=a</c>), again to without (<c>genre_not=a</c>) and again to off; the legend "with / without" stands under the chips.
/// With <paramref name="Exclude"/> (several choices only) every chip has a small second box "without" that sends the value under <see cref="FilterGroup.NotName"/> (<c>genre_not</c>): a value is with (<c>genre=a</c>) or without (<c>genre_not=a</c>), and one sent both ways counts as without; <see cref="FilterOption.Not"/> is that box as it stands. One choice (<paramref name="Multi"/> false) is a radio group,
/// with <paramref name="AnyKey"/> as a first choice that sends the name with an empty value ("All", <c>?status=</c>): the page reads an empty value as no filter, as it does an absent one (with script, <c>FilterSheet.js</c> leaves the empty fields and the "All" choice out of the address when Apply is pressed, so the address stays short), and the count and the reset link count it as none; several are check boxes under one name, so the address carries the name once for each (<c>?tag=a&amp;tag=b</c>).
/// </summary>
public sealed record FilterGroup(string Name, string LabelKey, FilterOption[] Options, bool Multi = false, string? AnyKey = null, int Own = 0, bool Exclude = false, bool Tri = false) : IComponent
{
    /// <summary>The chips alone, with no label (a <see cref="FilterSection"/> has its heading), so a group can stand among the controls of a section.</summary>
    public void Write(ref Html h) => FilterSheet.WriteGroup(ref h, this, labelled: false);

    /// <summary>The field the "without" boxes of a group send (<c>genre</c> gives <c>genre_not</c>).</summary>
    public static string NotName(string name) => name + "_not";
}

/// <summary>A number range in a <see cref="FilterSheet"/> (the year from and to, a rating from): two number fields side by side (<see cref="FieldPair"/>, <see cref="FormControl"/>) named <paramref name="FromName"/> and <paramref name="ToName"/>, bounded by <paramref name="Min"/> and <paramref name="Max"/>, with the values now chosen (null: empty). A single bound (a rating from) leaves <paramref name="ToName"/> null.</summary>
public sealed record FilterRange(string FromName, string? ToName, string LabelKey, int Min, int Max, int? From = null, int? To = null) : IComponent
{
    /// <summary>The fields alone (a <see cref="FilterSection"/> has its heading; the label stays for a screen reader).</summary>
    public void Write(ref Html h) => FilterSheet.WriteRange(ref h, this);
}

/// <summary>
/// One group of a sectioned <see cref="FilterSheet"/> (<see cref="FilterSheet.Sections"/>): <paramref name="id"/> (a-z, 0-9, dash, underscore) names it in the list at the left, <paramref name="labelKey"/> is its heading (or <see cref="Text"/>, words of the data). First the <see cref="Quick"/> picks
/// as chips (links: a pick is one tap and works without script), then the exact <paramref name="controls"/> one under the other: a <see cref="FormSegmented"/> for one of a few, a <see cref="FilterRow"/> of multi-choice <see cref="FormSelect"/>s, a <see cref="FilterGroup"/> (chips; with <c>Tri</c> with and without),
/// a <see cref="FormRange"/> or a <see cref="FilterRange"/>; any <see cref="IComponent"/> works. The label of a segmented choice or a range is kept for a screen reader and not drawn again under the heading.
/// </summary>
public sealed class FilterSection(string id, string labelKey, params IComponent[] controls)
{
    public string Id => id;
    public string LabelKey => labelKey;
    public IComponent[] Controls => controls;

    /// <summary>The heading and the entry of the list as words of the data; replaces the key.</summary>
    public string? Text { get; init; }

    /// <summary>The quick picks of the group: chips before the exact control, each leading to the list with a preset.</summary>
    public Chip[] Quick { get; init; } = [];

    public string QuickLabelKey { get; init; } = "filtersheet.quick";
}

/// <summary>Several controls of a <see cref="FilterSection"/> side by side in equal columns (three dropdowns "Sound", "Subtitles", "Output"); one column on a phone.</summary>
public sealed class FilterRow(params IComponent[] controls) : IComponent
{
    public void Write(ref Html h)
    {
        h.Open(Tag.Div); h.Class("filter-row"u8);
        foreach (var c in controls) c.Write(ref h);
        h.Close(Tag.Div);
    }
}

/// <summary>
/// The filters of a list: groups of choices drawn as chips (<see cref="Chips"/>' look: real radio buttons and check boxes, so the keys and a screen reader work as they do everywhere), an "Apply" button, "Reset" and how many
/// entries the filter shows now. It is a <see cref="BottomSheet"/> (decision 732) that a link opens by the address: <see cref="Opener"/> is the address a <see cref="ToolbarFilter"/> or a button leads to; the form is a GET form,
/// so the choice lands in the address of the list and a reload shows the same list, with no script (PAGE-01). On a phone the sheet rises from the bottom edge, on a wide window it stands centred like a dialog.
/// The count in the foot is the server's number for the filters as they stand when the page is written: base has no live way for a GET form (<see cref="Swap"/> posts), so it changes with Apply; an app that wants it live asks its own <see cref="Part"/> for the count.
/// <see cref="Keep"/> carries the rest of the address (a search, a sort) as hidden fields; <see cref="ResetHref"/> is the address of the list without the filters. Write the sheet outside the toolbar's form.
/// </summary>
public sealed class FilterSheet(string id, string titleKey, string action, params FilterGroup[] groups) : IComponent
{
    /// <summary>Quick picks: a row of chips at the top, each a link to the list with a preset (the address carries the whole choice), so a preset is one tap and works without script. <see cref="QuickLabelKey"/> names the row.</summary>
    public Chip[] Quick { get; init; } = [];

    public string QuickLabelKey { get; init; } = "filtersheet.quick";

    /// <summary>
    /// The dialog of the draft: ONE wide dialog (a full-height sheet on a phone) with the list of the groups at the left (with script a tap scrolls to the group and the one in view is marked; without script the list is not shown), ALL groups one under the other in one scrolling column at the right,
    /// and the foot with "Reset" and "Show n results" (<see cref="Count"/>). Set it and the groups of the constructor, <see cref="Quick"/> and <see cref="Ranges"/> are not written: the sections hold them.
    /// </summary>
    public FilterSection[] Sections { get; init; } = [];

    /// <summary>The title as words of the data ("Filter · Anime", the name of the list) in place of the text key of the constructor.</summary>
    public string? TitleText { get; init; }

    /// <summary>Number ranges, written after the groups of choices.</summary>
    public FilterRange[] Ranges { get; init; } = [];

    /// <summary>The address that opens the sheet with this id.</summary>
    public static string Opener(string id) => BottomSheet.Opener(id);

    /// <summary>The other parts of the address, sent again as hidden fields.</summary>
    public IReadOnlyList<(string Name, string Value)> Keep { get; init; } = [];

    /// <summary>The list without its filters; the "Reset" link. Null leaves the link out.</summary>
    public string? ResetHref { get; init; }

    /// <summary>How many entries the list shows with the filters as they stand (written in the foot).</summary>
    public int? Count { get; init; }

    public void Write(ref Html h)
    {
        foreach (var sec in Sections) if (!BottomSheet.IsId(sec.Id)) throw new ArgumentException("A section id is 1 to 40 characters of a-z, 0-9, dash, underscore.", nameof(Sections));
        new BottomSheet(id, titleKey, new Body(this, id, action, groups)) { TitleText = TitleText }.Write(ref h);
    }

    private sealed class Body(FilterSheet s, string id, string action, FilterGroup[] groups) : IComponent
    {
        public void Write(ref Html h)
        {
            h.Use("c/FilterSheet.js");
            h.Open(Tag.BFilter);
            Form.Begin(ref h, action, s.Sections.Length > 0 ? "filter-form filter-sections" : "filter-form", get: true);
            for (var i = 0; i < s.Keep.Count; i++) { h.Open(Tag.Input); h.Set(Attr.Type, "hidden"); h.Set(Attr.NameOf, s.Keep[i].Name); h.Set(Attr.Value, s.Keep[i].Value); }
            if (s.Sections.Length > 0) { WriteSections(ref h); h.Close(Tag.Form); h.Close(Tag.BFilter); return; }
            if (s.Quick.Length > 0) new Chips(s.QuickLabelKey, s.Quick) { Wrap = true }.Write(ref h);
            foreach (var g in groups) WriteGroup(ref h, g, labelled: true);
            foreach (var r in s.Ranges) WriteRange(ref h, r);
            h.Open(Tag.Div); h.Class("sheet-foot"u8); h.Class("filter-foot"u8);
            if (s.Count is { } n) { h.Open(Tag.Span); h.Class("filter-count"u8); h.Set(Attr.Role, "status"); h.T("filtersheet.count", ("n", n)); h.Close(Tag.Span); }
            if (s.ResetHref is { } reset) new LinkButton(reset, "filtersheet.reset", ButtonKind.Quiet).Write(ref h);
            new Button("filtersheet.apply", ButtonKind.Primary).Write(ref h);
            h.Close(Tag.Div);
            h.Close(Tag.Form);
            h.Close(Tag.BFilter);
        }

        private void WriteSections(ref Html h)
        {
            // the list of the groups is written hidden and FilterSheet.js shows it: a link to a place in the sheet would close the sheet, whose address is its :target
            h.Open(Tag.Nav); h.Class("filter-nav"u8); h.AttrT(Attr.AriaLabel, "filtersheet.groups");
            foreach (var sec in s.Sections)
            {
                h.Open(Tag.Button); h.Class("filter-nav-item"u8); h.Set(Attr.Type, "button"); h.Set(Attr.Data("to"), id + "-" + sec.Id);
                if (sec.Text is not null) h.Text(sec.Text); else h.T(sec.LabelKey);
                h.Close(Tag.Button);
            }
            h.Close(Tag.Nav);
            h.Open(Tag.Div); h.Class("filter-main"u8);
            foreach (var sec in s.Sections)
            {
                var sid = id + "-" + sec.Id;
                h.Open(Tag.Section); h.Class("filter-section"u8); h.Set(Attr.Id, sid); h.Set(Attr.AriaLabelledBy, sid + "-h");
                h.Open(Tag.H3); h.Class("filter-heading"u8); h.Set(Attr.Id, sid + "-h"); if (sec.Text is not null) h.Text(sec.Text); else h.T(sec.LabelKey); h.Close(Tag.H3);
                if (sec.Quick.Length > 0) new Chips(sec.QuickLabelKey, sec.Quick) { Wrap = true }.Write(ref h);
                foreach (var c in sec.Controls) c.Write(ref h);
                h.Close(Tag.Section);
            }
            h.Close(Tag.Div);
            h.Open(Tag.Div); h.Class("sheet-foot"u8); h.Class("filter-foot"u8);
            if (s.ResetHref is { } reset) new LinkButton(reset, "filtersheet.reset", ButtonKind.Neutral).Write(ref h);
            h.Open(Tag.Button); ButtonLook.Classes(ref h, ButtonKind.Primary, iconOnly: false, wide: false); h.Set(Attr.Type, "submit");
            if (s.Count is { } n) h.T("filtersheet.show", ("n", n)); else h.T("filtersheet.apply");
            h.Close(Tag.Button);
            h.Close(Tag.Div);
        }
    }

    internal static void WriteRange(ref Html h, FilterRange r)
    {
        h.Open(Tag.Div); h.Class("filter-group"u8); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, r.LabelKey);
        if (r.ToName is not null) { h.Open(Tag.Span); h.Class("field-label"u8); h.Set(Attr.AriaHidden, "true"); h.T(r.LabelKey); h.Close(Tag.Span); }
        var from = new FormControl(r.FromName, r.ToName is null ? r.LabelKey : "filtersheet.from", FormState.Empty, ControlKind.Number, 0, r.From?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "").Range(Num(r.Min), Num(r.Max));
        if (r.ToName is null) from.Write(ref h);
        else
        {
            var to = new FormControl(r.ToName, "filtersheet.to", FormState.Empty, ControlKind.Number, 0, r.To?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "").Range(Num(r.Min), Num(r.Max));
            new FieldPair(from, to).Write(ref h);
        }
        h.Close(Tag.Div);
    }

    private static string Num(int n) => n.ToString(System.Globalization.CultureInfo.InvariantCulture);

    internal static void WriteGroup(ref Html h, FilterGroup g, bool labelled)
    {
        h.Open(Tag.Div); h.Class("filter-group"u8); h.Set(Attr.Role, "group"); h.AttrT(Attr.AriaLabel, g.LabelKey);
        if (labelled) { h.Open(Tag.Span); h.Class("field-label"u8); h.Set(Attr.AriaHidden, "true"); h.T(g.LabelKey); h.Close(Tag.Span); }
        h.Open(Tag.Div); h.Class("chips"u8); h.Class("wraps"u8);
        var none = !g.Options.Any(o => o.On);
        if (!g.Multi && g.AnyKey is not null) WriteChoice(ref h, g, new FilterOption("", g.AnyKey, none));
        for (var i = 0; i < g.Options.Length; i++)
        {
            if (i == g.Own && i > 0) { h.Open(Tag.Span); h.Class("chip-sep"u8); h.Set(Attr.AriaHidden, "true"); h.Close(Tag.Span); }
            WriteChoice(ref h, g, g.Options[i]);
        }
        h.Close(Tag.Div);
        if (g.Tri)
        {
            // the legend of the two states a chip can have besides off, each with its sign (the owner, 23 Dec: no dots)
            h.Open(Tag.P); h.Class("filter-legend"u8);
            h.Open(Tag.Span); h.Class("filter-legend-with"u8); Icon.WriteSmall(ref h, Ic.Check); h.T("filtersheet.legend_with"); h.Close(Tag.Span);
            h.Open(Tag.Span); h.Class("filter-legend-without"u8); Icon.WriteSmall(ref h, Ic.X); h.T("filtersheet.legend_without"); h.Close(Tag.Span);
            h.Close(Tag.P);
        }
        h.Close(Tag.Div);
    }

    internal static void WriteChoice(ref Html h, FilterGroup g, FilterOption o)
    {
        var pair = g.Multi && (g.Exclude || g.Tri);
        if (g.Tri) { h.Open(Tag.Span); h.Class("chip-pair"u8); }
        h.Gap(); h.Open(Tag.Label); h.Class("chip"u8); if (o.On) h.Class("on"u8);
        h.Open(Tag.Input); h.Class("sr-only"u8); h.Set(Attr.Type, g.Multi ? "checkbox" : "radio"); h.Set(Attr.NameOf, g.Name); h.Set(Attr.Value, o.Value); if (o.On) h.Flag(Attr.Checked); h.Close(Tag.Input);
        h.Open(Tag.Span); PartWords.Put(ref h, o.TextKey, o.Text); h.Close(Tag.Span);
        if (o.Count is { } c) { h.Gap(); h.Open(Tag.Span); h.Class("chip-count"u8); h.Number(c); h.Close(Tag.Span); }
        h.Close(Tag.Label);
        if (pair)
        {
            var words = o.Text ?? h.Plain(o.TextKey ?? "");
            h.Gap(); h.Open(Tag.Label); h.Class("chip"u8); h.Class("chip-not"u8); if (o.Not) h.Class("on"u8);
            h.Open(Tag.Input); h.Class("sr-only"u8); h.Set(Attr.Type, "checkbox"); h.Set(Attr.NameOf, FilterGroup.NotName(g.Name)); h.Set(Attr.Value, o.Value); if (o.Not) h.Flag(Attr.Checked); h.Close(Tag.Input);
            Icon.WriteSmall(ref h, Ic.X);
            h.Open(Tag.Span); h.Class("sr-only"u8); h.T("filtersheet.without", ("name", words)); h.Close(Tag.Span);
            h.Close(Tag.Label);
        }
        if (g.Tri) h.Close(Tag.Span);
    }
}
